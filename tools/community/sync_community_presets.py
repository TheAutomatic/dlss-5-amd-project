#!/usr/bin/env python3
"""Sync assets/community/presets.json from private GitHub inbox and run relay health watchdog (Python 3 stdlib only).

Control-plane pipeline for RedOtter community presets:
- Ingests preset submissions from a checked-out private GitHub inbox repo (`--inbox-dir`, e.g.
  `TheAutomatic/RedOtter-Community-Inbox` -> `submissions/**/*.json`), completely decoupled from
  the live relay endpoint so zero GitHub API rate limits apply and relay downtime never blocks archiving.
- Validates every MZ4/MZ5 share code (CRC-16/CCITT-FALSE, payload structure, GameTag match, empty Note),
  sanitizes display strings, enforces the tag catalog in `assets/community/tags.json`,
  unifies exe grouping / canonical game display names via `assets/community/game-aliases.json`,
  and strips moderated entries via `assets/community/blocklist.json`.
- Records `versions` (`launcher`, `dlssnr`, optional `cameraFilters`) and reserves `kind` for future
  CameraFilters / multi-plugin preset compatibility.
- Independently probes `relayEndpoint + healthPath` (HTTPS port 443) and automatically trips/recovers
  `manifest.json` (`communityPresets.relayEndpoint`).
"""
from __future__ import annotations

import argparse
import base64
import datetime as dt
from decimal import Decimal, InvalidOperation
import hashlib
import json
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
CANONICAL_TAGS_URL = (
    f"https://raw.githubusercontent.com/{REPO_OWNER}/{REPO_NAME}/v2.0/assets/community/tags.json"
)
CANONICAL_ALIASES_URL = (
    f"https://raw.githubusercontent.com/{REPO_OWNER}/{REPO_NAME}/v2.0/assets/community/game-aliases.json"
)
USER_AGENT = "RedOtter-CommunityPresetsSync/1.0"
MAX_FILE_BYTES = 1 * 1024 * 1024
MAX_CODE_CHARS = 65536
HTTP_TIMEOUT_SEC = 15

SUPPORTED_KINDS = frozenset({"dlssnr-mz5", "dlssnr-mz6", "dlssnr-cf-mz6", "camerafilters-mz6"})
MZ6_ONLY_NR_KEYS = frozenset({
    "style grade acceleration",
    "nrspatialcenterx",
    "nrspatialcentery",
    "nrspatialworkx",
    "nrspatialworky",
    "nrspatialoffsetx",
    "nrspatialoffsety",
    "nrspatialshiftx",
    "nrspatialshifty",
    "nrspatialupsample",
})
CF_KEY_RE = re.compile(r"^[A-Za-z0-9_.-]{1,64}$", re.ASCII)
CF_NUM_RE = re.compile(r"^[+-]?(?:[0-9]+(?:\.[0-9]+)?|\.[0-9]+)$", re.ASCII)
LAYER_NUM_RE = re.compile(r"^[1-9][0-9]{0,5}$", re.ASCII)
DOTNET_DECIMAL_MAX = Decimal("79228162514264337593543950335")
DISALLOWED_CF_KEYS = frozenset({
    "language",
    "cjkfontpath",
    "autoapplypreset",
    "lutpath",
    "shaderdump",
    "shaderhotreload",
    "perflog",
    "gputiming",
    "hdrhistogram",
    "debugview",
    "huddebug",
})
IGNORED_LOCAL_CF_KEYS = frozenset({
    "filterguard",
    "comparefkey",
    "skipvulkanhooks",
    "gamehdrprobe11",
    "gamehdrlayout11",
    "gamehdrgraphtrace",
    "uetracelut",
    "ueuisurvey",
    "uedump",
})
MAX_CF_ENTRIES = 512
DEFAULT_ALLOWED_TAGS = frozenset({
    "balanced",
    "quality",
    "performance",
    "natural",
    "vivid",
    "warm",
    "cool",
    "cinematic",
    "low-light",
    "shadow-lift",
    "high-contrast",
    "dehaze",
    "hdr",
    "sharp",
    "soft",
    "realistic",
    "anime",
    "other",
})
MZ_PREFIX_RE = re.compile(r"^MZ([456]):", re.ASCII)
HEX4_RE = re.compile(r"^[0-9A-Fa-f]{4}$")
GENERIC_EXE_TAGS = frozenset({
    "client-win64-shipping",
    "client-wingdk-shipping",
    "client-win32-shipping",
    "game-win64-shipping",
    "game-wingdk-shipping",
    "game-win32-shipping",
    "shipping-win64-shipping",
    "unrealgame-win64-shipping",
    "client",
    "game",
    "launcher",
    "start",
    "main",
    "app",
    "bootstrap",
    "nvremixbridge",
})


class ValidationError(ValueError):
    """Raised when a preset submission or whitelist fails validation."""

    def __init__(self, message: str, category: str = "validation_failed") -> None:
        super().__init__(message)
        self.category = category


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


def normalize_game_tag(game: str) -> str:
    text = sanitize_text(game, 80)
    if not text:
        return ""
    text = text.replace("\\", "/").rsplit("/", 1)[-1].strip()
    if text.lower().endswith(".exe"):
        text = text[:-4]
    return text


def load_allowed_tags(tags_doc: Optional[dict[str, Any]]) -> tuple[frozenset[str], int]:
    if not isinstance(tags_doc, dict) or not isinstance(tags_doc.get("groups"), list):
        return DEFAULT_ALLOWED_TAGS, 3
    ids: set[str] = set()
    for group in tags_doc["groups"]:
        if not isinstance(group, dict) or not isinstance(group.get("tags"), list):
            continue
        for item in group["tags"]:
            if isinstance(item, dict) and isinstance(item.get("id"), str) and item["id"].strip():
                ids.add(item["id"].strip().lower())
    max_tags = int(tags_doc.get("maxTagsPerPreset", 3))
    if max_tags < 1 or max_tags > 10:
        max_tags = 3
    return (frozenset(ids) if ids else DEFAULT_ALLOWED_TAGS), max_tags


