"""Style Workshop (community presets) client for Linux RedOtter (mirrors CommunityPresetClient.cs)."""
from __future__ import annotations

import json
import re
import urllib.parse
from pathlib import Path
from typing import Optional

from . import sharecode, updates

SUPPORTED_KINDS = ("dlssnr-mz5", "dlssnr-mz6", "dlssnr-cf-mz6", "camerafilters-mz6")
_DISPLAY_SEP_RE = re.compile(r"[\x00-\x1f\x7f\u202a-\u202e\u2066-\u2069]+")
_TAG_ID_RE = re.compile(r"^[a-z0-9][a-z0-9_-]{0,31}$")

DEFAULT_TAGS = {
    "schema": 1,
    "maxTagsPerPreset": 3,
    "groups": [
        {
            "id": "focus", "labelZh": "调校取向", "labelEn": "Tuning Focus", "singleSelect": True,
            "tags": [
                {"id": "balanced", "labelZh": "均衡", "labelEn": "Balanced"},
                {"id": "quality", "labelZh": "画质优先", "labelEn": "Quality"},
                {"id": "performance", "labelZh": "性能优先", "labelEn": "Performance"},
            ],
        },
        {
            "id": "color", "labelZh": "色彩与光影", "labelEn": "Color & Lighting", "singleSelect": False,
            "tags": [
                {"id": "natural", "labelZh": "自然", "labelEn": "Natural"},
                {"id": "vivid", "labelZh": "鲜艳", "labelEn": "Vivid"},
                {"id": "warm", "labelZh": "暖色", "labelEn": "Warm"},
                {"id": "cool", "labelZh": "冷色", "labelEn": "Cool"},
                {"id": "cinematic", "labelZh": "电影感", "labelEn": "Cinematic"},
                {"id": "low-light", "labelZh": "暗光 / 夜景", "labelEn": "Low Light"},
                {"id": "shadow-lift", "labelZh": "暗部提亮", "labelEn": "Shadow Lift"},
                {"id": "high-contrast", "labelZh": "高对比", "labelEn": "High Contrast"},
                {"id": "dehaze", "labelZh": "去灰通透", "labelEn": "Dehaze"},
                {"id": "hdr", "labelZh": "HDR 适配", "labelEn": "HDR Tuned"},
            ],
        },
        {
            "id": "feel", "labelZh": "画面质感", "labelEn": "Visual Feel", "singleSelect": False,
            "tags": [
                {"id": "sharp", "labelZh": "锐利清晰", "labelEn": "Sharp"},
                {"id": "soft", "labelZh": "柔和", "labelEn": "Soft"},
                {"id": "realistic", "labelZh": "写实", "labelEn": "Realistic"},
                {"id": "anime", "labelZh": "二次元 / 风格化", "labelEn": "Stylized / Anime"},
                {"id": "other", "labelZh": "其他", "labelEn": "Other"},
            ],
        },
    ],
}

_MAX_RESPONSE_BYTES = 4 * 1024 * 1024
_DEFAULT_INDEX_URL = "https://raw.githubusercontent.com/TheAutomatic/dlss-5-amd-project/v2.0/assets/community/presets.json"
_DEFAULT_TAGS_URL = "https://raw.githubusercontent.com/TheAutomatic/dlss-5-amd-project/v2.0/assets/community/tags.json"
_DEFAULT_ALIASES_URL = "https://raw.githubusercontent.com/TheAutomatic/dlss-5-amd-project/v2.0/assets/community/game-aliases.json"
_DEFAULT_RELAY_URL = "https://nr.klang.top"


def display_text(value: Optional[str], maximum: int = 120) -> str:
    if maximum <= 0:
        return ""
    cleaned = _DISPLAY_SEP_RE.sub(" ", value or "").strip()
    return cleaned[:maximum].rstrip() if len(cleaned) > maximum else cleaned


def validate_https_url(value: Optional[str], relay: bool = False) -> Optional[str]:
    if not value:
        return None
    raw = str(value).strip()
    try:
        parsed = urllib.parse.urlsplit(raw)
    except ValueError:
        return None
    if parsed.scheme.lower() != "https" or not parsed.hostname:
        return None
    if parsed.username or parsed.password or parsed.fragment:
        return None
    if relay and ((parsed.port not in (None, 443)) or parsed.query):
        return None
    return raw


