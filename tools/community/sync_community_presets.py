#!/usr/bin/env python3
"""Sync assets/community/presets.json and manage relay circuit breaker (Python 3 stdlib only).

Control-plane pipeline for RedOtter community presets:
- Ingests verified presets from GitHub Issues labeled `community-preset` (global / GitHub users)
  and optionally pulls incremental presets from a community relay node (e.g. China / no-GitHub users).
- Validates every MZ4/MZ5 share code (CRC-16/CCITT-FALSE, payload structure, GameTag match, empty Note),
  sanitizes display strings, enforces tag allowlist, and applies `assets/community/blocklist.json`.
- Maintains monotonic positive integer preset IDs compatible with the Windows launcher client.
- Runs a relay health watchdog that automatically trips/recovers `manifest.json` (`communityPresets.relayEndpoint`).
"""
from __future__ import annotations

import argparse
import base64
import datetime as dt
import hashlib
import json
import os
import re
import sys
import unicodedata
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path
from typing import Any, Optional

REPO_OWNER = "TheAutomatic"
REPO_NAME = "dlss-5-amd-project"
CANONICAL_INDEX_URL = (
    f"https://raw.githubusercontent.com/{REPO_OWNER}/{REPO_NAME}/v2.0/assets/community/presets.json"
)
GITHUB_SUBMIT_URL = (
    f"https://github.com/{REPO_OWNER}/{REPO_NAME}/issues/new?template=community-preset.yml"
)
USER_AGENT = "RedOtter-CommunityPresetsSync/1.0"
MAX_HTTP_BYTES = 4 * 1024 * 1024
MAX_CODE_CHARS = 65536
HTTP_TIMEOUT_SEC = 15

ALLOWED_TAGS = (
    "balanced",
    "quality",
    "performance",
    "natural",
    "vivid",
    "warm",
    "cool",
    "low-light",
)
ALLOWED_TAG_SET = frozenset(ALLOWED_TAGS)
MZ_PREFIX_RE = re.compile(r"^MZ([1-9]\d*):")
HEX4_RE = re.compile(r"^[0-9A-Fa-f]{4}$")
ISSUE_SECTION_RE = re.compile(r"^###\s+(.+?)\s*$", re.MULTILINE)


class ValidationError(ValueError):
    """Raised when a preset submission fails schema or MZ5 validation."""