def sanitize_tags(raw: Any, allowed_tags: frozenset[str] = DEFAULT_ALLOWED_TAGS, max_tags: int = 3) -> list[str]:
    if isinstance(raw, str):
        items = [part.strip().lower() for part in re.split(r"[,;\s]+", raw) if part.strip()]
    elif isinstance(raw, list):
        items = [str(part).strip().lower() for part in raw if isinstance(part, str)]
    else:
        return []
    result: list[str] = []
    for tag in items:
        if tag in allowed_tags and tag not in result:
            result.append(tag)
            if len(result) >= max_tags:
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


def sanitize_versions(raw: dict[str, Any]) -> tuple[str, dict[str, str]]:
    """Extract normalized component versions (`launcher`, `dlssnr`, optional `cameraFilters`)."""
    ver_obj = raw.get("versions") if isinstance(raw.get("versions"), dict) else {}
    launcher = sanitize_text(ver_obj.get("launcher") or raw.get("launcherVersion", ""), 40)
    dlssnr = sanitize_text(ver_obj.get("dlssnr") or raw.get("dlssnrVersion", ""), 40)
    camera_filters = sanitize_text(ver_obj.get("cameraFilters") or raw.get("cameraFiltersVersion", ""), 40)
    versions: dict[str, str] = {}
    if launcher:
        versions["launcher"] = launcher
    if dlssnr:
        versions["dlssnr"] = dlssnr
    if camera_filters:
        versions["cameraFilters"] = camera_filters
    return launcher, versions


def validate_https_endpoint(url: str, *, allow_empty: bool = True) -> str:
    text = (url or "").strip().rstrip("/")
    if not text:
        if allow_empty:
            return ""
        raise ValidationError("Empty endpoint URL", category="invalid_endpoint")
    parsed = urllib.parse.urlparse(text)
    if parsed.scheme != "https" or not parsed.hostname or parsed.username or parsed.password:
        raise ValidationError(f"Endpoint must be a clean HTTPS URL: {url}", category="invalid_endpoint")
    if parsed.port not in (None, 443):
        raise ValidationError(f"Relay endpoint must use standard HTTPS port 443: {url}", category="invalid_endpoint")
    if parsed.query or parsed.fragment:
        raise ValidationError(f"Endpoint must not contain query or fragment: {url}", category="invalid_endpoint")
    return text