def _norm_key(value: Optional[str]) -> str:
    return re.sub(r"[\s_\-:./\\]+", "", (value or "").lower())


def bundled_community_dir(pkg_root: Optional[Path] = None) -> Optional[Path]:
    """Locate offline community presets data in pkg_root, release package layout, or source tree."""
    here = Path(__file__).resolve()
    candidates: list[Path] = []
    if pkg_root:
        candidates.append(Path(pkg_root) / "community")
    if len(here.parents) > 1:
        candidates.append(here.parents[1] / "community")
    if len(here.parents) > 3:
        candidates.append(here.parents[3] / "assets" / "community")
    for cand in candidates:
        if (cand / "presets.json").is_file():
            return cand
    return None


def _matches_kind_and_code(kind: str, decoded: sharecode.DecodedCode) -> bool:
    k = kind or "dlssnr-mz5"
    if k == "dlssnr-mz5":
        return decoded.version <= 5 and not decoded.has_camera_filters
    if k == "dlssnr-mz6":
        return decoded.version == 6 and decoded.has_dlssnr and not decoded.has_camera_filters
    if k == "dlssnr-cf-mz6":
        return decoded.version == 6 and decoded.has_dlssnr and decoded.has_camera_filters
    if k == "camerafilters-mz6":
        return decoded.version == 6 and not decoded.has_dlssnr and decoded.has_camera_filters
    return False


def _scope_badge(kind: str, zh: bool) -> str:
    if kind == "dlssnr-cf-mz6":
        return "NR + 滤镜" if zh else "NR + CF"
    if kind == "camerafilters-mz6":
        return "仅滤镜" if zh else "CF Only"
    return ""


def _read_config(manifest: Optional[dict]) -> dict:
    cfg = manifest.get("communityPresets") if isinstance(manifest, dict) else None
    if isinstance(cfg, dict) and cfg.get("schema") == 1:
        urls = [u for u in (cfg.get("indexUrls") or ()) if validate_https_url(u, relay=False)]
        return {
            "enabled": bool(cfg.get("enabled", True)),
            "indexUrls": urls or [_DEFAULT_INDEX_URL],
            "tagsUrl": validate_https_url(cfg.get("tagsUrl"), False) or _DEFAULT_TAGS_URL,
            "aliasesUrl": validate_https_url(cfg.get("aliasesUrl"), False) or _DEFAULT_ALIASES_URL,
            "relayEndpoint": validate_https_url(cfg.get("relayEndpoint"), True) or "",
        }
    return {
        "enabled": True,
        "indexUrls": [_DEFAULT_INDEX_URL],
        "tagsUrl": _DEFAULT_TAGS_URL,
        "aliasesUrl": _DEFAULT_ALIASES_URL,
        "relayEndpoint": _DEFAULT_RELAY_URL,
    }