class _NoRedirectHandler(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise urllib.error.HTTPError(req.full_url, code, f"Redirect blocked: {msg}", headers, fp)


def utc_now_iso() -> str:
    return dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def crc16_ccitt(payload: str) -> int:
    crc = 0xFFFF
    for b in payload.encode("utf-8"):
        crc ^= b << 8
        for _ in range(8):
            if crc & 0x8000:
                crc = ((crc << 1) ^ 0x1021) & 0xFFFF
            else:
                crc = (crc << 1) & 0xFFFF
    return crc


def unescape_field(value: str) -> str:
    if not value:
        return ""
    return value.replace("~3B", ";").replace("~7C", "|").replace("~7E", "~")


def normalize_game_tag(game: str) -> str:
    text = sanitize_text(game, 80)
    if not text:
        return ""
    text = text.replace("\\", "/").rsplit("/", 1)[-1].strip()
    if text.lower().endswith(".exe"):
        text = text[:-4]
    return text


def sanitize_text(value: Any, max_len: int) -> str:
    if not isinstance(value, str):
        return ""
    cleaned_chars = []
    for ch in value:
        cat = unicodedata.category(ch)
        if cat in ("Cc", "Cf"):
            if ch in ("\t", "\r", "\n"):
                cleaned_chars.append(" ")
            continue
        cleaned_chars.append(ch)
    normalized = re.sub(r"\s+", " ", "".join(cleaned_chars)).strip()
    if len(normalized) > max_len:
        normalized = normalized[:max_len].rstrip()
    return normalized


def sanitize_tags(raw: Any) -> list[str]:
    if isinstance(raw, str):
        items = [part.strip().lower() for part in re.split(r"[,;\s]+", raw) if part.strip()]
    elif isinstance(raw, list):
        items = [str(part).strip().lower() for part in raw if isinstance(part, str)]
    else:
        return []
    result: list[str] = []
    for tag in items:
        if tag in ALLOWED_TAG_SET and tag not in result:
            result.append(tag)
            if len(result) >= 3:
                break
    return result


def sanitize_memory_gb(raw: Any) -> int:
    if isinstance(raw, bool):
        return 0
    if isinstance(raw, (int, float)):
        val = int(round(raw))
    elif isinstance(raw, str):
        m = re.search(r"\d+", raw)
        val = int(m.group(0)) if m else 0
    else:
        return 0
    return val if 0 < val <= 4096 else 0


def validate_https_endpoint(url: str, *, allow_empty: bool = True) -> str:
    text = (url or "").strip().rstrip("/")
    if not text:
        if allow_empty:
            return ""
        raise ValidationError("Empty endpoint URL")
    parsed = urllib.parse.urlparse(text)
    if parsed.scheme != "https" or not parsed.hostname or parsed.username or parsed.password:
        raise ValidationError(f"Endpoint must be a clean HTTPS URL: {url}")
    if parsed.port not in (None, 443):
        raise ValidationError(f"Relay endpoint must use standard HTTPS port 443: {url}")
    if parsed.query or parsed.fragment:
        raise ValidationError(f"Endpoint must not contain query or fragment: {url}")
    return text


def validate_share_code(code: str, expected_game: str) -> tuple[str, str]:
    """Validate an MZ4/MZ5 share code and return (normalized_code, decoded_game_tag)."""
    if not isinstance(code, str):
        raise ValidationError("Share code must be a string")
    text = code.strip()
    if not text or len(text) > MAX_CODE_CHARS:
        raise ValidationError("Share code is empty or exceeds maximum length")
    m = MZ_PREFIX_RE.match(text)
    if not m:
        raise ValidationError("Missing MZ version prefix")
    version = int(m.group(1))
    if version not in (4, 5):
        raise ValidationError(f"Unsupported MZ version: {version}")

    end = text.rfind(";")
    if end < 4 or len(text) != end + 5:
        raise ValidationError("Invalid CRC trailer format")
    crc_hex = text[end + 1 :]
    if not HEX4_RE.match(crc_hex):
        raise ValidationError("Invalid CRC hex digits")
    payload = text[len(m.group(0)) : end]
    if crc16_ccitt(payload) != int(crc_hex, 16):
        raise ValidationError("Share code CRC mismatch")

    parts = payload.split("|", 3)
    if len(parts) != 4 or parts[0] != "1":
        raise ValidationError("Invalid MZ payload schema version")
    game_tag = unescape_field(parts[1])
    note = unescape_field(parts[2])
    if note:
        raise ValidationError("Community preset share codes must not include embedded notes")
    if not game_tag:
        raise ValidationError("Share code is missing game tag")
    if expected_game and game_tag.lower() != expected_game.lower():
        raise ValidationError(f"Game tag mismatch: expected '{expected_game}', got '{game_tag}'")

    try:
        raw_bytes = base64.b64decode(parts[3], validate=True)
        decoded_text = raw_bytes.decode("utf-8", errors="strict")
    except Exception as exc:
        raise ValidationError(f"Invalid base64/UTF-8 payload: {exc}") from exc

    for line in decoded_text.split("\n"):
        if not line:
            continue
        cols = line.split("\t")
        if len(cols) != 4:
            raise ValidationError("Malformed TSV entry in share code")
        kind = cols[0]
        if kind == "G":
            if not cols[1] or not cols[2] or not cols[3]:
                raise ValidationError("Empty global entry column")
        elif kind == "L":
            if not cols[1].isdigit() or int(cols[1]) <= 0 or not cols[2] or not cols[3]:
                raise ValidationError("Invalid layer entry in share code")
        else:
            raise ValidationError(f"Unknown entry kind: {kind}")

    return text, game_tag


def code_sha256(code: str) -> str:
    return hashlib.sha256(code.strip().encode("utf-8")).hexdigest()


def parse_issue_form(body: str) -> dict[str, str]:
    """Parse GitHub Issue Form markdown body into normalized field keys."""
    if not isinstance(body, str) or not body.strip():
        return {}
    matches = list(ISSUE_SECTION_RE.finditer(body))
    fields: dict[str, str] = {}
    heading_map = (
        ("game tag", "game"),
        ("游戏标识", "game"),
        ("game display name", "game_name"),
        ("游戏名称", "game_name"),
        ("mz5 share code", "code"),
        ("mz5 分享码", "code"),
        ("redotter version", "launcher_version"),
        ("启动器版本", "launcher_version"),
        ("cpu model", "cpu"),
        ("处理器型号", "cpu"),
        ("gpu model", "gpu"),
        ("显卡型号", "gpu"),
        ("system ram", "memory_gb"),
        ("内存容量", "memory_gb"),
        ("tags", "tags"),
        ("标签", "tags"),
    )
    for idx, match in enumerate(matches):
        heading = match.group(1).strip().lower()
        start = match.end()
        end = matches[idx + 1].start() if idx + 1 < len(matches) else len(body)
        val = body[start:end].strip()
        if val == "_No response_":
            val = ""
        # Strip optional fenced code block around MZ5 code
        if val.startswith("```") and val.endswith("```"):
            lines = val.splitlines()
            if len(lines) >= 2:
                val = "\n".join(lines[1:-1]).strip()
        for needle, key in heading_map:
            if needle in heading:
                fields[key] = val
                break
    return fields


def normalize_candidate(raw: dict[str, Any], source: str) -> dict[str, Any]:
    """Validate and normalize a preset candidate from GitHub Issue or relay."""
    game = normalize_game_tag(raw.get("game", ""))
    code, decoded_game = validate_share_code(raw.get("code", ""), game)
    game = decoded_game
    game_name = sanitize_text(raw.get("gameName", ""), 120) or game
    created_at = sanitize_text(raw.get("createdAt", ""), 40) or utc_now_iso()
    launcher_version = sanitize_text(raw.get("launcherVersion", ""), 40)
    tags = sanitize_tags(raw.get("tags"))

    hw_raw = raw.get("hardware") if isinstance(raw.get("hardware"), dict) else {}
    hardware = {
        "cpu": sanitize_text(hw_raw.get("cpu", ""), 120),
        "gpu": sanitize_text(hw_raw.get("gpu", ""), 240),
        "memoryGb": sanitize_memory_gb(hw_raw.get("memoryGb", 0)),
    }
    use_count = raw.get("useCount", 0)
    if not isinstance(use_count, int) or isinstance(use_count, bool) or use_count < 0:
        use_count = 0

    entry: dict[str, Any] = {
        "game": game,
        "gameName": game_name,
        "code": code,
        "createdAt": created_at,
        "hardware": hardware,
        "tags": tags,
        "launcherVersion": launcher_version,
        "useCount": use_count,
        "source": source,
    }
    if "issueNumber" in raw and isinstance(raw["issueNumber"], int):
        entry["issueNumber"] = raw["issueNumber"]
    if "relayId" in raw and isinstance(raw["relayId"], str) and raw["relayId"]:
        entry["relayId"] = raw["relayId"]
    return entry


def http_get_json(url: str, headers: Optional[dict[str, str]] = None) -> Any:
    req_headers = {"User-Agent": USER_AGENT, "Accept": "application/json"}
    if headers:
        req_headers.update(headers)
    req = urllib.request.Request(url, headers=req_headers, method="GET")
    opener = urllib.request.build_opener(_NoRedirectHandler())
    with opener.open(req, timeout=HTTP_TIMEOUT_SEC) as resp:
        cl = resp.headers.get("Content-Length")
        if cl and cl.isdigit() and int(cl) > MAX_HTTP_BYTES:
            raise ValueError(f"Response too large: {cl} bytes")
        data = resp.read(MAX_HTTP_BYTES + 1)
        if len(data) > MAX_HTTP_BYTES:
            raise ValueError("Response exceeded maximum byte limit")
        return json.loads(data.decode("utf-8"))


def fetch_github_issue_candidates(token: Optional[str]) -> list[dict[str, Any]]:
    headers: dict[str, str] = {"Accept": "application/vnd.github+json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    candidates: list[dict[str, Any]] = []
    for page in range(1, 11):
        url = (
            f"https://api.github.com/repos/{REPO_OWNER}/{REPO_NAME}/issues"
            f"?labels=community-preset&state=open&per_page=100&page={page}"
        )
        items = http_get_json(url, headers=headers)
        if not isinstance(items, list) or not items:
            break
        for issue in items:
            if not isinstance(issue, dict) or "pull_request" in issue:
                continue
            parsed = parse_issue_form(issue.get("body") or "")
            if not parsed.get("code"):
                continue
            reactions = issue.get("reactions") if isinstance(issue.get("reactions"), dict) else {}
            upvotes = reactions.get("+1", 0) if isinstance(reactions.get("+1"), int) else 0
            raw = {
                "game": parsed.get("game", ""),
                "gameName": parsed.get("game_name", ""),
                "code": parsed.get("code", ""),
                "createdAt": issue.get("created_at") or utc_now_iso(),
                "launcherVersion": parsed.get("launcher_version", ""),
                "tags": parsed.get("tags", ""),
                "hardware": {
                    "cpu": parsed.get("cpu", ""),
                    "gpu": parsed.get("gpu", ""),
                    "memoryGb": parsed.get("memory_gb", 0),
                },
                "useCount": max(0, upvotes),
                "issueNumber": issue.get("number"),
            }
            try:
                candidates.append(normalize_candidate(raw, "github"))
            except ValidationError as exc:
                print(f"[skip] issue #{issue.get('number')}: {exc}", file=sys.stderr)
        if len(items) < 100:
            break
    return candidates


def fetch_relay_candidates(relay_cfg: dict[str, Any]) -> tuple[bool, list[dict[str, Any]]]:
    endpoint = validate_https_endpoint(relay_cfg.get("relayEndpoint", ""), allow_empty=True)
    if not endpoint:
        return False, []
    export_path = "/" + str(relay_cfg.get("exportPath") or "/api/presets").lstrip("/")
    url = endpoint + export_path
    try:
        payload = http_get_json(url)
    except Exception as exc:
        print(f"[relay] fetch failed ({url}): {exc}", file=sys.stderr)
        return False, []
    if not isinstance(payload, dict) or not isinstance(payload.get("presets"), list):
        print(f"[relay] invalid payload shape from {url}", file=sys.stderr)
        return False, []
    candidates: list[dict[str, Any]] = []
    for item in payload["presets"]:
        if not isinstance(item, dict):
            continue
        raw = dict(item)
        if isinstance(item.get("id"), str):
            raw["relayId"] = item["id"]
        try:
            candidates.append(normalize_candidate(raw, "relay"))
        except ValidationError as exc:
            print(f"[skip] relay item {item.get('id')}: {exc}", file=sys.stderr)
    return True, candidates


def merge_presets(
    existing_doc: dict[str, Any],
    candidates: list[dict[str, Any]],
    blocklist: dict[str, Any],
) -> dict[str, Any]:
    blocked_ids = set(str(x) for x in blocklist.get("blockedPresetIds", []))
    blocked_hashes = set(str(x).lower() for x in blocklist.get("blockedCodeSha256", []))
    blocked_issues = set(int(x) for x in blocklist.get("blockedIssueNumbers", []) if isinstance(x, int))
    blocked_relay_ids = set(str(x) for x in blocklist.get("blockedRelayIds", []))

    existing_presets = existing_doc.get("presets", []) if isinstance(existing_doc, dict) else []
    next_id = int(existing_doc.get("nextId", 1)) if isinstance(existing_doc, dict) else 1
    by_key: dict[tuple[str, str], dict[str, Any]] = {}

    for item in existing_presets:
        if not isinstance(item, dict):
            continue
        pid = str(item.get("id", ""))
        if not pid.isdigit() or int(pid) <= 0:
            continue
        next_id = max(next_id, int(pid) + 1)
        h = code_sha256(str(item.get("code", "")))
        if pid in blocked_ids or h in blocked_hashes:
            continue
        if isinstance(item.get("issueNumber"), int) and item["issueNumber"] in blocked_issues:
            continue
        if isinstance(item.get("relayId"), str) and item["relayId"] in blocked_relay_ids:
            continue
        key = (str(item.get("game", "")).lower(), h)
        by_key[key] = dict(item)

    for cand in candidates:
        h = code_sha256(cand["code"])
        if h in blocked_hashes:
            continue
        if isinstance(cand.get("issueNumber"), int) and cand["issueNumber"] in blocked_issues:
            continue
        if isinstance(cand.get("relayId"), str) and cand["relayId"] in blocked_relay_ids:
            continue
        key = (cand["game"].lower(), h)
        existing = by_key.get(key)
        if existing is not None:
            existing["useCount"] = max(int(existing.get("useCount", 0)), int(cand.get("useCount", 0)))
            if cand.get("tags") and not existing.get("tags"):
                existing["tags"] = cand["tags"]
            if cand.get("launcherVersion") and not existing.get("launcherVersion"):
                existing["launcherVersion"] = cand["launcherVersion"]
            continue
        pid = str(next_id)
        next_id += 1
        if pid in blocked_ids:
            continue
        record = {
            "id": pid,
            "game": cand["game"],
            "gameName": cand["gameName"],
            "code": cand["code"],
            "createdAt": cand["createdAt"],
            "hardware": cand["hardware"],
            "tags": cand["tags"],
            "launcherVersion": cand["launcherVersion"],
            "useCount": cand["useCount"],
            "source": cand["source"],
        }
        if "issueNumber" in cand:
            record["issueNumber"] = cand["issueNumber"]
        if "relayId" in cand:
            record["relayId"] = cand["relayId"]
        by_key[key] = record

    ordered = sorted(
        by_key.values(),
        key=lambda x: (str(x.get("createdAt", "")), int(x["id"])),
        reverse=True,
    )
    return {
        "schema": 1,
        "generated": utc_now_iso(),
        "nextId": next_id,
        "presets": ordered,
    }


def update_relay_circuit_breaker(
    manifest: dict[str, Any],
    relay_cfg: dict[str, Any],
    relay_ok: Optional[bool],
) -> None:
    cp = manifest.setdefault("communityPresets", {})
    cp.setdefault("schema", 1)
    cp.setdefault("enabled", False)
    cp.setdefault("githubSubmitUrl", GITHUB_SUBMIT_URL)
    cp.setdefault("minLauncherVersion", "2.3.3")

    configured_endpoint = validate_https_endpoint(relay_cfg.get("relayEndpoint", ""), allow_empty=True)
    mirror_url = validate_https_endpoint(relay_cfg.get("mirrorIndexUrl", ""), allow_empty=True)
    max_failures = max(1, int(relay_cfg.get("maxConsecutiveFailures", 3)))

    if not configured_endpoint:
        relay_cfg["consecutiveFailures"] = 0
        cp["relayEndpoint"] = ""
        cp["relayStatus"] = "disabled"
        cp["indexUrls"] = [CANONICAL_INDEX_URL]
        return

    if relay_ok is None:
        return

    if relay_ok:
        relay_cfg["consecutiveFailures"] = 0
        cp["relayEndpoint"] = configured_endpoint
        cp["relayStatus"] = "healthy"
        urls = [CANONICAL_INDEX_URL]
        if mirror_url and mirror_url != CANONICAL_INDEX_URL:
            urls.insert(0, mirror_url)
        cp["indexUrls"] = urls
    else:
        failures = int(relay_cfg.get("consecutiveFailures", 0)) + 1
        relay_cfg["consecutiveFailures"] = failures
        if failures >= max_failures:
            cp["relayEndpoint"] = ""
            cp["relayStatus"] = "degraded"
            cp["indexUrls"] = [CANONICAL_INDEX_URL]


def write_json_if_changed(path: Path, data: dict[str, Any], *, ignore_keys: tuple[str, ...] = ()) -> bool:
    def strip_ignored(obj: Any) -> Any:
        if isinstance(obj, dict):
            return {k: v for k, v in obj.items() if k not in ignore_keys}
        return obj

    if path.exists():
        old = json.loads(path.read_text(encoding="utf-8"))
        if strip_ignored(old) == strip_ignored(data):
            return False
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    return True


def main(argv: Optional[list[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="Sync RedOtter community presets SSOT and relay watchdog.")
    parser.add_argument("--repo-root", type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument("--dry-run", action="store_true", help="Validate and compute without writing files")
    parser.add_argument("--skip-github", action="store_true", help="Skip GitHub Issues API fetch")
    parser.add_argument("--skip-relay", action="store_true", help="Skip relay node fetch and watchdog")
    args = parser.parse_args(argv)

    root: Path = args.repo_root
    presets_path = root / "assets" / "community" / "presets.json"
    blocklist_path = root / "assets" / "community" / "blocklist.json"
    relay_cfg_path = root / "assets" / "community" / "relay-config.json"
    manifest_path = root / "assets" / "updates" / "manifest.json"

    existing_doc = json.loads(presets_path.read_text(encoding="utf-8")) if presets_path.exists() else {}
    blocklist = json.loads(blocklist_path.read_text(encoding="utf-8")) if blocklist_path.exists() else {}
    relay_cfg = json.loads(relay_cfg_path.read_text(encoding="utf-8")) if relay_cfg_path.exists() else {}
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))

    candidates: list[dict[str, Any]] = []
    if not args.skip_github:
        candidates.extend(fetch_github_issue_candidates(os.environ.get("GITHUB_TOKEN")))

    relay_ok: Optional[bool] = None
    if not args.skip_relay:
        configured = validate_https_endpoint(relay_cfg.get("relayEndpoint", ""), allow_empty=True)
        if configured:
            relay_ok, relay_items = fetch_relay_candidates(relay_cfg)
            candidates.extend(relay_items)
        else:
            relay_ok = None

    merged = merge_presets(existing_doc, candidates, blocklist)
    update_relay_circuit_breaker(manifest, relay_cfg, relay_ok)

    if args.dry_run:
        print(f"[dry-run] presets={len(merged['presets'])}, relayStatus={manifest['communityPresets'].get('relayStatus')}")
        return 0

    changed_presets = write_json_if_changed(presets_path, merged, ignore_keys=("generated",))
    changed_relay = write_json_if_changed(relay_cfg_path, relay_cfg)
    changed_manifest = write_json_if_changed(manifest_path, manifest)
    print(
        f"[sync] presets={len(merged['presets'])} (changed={changed_presets}), "
        f"relay_cfg_changed={changed_relay}, manifest_changed={changed_manifest}"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