def validate_share_code(code: str, expected_game: str, expected_kind: str = "dlssnr-mz5") -> tuple[str, str]:
    """Validate an MZ4/MZ5/MZ6 share code and return (normalized_code, decoded_game_tag)."""
    if not isinstance(code, str):
        raise ValidationError("Share code must be a string", category="invalid_share_code")
    text = code.strip()
    if not text or len(text) > MAX_CODE_CHARS:
        raise ValidationError("Share code is empty or exceeds maximum length", category="invalid_share_code")
    m = MZ_PREFIX_RE.match(text)
    if not m:
        raise ValidationError("Missing MZ version prefix", category="invalid_share_code")
    version = int(m.group(1))
    if version not in (4, 5, 6):
        raise ValidationError(f"Unsupported MZ version: {version}", category="invalid_share_code")

    end = text.rfind(";")
    if end < len(m.group(0)) or len(text) != end + 5:
        raise ValidationError("Invalid CRC trailer format", category="invalid_share_code")
    crc_hex = text[end + 1 :]
    if not HEX4_RE.match(crc_hex):
        raise ValidationError("Invalid CRC hex digits", category="invalid_share_code")
    payload = text[len(m.group(0)) : end]
    if crc16_ccitt(payload) != int(crc_hex, 16):
        raise ValidationError("Share code CRC mismatch", category="crc_mismatch")

    parts = payload.split("|", 3)
    if len(parts) != 4 or parts[0] != "1":
        raise ValidationError("Invalid MZ payload schema version", category="invalid_share_code")
    game_tag = unescape_field(parts[1])
    note = unescape_field(parts[2])
    if note:
        raise ValidationError("Community preset share codes must not include embedded notes", category="embedded_note")
    if not game_tag:
        raise ValidationError("Share code is missing game tag", category="invalid_share_code")
    if expected_game and game_tag.lower() != expected_game.lower():
        raise ValidationError(
            f"Game tag mismatch: expected '{expected_game}', got '{game_tag}'",
            category="game_tag_mismatch",
        )

    try:
        raw_bytes = base64.b64decode(parts[3], validate=True)
        decoded_text = raw_bytes.decode("utf-8", errors="strict")
    except Exception as exc:
        raise ValidationError(f"Invalid base64/UTF-8 payload: {exc}", category="invalid_share_code") from exc

    nr_count = 0
    cf_count = 0
    seen_globals: set[tuple[str, str]] = set()
    seen_layers: set[tuple[int, str]] = set()
    seen_cf_keys: set[str] = set()
    for line in decoded_text.split("\n"):
        if not line:
            continue
        cols = line.split("\t")
        if len(cols) != 4:
            raise ValidationError("Malformed TSV entry in share code", category="invalid_share_code")
        for col in cols:
            if any(ord(ch) < 0x20 or ord(ch) == 0x7F for ch in col):
                raise ValidationError("Control character forbidden in share code field", category="invalid_share_code")
        row_kind = cols[0]
        if row_kind == "G":
            if not cols[1] or not cols[2] or not cols[3]:
                raise ValidationError("Empty global entry column", category="invalid_share_code")
            key_lower = cols[2].lower()
            if version < 6 and key_lower in MZ6_ONLY_NR_KEYS:
                raise ValidationError(f"Key '{cols[2]}' requires MZ6", category="version_mismatch")
            g_id = (cols[1].lower(), key_lower)
            if g_id in seen_globals:
                raise ValidationError(f"Duplicate global key: {cols[1]}.{cols[2]}", category="duplicate_key")
            seen_globals.add(g_id)
            nr_count += 1
        elif row_kind == "L":
            if not LAYER_NUM_RE.match(cols[1]) or not cols[2] or not cols[3]:
                raise ValidationError("Invalid layer entry in share code", category="invalid_share_code")
            layer_no = int(cols[1])
            key_lower = cols[2].lower()
            if version < 6 and key_lower in MZ6_ONLY_NR_KEYS:
                raise ValidationError(f"Key '{cols[2]}' requires MZ6", category="version_mismatch")
            l_id = (layer_no, key_lower)
            if l_id in seen_layers:
                raise ValidationError(f"Duplicate layer key: Layer{layer_no}.{cols[2]}", category="duplicate_key")
            seen_layers.add(l_id)
            nr_count += 1
        elif row_kind == "C":
            if version < 6:
                raise ValidationError("CameraFilters rows require MZ6", category="version_mismatch")
            if cols[1].lower() != "camerafilters":
                raise ValidationError(f"Invalid CameraFilters section: {cols[1]}", category="invalid_share_code")
            key = cols[2]
            if not CF_KEY_RE.match(key) or key.lower() in DISALLOWED_CF_KEYS:
                raise ValidationError(f"Disallowed CameraFilters key: {key}", category="disallowed_key")
            val = cols[3]
            if not val or len(val) > 32:
                raise ValidationError(f"Invalid CameraFilters value for {key}", category="invalid_value")
            if val.lower() not in ("true", "false"):
                if not CF_NUM_RE.match(val):
                    raise ValidationError(f"Invalid CameraFilters value for {key}", category="invalid_value")
                try:
                    num = Decimal(val)
                except InvalidOperation as exc:
                    raise ValidationError(f"Invalid CameraFilters decimal for {key}", category="invalid_value") from exc
                if not num.is_finite() or num.copy_abs() > DOTNET_DECIMAL_MAX:
                    raise ValidationError(f"Out-of-range CameraFilters value for {key}", category="invalid_value")
            key_lower = key.lower()
            if key_lower in seen_cf_keys:
                raise ValidationError(f"Duplicate CameraFilters key: {key}", category="duplicate_key")
            seen_cf_keys.add(key_lower)
            if len(seen_cf_keys) > MAX_CF_ENTRIES:
                raise ValidationError("Too many CameraFilters entries", category="too_many_entries")
            if key_lower not in IGNORED_LOCAL_CF_KEYS:
                cf_count += 1
        else:
            raise ValidationError(f"Unknown entry kind: {row_kind}", category="invalid_share_code")

    norm_kind = (expected_kind or "dlssnr-mz5").strip().lower()
    if norm_kind == "dlssnr-mz5":
        if version not in (4, 5) or cf_count != 0:
            raise ValidationError("dlssnr-mz5 must use MZ4/MZ5 without CameraFilters rows", category="kind_mismatch")
    elif norm_kind == "dlssnr-mz6":
        if version != 6 or nr_count == 0 or cf_count != 0:
            raise ValidationError("dlssnr-mz6 must use MZ6 with DLSSNR rows only", category="kind_mismatch")
    elif norm_kind == "dlssnr-cf-mz6":
        if version != 6 or nr_count == 0 or cf_count == 0:
            raise ValidationError("dlssnr-cf-mz6 must use MZ6 with both DLSSNR and CameraFilters rows", category="kind_mismatch")
    elif norm_kind == "camerafilters-mz6":
        if version != 6 or nr_count != 0 or cf_count == 0:
            raise ValidationError("camerafilters-mz6 must use MZ6 with CameraFilters rows only", category="kind_mismatch")
    else:
        raise ValidationError(f"Unsupported preset kind: {norm_kind}", category="unsupported_kind")

    return text, game_tag


def code_sha256(code: str) -> str:
    return hashlib.sha256(code.strip().encode("utf-8")).hexdigest()


_MZ4_FAST_METHOD_MAP = {"0": "1", "1": "2", "2": "3", "3": "4", "4": "0"}


def preset_content_sha256(code: str) -> str:
    """Compute canonical parameter SHA-256 matching C# MochizukiShareCode.ContentFingerprint."""
    text = (code or "").strip()
    m = MZ_PREFIX_RE.match(text)
    if not m:
        return code_sha256(text)
    version = int(m.group(1))
    end = text.rfind(";")
    if end < len(m.group(0)) or len(text) != end + 5:
        return code_sha256(text)
    payload = text[len(m.group(0)) : end]
    parts = payload.split("|", 3)
    if len(parts) != 4 or parts[0] != "1":
        return code_sha256(text)
    try:
        decoded_text = base64.b64decode(parts[3], validate=True).decode("utf-8", errors="strict")
    except Exception:
        return code_sha256(text)
    g_rows: list[tuple[str, str, str]] = []
    l_rows: list[tuple[int, str, str]] = []
    c_rows: list[tuple[str, str]] = []
    for line in decoded_text.split("\n"):
        if not line:
            continue
        cols = line.split("\t")
        if len(cols) != 4:
            return code_sha256(text)
        row_kind = cols[0]
        if row_kind == "G":
            sec = cols[1].strip().lower()
            key = cols[2].strip().lower()
            val = cols[3].strip().lower()
            if version == 4 and key in ("nrfastmethod", "fastmethod"):
                val = _MZ4_FAST_METHOD_MAP.get(val, val)
            if sec == "network" and key == "model" and val == "cc_small_fp8_experimental":
                val = "cc_small_fp8_optimized"
            g_rows.append((sec, key, val))
        elif row_kind == "L":
            layer_str = cols[1].strip()
            if not layer_str.isascii() or not layer_str.isdigit():
                return code_sha256(text)
            layer_no = int(layer_str)
            if layer_no <= 0:
                return code_sha256(text)
            key = cols[2].strip().lower()
            val = cols[3].strip().lower()
            if version == 4 and key in ("nrfastmethod", "fastmethod"):
                val = _MZ4_FAST_METHOD_MAP.get(val, val)
            if key == "network" and val == "cc_small_fp8_experimental":
                val = "cc_small_fp8_optimized"
            l_rows.append((layer_no, key, val))
        elif row_kind == "C":
            if cols[1].strip().lower() != "camerafilters":
                return code_sha256(text)
            key = cols[2].strip().lower()
            if key in IGNORED_LOCAL_CF_KEYS:
                continue
            c_rows.append((key, cols[3].strip().lower()))
        else:
            return code_sha256(text)

    # Mirror C# MochizukiShareCode.MigrateLegacyOptimizedLayers
    has_silver_layers = any(
        sec == "cc_silver_aardwold_optimized" and key == "layers"
        for sec, key, _ in g_rows
    )
    migrated_g_rows: list[tuple[str, str, str]] = []
    for sec, key, val in reversed(g_rows):
        if sec == "network" and key == "optimizedlayers":
            if has_silver_layers:
                continue
            migrated_g_rows.append(("cc_silver_aardwold_optimized", "layers", val))
            has_silver_layers = True
        else:
            migrated_g_rows.append((sec, key, val))

    rows = (
        [f"G\t{sec}\t{key}\t{val}" for sec, key, val in migrated_g_rows]
        + [f"L\t{layer_no}\t{key}\t{val}" for layer_no, key, val in l_rows]
        + [f"C\tcamerafilters\t{key}\t{val}" for key, val in c_rows]
    )
    rows.sort()
    return hashlib.sha256("\n".join(rows).encode("utf-8")).hexdigest()