def _load_json_with_cache(
    urls: list[str],
    cache_file: Path,
    local_fallback: Optional[Path],
    proxy: Optional[dict] = None,
    mirror: str = "",
    force: bool = False,
) -> Optional[dict]:
    import time
    if not force and cache_file.is_file():
        try:
            if time.time() - cache_file.stat().st_mtime < 600:
                return json.loads(cache_file.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            pass
    for u in urls:
        clean = validate_https_url(u, relay=False)
        if not clean:
            continue
        try:
            status, body, _ = updates._http_get_bytes(
                clean,
                max_bytes=_MAX_RESPONSE_BYTES,
                timeout=15.0,
                mirror=mirror,
                proxy=proxy,
                allow_custom_origin=True,
            )
            if status == 200 and body:
                doc = json.loads(body.decode("utf-8"))
                if isinstance(doc, dict):
                    import os
                    import tempfile
                    cache_file.parent.mkdir(parents=True, exist_ok=True)
                    fd, tmp_name = tempfile.mkstemp(dir=str(cache_file.parent), prefix=f".{cache_file.name}.", suffix=".tmp")
                    try:
                        with os.fdopen(fd, "wb") as f:
                            f.write(body)
                        os.replace(tmp_name, cache_file)
                    except BaseException:
                        try:
                            os.unlink(tmp_name)
                        except OSError:
                            pass
                        raise
                    return doc
        except Exception:
            continue
    if cache_file.is_file():
        try:
            return json.loads(cache_file.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            pass
    if local_fallback and local_fallback.is_file():
        try:
            return json.loads(local_fallback.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            pass
    return None


def _build_alias_lookup(doc: Optional[dict]) -> tuple[dict[str, dict], dict[str, dict]]:
    by_key: dict[str, dict] = {}
    by_relay_id: dict[str, dict] = {}
    if not isinstance(doc, dict):
        return by_key, by_relay_id
    aliases = doc.get("aliases") or {}
    if isinstance(aliases, dict):
        for exe_key, rule in aliases.items():
            if not isinstance(rule, dict):
                continue
            by_key[_norm_key(exe_key)] = rule
            by_key[_norm_key(rule.get("canonicalExe"))] = rule
            for term in (rule.get("nicknames") or ()):
                if term:
                    by_key[_norm_key(term)] = rule
    for rule in (doc.get("nameAliases") or ()):
        if not isinstance(rule, dict):
            continue
        by_key[_norm_key(rule.get("canonicalExe"))] = rule
        for term in list(rule.get("names") or ()) + list(rule.get("nicknames") or ()):
            if term:
                by_key[_norm_key(term)] = rule
    preset_ov = doc.get("presetOverrides") or {}
    if isinstance(preset_ov, dict):
        for relay_id, rule in preset_ov.items():
            if isinstance(relay_id, str) and relay_id.strip() and isinstance(rule, dict):
                by_relay_id[relay_id.strip().lower()] = rule
    return by_key, by_relay_id


def _preset_display_name(p: dict, zh: bool) -> str:
    pref = display_text(p.get("gameNameZh") if zh else p.get("gameNameEn"), 120)
    if pref:
        return pref
    for field in ("gameName", "game", "exe"):
        val = display_text(p.get(field), 120)
        if val:
            return val
    return ""


def _validate_and_enrich_preset(
    raw: dict,
    alias_map: dict[str, dict],
    preset_overrides: Optional[dict[str, dict]] = None,
) -> Optional[dict]:
    if not isinstance(raw, dict):
        return None
    pid = str(raw.get("id") or "")
    if not pid.isdigit() or int(pid) <= 0:
        return None
    kind = str(raw.get("kind") or "dlssnr-mz5")
    if kind not in SUPPORTED_KINDS:
        return None
    code = str(raw.get("code") or "")
    if not code:
        return None
    try:
        decoded = sharecode.decode(code)
    except sharecode.CodeError:
        return None
    if not _matches_kind_and_code(kind, decoded):
        return None
    exe = sharecode.normalize_game_tag(raw.get("exe") or raw.get("game") or "")
    game = str(raw.get("game") or exe).strip()
    if not exe and not game:
        return None
    relay_id = str(raw.get("relayId") or "").strip().lower()
    override_rule = (preset_overrides or {}).get(relay_id) if relay_id else None
    rule = override_rule or alias_map.get(_norm_key(exe)) or alias_map.get(_norm_key(game))
    canon = (rule or {}).get("canonicalExe") or exe or game
    raw_tags = raw.get("tags")
    tags = [str(t) for t in raw_tags if isinstance(t, str) and _TAG_ID_RE.match(t)] if isinstance(raw_tags, list) else []
    try:
        use_count = int(raw.get("useCount") or 0)
    except (TypeError, ValueError):
        use_count = 0
    return {
        "id": pid,
        "kind": kind,
        "exe": exe,
        "game": game,
        "canonicalGame": canon,
        "gameName": display_text((override_rule or {}).get("displayName") or raw.get("gameName") or (rule or {}).get("displayName") or "", 120),
        "gameNameZh": display_text((override_rule or {}).get("displayNameZh") or raw.get("gameNameZh") or (rule or {}).get("displayNameZh") or "", 120),
        "gameNameEn": display_text((override_rule or {}).get("displayNameEn") or raw.get("gameNameEn") or (rule or {}).get("displayNameEn") or "", 120),
        "note": display_text(decoded.note, 60),
        "code": code,
        "fingerprint": sharecode.content_fingerprint(decoded),
        "createdAt": str(raw.get("createdAt") or ""),
        "useCount": use_count,
        "tags": tags,
        "hardware": raw.get("hardware") if isinstance(raw.get("hardware"), dict) else {},
        "versions": raw.get("versions") if isinstance(raw.get("versions"), dict) else {},
        "nrCount": len(decoded.entries),
        "cfCount": len(decoded.cf_entries),
        "hasDlssnr": decoded.has_dlssnr,
        "hasCameraFilters": decoded.has_camera_filters,
        "summaryZh": sharecode.summary(decoded, zh=True),
        "summaryEn": sharecode.summary(decoded, zh=False),
        "scopeBadgeZh": _scope_badge(kind, zh=True),
        "scopeBadgeEn": _scope_badge(kind, zh=False),
    }


def load_catalog(
    cache_dir: Path,
    manifest: Optional[dict] = None,
    proxy: Optional[dict] = None,
    mirror: str = "",
    force: bool = False,
    pkg_root: Optional[Path] = None,
) -> dict:
    cfg = _read_config(manifest)
    cdir = Path(cache_dir) / "community"
    repo_dir = bundled_community_dir(pkg_root)
    idx_doc = _load_json_with_cache(
        cfg["indexUrls"],
        cdir / "presets.json",
        (repo_dir / "presets.json") if repo_dir else None,
        proxy=proxy, mirror=mirror, force=force,
    )
    tags_doc = _load_json_with_cache(
        [cfg["tagsUrl"]],
        cdir / "tags.json",
        (repo_dir / "tags.json") if repo_dir else None,
        proxy=proxy, mirror=mirror, force=force,
    ) or DEFAULT_TAGS
    aliases_doc = _load_json_with_cache(
        [cfg["aliasesUrl"]],
        cdir / "game-aliases.json",
        (repo_dir / "game-aliases.json") if repo_dir else None,
        proxy=proxy, mirror=mirror, force=force,
    ) or {}
    alias_map, preset_overrides = _build_alias_lookup(aliases_doc)
    raw_presets = (idx_doc or {}).get("presets") if isinstance(idx_doc, dict) else []
    seen_ids: set[str] = set()
    items: list[dict] = []
    for raw in raw_presets or ():
        item = _validate_and_enrich_preset(raw, alias_map, preset_overrides)
        if item and item["id"] not in seen_ids:
            seen_ids.add(item["id"])
            items.append(item)
    items.sort(key=lambda p: (p.get("createdAt") or "", int(p["id"])), reverse=True)
    return {
        "enabled": cfg["enabled"],
        "relayAvailable": bool(cfg["relayEndpoint"]),
        "relayEndpoint": cfg["relayEndpoint"],
        "tags": tags_doc,
        "presets": items,
    }


def filter_presets(
    items: list[dict],
    query: str = "",
    kind: str = "",
    tag: str = "",
    game_exe: str = "",
    zh: bool = True,
) -> list[dict]:
    out: list[dict] = []
    q = (query or "").strip().lower()
    game_key = _norm_key(sharecode.normalize_game_tag(game_exe)) if game_exe else ""
    tokens = [tok for tok in q.split() if tok]
    for p in items:
        if kind and kind != "all" and p.get("kind") != kind:
            continue
        if tag and tag not in (p.get("tags") or ()):
            continue
        if game_key and _norm_key(p.get("exe")) != game_key and _norm_key(p.get("canonicalGame")) != game_key and _norm_key(p.get("game")) != game_key:
            continue
        if tokens:
            hay = " ".join([
                p.get("id") or "",
                "#" + (p.get("id") or ""),
                p.get("gameName") or "",
                p.get("gameNameZh") or "",
                p.get("gameNameEn") or "",
                p.get("game") or "",
                p.get("exe") or "",
                p.get("note") or "",
                p.get("kind") or "",
                _scope_badge(p.get("kind") or "", zh),
                " ".join(p.get("tags") or ()),
            ]).lower()
            matched = True
            for tok in tokens:
                if re.match(r"^#[0-9]+$", tok):
                    if tok != "#" + (p.get("id") or ""):
                        matched = False
                        break
                elif tok not in hay:
                    matched = False
                    break
            if not matched:
                continue
        out.append(p)
    return out


def find_duplicate(items: list[dict], fingerprint: str, game_tag: str) -> Optional[dict]:
    if not fingerprint:
        return None
    norm_game = _norm_key(sharecode.normalize_game_tag(game_tag))
    cross = None
    for p in items:
        if (p.get("fingerprint") or "").lower() != fingerprint.lower():
            continue
        if norm_game and (_norm_key(p.get("exe")) == norm_game or _norm_key(p.get("canonicalGame")) == norm_game):
            return {"preset": p, "sameGame": True}
        if cross is None:
            cross = p
    return {"preset": cross, "sameGame": False} if cross else None


def publish_preset(
    relay_endpoint: str,
    kind: str,
    game: str,
    game_name: str,
    code: str,
    hardware: dict,
    tags: list[str],
    versions: dict,
    proxy: Optional[dict] = None,
) -> str:
    relay = validate_https_url(relay_endpoint, relay=True)
    if not relay:
        raise ValueError("The preset relay is unavailable.")
    norm_kind = (kind or "dlssnr-mz5").strip()
    if norm_kind not in SUPPORTED_KINDS:
        raise ValueError("Unsupported community preset kind.")
    decoded = sharecode.decode(code)
    if not _matches_kind_and_code(norm_kind, decoded):
        raise ValueError("Preset kind does not match share code payload.")
    clean_tags = [str(t) for t in (tags or ()) if isinstance(t, str) and _TAG_ID_RE.match(t)][:3]
    payload = {
        "kind": norm_kind,
        "exe": sharecode.normalize_game_tag(game),
        "game": sharecode.normalize_game_tag(game),
        "gameName": display_text(game_name, 120),
        "code": code,
        "hardware": {
            "cpu": display_text((hardware or {}).get("cpu"), 80),
            "gpu": display_text((hardware or {}).get("gpu") or (hardware or {}).get("primaryGpu"), 80),
            "memoryGb": int((hardware or {}).get("memoryGb") or 0),
        },
        "tags": clean_tags,
        "launcherVersion": str((versions or {}).get("launcher") or ""),
        "versions": {
            "launcher": str((versions or {}).get("launcher") or ""),
            "dlssnr": str((versions or {}).get("dlssnr") or ""),
            "cameraFilters": str((versions or {}).get("cameraFilters") or ""),
        },
    }
    body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
    clean_proxy = updates.sanitize_proxy((proxy or {}).get("mode"), (proxy or {}).get("host"), (proxy or {}).get("port"))
    target_url = relay.rstrip("/") + "/api/presets"
    target_host = (urllib.parse.urlsplit(target_url).hostname or "").lower()
    status, _, resp_body = updates._open_https_once(
        target_url,
        "POST",
        headers={
            "User-Agent": "RedOtter/CommunityPresets",
            "Accept": "application/json",
            "Content-Type": "application/json",
        },
        max_bytes=65536,
        timeout=20.0,
        allowed_mirror_host="",
        proxy=clean_proxy,
        allow_custom_origin=True,
        initial_host=target_host,
        body=body,
    )
    if status < 200 or status >= 300:
        msg = f"HTTP {status}"
        try:
            err_doc = json.loads(resp_body.decode("utf-8"))
            msg = display_text(err_doc.get("message") or err_doc.get("error") or msg, 200)
        except Exception:
            pass
        raise RuntimeError(f"Relay rejected submission: {msg}")
    receipt = json.loads(resp_body.decode("utf-8"))
    if receipt.get("status") != "accepted" or not str(receipt.get("relayId") or "").strip():
        raise ValueError("The preset relay did not acknowledge the submission.")
    return str(receipt["relayId"]).strip()