_COMPACT_ROMAN_LONG_RE = re.compile(
    r"(?<![a-z0-9])(ff|dmc|gow|gta|tes|kcd|tlou|civ|mgs)(xviii|xvii|xvi|xiv|xix|xiii|xii|viii|vii|iii|xx|xv|xi|ix|vi|iv|ii|x|v|i)(?=$|[\s:\-·：_\u4e00-\u9fff])"
)
_COMPACT_ROMAN_SHORT_RE = re.compile(
    r"(?<![a-z0-9])(re|sh|ds|ac)(xviii|xvii|xvi|xiv|xix|xiii|xii|viii|vii|iii|xx|xv|xi|ix|vi|iv|ii)(?=$|[\s:\-·：_\u4e00-\u9fff])"
)
_ROMAN_NUM_RE = re.compile(
    r"(?<=[\s:\-·：_\u4e00-\u9fff])(xviii|xvii|xvi|xiv|xix|xiii|xii|viii|vii|iii|xx|xv|xi|ix|vi|iv|ii|x|v|i)(?=$|[\s:\-·：_\u4e00-\u9fff])"
)
_ROMAN_TO_DIGIT = {
    "i": "1", "ii": "2", "iii": "3", "iv": "4", "v": "5",
    "vi": "6", "vii": "7", "viii": "8", "ix": "9", "x": "10",
    "xi": "11", "xii": "12", "xiii": "13", "xiv": "14", "xv": "15",
    "xvi": "16", "xvii": "17", "xviii": "18", "xix": "19", "xx": "20",
}
_CJK_NUM_RE = re.compile(
    r"([\u4e00-\u9fff])[ \t]*([二三四五六七八九])(?=$|[\s:\-·：_]|重制|重製|重置|年度|豪华|豪華|终极|終極|完全|完整|高清|加强|加強|典藏|导演|導演|特别|特別|版|pc|端游|端遊)"
)
_CJK_TO_DIGIT = {"二": "2", "三": "3", "四": "4", "五": "5", "六": "6", "七": "7", "八": "8", "九": "9"}


def fold_numerals(value: Any) -> str:
    text = sanitize_text(value, 120)
    if not text:
        return ""
    text = unicodedata.normalize("NFKC", text).lower()
    text = _COMPACT_ROMAN_LONG_RE.sub(lambda m: m.group(1) + _ROMAN_TO_DIGIT[m.group(2)], text)
    text = _COMPACT_ROMAN_SHORT_RE.sub(lambda m: m.group(1) + _ROMAN_TO_DIGIT[m.group(2)], text)
    text = _ROMAN_NUM_RE.sub(lambda m: _ROMAN_TO_DIGIT[m.group(1)], text)
    text = _CJK_NUM_RE.sub(lambda m: m.group(1) + _CJK_TO_DIGIT[m.group(2)], text)
    return text


def normalize_name_key(value: Any) -> str:
    folded = fold_numerals(value)
    if not folded:
        return ""
    return "".join(ch for ch in folded if ch.isalnum())


def _validate_alias_rule(
    rule: Any,
    context: str,
    *,
    require_canonical_exe: bool,
    require_names: bool,
    default_canonical: str = "",
) -> None:
    if not isinstance(rule, dict):
        raise ValidationError(f"Invalid alias rule in {context}: must be an object", category="invalid_aliases_whitelist")
    if "canonicalExe" in rule:
        canon_raw = rule["canonicalExe"]
        if not isinstance(canon_raw, str) or not normalize_game_tag(canon_raw):
            raise ValidationError(
                f"Invalid canonicalExe in {context}: must be a non-empty string",
                category="invalid_aliases_whitelist",
            )
    elif require_canonical_exe or not default_canonical:
        raise ValidationError(f"Missing canonicalExe in {context}", category="invalid_aliases_whitelist")

    display_values: list[str] = []
    for field in ("displayName", "displayNameZh", "displayNameEn"):
        if field in rule:
            val = rule[field]
            if not isinstance(val, str):
                raise ValidationError(
                    f"Invalid {field} in {context}: must be a string",
                    category="invalid_aliases_whitelist",
                )
            clean = sanitize_text(val, 120)
            if clean:
                display_values.append(clean)
    if not display_values:
        raise ValidationError(
            f"Missing non-empty display name in {context}",
            category="invalid_aliases_whitelist",
        )

    if require_names:
        names = rule.get("names")
        if not isinstance(names, list) or len(names) == 0:
            raise ValidationError(
                f"Missing non-empty names list in {context}",
                category="invalid_aliases_whitelist",
            )
        for item in names:
            if not isinstance(item, str) or not sanitize_text(item, 120):
                raise ValidationError(
                    f"Invalid names entry in {context}: must be a non-empty string",
                    category="invalid_aliases_whitelist",
                )

    if "nicknames" in rule:
        nicks = rule["nicknames"]
        if not isinstance(nicks, list):
            raise ValidationError(
                f"Invalid nicknames in {context}: must be a list",
                category="invalid_aliases_whitelist",
            )
        for item in nicks:
            if not isinstance(item, str) or not sanitize_text(item, 120):
                raise ValidationError(
                    f"Invalid nicknames entry in {context}: must be a non-empty string",
                    category="invalid_aliases_whitelist",
                )


def validate_aliases_doc(doc: Any) -> dict[str, Any]:
    """Fail-closed validation of game-aliases.json whitelist schema and entries."""
    if not isinstance(doc, dict):
        raise ValidationError("Aliases whitelist must be a JSON object", category="invalid_aliases_whitelist")
    schema = doc.get("schema")
    if isinstance(schema, bool) or schema != 1:
        raise ValidationError("Aliases whitelist must declare schema == 1", category="invalid_aliases_whitelist")

    aliases_map = doc.get("aliases")
    if not isinstance(aliases_map, dict) or len(aliases_map) == 0:
        raise ValidationError("Aliases whitelist must have a non-empty aliases map", category="invalid_aliases_whitelist")
    seen_alias_keys: set[str] = set()
    for k, rule in aliases_map.items():
        if not isinstance(k, str):
            raise ValidationError("Aliases key must be a string", category="invalid_aliases_whitelist")
        clean_k = normalize_game_tag(k)
        if not clean_k or k != clean_k or clean_k.lower() in GENERIC_EXE_TAGS:
            raise ValidationError(
                f"Invalid or generic aliases key: {k!r}",
                category="invalid_aliases_whitelist",
            )
        key_lower = clean_k.lower()
        if key_lower in seen_alias_keys:
            raise ValidationError(
                f"Duplicate aliases key after normalization: {k!r}",
                category="invalid_aliases_whitelist",
            )
        seen_alias_keys.add(key_lower)
        _validate_alias_rule(
            rule,
            f"aliases[{k!r}]",
            require_canonical_exe=False,
            require_names=False,
            default_canonical=clean_k,
        )

    if "nameAliases" in doc:
        name_aliases = doc["nameAliases"]
        if not isinstance(name_aliases, list):
            raise ValidationError("nameAliases must be a list", category="invalid_aliases_whitelist")
        for idx, rule in enumerate(name_aliases):
            _validate_alias_rule(
                rule,
                f"nameAliases[{idx}]",
                require_canonical_exe=True,
                require_names=True,
            )

    if "presetOverrides" in doc:
        overrides = doc["presetOverrides"]
        if not isinstance(overrides, dict):
            raise ValidationError("presetOverrides must be a dict", category="invalid_aliases_whitelist")
        for k, rule in overrides.items():
            if not isinstance(k, str) or not sanitize_text(k, 120):
                raise ValidationError("presetOverrides key must be a non-empty string", category="invalid_aliases_whitelist")
            _validate_alias_rule(
                rule,
                f"presetOverrides[{k!r}]",
                require_canonical_exe=True,
                require_names=False,
            )

    return doc


def _apply_alias_rule(record: dict[str, Any], rule: dict[str, Any], raw_exe: str) -> None:
    canonical = normalize_game_tag(str(rule.get("canonicalExe") or raw_exe))
    if canonical:
        record["game"] = canonical
    display = sanitize_text(rule.get("displayName", ""), 120)
    display_zh = sanitize_text(rule.get("displayNameZh", ""), 120)
    display_en = sanitize_text(rule.get("displayNameEn", ""), 120)
    curated_name = display or display_en or display_zh
    if curated_name:
        record["gameName"] = curated_name
    if display_zh:
        record["gameNameZh"] = display_zh
    else:
        record.pop("gameNameZh", None)
    if display_en:
        record["gameNameEn"] = display_en
    else:
        record.pop("gameNameEn", None)


def apply_game_alias(record: dict[str, Any], aliases_doc: Optional[dict[str, Any]]) -> bool:
    """Apply canonical exe grouping & unified display name from game-aliases.json.

    Fail-closed: returns True ONLY if the record matches a curated rule in a valid whitelist.
    Tier 3 (canonical name matching) applies ONLY to generic EXEs and indexes ONLY official
    names (never `nicknames`), so arbitrary filenames cannot leak into public presets.json and
    user-rejected nickname suggestions remain quarantined for manual review.
    """
    raw_exe = normalize_game_tag(str(record.get("exe") or record.get("game") or ""))
    if not raw_exe:
        return False
    record["exe"] = raw_exe
    if not isinstance(aliases_doc, dict) or not (
        aliases_doc.get("aliases") or aliases_doc.get("nameAliases") or aliases_doc.get("presetOverrides")
    ):
        return False

    # 1. Per-submission override (keyed by relayId or "id:<presetId>")
    preset_overrides = aliases_doc.get("presetOverrides")
    if isinstance(preset_overrides, dict):
        override_lookup = {
            k.lower(): v for k, v in preset_overrides.items()
            if isinstance(k, str) and isinstance(v, dict)
        }
        relay_id = sanitize_text(record.get("relayId", ""), 120).lower()
        pid = sanitize_text(str(record.get("id", "")), 40)
        rule = (override_lookup.get(relay_id) if relay_id else None) or (
            override_lookup.get(f"id:{pid}".lower()) if pid else None
        )
        if rule:
            _apply_alias_rule(record, rule, raw_exe)
            return True

    aliases_map = aliases_doc.get("aliases") if isinstance(aliases_doc.get("aliases"), dict) else {}
    lookup: dict[str, dict[str, Any]] = {}
    for k, v in aliases_map.items():
        if not isinstance(k, str) or not isinstance(v, dict):
            continue
        clean_k = normalize_game_tag(k)
        if not clean_k or clean_k.lower() in GENERIC_EXE_TAGS:
            continue
        norm_rule = dict(v)
        norm_rule["canonicalExe"] = normalize_game_tag(str(v.get("canonicalExe") or clean_k)) or clean_k
        lookup[clean_k.lower()] = norm_rule
    is_generic = raw_exe.lower() in GENERIC_EXE_TAGS

    # 2. Exact exe alias match (never match generic engine/bridge executable names)
    if not is_generic:
        rule = lookup.get(raw_exe.lower())
        if rule:
            _apply_alias_rule(record, rule, raw_exe)
            return True
        # Non-generic unlisted EXEs (e.g. a.exe or custom filenames) must stay in private review.
        return False

    # 3. Generic EXE only: exact normalized canonical/official name match (never `nicknames`, never fuzzy)
    name_index: dict[str, Optional[dict[str, Any]]] = {}
    name_canon: dict[str, str] = {}
    for entry_key, rule in lookup.items():
        canon = normalize_game_tag(str(rule.get("canonicalExe") or entry_key)).lower()
        for field in ("displayName", "displayNameZh", "displayNameEn"):
            nkey = normalize_name_key(rule.get(field, ""))
            if len(nkey) < 2:
                continue
            if nkey in name_index:
                if name_canon.get(nkey) != canon:
                    name_index[nkey] = None
            else:
                name_index[nkey] = rule
                name_canon[nkey] = canon

    name_aliases = aliases_doc.get("nameAliases")
    if isinstance(name_aliases, list):
        for rule in name_aliases:
            if not isinstance(rule, dict):
                continue
            candidates_names: list[Any] = [
                rule.get("displayName", ""),
                rule.get("displayNameZh", ""),
                rule.get("displayNameEn", ""),
            ]
            if isinstance(rule.get("names"), list):
                candidates_names.extend(rule["names"])
            for nm in candidates_names:
                nkey = normalize_name_key(nm)
                if len(nkey) >= 2:
                    name_index[nkey] = rule

    raw_game = str(record.get("game", ""))
    for cand in (
        record.get("gameName", ""),
        record.get("gameNameEn", ""),
        record.get("gameNameZh", ""),
        raw_game if raw_game.lower() != raw_exe.lower() else "",
    ):
        nkey = normalize_name_key(cand)
        if len(nkey) < 2:
            continue
        matched = name_index.get(nkey)
        if matched:
            _apply_alias_rule(record, matched, raw_exe)
            return True

    # 4. Strict whitelist quarantine: non-matching submissions stay in private inbox awaiting review.
    return False


def preset_dedup_key(record: dict[str, Any], content_hash: str) -> tuple[str, ...]:
    return (str(record.get("game") or record.get("exe") or "").lower(), content_hash)


def normalize_candidate(
    raw: dict[str, Any],
    source: str,
    *,
    allowed_tags: frozenset[str] = DEFAULT_ALLOWED_TAGS,
    max_tags: int = 3,
) -> dict[str, Any]:
    """Validate and normalize a preset submission from the private inbox."""
    kind = sanitize_text(raw.get("kind") or "dlssnr-mz5", 32).lower()
    if kind not in SUPPORTED_KINDS:
        raise ValidationError(f"Unsupported preset kind: {kind}", category="unsupported_kind")

    game = normalize_game_tag(raw.get("exe") or raw.get("game", ""))
    code, decoded_game = validate_share_code(raw.get("code", ""), game, expected_kind=kind)
    exe = decoded_game
    game_name = sanitize_text(raw.get("gameName", ""), 120) or exe
    created_at = sanitize_text(raw.get("createdAt", ""), 40) or utc_now_iso()
    launcher_version, versions = sanitize_versions(raw)
    tags = sanitize_tags(raw.get("tags"), allowed_tags=allowed_tags, max_tags=max_tags)

    hw_raw = raw.get("hardware") if isinstance(raw.get("hardware"), dict) else {}
    hardware = {
        "cpu": sanitize_text(hw_raw.get("cpu", ""), 120),
        "gpu": sanitize_text(hw_raw.get("gpu", ""), 240),
        "memoryGb": sanitize_memory_gb(hw_raw.get("memoryGb", 0)),
    }
    # Never trust untrusted external useCount from inbox submissions (prevents ranking spoofing).
    use_count = 0

    entry: dict[str, Any] = {
        "kind": kind,
        "exe": exe,
        "game": exe,
        "gameName": game_name,
        "code": code,
        "createdAt": created_at,
        "hardware": hardware,
        "tags": tags,
        "launcherVersion": launcher_version,
        "versions": versions,
        "useCount": use_count,
        "source": source,
    }
    if "relayId" in raw and isinstance(raw["relayId"], str) and raw["relayId"]:
        entry["relayId"] = raw["relayId"]
    return entry


def load_inbox_candidates(
    inbox_dir: Path,
    submissions_subdir: str = "submissions",
    *,
    allowed_tags: frozenset[str] = DEFAULT_ALLOWED_TAGS,
    max_tags: int = 3,
) -> list[dict[str, Any]]:
    """Read and validate submission JSON files from a checked-out private inbox directory."""
    target = inbox_dir / submissions_subdir
    if not target.is_dir():
        return []
    candidates: list[dict[str, Any]] = []
    for path in sorted(target.rglob("*.json")):
        try:
            if path.stat().st_size > MAX_FILE_BYTES:
                print(f"[skip] inbox file too large: {path.name}", file=sys.stderr)
                continue
            payload = json.loads(path.read_text(encoding="utf-8"))
        except Exception as exc:
            print(f"[skip] unreadable inbox file {path.name}: {type(exc).__name__}", file=sys.stderr)
            continue

        rel_id = path.relative_to(target).as_posix()
        items = payload.get("presets") if isinstance(payload, dict) and isinstance(payload.get("presets"), list) else [payload]
        for idx, item in enumerate(items):
            if not isinstance(item, dict):
                continue
            raw = dict(item)
            if not raw.get("relayId"):
                raw["relayId"] = str(item.get("id") or (rel_id if len(items) == 1 else f"{rel_id}#{idx}"))
            try:
                candidates.append(normalize_candidate(raw, "inbox", allowed_tags=allowed_tags, max_tags=max_tags))
            except ValidationError as exc:
                print(f"[skip] inbox item {raw['relayId']}: {exc.category}", file=sys.stderr)
    return candidates


def probe_relay_health(relay_cfg: dict[str, Any]) -> Optional[bool]:
    """Independently probe relayEndpoint + healthPath (HTTPS port 443, HTTP 2xx = healthy)."""
    endpoint = validate_https_endpoint(relay_cfg.get("relayEndpoint", ""), allow_empty=True)
    if not endpoint:
        return None
    health_path = "/" + str(relay_cfg.get("healthPath") or "/health").lstrip("/")
    url = endpoint + health_path
    req = urllib.request.Request(url, headers={"User-Agent": USER_AGENT, "Accept": "application/json"}, method="GET")
    opener = urllib.request.build_opener(_NoRedirectHandler())
    try:
        with opener.open(req, timeout=HTTP_TIMEOUT_SEC) as resp:
            return 200 <= resp.status < 300
    except Exception as exc:
        print(f"[relay] health probe failed ({url}): {exc}", file=sys.stderr)
        return False


def merge_presets(
    existing_doc: dict[str, Any],
    candidates: list[dict[str, Any]],
    blocklist: dict[str, Any],
    aliases_doc: Optional[dict[str, Any]] = None,
    *,
    max_new_per_sync: int = 50,
    pending_out: Optional[list[dict[str, Any]]] = None,
) -> dict[str, Any]:
    validate_aliases_doc(aliases_doc)
    blocked_ids = set(str(x) for x in blocklist.get("blockedPresetIds", []))
    blocked_hashes = set(str(x).lower() for x in blocklist.get("blockedCodeSha256", []))
    blocked_relay_ids = set(str(x) for x in blocklist.get("blockedRelayIds", []))

    existing_presets = existing_doc.get("presets", []) if isinstance(existing_doc, dict) else []
    next_id = int(existing_doc.get("nextId", 1)) if isinstance(existing_doc, dict) else 1
    by_key: dict[tuple[str, ...], dict[str, Any]] = {}
    by_relay: dict[str, tuple[str, ...]] = {}
    pending_seen: set[tuple[str, str]] = set()

    def record_pending(item: dict[str, Any], code_hash: str) -> None:
        if pending_out is None:
            return
        rid_val = item.get("relayId") if isinstance(item.get("relayId"), str) else ""
        dedup = ("relay", rid_val) if rid_val else (str(item.get("exe", "")).lower(), code_hash)
        if dedup in pending_seen:
            return
        pending_seen.add(dedup)
        pending_out.append({
            "relayId": rid_val,
            "exe": str(item.get("exe", "")),
            "gameName": str(item.get("gameName", "")),
            "createdAt": str(item.get("createdAt", "")),
        })

    for item in existing_presets:
        if not isinstance(item, dict):
            continue
        pid = str(item.get("id", ""))
        if not pid.isdigit() or int(pid) <= 0:
            continue
        next_id = max(next_id, int(pid) + 1)
        code_str = str(item.get("code", ""))
        raw_h = code_sha256(code_str)
        if pid in blocked_ids or raw_h in blocked_hashes:
            continue
        if isinstance(item.get("relayId"), str) and item["relayId"] in blocked_relay_ids:
            continue
        record = dict(item)
        record.setdefault("kind", "dlssnr-mz5")
        record.setdefault("exe", normalize_game_tag(str(record.get("game", ""))))
        if not apply_game_alias(record, aliases_doc):
            record_pending(record, raw_h)
            continue
        content_h = preset_content_sha256(code_str)
        key = preset_dedup_key(record, content_h)
        by_key[key] = record
        rid = record.get("relayId")
        if isinstance(rid, str) and rid:
            by_relay[rid] = key

    added_count = 0
    for cand in candidates:
        raw_h = code_sha256(cand["code"])
        if raw_h in blocked_hashes:
            continue
        rid = cand.get("relayId")
        if isinstance(rid, str) and rid in blocked_relay_ids:
            continue
        resolved = dict(cand)
        if not apply_game_alias(resolved, aliases_doc):
            record_pending(resolved, raw_h)
            continue
        content_h = preset_content_sha256(resolved["code"])
        cand_key = preset_dedup_key(resolved, content_h)
        existing = by_key.get(cand_key)
        if existing is None and isinstance(rid, str) and rid in by_relay:
            old_key = by_relay[rid]
            old_rec = by_key.get(old_key)
            if (
                old_rec is not None
                and str(old_rec.get("exe", "")).lower() == str(resolved.get("exe", "")).lower()
                and preset_content_sha256(str(old_rec.get("code", ""))) == content_h
            ):
                # Promote an existing archived entry (e.g. from unclassified -> newly aliased game) in place.
                for field in ("game", "gameName", "gameNameZh", "gameNameEn"):
                    if field in resolved:
                        old_rec[field] = resolved[field]
                    else:
                        old_rec.pop(field, None)
                by_key.pop(old_key, None)
                by_key[cand_key] = old_rec
                by_relay[rid] = cand_key
                existing = old_rec
        if existing is not None:
            # Preserve archived useCount; never allow untrusted inbox entries to inflate it.
            if resolved.get("tags") and not existing.get("tags"):
                existing["tags"] = resolved["tags"]
            if resolved.get("versions"):
                merged_ver = dict(existing.get("versions") or {})
                for vk, vv in resolved["versions"].items():
                    if vv and not merged_ver.get(vk):
                        merged_ver[vk] = vv
                existing["versions"] = merged_ver
                if merged_ver.get("launcher") and not existing.get("launcherVersion"):
                    existing["launcherVersion"] = merged_ver["launcher"]
            apply_game_alias(existing, aliases_doc)
            continue
        if max_new_per_sync > 0 and added_count >= max_new_per_sync:
            raise ValidationError(
                f"New preset surge detected: exceeded maxNewPresetsPerSync ({max_new_per_sync}); aborting sync for manual review.",
                category="surge_limit",
            )
        while str(next_id) in blocked_ids:
            next_id += 1
        pid = str(next_id)
        next_id += 1
        record = {
            "id": pid,
            "kind": resolved["kind"],
            "exe": resolved["exe"],
            "game": resolved["game"],
            "gameName": resolved["gameName"],
            "code": resolved["code"],
            "createdAt": resolved["createdAt"],
            "hardware": resolved["hardware"],
            "tags": resolved["tags"],
            "launcherVersion": resolved["launcherVersion"],
            "versions": resolved["versions"],
            "useCount": 0,
            "source": resolved["source"],
        }
        if "gameNameZh" in resolved:
            record["gameNameZh"] = resolved["gameNameZh"]
        if "gameNameEn" in resolved:
            record["gameNameEn"] = resolved["gameNameEn"]
        if isinstance(rid, str) and rid:
            record["relayId"] = rid
            by_relay[rid] = cand_key
        by_key[cand_key] = record
        added_count += 1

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
    cp["tagsUrl"] = CANONICAL_TAGS_URL
    cp["aliasesUrl"] = CANONICAL_ALIASES_URL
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
    parser = argparse.ArgumentParser(description="Sync RedOtter community presets SSOT from private inbox and probe relay health.")
    parser.add_argument("--repo-root", type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument("--inbox-dir", type=Path, default=None, help="Path to checked-out private inbox repo")
    parser.add_argument("--dry-run", action="store_true", help="Validate and compute without writing files")
    parser.add_argument("--skip-inbox", action="store_true", help="Skip reading submissions from inbox")
    parser.add_argument("--skip-relay-probe", action="store_true", help="Skip independent relay health probe")
    parser.add_argument("--allow-surge", action="store_true", help="Bypass maxNewPresetsPerSync surge protection")
    args = parser.parse_args(argv)

    root: Path = args.repo_root
    presets_path = root / "assets" / "community" / "presets.json"
    blocklist_path = root / "assets" / "community" / "blocklist.json"
    aliases_path = root / "assets" / "community" / "game-aliases.json"
    tags_path = root / "assets" / "community" / "tags.json"
    relay_cfg_path = root / "assets" / "community" / "relay-config.json"
    manifest_path = root / "assets" / "updates" / "manifest.json"

    if not aliases_path.is_file():
        print(f"[error] missing game-aliases.json: {aliases_path}", file=sys.stderr)
        return 1
    try:
        aliases_doc = json.loads(aliases_path.read_text(encoding="utf-8"))
        validate_aliases_doc(aliases_doc)
    except ValidationError as exc:
        print(f"[error] invalid game-aliases.json ({exc.category}): {exc}; aborting sync to fail closed.", file=sys.stderr)
        return 1
    except Exception as exc:
        print(f"[error] unreadable game-aliases.json: {type(exc).__name__}", file=sys.stderr)
        return 1

    existing_doc = json.loads(presets_path.read_text(encoding="utf-8")) if presets_path.exists() else {}
    blocklist = json.loads(blocklist_path.read_text(encoding="utf-8")) if blocklist_path.exists() else {}
    tags_doc = json.loads(tags_path.read_text(encoding="utf-8")) if tags_path.exists() else {}
    relay_cfg = json.loads(relay_cfg_path.read_text(encoding="utf-8")) if relay_cfg_path.exists() else {}
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))

    allowed_tags, max_tags = load_allowed_tags(tags_doc)

    candidates: list[dict[str, Any]] = []
    if not args.skip_inbox and args.inbox_dir is not None and args.inbox_dir.is_dir():
        subdir = str(relay_cfg.get("inboxSubmissionsDir") or "submissions")
        candidates.extend(
            load_inbox_candidates(args.inbox_dir, subdir, allowed_tags=allowed_tags, max_tags=max_tags)
        )

    relay_ok: Optional[bool] = None
    if not args.skip_relay_probe:
        relay_ok = probe_relay_health(relay_cfg)

    max_new = 0 if args.allow_surge else max(1, int(relay_cfg.get("maxNewPresetsPerSync", 50)))
    pending: list[dict[str, Any]] = []
    merged = merge_presets(existing_doc, candidates, blocklist, aliases_doc, max_new_per_sync=max_new, pending_out=pending)
    update_relay_circuit_breaker(manifest, relay_cfg, relay_ok)

    if pending:
        print(f"[pending] count={len(pending)} (quarantined awaiting game-aliases.json whitelist review)")
        relay_ids = [item["relayId"] for item in pending if item["relayId"]]
        if relay_ids:
            print("[pending] relayIds=" + ", ".join(relay_ids))

    if args.dry_run:
        print(
            f"[dry-run] presets={len(merged['presets'])}, pending={len(pending)}, "
            f"relayStatus={manifest['communityPresets'].get('relayStatus')}"
        )
        return 0

    changed_presets = write_json_if_changed(presets_path, merged, ignore_keys=("generated",))
    changed_relay = write_json_if_changed(relay_cfg_path, relay_cfg)
    changed_manifest = write_json_if_changed(manifest_path, manifest)
    print(
        f"[sync] presets={len(merged['presets'])} (changed={changed_presets}), pending={len(pending)}, "
        f"relay_cfg_changed={changed_relay}, manifest_changed={changed_manifest}"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
