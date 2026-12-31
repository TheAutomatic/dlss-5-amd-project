"""Online launcher version checks, proxy transport, component hot-updates, and self-update.

Zero GitHub API rate-limit design:
- Primary source: static ``assets/updates/manifest.json`` on ``raw.githubusercontent.com`` (plus
  ``HEAD https://github.com/.../releases/latest`` 302 Location fallback for stable releases).
- Optional user-supplied proxy (system / direct / HTTP / HTTPS / SOCKS4a / SOCKS5) and optional
  HTTPS GitHub mirror prefix with strict target-host allowlist, TLS target hostname verification,
  and SSRF / private-IP / redirect validation.
- Mandatory 64-hex SHA-256 verification (fail-closed) + PE64/PE32 / schema / allowlist validation
  before atomic activation into isolated cache dirs. Never mutates user model weights.
- Atomic self-update & versioned component pointer pattern inspired by OpenNR-Installer (MIT).
"""
from __future__ import annotations

import datetime
import hashlib
import http.client
import io
import ipaddress
import json
import os
import re
import secrets
import shutil
import socket
import ssl
import struct
import subprocess
import sys
import tarfile
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile
from collections import deque
from contextlib import contextmanager
from pathlib import Path
from typing import Optional

from . import presets as presets_mod

REPO_OWNER = "TheAutomatic"
REPO_NAME = "dlss-5-amd-project"
FUTURE_REPO_NAME = "RedOtter"
ALLOWED_LAUNCHER_REPOS = (REPO_NAME, FUTURE_REPO_NAME)
REPO_BRANCH = "v2.0"

MANIFEST_URL = f"https://raw.githubusercontent.com/{REPO_OWNER}/{REPO_NAME}/{REPO_BRANCH}/assets/updates/manifest.json"
ALT_MANIFEST_URL = f"https://raw.githubusercontent.com/{REPO_OWNER}/{FUTURE_REPO_NAME}/{REPO_BRANCH}/assets/updates/manifest.json"
RELEASES_LATEST_URL = f"https://github.com/{REPO_OWNER}/{REPO_NAME}/releases/latest"
RELEASES_TAG_PREFIX = f"https://github.com/{REPO_OWNER}/{REPO_NAME}/releases/tag/"
ALLOWED_LAUNCHER_ARCHIVE_SUFFIXES = (
    "/OptiScalerNR-Launcher-Update-Linux.tar.gz",
    "/RedOtter-Launcher-Update-Linux.tar.gz",
)

COOLDOWN_SECONDS = 6 * 3600
MAX_JSON_BYTES = 512 * 1024
MAX_ASI_BYTES = 8 * 1024 * 1024
MAX_LAUNCHER_ARCHIVE_BYTES = 25 * 1024 * 1024
MAX_COMPONENT_ARCHIVE_BYTES = 192 * 1024 * 1024
MAX_COMPONENT_EXTRACTED_BYTES = 512 * 1024 * 1024
MAX_COMPONENT_ENTRIES = 5000
MAX_DLSSNR_ARCHIVE_BYTES = 512 * 1024 * 1024
DLSSNR_REQUIRED_FILES = (
    "reshade/ReShade.ini", "vulkan/winevulkan.dll", "ini/dlssnr-amd-addon.ini", "model-tools/extract_model.sh",
)
MAX_DLSSNR_EXTRACTED_BYTES = 1024 * 1024 * 1024
MAX_DLSSNR_ENTRIES = 8000
MAX_HEADER_BYTES = 32 * 1024
MIN_ASI_BYTES = 4096
MAX_REDIRECTS = 5

PROXY_MODES = ("system", "direct", "http", "https", "socks4", "socks5")
NOTIFY_KEYS = ("launcher", "data", "dlssnr", "openrr", "opensr", "cameraFilters")

DLSSNR_GITLAB_PRESET_URL = "https://gitlab.com/mochizuki0323/DLSSNR-AMD"
CAMERA_FILTERS_UPSTREAM_URL = "https://github.com/D-PhoebeFOX/CameraFilters"
CAMERA_FILTERS_FORK_URL = "https://github.com/TheAutomatic/CameraFilters"
OPTIPATCHER_ROLLING_URL = "https://github.com/optiscaler/OptiPatcher/releases/download/rolling/OptiPatcher.asi"
OPTIPATCHER_ROLLING_API_URL = "https://api.github.com/repos/optiscaler/OptiPatcher/releases/tags/rolling"
OPTIPATCHER_LIVE_SOURCE_TAG = "github-rolling"

_GITHUB_ORIGIN_HOSTS = frozenset({
    "github.com",
    "raw.githubusercontent.com",
    "objects.githubusercontent.com",
    "release-assets.githubusercontent.com",
    "github-releases.githubusercontent.com",
})

_TRUSTED_FORGE_HOSTS = frozenset({
    "github.com",
    "api.github.com",
    "raw.githubusercontent.com",
    "objects.githubusercontent.com",
    "release-assets.githubusercontent.com",
    "github-releases.githubusercontent.com",
    "codeload.github.com",
    "gitlab.com",
    "codeberg.org",
})

_FORGE_REPO_RE = re.compile(
    r"^https://(github\.com|gitlab\.com)/([A-Za-z0-9._-]+(?:/[A-Za-z0-9._-]+)+?)(?:\.git)?/?$",
    re.I,
)

_FORBIDDEN_RE = re.compile(
    r"^(nvngx.*\.dll|dlssnr_amd_pass.*\.dll|dlssnr_on_amd_weights\.bin|"
    r"dlssnr(?:-int4|-small)?\.bin|"
    r"CC_(?:SMALL_FP8|SMALL_FP8_EXPERIMENTAL|SMALL_FP8_OPTIMIZED|SMALL_FP8_OPTIMIZED_RDNA4|SMALL_FP8_OPTIMIZED_INT4|"
    r"SMALL_FP8_OPTIMIZED_INT4_SINK|SILVER_AARDWOLD|SILVER_AARDWOLD_OPTIMIZED|SILVER_AARDWOLD_OPTIMIZED_RDNA4|"
    r"SILVER_AARDWOLD_OPTIMIZED_INT4)\.bin|pipeline\.cache|version\.dll|dlssnr_on_amd_setup\.exe)$",
    re.I,
)
_LAUNCHER_ALLOWED_RE = re.compile(
    r"^(launcher/(?:[A-Za-z0-9_.-]+\.py|web/[A-Za-z0-9_.-]+)|OptiScalerNR-Launcher\.sh|uninstall\.sh|VERSION)$"
)
LAUNCHER_BACKUP_RE = re.compile(r"\.launcher-backup-[0-9a-f]{8}\Z")
_LAUNCHER_ROOT_FILES = ("OptiScalerNR-Launcher.sh", "uninstall.sh", "VERSION", "OptiScaler-NR-package.json")
_TAG_RE = re.compile(r"^v?([0-9]+(?:\.[0-9]+){2,3}(?:-[0-9A-Za-z][0-9A-Za-z.-]*)?)$")
_SHA256_RE = re.compile(r"^[0-9a-fA-F]{64}$")
_SHA12_RE = re.compile(r"^[0-9a-f]{12}$")
_CORE_RE = re.compile(r"^v?([0-9]+)\.([0-9]+)(?:\.([0-9]+))?(?:\.([0-9]+))?(?:-([0-9A-Za-z][0-9A-Za-z.-]*))?(?:\+.*)?$")
_TOKEN_SPLIT_RE = re.compile(r"([0-9]+|[A-Za-z]+)")
_PRERELEASE_RANK = {"dev": 0, "a": 1, "alpha": 1, "b": 2, "beta": 2, "pre": 3, "rc": 4}
_PROXY_HOST_BAD_RE = re.compile(r"[\x00-\x20\x7f@/?#\\]")


def _network_disabled() -> bool:
    return (
        os.environ.get("OPTISCALER_NO_NETWORK", "").strip().lower() in ("1", "true", "yes")
        or os.environ.get("OPTSCALER_NO_NETWORK", "").strip().lower() in ("1", "true", "yes")
    )


# ---------------------------------------------------------------------------
# Natural SemVer + component version ordering
# ---------------------------------------------------------------------------

def parse_version(raw: Optional[str]):
    """Parse ``[v]M.m[.p[.r]][-prerelease][+build]`` -> ``((M,m,p,r), prerelease_str)`` or ``None``."""
    if not raw or not isinstance(raw, str):
        return None
    s = raw.strip()
    m = _CORE_RE.match(s)
    if not m:
        return None
    core = (
        int(m.group(1)),
        int(m.group(2)),
        int(m.group(3) or 0),
        int(m.group(4) or 0),
    )
    pre = m.group(5) or ""
    return core, pre


def is_prerelease(raw: Optional[str]) -> bool:
    parsed = parse_version(raw)
    return bool(parsed and parsed[1])


def _pre_chunks(pre: str) -> list:
    out = []
    for part in re.split(r"[.-]+", pre):
        if not part:
            continue
        for tok in _TOKEN_SPLIT_RE.findall(part):
            if tok.isdigit():
                out.append((0, int(tok), ""))
            else:
                low = tok.lower()
                rank = _PRERELEASE_RANK.get(low, 10)
                out.append((1, rank, low))
    return out


def compare_versions(a: Optional[str], b: Optional[str]) -> Optional[int]:
    """Compare two SemVer strings with natural numeric prerelease order (-1, 0, 1, or None)."""
    pa, pb = parse_version(a), parse_version(b)
    if pa is None or pb is None:
        return None
    if pa[0] != pb[0]:
        return -1 if pa[0] < pb[0] else 1
    pre_a, pre_b = pa[1], pb[1]
    if not pre_a and not pre_b:
        return 0
    if not pre_a:
        return 1  # stable > prerelease
    if not pre_b:
        return -1
    ca, cb = _pre_chunks(pre_a), _pre_chunks(pre_b)
    for x, y in zip(ca, cb):
        if x != y:
            return -1 if x < y else 1
    if len(ca) != len(cb):
        return -1 if len(ca) < len(cb) else 1
    return 0


def compare_component_versions(a: Optional[str], b: Optional[str]) -> Optional[int]:
    """Compare upstream component versions such as ``0.1.0m7`` vs ``0.1.0m10`` or ``0.1.7.1plus5`` vs ``0.1.7.1plus6``."""
    if not a or not b or not isinstance(a, str) or not isinstance(b, str):
        return None
    sa = a.strip().lstrip("vV")
    sb = b.strip().lstrip("vV")
    if not sa or not sb:
        return None
    sem = compare_versions(sa, sb)
    if sem is not None:
        return sem
    ta = [(0, int(tok), "") if tok.isdigit() else (1, 0, tok.lower()) for tok in _TOKEN_SPLIT_RE.findall(sa)]
    tb = [(0, int(tok), "") if tok.isdigit() else (1, 0, tok.lower()) for tok in _TOKEN_SPLIT_RE.findall(sb)]
    if not ta or not tb:
        return None
    for x, y in zip(ta, tb):
        if x != y:
            return -1 if x < y else 1
    if len(ta) != len(tb):
        return -1 if len(ta) < len(tb) else 1
    return 0


def _superseded_by_bundled(pointer: dict, bundled: str) -> bool:
    if pointer.get("source") and (compare_component_versions(bundled, pointer.get("bundledAtInstall")) or 0) <= 0:
        return False
    cmp_val = compare_component_versions(pointer["version"], bundled)
    return cmp_val is not None and cmp_val <= 0


def canonical_release_url(tag: Optional[str]) -> str:
    """Synthesize a strictly allowlisted GitHub Release URL for ``tag`` (or releases/latest)."""
    if tag and isinstance(tag, str):
        t = tag.strip()
        m = _TAG_RE.match(t)
        if m:
            norm = t if t.startswith("v") else "v" + t
            return RELEASES_TAG_PREFIX + norm
    return RELEASES_LATEST_URL


# ---------------------------------------------------------------------------
# Proxy, mirror & notification preference validation
# ---------------------------------------------------------------------------

def sanitize_proxy(mode: Optional[str], host: Optional[str] = "", port: Optional[int | str] = 0) -> dict:
    """Validate optional proxy configuration. Allows localhost/LAN for the proxy endpoint itself."""
    m = (mode or "system").strip().lower() if isinstance(mode, str) else "system"
    if m not in PROXY_MODES:
        raise ValueError(f"Unsupported proxy protocol: {mode}")
    if m in ("system", "direct"):
        return {"mode": m, "host": "", "port": 0}
    h = (host or "").strip() if isinstance(host, str) else ""
    if h.startswith("[") and h.endswith("]"):
        h = h[1:-1].strip()
    if not h or len(h) > 255 or _PROXY_HOST_BAD_RE.search(h):
        raise ValueError("Proxy host must be a valid hostname or IP address without credentials or path.")
    try:
        p = int(str(port).strip())
    except (TypeError, ValueError):
        raise ValueError("Proxy port must be an integer between 1 and 65535.")
    if p < 1 or p > 65535:
        raise ValueError("Proxy port must be between 1 and 65535.")
    return {"mode": m, "host": h, "port": p}


def sanitize_notify_updates(raw: Optional[dict], base: Optional[dict] = None) -> dict:
    out = {k: True for k in NOTIFY_KEYS}
    if isinstance(base, dict):
        for k in NOTIFY_KEYS:
            if isinstance(base.get(k), bool):
                out[k] = base[k]
    if isinstance(raw, dict):
        for k in NOTIFY_KEYS:
            if k in raw and isinstance(raw[k], bool):
                out[k] = raw[k]
    return out


def _is_blocked_ip(ip_str: str) -> bool:
    try:
        ip = ipaddress.ip_address(ip_str.strip("[]"))
    except ValueError:
        return False
    if isinstance(ip, ipaddress.IPv6Address) and ip.ipv4_mapped is not None:
        ip = ip.ipv4_mapped
    if (
        ip.is_private
        or ip.is_loopback
        or ip.is_link_local
        or ip.is_multicast
        or ip.is_unspecified
        or ip.is_reserved
    ):
        return True
    if isinstance(ip, ipaddress.IPv4Address) and ip in ipaddress.ip_network("100.64.0.0/10"):
        return True
    return False


def _host_is_private_or_internal(host: str, resolve_dns: bool = False) -> bool:
    h = (host or "").strip().lower().rstrip(".")
    if not h or h == "localhost" or h.endswith(".localhost") or h.endswith(".local") or h.endswith(".internal"):
        return True
    if _is_blocked_ip(h):
        return True
    if resolve_dns:
        try:
            infos = socket.getaddrinfo(h, 443, type=socket.SOCK_STREAM)
        except OSError as e:
            raise OSError(f"DNS resolution failed for {h}: {e}")
        if not infos:
            raise OSError(f"DNS resolution returned no addresses for {h}")
        for info in infos:
            addr = info[4][0]
            if _is_blocked_ip(addr):
                return True
    return False


def sanitize_mirror(raw: Optional[str]) -> str:
    """Validate and normalize an optional HTTPS GitHub mirror prefix. Raises ValueError on bad input."""
    if raw is None:
        return ""
    if not isinstance(raw, str):
        raise ValueError("Mirror prefix must be a string.")
    s = raw.strip()
    if not s:
        return ""
    if len(s) > 128:
        raise ValueError("Mirror prefix is too long (max 128 characters).")
    if any(ord(ch) < 0x21 or ord(ch) == 0x7F for ch in s):
        raise ValueError("Mirror prefix contains invalid whitespace or control characters.")
    if any(ch in s for ch in ("?", "#", "@", "\\")):
        raise ValueError("Mirror prefix must not contain query, fragment, userinfo, or backslashes.")
    parsed = urllib.parse.urlsplit(s)
    if parsed.scheme.lower() != "https" or not parsed.netloc or parsed.username or parsed.password:
        raise ValueError("Mirror prefix must be an https:// URL without credentials.")
    host = parsed.hostname or ""
    if _host_is_private_or_internal(host, resolve_dns=False):
        raise ValueError("Mirror host cannot be localhost or a private/internal IP address.")
    if ".." in parsed.path.split("/"):
        raise ValueError("Mirror path must not contain '..' segments.")
    norm = f"https://{parsed.netloc}{parsed.path}"
    if not norm.endswith("/"):
        norm += "/"
    return norm


def sanitize_manifest_url(raw: Optional[str]) -> str:
    """Validate and normalize an optional custom HTTPS manifest.json URL."""
    if raw is None:
        return ""
    if not isinstance(raw, str):
        raise ValueError("Manifest URL must be a string.")
    s = raw.strip()
    if not s:
        return ""
    if len(s) > 512:
        raise ValueError("Manifest URL is too long (max 512 characters).")
    if any(ord(ch) < 0x21 or ord(ch) == 0x7F or ch == "\\" for ch in s):
        raise ValueError("Manifest URL contains invalid characters.")
    parsed = urllib.parse.urlsplit(s)
    if parsed.scheme.lower() != "https" or not parsed.netloc or parsed.username or parsed.password:
        raise ValueError("Manifest URL must be an https:// URL without credentials.")
    host = parsed.hostname or ""
    if _host_is_private_or_internal(host, resolve_dns=False):
        raise ValueError("Manifest host cannot be localhost or a private/internal IP address.")
    if ".." in parsed.path.split("/"):
        raise ValueError("Manifest URL path must not contain '..' segments.")
    return urllib.parse.urlunsplit(parsed)


def sanitize_component_source(component: str, raw: Optional[str]) -> str:
    """Validate and normalize an optional component update source preset key or GitHub/GitLab HTTPS URL."""
    if raw is None:
        return ""
    if not isinstance(raw, str):
        raise ValueError("Component source must be a string.")
    s = raw.strip()
    if not s or s.lower() == "default":
        return ""
    comp = (component or "").strip()
    if comp.lower() == "dlssnr":
        if s.lower() == "gitlab":
            return "gitlab"
    elif comp.lower() == "camerafilters":
        if s.lower() == "upstream":
            return "upstream"
        # Backward-compat: legacy saved preset "theautomatic" migrates cleanly to its custom URL.
        if s.lower() == "theautomatic":
            return CAMERA_FILTERS_FORK_URL
    else:
        raise ValueError(f"Component does not support custom update sources: {component}")

    if len(s) > 200:
        raise ValueError("Repository URL is too long (max 200 characters).")
    if any(ord(ch) < 0x21 or ord(ch) == 0x7F for ch in s) or any(ch in s for ch in ("?", "#", "@", "\\")):
        raise ValueError("Repository URL contains invalid characters.")
    m = _FORGE_REPO_RE.match(s)
    if not m:
        raise ValueError("Source must be a GitHub or GitLab repository https:// URL.")
    host = m.group(1).lower()
    repo_path = m.group(2).strip("/")
    if repo_path.lower().endswith(".git"):
        repo_path = repo_path[:-4].strip("/")
    if ".." in repo_path or "//" in repo_path:
        raise ValueError("Repository path is invalid.")
    segs = repo_path.split("/")
    if host == "github.com" and len(segs) != 2:
        raise ValueError("GitHub source URL must be https://github.com/<owner>/<repo>.")
    if len(segs) < 2 or any(not seg or seg.startswith(".") or seg == "-" for seg in segs):
        raise ValueError("Repository path segment is invalid.")
    canonical = f"https://{host}/{repo_path}"
    if comp.lower() == "dlssnr" and canonical.lower() == DLSSNR_GITLAB_PRESET_URL.lower():
        return "gitlab"
    if comp.lower() == "camerafilters":
        if canonical.lower() == CAMERA_FILTERS_UPSTREAM_URL.lower():
            return "upstream"
    return canonical


def resolve_component_repo_url(component: str, configured_source: Optional[str]) -> str:
    s = (configured_source or "").strip()
    if not s:
        return ""
    comp = (component or "").strip().lower()
    if comp == "dlssnr" and s.lower() == "gitlab":
        return DLSSNR_GITLAB_PRESET_URL
    if comp == "camerafilters":
        if s.lower() == "upstream":
            return CAMERA_FILTERS_UPSTREAM_URL
        if s.lower() == "theautomatic":
            return CAMERA_FILTERS_FORK_URL
    return s


def _select_dlssnr_linux_asset(assets: list, arch: str = "x86_64") -> Optional[dict]:
    """Select RedOtter-dlssnr-linux64-*.tar.gz, then legacy -launcher-<arch>, falling back to full Linux archive."""
    redotter_slim = None
    legacy_slim = None
    full = None
    want_i686 = (arch or "").lower() == "i686"
    for item in assets or ():
        if not isinstance(item, dict):
            continue
        name = str(item.get("name") or "").strip()
        url = str(item.get("url") or "").strip()
        if not name or not url:
            continue
        n = name.lower()
        if not (n.endswith(".tar.gz") or n.endswith(".tgz")):
            continue
        if "lang-cjk" in n or "windows" in n or "optiscaler-nr" in n or "optiscalernr" in n:
            continue
        is_redotter_slim64 = n.startswith("redotter-dlssnr-linux64-") and n.endswith(".tar.gz")
        has64 = is_redotter_slim64 or "x86_64" in n or "amd64" in n or "linux64" in n
        has32 = "i686" in n or ("x86" in n and not has64)
        if want_i686:
            if not has32 or has64:
                continue
        else:
            if has32 or (not has64 and "linux" not in n):
                continue
        if is_redotter_slim64:
            if redotter_slim is None:
                redotter_slim = item
        elif "-launcher-" in n or ("launcher" in n and "optiscaler" not in n):
            if legacy_slim is None:
                legacy_slim = item
        elif "dlssnr" in n or "linux" in n:
            if full is None:
                full = item
        elif full is None:
            full = item
    slim = redotter_slim or legacy_slim
    chosen = slim or full
    if chosen is None:
        return None
    out = dict(chosen)
    out["isSlim"] = slim is not None
    if slim is not None and full is not None:
        out["fallback"] = full
    return out


def _select_camera_filters_asset(assets: list) -> Optional[dict]:
    return _select_camera_filters_asset_by_ext(assets, ".zip")


def _select_camera_filters_7z_asset(assets: list) -> Optional[dict]:
    return _select_camera_filters_asset_by_ext(assets, ".7z")


def _select_camera_filters_asset_by_ext(assets: list, ext: str) -> Optional[dict]:
    preferred = None
    named = None
    sole_match = None
    match_count = 0
    for item in assets or ():
        if not isinstance(item, dict):
            continue
        name = str(item.get("name") or "").strip()
        url = str(item.get("url") or "").strip()
        if not name or not url:
            continue
        n = name.lower()
        if not n.endswith(ext):
            continue
        if "linux" in n or "source" in n:
            continue
        match_count += 1
        sole_match = item
        if "camerafilters" in n:
            if named is None:
                named = item
            if "win64" in n or "x64" in n or "optiscaler" in n:
                if preferred is None:
                    preferred = item
    return preferred or named or (sole_match if match_count == 1 else None)


def _has_allowed_launcher_repo_prefix(url: str, host_prefix: str, suffix: str) -> bool:
    low = url.lower()
    owner_low = REPO_OWNER.lower()
    hp_low = host_prefix.lower()
    suf_low = suffix.lower()
    return any(low.startswith(f"{hp_low}{owner_low}/{repo.lower()}{suf_low}") for repo in ALLOWED_LAUNCHER_REPOS)


def _is_allowed_launcher_tag_url(url: str, tag: str) -> bool:
    if not url or not tag or not isinstance(url, str) or not isinstance(tag, str):
        return False
    t = tag.strip()
    if not _TAG_RE.match(t):
        return False
    norm = t if t.startswith("v") else "v" + t
    low = url.strip().lower()
    return any(
        low == f"https://github.com/{REPO_OWNER}/{repo}/releases/tag/{norm}".lower()
        for repo in ALLOWED_LAUNCHER_REPOS
    )


def _is_allowed_manifest_target_url(target: str, url: str, manifest_source_url: str = "") -> bool:
    if not isinstance(url, str) or not url.startswith("https://"):
        return False
    if manifest_source_url:
        try:
            u = urllib.parse.urlsplit(url)
            mf = urllib.parse.urlsplit(manifest_source_url)
        except ValueError:
            return False
        if u.scheme.lower() != "https" or not u.netloc or u.username or u.password:
            return False
        host = (u.hostname or "").lower()
        if _host_is_private_or_internal(host, resolve_dns=False):
            return False
        if ".." in u.path.split("/"):
            return False
        return host in _TRUSTED_FORGE_HOSTS or host == (mf.hostname or "").lower()
    if target == "launcher":
        return _has_allowed_launcher_repo_prefix(url, "https://github.com/", "/releases/")
    if target == "launcherArchive":
        low = url.lower()
        return (
            _has_allowed_launcher_repo_prefix(url, "https://github.com/", "/releases/download/")
            and any(low.endswith(suf.lower()) for suf in ALLOWED_LAUNCHER_ARCHIVE_SUFFIXES)
        )
    if target == "optipatcher":
        return (
            url.startswith("https://github.com/optiscaler/OptiPatcher/releases/")
            or _has_allowed_launcher_repo_prefix(url, "https://github.com/", "/releases/")
        )
    if target == "openrr":
        return (
            url.startswith(f"https://github.com/{REPO_OWNER}/OtterRR/releases/download/")
            or url.startswith(f"https://github.com/{REPO_OWNER}/OpenRR-ASI/releases/download/")
            or _has_allowed_launcher_repo_prefix(url, "https://github.com/", "/releases/download/")
        )
    if target == "opensr":
        return (
            url.startswith(f"https://github.com/{REPO_OWNER}/OpenSR-ACO/releases/download/")
            or url.startswith(f"https://github.com/{REPO_OWNER}/OpenSR/releases/download/")
            or _has_allowed_launcher_repo_prefix(url, "https://github.com/", "/releases/download/")
        )
    if target == "cameraFilters":
        return (
            url.startswith(f"https://github.com/{REPO_OWNER}/CameraFilters/releases/download/")
            or url.startswith("https://github.com/D-PhoebeFOX/CameraFilters/releases/download/")
            or _has_allowed_launcher_repo_prefix(url, "https://github.com/", "/releases/download/")
        )
    if target == "dlssnr":
        return (
            url.startswith(f"https://github.com/{REPO_OWNER}/DLSSNR-AMD/releases/download/")
            or _has_allowed_launcher_repo_prefix(url, "https://github.com/", "/releases/download/")
        )
    if target == "rtxRemixMc":
        return (
            url.startswith(f"https://github.com/{REPO_OWNER}/rtx-remix-minecraft-amd-patch/releases/download/")
            or _has_allowed_launcher_repo_prefix(url, "https://github.com/", "/releases/download/")
        )
    if target == "redrt":
        return (
            url.startswith(f"https://github.com/{REPO_OWNER}/rdna4-rt-layer/releases/download/")
            or url.startswith(f"https://github.com/{REPO_OWNER}/RedRT/releases/download/")
            or _has_allowed_launcher_repo_prefix(url, "https://github.com/", "/releases/download/")
        )
    if target in ("launcherOverrides", "presetsOverlay"):
        return (
            _has_allowed_launcher_repo_prefix(url, "https://raw.githubusercontent.com/", "/")
            or _has_allowed_launcher_repo_prefix(url, "https://github.com/", "/releases/")
        )
    return False


def rewrite_github_url(url: str, mirror: str) -> str:
    if not mirror:
        return url
    parsed = urllib.parse.urlsplit(url)
    if parsed.scheme.lower() == "https" and (parsed.hostname or "").lower() in _GITHUB_ORIGIN_HOSTS:
        return mirror + url
    return url


# ---------------------------------------------------------------------------
# Pure-stdlib HTTPS transport (system / direct / HTTP / HTTPS / SOCKS4a / SOCKS5)
# ---------------------------------------------------------------------------

def _read_exact(sock, n: int) -> bytes:
    buf = bytearray()
    while len(buf) < n:
        chunk = sock.recv(n - len(buf))
        if not chunk:
            raise OSError("Unexpected EOF from proxy.")
        buf.extend(chunk)
    return bytes(buf)


def _format_host_header(host: str, port: int) -> str:
    h = f"[{host}]" if ":" in host else host
    return h if port == 443 else f"{h}:{port}"


def _build_socks4a_request(target_host: str, target_port: int) -> bytes:
    hb = target_host.encode("ascii")
    if len(hb) > 255:
        raise ValueError("Target hostname too long for SOCKS4a.")
    return struct.pack("!BBH4s", 0x04, 0x01, target_port, b"\x00\x00\x00\x01") + b"\x00" + hb + b"\x00"


def _build_socks5_connect_request(target_host: str, target_port: int) -> bytes:
    hb = target_host.encode("ascii")
    if len(hb) > 255:
        raise ValueError("Target hostname too long for SOCKS5.")
    return struct.pack("!BBBB", 0x05, 0x01, 0x00, 0x03) + bytes([len(hb)]) + hb + struct.pack("!H", target_port)


def _socks4a_handshake(sock, target_host: str, target_port: int) -> None:
    sock.sendall(_build_socks4a_request(target_host, target_port))
    rep = _read_exact(sock, 8)
    if rep[1] != 0x5A:
        raise OSError(f"SOCKS4a proxy rejected connection (code 0x{rep[1]:02x}).")


def _socks5_handshake(sock, target_host: str, target_port: int) -> None:
    sock.sendall(b"\x05\x01\x00")
    greet = _read_exact(sock, 2)
    if greet[0] != 0x05:
        raise OSError("Invalid SOCKS5 proxy response.")
    if greet[1] == 0xFF:
        raise OSError("SOCKS5 proxy requires authentication (not supported).")
    if greet[1] != 0x00:
        raise OSError(f"Unsupported SOCKS5 auth method 0x{greet[1]:02x}.")
    sock.sendall(_build_socks5_connect_request(target_host, target_port))
    head = _read_exact(sock, 4)
    if head[0] != 0x05 or head[1] != 0x00:
        raise OSError(f"SOCKS5 CONNECT failed (reply 0x{head[1]:02x}).")
    atyp = head[3]
    if atyp == 0x01:
        _read_exact(sock, 6)
    elif atyp == 0x03:
        alen = _read_exact(sock, 1)[0]
        _read_exact(sock, alen + 2)
    elif atyp == 0x04:
        _read_exact(sock, 18)
    else:
        raise OSError(f"Unknown SOCKS5 address type 0x{atyp:02x}.")


def _http_connect_handshake(sock, target_host: str, target_port: int) -> None:
    authority = f"[{target_host}]:{target_port}" if ":" in target_host else f"{target_host}:{target_port}"
    req = f"CONNECT {authority} HTTP/1.1\r\nHost: {authority}\r\nProxy-Connection: keep-alive\r\n\r\n".encode("ascii")
    sock.sendall(req)
    buf = bytearray()
    while b"\r\n\r\n" not in buf:
        chunk = sock.recv(4096)
        if not chunk:
            raise OSError("Proxy closed connection during CONNECT.")
        buf.extend(chunk)
        if len(buf) > MAX_HEADER_BYTES:
            raise OSError("Proxy CONNECT response headers too large.")
    status_line = bytes(buf).split(b"\r\n", 1)[0].decode("latin-1", "replace")
    parts = status_line.split(" ", 2)
    code = int(parts[1]) if len(parts) >= 2 and parts[1].isdigit() else 0
    if code == 407:
        raise OSError("HTTP proxy requires authentication (HTTP 407).")
    if code != 200:
        raise OSError(f"Proxy CONNECT failed: {status_line}")


class _MemoryBioTlsStream:
    """Pumps an inner TLS 1.2+ session over an outer TLS ``SSLSocket`` using ``ssl.MemoryBIO``."""

    def __init__(self, outer_sock, inner_ctx: ssl.SSLContext, server_hostname: str):
        self._outer = outer_sock
        self._in_bio = ssl.MemoryBIO()
        self._out_bio = ssl.MemoryBIO()
        self._ssl_obj = inner_ctx.wrap_bio(self._in_bio, self._out_bio, server_hostname=server_hostname)
        self._handshake()

    def _flush_out(self) -> None:
        out = self._out_bio.read()
        if out:
            self._outer.sendall(out)

    def _feed_in(self) -> bool:
        data = self._outer.recv(16384)
        if not data:
            self._in_bio.write_eof()
            return False
        self._in_bio.write(data)
        return True

    def _handshake(self) -> None:
        while True:
            try:
                self._ssl_obj.do_handshake()
                self._flush_out()
                return
            except ssl.SSLWantReadError:
                self._flush_out()
                if not self._feed_in():
                    raise OSError("TLS handshake over HTTPS proxy truncated.")
            except ssl.SSLWantWriteError:
                self._flush_out()

    def sendall(self, data: bytes) -> None:
        mv = memoryview(data)
        off = 0
        while off < len(mv):
            try:
                n = self._ssl_obj.write(mv[off:])
                off += n
                self._flush_out()
            except ssl.SSLWantReadError:
                self._flush_out()
                if not self._feed_in():
                    raise OSError("HTTPS proxy closed during write.")
            except ssl.SSLWantWriteError:
                self._flush_out()

    def recv(self, n: int) -> bytes:
        while True:
            try:
                return self._ssl_obj.read(n)
            except ssl.SSLWantReadError:
                self._flush_out()
                if not self._feed_in():
                    return b""
            except ssl.SSLWantWriteError:
                self._flush_out()
            except (ssl.SSLZeroReturnError, ssl.SSLEOFError):
                return b""

    def settimeout(self, timeout):
        self._outer.settimeout(timeout)

    def close(self) -> None:
        try:
            self._outer.close()
        except OSError:
            pass


class DownloadCancelled(Exception):
    pass


class UpdateTransfer:
    def __init__(self):
        self._cancelled = threading.Event()
        self._lock = threading.Lock()
        self._socket = None
        self._accepting_cancel = True
        self.progress = (0, 0)

    def check(self):
        if self._cancelled.is_set():
            raise DownloadCancelled("Update download cancelled.")

    def cancel(self, *, shutting_down=False):
        with self._lock:
            if not self._accepting_cancel and not shutting_down:
                return False
            self._cancelled.set()
        self.interrupt()
        return True

    @property
    def cancellable(self):
        with self._lock:
            return self._accepting_cancel and not self._cancelled.is_set()

    def begin_commit(self):
        with self._lock:
            self.check()
            self._accepting_cancel = False

    def begin_next_target(self):
        with self._lock:
            self.check()
            self._accepting_cancel = True

    def finish(self):
        with self._lock:
            if self._accepting_cancel:
                self._accepting_cancel = False
                self.check()

    def interrupt(self):
        with self._lock:
            if self._socket is not None:
                try:
                    self._socket.shutdown(socket.SHUT_RDWR)
                except OSError:
                    pass

    def bind(self, sock):
        with self._lock:
            if sock is not None:
                self.check()
            self._socket = sock


def _begin_update_commit(transfer):
    if transfer is not None:
        transfer.begin_commit()


class _DownloadWatchdog:
    def __init__(
        self,
        total_timeout: Optional[float],
        transfer: Optional[UpdateTransfer] = None,
        stall_window_s: float = 420.0,
        min_bytes_per_sec: int = 16 * 1024,
    ):
        self.total_timeout = total_timeout
        self.transfer = transfer or UpdateTransfer()
        self.stall_window_s = stall_window_s
        self.min_bytes_per_sec = min_bytes_per_sec
        self._start = time.monotonic()
        self._samples = deque()
        self._window_bytes = 0
        self._received = 0
        self._length = 0
        self._lock = threading.Lock()
        self._error = None
        self.set_length(0)

    def remaining(self) -> float:
        with self._lock:
            self.transfer.check()
            if self._error is not None:
                raise self._error
            elapsed = time.monotonic() - self._start
            self.check_elapsed(elapsed, 0)
            return self.total_timeout - elapsed if self.total_timeout is not None else float("inf")

    def set_length(self, length):
        self._length = length
        self.transfer.progress = (self._received, length)

    def record(self, delta_bytes: int) -> None:
        with self._lock:
            self.transfer.check()
            if self._error is not None:
                raise self._error
            self.check_elapsed(time.monotonic() - self._start, delta_bytes)

    def check_elapsed(self, elapsed_s: float, delta_bytes: int) -> None:
        if delta_bytes > 0:
            self._received += delta_bytes
            self.transfer.progress = (self._received, self._length)
        if self.total_timeout is not None:
            if elapsed_s >= self.total_timeout:
                raise TimeoutError(
                    f"Download timed out after {int(self.total_timeout)}s; check proxy or GitHub mirror."
                )
            return
        if delta_bytes > 0:
            self._samples.append((elapsed_s, delta_bytes))
            self._window_bytes += delta_bytes
        cutoff = elapsed_s - self.stall_window_s
        while self._samples and self._samples[0][0] <= cutoff:
            self._window_bytes -= self._samples.popleft()[1]
        if cutoff >= 0 and self._window_bytes < self.min_bytes_per_sec * self.stall_window_s:
            self._error = TimeoutError(
                f"Download stalled (< {self.min_bytes_per_sec // 1024} KB/s for {int(self.stall_window_s)}s); check proxy or GitHub mirror."
            )
            raise self._error

    @contextmanager
    def monitor(self):
        done = threading.Event()
        first_interval = self.remaining() if self.total_timeout is not None else 1

        def check_idle():
            interval = first_interval
            while not done.wait(interval):
                try:
                    remaining = self.remaining()
                    if self.total_timeout is not None:
                        interval = remaining
                except (TimeoutError, DownloadCancelled):
                    self.transfer.interrupt()
                    return

        worker = threading.Thread(target=check_idle, daemon=True)
        worker.start()
        try:
            yield
        finally:
            done.set()
            worker.join()
            self.transfer.bind(None)
            self.record(0)


class _WatchedHTTPSHandler(urllib.request.HTTPSHandler):
    def __init__(self, watchdog):
        super().__init__()
        self.watchdog = watchdog

    def https_open(self, req):
        watchdog = self.watchdog

        class Connection(http.client.HTTPSConnection):
            def _tunnel(self):
                watchdog.transfer.bind(self.sock)
                super()._tunnel()

            def connect(self):
                http.client.HTTPConnection.connect(self)
                self.sock = self._context.wrap_socket(
                    self.sock, server_hostname=self._tunnel_host or self.host, do_handshake_on_connect=False,
                )
                watchdog.transfer.bind(self.sock)
                watchdog.record(0)
                self.sock.do_handshake()
                if watchdog.total_timeout is None:
                    self.sock.settimeout(None)

        return self.do_open(Connection, req, context=self._context)


def _read_http_response(stream, method: str, max_bytes: int, watchdog: Optional[_DownloadWatchdog] = None):
    """Parse an HTTP/1.1 response with fixed-length, chunked, or close-delimited framing."""
    def recv(size, framing=False):
        if watchdog is not None and watchdog.total_timeout is not None:
            stream.settimeout(watchdog.remaining())
        data = stream.recv(size)
        if watchdog is not None and framing:
            watchdog.record(0)
        return data

    raw = bytearray()
    while b"\r\n\r\n" not in raw:
        chunk = recv(8192, framing=True)
        if not chunk:
            raise OSError("Connection closed before HTTP headers completed.")
        raw.extend(chunk)
        if len(raw) > MAX_HEADER_BYTES:
            raise ValueError("HTTP response headers too large.")
    sep = raw.index(b"\r\n\r\n")
    head_bytes = bytes(raw[:sep])
    leftover = bytes(raw[sep + 4:])

    lines = head_bytes.split(b"\r\n")
    status_line = lines[0].decode("latin-1", "replace")
    parts = status_line.split(" ", 2)
    if len(parts) < 2 or not parts[1].isdigit():
        raise ValueError(f"Invalid HTTP status line: {status_line}")
    status = int(parts[1])
    headers: dict[str, str] = {}
    for line in lines[1:]:
        if b":" not in line:
            continue
        k, v = line.split(b":", 1)
        headers[k.decode("latin-1").strip()] = v.decode("latin-1").strip()

    if method.upper() == "HEAD" or status in (204, 304) or (300 <= status < 400):
        return status, headers, b""

    # Case-insensitive header lookup
    hdr_low = {k.lower(): v for k, v in headers.items()}
    te = hdr_low.get("transfer-encoding", "").lower()
    if "chunked" in te:
        buf = bytearray(leftover)
        out = io.BytesIO()
        def ensure(need: int) -> None:
            while len(buf) < need:
                c = recv(16384, framing=True)
                if not c:
                    raise OSError("Truncated chunked HTTP response.")
                buf.extend(c)

        while True:
            while b"\r\n" not in buf:
                if len(buf) > 4096:
                    raise ValueError("Chunk size line too long.")
                c = recv(8192, framing=True)
                if not c:
                    raise OSError("Truncated chunk size line.")
                buf.extend(c)
            idx = buf.index(b"\r\n")
            if idx > 4096:
                raise ValueError("Chunk size line too long.")
            size_tok = bytes(buf[:idx]).split(b";", 1)[0].strip()
            del buf[:idx + 2]
            try:
                chunk_len = int(size_tok, 16)
            except ValueError:
                raise ValueError("Invalid HTTP chunk size.")
            if chunk_len < 0 or out.tell() + chunk_len > max_bytes:
                raise ValueError("Response stream exceeded maximum allowed size.")
            if chunk_len == 0:
                break
            available = min(chunk_len, len(buf))
            out.write(buf[:available])
            if watchdog is not None:
                watchdog.record(available)
            del buf[:available]
            remaining = chunk_len - available
            while remaining:
                data = recv(min(65536, remaining))
                if not data:
                    raise OSError("Truncated chunked HTTP response.")
                out.write(data)
                remaining -= len(data)
                if watchdog is not None:
                    watchdog.record(len(data))
            ensure(2)
            if buf[:2] != b"\r\n":
                raise ValueError("Missing CRLF after HTTP chunk.")
            del buf[:2]
        return status, headers, out.getvalue()

    cl_str = hdr_low.get("content-length")
    if cl_str and cl_str.isdigit():
        expected = int(cl_str)
        if expected > max_bytes:
            raise ValueError("Response exceeds maximum allowed size.")
        if watchdog is not None:
            watchdog.set_length(expected)
        out = io.BytesIO()
        init_chunk = leftover[:expected]
        out.write(init_chunk)
        if watchdog is not None and init_chunk:
            watchdog.record(len(init_chunk))
        while out.tell() < expected:
            c = recv(min(65536, expected - out.tell()))
            if not c:
                raise OSError("Truncated HTTP response body.")
            out.write(c)
            if watchdog is not None:
                watchdog.record(len(c))
        return status, headers, out.getvalue()

    out = io.BytesIO()
    out.write(leftover)
    if watchdog is not None and leftover:
        watchdog.record(len(leftover))
    if out.tell() > max_bytes:
        raise ValueError("Response stream exceeded maximum allowed size.")
    while True:
        c = recv(65536)
        if not c:
            break
        out.write(c)
        if out.tell() > max_bytes:
            raise ValueError("Response stream exceeded maximum allowed size.")
        if watchdog is not None:
            watchdog.record(len(c))
    return status, headers, out.getvalue()


def _request_via_proxy_tunnel(
    url: str,
    method: str,
    req_headers: dict,
    max_bytes: int,
    timeout: float,
    proxy: dict,
    watchdog: Optional[_DownloadWatchdog] = None,
    body: Optional[bytes] = None,
):
    parsed = urllib.parse.urlsplit(url)
    target_host = parsed.hostname or ""
    target_port = parsed.port or 443
    path_q = parsed.path or "/"
    if parsed.query:
        path_q += "?" + parsed.query
    if any(ch in target_host or ch in path_q for ch in ("\r", "\n")):
        raise ValueError("Invalid characters in request URL.")

    sock_timeout = min(float(timeout), watchdog.remaining()) if watchdog is not None else float(timeout)
    raw_sock = socket.create_connection((proxy["host"], proxy["port"]), timeout=sock_timeout)
    stream = None
    try:
        raw_sock.settimeout(sock_timeout)
        if watchdog is not None:
            watchdog.transfer.bind(raw_sock)

        def wrap_tls(ctx, sock, host):
            tls = ctx.wrap_socket(sock, server_hostname=host, do_handshake_on_connect=False)
            try:
                if watchdog is not None:
                    watchdog.transfer.bind(tls)
                    watchdog.record(0)
                tls.do_handshake()
                return tls
            except BaseException:
                tls.close()
                raise

        inner_ctx = ssl.create_default_context()
        inner_ctx.minimum_version = ssl.TLSVersion.TLSv1_2
        mode = proxy["mode"]
        if mode == "http":
            _http_connect_handshake(raw_sock, target_host, target_port)
            stream = wrap_tls(inner_ctx, raw_sock, target_host)
        elif mode == "https":
            outer_ctx = ssl.create_default_context()
            outer_ctx.minimum_version = ssl.TLSVersion.TLSv1_2
            outer_tls = wrap_tls(outer_ctx, raw_sock, proxy["host"])
            raw_sock = outer_tls
            _http_connect_handshake(outer_tls, target_host, target_port)
            stream = _MemoryBioTlsStream(outer_tls, inner_ctx, server_hostname=target_host)
        elif mode == "socks4":
            _socks4a_handshake(raw_sock, target_host, target_port)
            stream = wrap_tls(inner_ctx, raw_sock, target_host)
        elif mode == "socks5":
            _socks5_handshake(raw_sock, target_host, target_port)
            stream = wrap_tls(inner_ctx, raw_sock, target_host)
        else:
            raise ValueError(f"Unsupported tunnel proxy mode: {mode}")

        if watchdog is not None:
            watchdog.record(0)
            if watchdog.total_timeout is None:
                (raw_sock if mode == "https" else stream).settimeout(None)

        lines = [
            f"{method.upper()} {path_q} HTTP/1.1",
            f"Host: {_format_host_header(target_host, target_port)}",
            "Accept-Encoding: identity",
            "Connection: close",
        ]
        has_cl = False
        for k, v in req_headers.items():
            if any(ch in k or ch in str(v) for ch in ("\r", "\n")):
                continue
            if k.lower() == "content-length":
                has_cl = True
            lines.append(f"{k}: {v}")
        if body is not None and not has_cl:
            lines.append(f"Content-Length: {len(body)}")
        req_bytes = ("\r\n".join(lines) + "\r\n\r\n").encode("ascii")
        stream.sendall(req_bytes + body if body is not None else req_bytes)
        return _read_http_response(stream, method, max_bytes, watchdog=watchdog)
    finally:
        if stream is not None:
            try:
                stream.close()
            except OSError:
                pass
        else:
            try:
                raw_sock.close()
            except OSError:
                pass


def _resolve_system_proxy(target: str) -> Optional[dict]:
    """Detect system HTTPS/ALL_PROXY if it uses SOCKS/HTTPS proxy schemes urllib cannot handle."""
    proxies = urllib.request.getproxies()
    raw = proxies.get("https") or proxies.get("all") or ""
    if not raw:
        return None
    if urllib.request.proxy_bypass(target):
        return sanitize_proxy("direct")
    try:
        p = urllib.parse.urlsplit(raw)
        port = p.port
        mode = {"socks5h": "socks5", "socks4a": "socks4"}.get(p.scheme, p.scheme)
        if mode not in ("https", "socks4", "socks5"):
            return None
        proxy = sanitize_proxy(mode, p.hostname, port or (443 if mode == "https" else 1080))
    except ValueError:
        return sanitize_proxy("direct")
    if p.username is not None or p.password is not None:
        raise ValueError("Authenticated HTTPS and SOCKS system proxies are not supported.")
    return proxy


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def _open_https_once(
    url: str,
    method: str,
    headers: dict,
    max_bytes: int,
    timeout: float,
    allowed_mirror_host: str,
    proxy: dict,
    allow_custom_origin: bool = False,
    initial_host: str = "",
    hop: int = 0,
    watchdog: Optional[_DownloadWatchdog] = None,
    body: Optional[bytes] = None,
):
    parsed = urllib.parse.urlsplit(url)
    if parsed.scheme.lower() != "https":
        raise ValueError("Refusing non-HTTPS URL.")
    host = (parsed.hostname or "").lower()
    allowed_hosts = set(_GITHUB_ORIGIN_HOSTS)
    if allowed_mirror_host:
        allowed_hosts.add(allowed_mirror_host.lower())
    is_github_origin = host in _GITHUB_ORIGIN_HOSTS
    custom_ok = allow_custom_origin and (
        host in _TRUSTED_FORGE_HOSTS or (bool(initial_host) and host == initial_host.lower()) or hop > 0
    )
    if host not in allowed_hosts and not custom_ok:
        raise ValueError(f"Host not allowlisted: {host}")
    eff_proxy = proxy
    if proxy["mode"] == "system":
        sys_p = _resolve_system_proxy(parsed.netloc)
        if sys_p is not None:
            eff_proxy = sys_p

    use_tunnel = eff_proxy["mode"] in ("http", "https", "socks4", "socks5")
    # Static private/internal check always runs; only resolve DNS locally for non-GitHub mirror hosts without a proxy
    resolve_dns = (not is_github_origin) and (not use_tunnel)
    if _host_is_private_or_internal(host, resolve_dns=resolve_dns):
        raise ValueError(f"Refusing private/internal host: {host}")

    sock_timeout = min(float(timeout), 30.0)
    if watchdog is not None:
        sock_timeout = min(sock_timeout, watchdog.remaining())

    if use_tunnel:
        return _request_via_proxy_tunnel(url, method, headers, max_bytes, sock_timeout, eff_proxy, watchdog=watchdog, body=body)

    req = urllib.request.Request(url, data=body, method=method, headers=headers)
    handlers = [_NoRedirect]
    if watchdog is not None:
        handlers.append(_WatchedHTTPSHandler(watchdog))
    if eff_proxy["mode"] == "direct":
        handlers.append(urllib.request.ProxyHandler({}))
    opener = urllib.request.build_opener(*handlers)
    try:
        resp = opener.open(req, timeout=sock_timeout)
    except urllib.error.HTTPError as e:
        resp = e
    try:
        status = resp.status
        resp_headers = dict(resp.headers.items())
        if method.upper() == "HEAD" or status in (204, 304) or (300 <= status < 400):
            return status, resp_headers, b""
        cl = resp_headers.get("Content-Length") or resp_headers.get("content-length")
        if cl and cl.isdigit() and int(cl) > max_bytes:
            raise ValueError("Response exceeds maximum allowed size.")
        if watchdog is not None and cl and cl.isdigit():
            watchdog.set_length(int(cl))
        body = io.BytesIO()
        while True:
            buf = resp.read1(65536)
            if not buf:
                break
            if body.tell() + len(buf) > max_bytes:
                raise ValueError("Response stream exceeded maximum allowed size.")
            body.write(buf)
            if watchdog is not None:
                watchdog.record(len(buf))
        return status, resp_headers, body.getvalue()
    finally:
        try:
            resp.close()
        except Exception:
            pass


def _http_get_bytes(
    url: str,
    max_bytes: int,
    timeout: Optional[float] = 15.0,
    mirror: str = "",
    etag: str = "",
    proxy: Optional[dict] = None,
    allow_custom_origin: bool = False,
    same_host_only: bool = False,
    transfer: Optional[UpdateTransfer] = None,
):
    """Fetch HTTPS resource with manual redirect validation and strict byte limit."""
    clean_mirror = sanitize_mirror(mirror)
    clean_proxy = sanitize_proxy((proxy or {}).get("mode"), (proxy or {}).get("host"), (proxy or {}).get("port"))
    mirror_host = (urllib.parse.urlsplit(clean_mirror).hostname or "").lower() if clean_mirror else ""
    initial_host = (urllib.parse.urlsplit(url).hostname or "").lower()
    cur_url = rewrite_github_url(url, clean_mirror)
    req_headers = {"User-Agent": "OptiScalerNR-Launcher-Linux"}
    if etag:
        req_headers["If-None-Match"] = etag
    watchdog = _DownloadWatchdog(timeout, transfer)

    for hop in range(MAX_REDIRECTS + 1):
        watchdog.remaining()
        if same_host_only and urllib.parse.urlsplit(cur_url).hostname != initial_host:
            raise ValueError("Refusing cross-host redirect.")
        with watchdog.monitor():
            status, resp_headers, body = _open_https_once(
                cur_url,
                "GET",
                req_headers,
                max_bytes,
                timeout if timeout is not None else 30.0,
                mirror_host,
                clean_proxy,
                allow_custom_origin=allow_custom_origin,
                initial_host=initial_host,
                hop=hop,
                watchdog=watchdog,
            )
        if status in (301, 302, 303, 307, 308):
            loc = resp_headers.get("Location") or resp_headers.get("location") or ""
            if not loc:
                raise ValueError("Redirect missing Location header.")
            cur_url = urllib.parse.urljoin(cur_url, loc)
            req_headers.pop("If-None-Match", None)
            continue
        if status == 304:
            return 304, None, resp_headers
        if status != 200:
            raise ValueError(f"HTTP {status}")
        return 200, body, resp_headers
    raise ValueError("Too many redirects.")


def _extract_launcher_tag_from_location(loc: str) -> Optional[str]:
    if not loc or not isinstance(loc, str):
        return None
    low = loc.lower()
    for repo in ALLOWED_LAUNCHER_REPOS:
        marker = f"/{REPO_OWNER}/{repo}/releases/tag/".lower()
        idx = low.find(marker)
        if idx < 0:
            continue
        tag = loc[idx + len(marker):].split("?", 1)[0].split("#", 1)[0].strip("/")
        return tag if _TAG_RE.match(tag) else None
    return None


def _is_allowed_launcher_latest_redirect(url: str) -> bool:
    low = (url or "").lower()
    return any(
        low == f"https://github.com/{REPO_OWNER}/{repo}/releases/latest".lower()
        for repo in ALLOWED_LAUNCHER_REPOS
    )


def _head_releases_latest_tag(timeout: float = 10.0, mirror: str = "", proxy: Optional[dict] = None) -> Optional[str]:
    """Zero-rate-limit stable release check via ``HEAD /releases/latest`` 302 Location."""
    clean_mirror = sanitize_mirror(mirror)
    clean_proxy = sanitize_proxy((proxy or {}).get("mode"), (proxy or {}).get("host"), (proxy or {}).get("port"))
    mirror_host = (urllib.parse.urlsplit(clean_mirror).hostname or "").lower() if clean_mirror else ""
    cur_origin_url = RELEASES_LATEST_URL
    watchdog = _DownloadWatchdog(timeout)
    with watchdog.monitor():
        for _ in range(3):
            url = rewrite_github_url(cur_origin_url, clean_mirror)
            status, headers, _ = _open_https_once(
                url, "HEAD", {"User-Agent": "OptiScalerNR-Launcher-Linux"}, 0, timeout, mirror_host, clean_proxy,
                watchdog=watchdog,
            )
            if status not in (301, 302, 303, 307, 308):
                return None
            loc = headers.get("Location") or headers.get("location") or ""
            tag = _extract_launcher_tag_from_location(loc)
            if tag:
                return tag
            next_url = urllib.parse.urljoin(cur_origin_url, loc)
            if _is_allowed_launcher_latest_redirect(next_url) and next_url.lower() != cur_origin_url.lower():
                cur_origin_url = next_url
                continue
            return None
    return None


# ---------------------------------------------------------------------------
# PE verification & safe archive extraction helpers
# ---------------------------------------------------------------------------

def is_valid_pe_dll(data: bytes, bits: int = 64, max_bytes: int = MAX_ASI_BYTES) -> bool:
    """Verify ``data`` is a valid Windows DLL (PE32+ AMD64 for bits=64, PE32 x86 for bits=32)."""
    if not isinstance(data, (bytes, bytearray)):
        return False
    n = len(data)
    if n < MIN_ASI_BYTES or n > max_bytes or data[:2] != b"MZ":
        return False
    (e_lfanew,) = struct.unpack_from("<I", data, 0x3C)
    if e_lfanew < 0x40 or e_lfanew + 26 > n:
        return False
    if data[e_lfanew:e_lfanew + 4] != b"PE\x00\x00":
        return False
    machine, _sections, _ts, _sym, _nsym, opt_size, chars = struct.unpack_from("<HHIIIHH", data, e_lfanew + 4)
    if (chars & 0x2000) == 0:  # IMAGE_FILE_DLL
        return False
    if opt_size < 2 or e_lfanew + 24 + 2 > n:
        return False
    (opt_magic,) = struct.unpack_from("<H", data, e_lfanew + 24)
    if bits == 64:
        return machine == 0x8664 and opt_magic == 0x020B
    return machine == 0x014C and opt_magic == 0x010B


def is_valid_asi_pe64(data: bytes) -> bool:
    return is_valid_pe_dll(data, bits=64, max_bytes=MAX_ASI_BYTES)


def _is_valid_pe_file(path: Path, bits: int = 64, max_bytes: int = 64 * 1024 * 1024) -> bool:
    try:
        if path.is_symlink() or not path.is_file():
            return False
        st = path.stat()
        if st.st_size < MIN_ASI_BYTES or st.st_size > max_bytes:
            return False
        return is_valid_pe_dll(path.read_bytes(), bits=bits, max_bytes=max_bytes)
    except OSError:
        return False


def _sha256_file(path: Path) -> str:
    try:
        if path.is_symlink() or not path.is_file():
            return ""
        h = hashlib.sha256()
        with open(path, "rb") as f:
            while True:
                buf = f.read(65536)
                if not buf:
                    break
                h.update(buf)
        return h.hexdigest()
    except OSError:
        return ""


def _atomic_write_bytes(dest: Path, data: bytes, mode: int = 0o644) -> None:
    if dest.is_symlink():
        raise ValueError(f"Refusing to overwrite symlink: {dest}")
    dest.parent.mkdir(parents=True, exist_ok=True)
    fd, tmp = tempfile.mkstemp(prefix=".upd-", dir=str(dest.parent))
    try:
        with os.fdopen(fd, "wb") as f:
            f.write(data)
        os.chmod(tmp, mode)
        os.replace(tmp, dest)
    except BaseException:
        try:
            os.unlink(tmp)
        except OSError:
            pass
        raise


def _parse_iso_date_ts(s: Optional[str]) -> float:
    if not s or not isinstance(s, str):
        return 0.0
    txt = s.strip()
    for fmt in ("%Y-%m-%dT%H:%M:%SZ", "%Y-%m-%d"):
        try:
            dt = datetime.datetime.strptime(txt, fmt).replace(tzinfo=datetime.timezone.utc)
            return dt.timestamp()
        except ValueError:
            continue
    return 0.0


def _parse_iso_date_utc(s: Optional[str]) -> tuple[Optional[datetime.datetime], bool]:
    if not s or not isinstance(s, str):
        return None, False
    txt = s.strip()
    for fmt, has_time in (("%Y-%m-%dT%H:%M:%SZ", True), ("%Y-%m-%dT%H:%M:%S.%fZ", True), ("%Y-%m-%d", False)):
        try:
            dt = datetime.datetime.strptime(txt, fmt).replace(tzinfo=datetime.timezone.utc)
            return dt, has_time
        except ValueError:
            continue
    return None, False


def _extract_iso_date_prefix(s: Optional[str]) -> str:
    if not s or not isinstance(s, str):
        return ""
    txt = s.strip()
    if len(txt) >= 10:
        prefix = txt[:10]
        try:
            datetime.datetime.strptime(prefix, "%Y-%m-%d")
            return prefix
        except ValueError:
            return ""
    return ""


def is_default_optipatcher_rolling_url(url: Optional[str]) -> bool:
    return bool(url and isinstance(url, str) and url.strip().lower() == OPTIPATCHER_ROLLING_URL.lower())


def parse_optipatcher_rolling_release_json(raw_json: str, min_launcher_version: str = "") -> Optional[dict]:
    if not raw_json or not isinstance(raw_json, str):
        return None
    try:
        rel = json.loads(raw_json)
    except ValueError:
        return None
    if not isinstance(rel, dict) or rel.get("draft"):
        return None
    assets = rel.get("assets")
    if not isinstance(assets, list) or not assets:
        return None
    for a in assets:
        if not isinstance(a, dict):
            continue
        if str(a.get("name") or "").strip().lower() != "optipatcher.asi":
            continue
        url = str(a.get("browser_download_url") or "").strip()
        if not _is_allowed_manifest_target_url("optipatcher", url, ""):
            return None
        digest = str(a.get("digest") or "").strip()
        if not digest.lower().startswith("sha256:"):
            return None
        sha = digest[7:].strip().lower()
        if not _SHA256_RE.match(sha):
            return None
        updated = (
            _extract_iso_date_prefix(a.get("updated_at"))
            or _extract_iso_date_prefix(rel.get("updated_at"))
            or _extract_iso_date_prefix(rel.get("published_at"))
        )
        return {
            "version": f"rolling-{updated}" if updated else "rolling",
            "updated": updated,
            "url": url,
            "sha256": sha,
            "minLauncherVersion": str(min_launcher_version or ""),
            "source": OPTIPATCHER_LIVE_SOURCE_TAG,
        }
    return None


def is_optipatcher_static_fallback_stale(
    remote_op: Optional[dict],
    active_path: Optional[Path],
    cached_meta_updated: str = "",
) -> bool:
    if not isinstance(remote_op, dict) or active_path is None:
        return False
    if str(remote_op.get("source") or "").lower() == OPTIPATCHER_LIVE_SOURCE_TAG:
        return False
    remote_dt, remote_has_time = _parse_iso_date_utc(remote_op.get("updated"))
    if remote_dt is None:
        return False
    try:
        if not active_path.is_file() or active_path.is_symlink():
            return False
        local_dt = datetime.datetime.fromtimestamp(active_path.stat().st_mtime, tz=datetime.timezone.utc)
        meta_dt, meta_has_time = _parse_iso_date_utc(cached_meta_updated)
        if meta_dt is not None:
            if remote_has_time:
                cmp_meta = meta_dt if meta_has_time else meta_dt.replace(hour=0, minute=0, second=0, microsecond=0)
                if cmp_meta > local_dt:
                    local_dt = cmp_meta
            else:
                if meta_dt.date() > local_dt.date():
                    local_dt = meta_dt
        return (remote_dt < local_dt) if remote_has_time else (remote_dt.date() < local_dt.date())
    except OSError:
        return False


def _clean_archive_relpath(raw: str) -> Optional[str]:
    if not raw or "\x00" in raw:
        raise ValueError("Archive entry contains NUL byte.")
    norm = raw.replace("\\", "/")
    while norm.startswith("./"):
        norm = norm[2:]
    if norm.startswith("/") or ":" in norm:
        raise ValueError(f"Unsafe archive path: {raw}")
    parts = [p for p in norm.split("/") if p and p != "."]
    if any(p == ".." for p in parts):
        raise ValueError(f"Path traversal in archive: {raw}")
    if not parts:
        return None
    if _FORBIDDEN_RE.match(parts[-1]):
        raise ValueError(f"Forbidden file in archive: {raw}")
    return "/".join(parts)


def _write_exclusive_stream(dest: Path, src_fp, budget: list[int], mode: int = 0o644) -> None:
    dest.parent.mkdir(parents=True, exist_ok=True)
    flags = os.O_WRONLY | os.O_CREAT | os.O_EXCL
    if hasattr(os, "O_NOFOLLOW"):
        flags |= os.O_NOFOLLOW
    fd = os.open(str(dest), flags, mode)
    try:
        with os.fdopen(fd, "wb") as out:
            while True:
                buf = src_fp.read(65536)
                if not buf:
                    break
                budget[0] -= len(buf)
                if budget[0] < 0:
                    raise ValueError("Archive expanded size exceeded safety limit.")
                out.write(buf)
        os.chmod(dest, mode)
    except BaseException:
        try:
            dest.unlink()
        except OSError:
            pass
        raise


def safe_extract_tar_gz(
    data: bytes,
    dest_dir: Path,
    *,
    allow_re: Optional[re.Pattern] = None,
    strip_single_root: bool = False,
    max_bytes: int = MAX_COMPONENT_EXTRACTED_BYTES,
    max_entries: int = MAX_COMPONENT_ENTRIES,
) -> list[str]:
    """Safely extract a ``.tar.gz`` byte payload into ``dest_dir`` with streaming byte caps."""
    dest_dir.mkdir(parents=True, exist_ok=True)
    budget = [max_bytes]
    written: list[str] = []
    with tarfile.open(fileobj=io.BytesIO(data), mode="r:gz") as tf:
        members = tf.getmembers()
        if len(members) > max_entries:
            raise ValueError("Archive contains too many entries.")
        # Determine optional single top-level directory to strip
        prefix = ""
        if strip_single_root:
            roots = set()
            for m in members:
                if m.issym() or m.islnk() or m.isdev() or m.isfifo():
                    raise ValueError(f"Refusing special tar entry: {m.name}")
                rel = _clean_archive_relpath(m.name)
                if rel:
                    roots.add(rel.split("/", 1)[0])
            if len(roots) == 1:
                only = next(iter(roots))
                # Only strip if all non-root files are under only/
                if all((_clean_archive_relpath(m.name) or "").startswith(only + "/") or _clean_archive_relpath(m.name) == only for m in members):
                    prefix = only + "/"

        for m in members:
            if m.issym() or m.islnk() or m.isdev() or m.isfifo():
                raise ValueError(f"Refusing symlink/special entry in tar archive: {m.name}")
            rel = _clean_archive_relpath(m.name)
            if not rel:
                continue
            if prefix and rel == prefix[:-1]:
                continue
            if prefix and rel.startswith(prefix):
                rel = rel[len(prefix):]
            if not rel:
                continue
            if m.isdir():
                continue
            if not m.isfile():
                raise ValueError(f"Unsupported tar entry type: {m.name}")
            if allow_re is not None and not allow_re.match(rel):
                raise ValueError(f"Archive entry not in allowlist: {rel}")
            fp = tf.extractfile(m)
            if fp is None:
                continue
            mode = 0o755 if (rel.endswith(".sh") or (m.mode & 0o111) != 0 and rel.startswith("int4/")) else 0o644
            _write_exclusive_stream(dest_dir / rel, fp, budget, mode=mode)
            written.append(rel)
    return written


def safe_extract_zip(
    data: bytes,
    dest_dir: Path,
    *,
    skip_prefixes: tuple[str, ...] = (),
    strip_single_root: bool = False,
    max_bytes: int = MAX_COMPONENT_EXTRACTED_BYTES,
    max_entries: int = MAX_COMPONENT_ENTRIES,
) -> list[str]:
    """Safely extract a ``.zip`` byte payload into ``dest_dir`` with streaming byte caps."""
    dest_dir.mkdir(parents=True, exist_ok=True)
    budget = [max_bytes]
    written: list[str] = []
    with zipfile.ZipFile(io.BytesIO(data), "r") as zf:
        infos = zf.infolist()
        if len(infos) > max_entries:
            raise ValueError("Zip archive contains too many entries.")
        prefix = ""
        if strip_single_root:
            roots = set()
            for info in infos:
                rel = _clean_archive_relpath(info.filename)
                if rel:
                    roots.add(rel.split("/", 1)[0])
            if len(roots) == 1:
                only = next(iter(roots))
                if any((_clean_archive_relpath(i.filename) or "").startswith(only + "/") for i in infos):
                    prefix = only + "/"

        for info in infos:
            # Reject Unix symlinks in zip external_attr
            unix_mode = (info.external_attr >> 16) & 0o170000
            if unix_mode == 0o120000:
                raise ValueError(f"Refusing symlink in zip archive: {info.filename}")
            if info.is_dir():
                continue
            rel = _clean_archive_relpath(info.filename)
            if not rel:
                continue
            if prefix and rel.startswith(prefix):
                rel = rel[len(prefix):]
            if not rel:
                continue
            low = rel.lower()
            if any(low == sp.lower() or low.startswith(sp.lower() + "/") for sp in skip_prefixes):
                continue
            with zf.open(info, "r") as fp:
                _write_exclusive_stream(dest_dir / rel, fp, budget, mode=0o644)
            written.append(rel)
    return written


def _find_7z_cli() -> Optional[str]:
    for name in ("7z", "7zz", "7za"):
        found = shutil.which(name)
        if found:
            return found
    return None


def safe_extract_7z(
    data: bytes,
    dest_dir: Path,
    *,
    strip_single_root: bool = True,
    max_bytes: int = MAX_COMPONENT_EXTRACTED_BYTES,
    max_entries: int = MAX_COMPONENT_ENTRIES,
) -> list[str]:
    """Safely extract a ``.7z`` byte payload into ``dest_dir`` via 7z CLI with symlink and size guards."""
    sevenz = _find_7z_cli()
    if not sevenz:
        raise ValueError("No 7z CLI available on this system.")
    tmp_root = Path(tempfile.mkdtemp(prefix="redotter-7z-"))
    try:
        arc_path = tmp_root / "archive.7z"
        ext_dir = tmp_root / "extract"
        ext_dir.mkdir(parents=True, exist_ok=True)
        arc_path.write_bytes(data)
        res = subprocess.run(
            [sevenz, "x", "-y", "-bd", f"-o{ext_dir}", "--", str(arc_path)],
            capture_output=True,
            text=True,
            timeout=120,
        )
        if res.returncode != 0:
            detail = (res.stderr or res.stdout or "").strip()
            raise ValueError(f"7z extraction failed (exit {res.returncode}){': ' + detail if detail else '.'}")

        entries = 0
        total_bytes = 0
        files: list[str] = []
        for root_str, dirnames, filenames in os.walk(ext_dir, followlinks=False):
            root_p = Path(root_str)
            for d in dirnames:
                dp = root_p / d
                if dp.is_symlink():
                    raise ValueError(f"Refusing symlink directory in 7z archive: {d}")
                entries += 1
                if entries > max_entries:
                    raise ValueError("7z archive contains too many entries.")
            for fn in filenames:
                fp = root_p / fn
                if fp.is_symlink():
                    raise ValueError(f"Refusing symlink in 7z archive: {fn}")
                entries += 1
                if entries > max_entries:
                    raise ValueError("7z archive contains too many entries.")
                rel_raw = fp.relative_to(ext_dir).as_posix()
                rel = _clean_archive_relpath(rel_raw)
                if not rel:
                    continue
                total_bytes += fp.stat().st_size
                if total_bytes > max_bytes:
                    raise ValueError("7z archive expanded size exceeded safety limit.")
                files.append(rel)

        prefix = ""
        if strip_single_root and files:
            roots = {r.split("/", 1)[0] for r in files}
            if len(roots) == 1:
                only = next(iter(roots))
                if all(r.startswith(only + "/") for r in files) and only.lower() not in (
                    "optiscaler", "otterrr", "openrr-amd", "opensr-amd", "dlssnr-amd"
                ):
                    prefix = only + "/"

        dest_dir.mkdir(parents=True, exist_ok=True)
        dest_root = dest_dir.resolve()
        written: list[str] = []
        for rel in files:
            dst_rel = rel[len(prefix):] if prefix and rel.startswith(prefix) else rel
            if not dst_rel:
                continue
            out_path = (dest_root / dst_rel).resolve()
            try:
                out_path.relative_to(dest_root)
            except ValueError:
                raise ValueError(f"Escaped destination path: {dst_rel}")
            if out_path.exists():
                raise ValueError(f"Duplicate entry in 7z archive: {dst_rel}")
            out_path.parent.mkdir(parents=True, exist_ok=True)
            shutil.move(str(ext_dir / rel), str(out_path))
            os.chmod(out_path, 0o644)
            written.append(dst_rel)
        return written
    finally:
        shutil.rmtree(tmp_root, ignore_errors=True)


# ---------------------------------------------------------------------------
# UpdateManager
# ---------------------------------------------------------------------------

class UpdateManager:
    """Manages cached launcher update status, component hot-updates & self-update."""

    def __init__(self, cache_dir: Path, pkg):
        self.cache_dir = Path(cache_dir)
        self.pkg = pkg
        self._lock = threading.RLock()
        self._state_path = self.cache_dir / "updates-state.json"
        self._optipatcher_path = self.cache_dir / "OptiPatcher.asi"
        self._optipatcher_meta = self.cache_dir / "OptiPatcher.meta.json"
        self._presets_overlay_path = self.cache_dir / "presets-overlay.json"
        self._openrr_root = self.cache_dir / "updates" / "openrr"
        self._opensr_root = self.cache_dir / "updates" / "opensr"
        self._camera_filters_root = self.cache_dir / "updates" / "camera-filters"
        self._dlssnr_root = self.cache_dir / "updates" / "dlssnr"
        self._rtx_mc_root = self.cache_dir / "updates" / "rtx-remix-mc"
        self._manifest_url = ""
        self._dlssnr_source = ""
        self._camera_filters_source = ""
        self._dlssnr_source_error = ""
        self._camera_filters_source_error = ""
        self._state = self._load_state()
        try:
            self.sweep_stale_updates()
        except Exception:
            pass

    def set_sources(self, manifest_url: str = "", component_sources: Optional[dict] = None) -> None:
        next_manifest = sanitize_manifest_url(manifest_url or "")
        comp = component_sources if isinstance(component_sources, dict) else {}
        next_dnr = sanitize_component_source("dlssnr", comp.get("dlssnr") or "")
        next_cf = sanitize_component_source("cameraFilters", comp.get("cameraFilters") or "")
        with self._lock:
            prev_manifest = str(self._state.get("sourceManifestUrl") or "")
            prev_dnr = str(self._state.get("sourceDlssnr") or "")
            prev_cf = str(self._state.get("sourceCameraFilters") or "")
            manifest_changed = next_manifest.lower() != prev_manifest.lower()
            dnr_changed = next_dnr.lower() != prev_dnr.lower()
            cf_changed = next_cf.lower() != prev_cf.lower()
            self._manifest_url = next_manifest
            self._dlssnr_source = next_dnr
            self._camera_filters_source = next_cf
            if manifest_changed:
                self._state["manifest"] = None
                self._state["fallbackStableTag"] = ""
                self._state["optiPatcherEtag"] = ""
                self._state["optiPatcherLive"] = None
                self._dlssnr_source_error = ""
                self._camera_filters_source_error = ""
            if dnr_changed:
                self._dlssnr_source_error = ""
            if cf_changed:
                self._camera_filters_source_error = ""
            if manifest_changed or dnr_changed or cf_changed:
                self._state["manifestEtag"] = ""
                self._state["checkedAt"] = 0
                self._state["sourceManifestUrl"] = next_manifest
                self._state["sourceDlssnr"] = next_dnr
                self._state["sourceCameraFilters"] = next_cf
                try:
                    self._save_state()
                except OSError:
                    pass

    def _load_state(self) -> dict:
        try:
            raw = json.loads(self._state_path.read_text(encoding="utf-8"))
            if isinstance(raw, dict) and raw.get("directMetadata") is True:
                return raw
        except (OSError, ValueError):
            pass
        return {}

    def _save_state(self) -> None:
        self._state["directMetadata"] = True
        payload = (json.dumps(self._state, ensure_ascii=False, indent=2, sort_keys=True) + "\n").encode("utf-8")
        _atomic_write_bytes(self._state_path, payload)

    def _bundled_optipatcher_path(self) -> Optional[Path]:
        if self.pkg and self.pkg.root and self.pkg.bits == 64:
            p = self.pkg.root / "optiscaler" / "asi" / "OptiPatcher.asi"
            if p.is_file() and not p.is_symlink():
                return p
        return None

    def _read_active_pointer(self, comp_root: Path) -> Optional[dict]:
        ptr = comp_root / "active.json"
        if not ptr.is_file() or ptr.is_symlink():
            return None
        try:
            doc = json.loads(ptr.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            return None
        if not isinstance(doc, dict):
            return None
        dname = str(doc.get("dir") or "")
        sha = str(doc.get("sha256") or "").lower()
        ver = str(doc.get("version") or "").strip()
        if not _SHA12_RE.match(dname) or not _SHA256_RE.match(sha) or not ver:
            return None
        target_dir = comp_root / dname
        if not target_dir.is_dir() or target_dir.is_symlink():
            return None
        doc["path"] = target_dir
        return doc

    @staticmethod
    def _find_openrr_stage_layout(root: Path) -> Optional[tuple[Path, Path, Optional[Path], int]]:
        v2_asi = root / "OptiScaler" / "plugins" / "OtterRR.asi"
        if not v2_asi.is_file():
            v2_asi = root / "OtterRR.asi"
        v2_assets = root / "OtterRR"
        if _is_valid_pe_file(v2_asi, bits=64) and v2_assets.is_dir():
            v2_ini = root / "OtterRR.ini"
            if not v2_ini.is_file():
                v2_ini = root / "OptiScaler" / "OtterRR.ini"
            return v2_asi, v2_assets, (v2_ini if v2_ini.is_file() else None), 2
        v1_asi = root / "OptiScaler" / "plugins" / "openrr-amd.asi"
        if not v1_asi.is_file():
            v1_asi = root / "openrr-amd.asi"
        v1_assets = root / "openrr-amd"
        if _is_valid_pe_file(v1_asi, bits=64) and v1_assets.is_dir():
            v1_ini = root / "openrr-amd.ini"
            if not v1_ini.is_file():
                v1_ini = root / "OptiScaler" / "openrr-amd.ini"
            return v1_asi, v1_assets, (v1_ini if v1_ini.is_file() else None), 1
        return None

    def active_openrr_override(self) -> Optional[dict]:
        """Return active hot-updated OtterRR / OpenRR pointer ``{path, version, sha256, ...}`` if valid & newer than bundled."""
        if not (self.pkg and self.pkg.bits == 64 and self.pkg.has_openrr):
            return None
        ptr = self._read_active_pointer(self._openrr_root)
        if not ptr:
            return None
        bundled_ver = self.pkg.openrr_version or ""
        if bundled_ver:
            cmp_val = compare_component_versions(ptr["version"], bundled_ver)
            if cmp_val is not None and cmp_val <= 0:
                return None
        root = ptr["path"]
        found = self._find_openrr_stage_layout(root)
        if not found:
            return None
        asi, assets_dir, ini, layout_schema = found
        ptr["asiPath"] = asi
        ptr["assetsDir"] = assets_dir
        ptr["iniPath"] = ini
        ptr["layoutSchema"] = layout_schema
        return ptr

    @staticmethod
    def _find_opensr_stage_layout(root: Path) -> Optional[tuple[Path, Path]]:
        asi = root / "OptiScaler/plugins/opensr-amd.asi"
        if not asi.is_file():
            asi = root / "opensr-amd.asi"
        assets = root / "opensr-amd"
        if _is_valid_pe_file(asi, bits=64) and (assets / "shaders").is_dir():
            return asi, assets
        return None

    def active_opensr_override(self) -> Optional[dict]:
        if not (self.pkg and self.pkg.has_opensr):
            return None
        ptr = self._read_active_pointer(self._opensr_root)
        if not ptr or _superseded_by_bundled(ptr, self.pkg.opensr_version):
            return None
        found = self._find_opensr_stage_layout(ptr["path"])
        if not found:
            return None
        ptr["asiPath"], ptr["assetsDir"] = found
        return ptr

    @staticmethod
    def _dir_has_regular_file(directory: Path) -> bool:
        if not directory.is_dir() or directory.is_symlink():
            return False
        stack = [directory]
        while stack:
            cur = stack.pop()
            try:
                entries = list(os.scandir(cur))
            except OSError:
                continue
            for item in entries:
                if item.is_symlink():
                    continue
                if item.is_dir(follow_symlinks=False):
                    stack.append(Path(item.path))
                elif item.is_file(follow_symlinks=False) and item.name.lower() != "compat.json":
                    return True
        return False

    @classmethod
    def _find_camera_filters_stage_layout(cls, root: Path) -> Optional[tuple[Path, Optional[Path]]]:
        asi = root / "OptiScaler" / "plugins" / "CameraFilters.asi"
        if not asi.is_file():
            asi = root / "plugins" / "CameraFilters.asi"
        if not asi.is_file():
            asi = root / "CameraFilters.asi"
        if not _is_valid_pe_file(asi, bits=64):
            return None
        data_dir: Optional[Path] = None
        for cand in (
            asi.parent / "CameraFilters",
            root / "OptiScaler" / "plugins" / "CameraFilters",
            root / "plugins" / "CameraFilters",
            root / "CameraFilters",
        ):
            if cls._dir_has_regular_file(cand):
                data_dir = cand
                break
        return asi, data_dir

    def active_camera_filters_override(self) -> Optional[dict]:
        """Return active hot-updated CameraFilters pointer ``{path, version, sha256, asiPath, dataDir, layoutSchema, ...}`` if valid & newer than bundled."""
        if not (self.pkg and self.pkg.bits == 64 and self.pkg.has_camera_filters):
            return None
        ptr = self._read_active_pointer(self._camera_filters_root)
        if not ptr:
            return None
        bundled_ver = self.pkg.camera_filters_version or ""
        if _superseded_by_bundled(ptr, bundled_ver):
            return None
        root = ptr["path"]
        found = self._find_camera_filters_stage_layout(root)
        if not found:
            return None
        asi, data_dir = found
        try:
            compat_schema = self._verify_archive_compat(root, "cameraFilters")
        except ValueError:
            return None
        stored_schema = ptr.get("layoutSchema")
        if isinstance(stored_schema, int) and stored_schema > compat_schema:
            compat_schema = stored_schema
        if compat_schema >= 2 and data_dir is None:
            return None
        ptr["asiPath"] = asi
        ptr["dataDir"] = data_dir
        ptr["layoutSchema"] = compat_schema
        return ptr

    def active_rtx_mc_override(self) -> Optional[dict]:
        """Return active hot-updated RTX Remix Minecraft patch pointer if valid & newer than bundled."""
        if not (self.pkg and self.pkg.bits == 64 and self.pkg.has_rtx_remix_mc):
            return None
        ptr = self._read_active_pointer(self._rtx_mc_root)
        if not ptr:
            return None
        bundled_ver = self.pkg.rtx_remix_mc_version or ""
        if bundled_ver:
            cmp_val = compare_component_versions(ptr["version"], bundled_ver)
            if cmp_val is not None and cmp_val <= 0:
                return None
        root = ptr["path"]
        dll = root / "remixbridge.dll"
        if not dll.is_file():
            dll = root / "rtx-remix-mc" / "remixbridge.dll"
        if not _is_valid_pe_file(dll, bits=64):
            return None
        ptr["dllPath"] = dll
        return ptr

    def active_dlssnr_override(self) -> Optional[dict]:
        """Return active hot-updated DLSSNR-AMD pointer if valid, arch-matched, and newer than bundled."""
        if not (self.pkg and self.pkg.ok):
            return None
        ptr = self._read_active_pointer(self._dlssnr_root)
        if not ptr:
            return None
        if str(ptr.get("arch") or "") != self.pkg.arch:
            return None
        bundled_ver = self.pkg.upstream_version or ""
        if _superseded_by_bundled(ptr, bundled_ver):
            return None
        root = ptr["path"]
        if not (root / "install.sh").is_file() or not (root / "dlssnr-amd").is_dir():
            return None
        if self.pkg.bits == 64:
            if not _is_valid_pe_file(root / "reshade" / "dlssnr_amd.addon64", bits=64):
                return None
            if not _is_valid_pe_file(root / "optiscaler" / "asi" / "dlssnr-amd.asi", bits=64):
                return None
        else:
            if not _is_valid_pe_file(root / "reshade" / "dlssnr_amd.addon32", bits=32):
                return None
        return ptr

    def active_optipatcher_path(self) -> Optional[Path]:
        """Return cached hot-updated ``OptiPatcher.asi`` only if valid PE64+DLL and not older than bundled."""
        bundled = self._bundled_optipatcher_path()
        cand = self._optipatcher_path
        if not cand.is_file() or cand.is_symlink():
            return None
        try:
            data = cand.read_bytes()
        except OSError:
            return None
        if not is_valid_asi_pe64(data):
            return None
        if bundled is not None:
            try:
                bundled_mtime = bundled.stat().st_mtime
                meta = {}
                if self._optipatcher_meta.is_file() and not self._optipatcher_meta.is_symlink():
                    meta = json.loads(self._optipatcher_meta.read_text(encoding="utf-8"))
                cached_ts = max(
                    _parse_iso_date_ts(meta.get("updated")),
                    float(meta.get("downloadedAt") or 0.0),
                    cand.stat().st_mtime,
                )
                if cached_ts + 60 < bundled_mtime:
                    return None
            except (OSError, ValueError):
                pass
        return cand

    def active_presets_overlay_path(self) -> Optional[Path]:
        """Return cached ``presets-overlay.json`` path only if valid and ``revision >= BASE_REVISION``."""
        p = self._presets_overlay_path
        if not p.is_file() or p.is_symlink():
            return None
        try:
            raw = p.read_bytes()
            if len(raw) > MAX_JSON_BYTES:
                return None
            doc = json.loads(raw.decode("utf-8"))
            if presets_mod.validate_overlay(doc) is not None:
                return p
        except (OSError, ValueError):
            return None
        return None

    def _validate_manifest(self, doc: dict, manifest_source_url: str = "") -> dict:
        if not isinstance(doc, dict) or doc.get("schema") != 1:
            raise ValueError("Unsupported update manifest schema.")
        is_custom = bool(manifest_source_url)
        out = {
            "schema": 1,
            "generated": str(doc.get("generated") or ""),
            "launcher": {},
        }
        for key in ("openrr", "opensr", "cameraFilters"):
            if key in doc:
                out[key] = None
        launcher = doc.get("launcher")
        if isinstance(launcher, dict):
            for ch in ("stable", "prerelease"):
                item = launcher.get(ch)
                if isinstance(item, dict) and parse_version(item.get("version")):
                    tag = str(item.get("tag") or ("v" + str(item["version"]).lstrip("v")))
                    raw_url = str(item.get("url") or "")
                    resolved_url = canonical_release_url(tag)
                    if is_custom and _is_allowed_manifest_target_url("launcher", raw_url, manifest_source_url):
                        resolved_url = raw_url.strip()
                    elif not is_custom and _is_allowed_launcher_tag_url(raw_url, tag):
                        resolved_url = raw_url.strip()
                    entry = {
                        "version": str(item["version"]).lstrip("v"),
                        "tag": tag,
                        "url": resolved_url,
                        "summaryZh": str(item.get("summaryZh") or "")[:240],
                        "summaryEn": str(item.get("summaryEn") or "")[:240],
                    }
                    if not is_custom:
                        lu_url = str(item.get("linuxUpdateUrl") or "")
                        lu_sha = str(item.get("linuxUpdateSha256") or "").lower()
                        if _is_allowed_manifest_target_url("launcherArchive", lu_url) and _SHA256_RE.match(lu_sha):
                            entry["linuxUpdateUrl"] = lu_url
                            entry["linuxUpdateSha256"] = lu_sha
                    out["launcher"][ch] = entry

        for key in ("optipatcher", "presetsOverlay"):
            item = doc.get(key)
            if not isinstance(item, dict):
                continue
            url = str(item.get("url") or "")
            sha = str(item.get("sha256") or "").lower()
            if not _is_allowed_manifest_target_url(key, url, manifest_source_url) or not _SHA256_RE.match(sha):
                continue
            entry = {
                "url": url,
                "sha256": sha,
                "updated": str(item.get("updated") or ""),
                "minLauncherVersion": str(item.get("minLauncherVersion") or ""),
            }
            if key == "optipatcher":
                entry["version"] = str(item.get("version") or "")
            else:
                entry["revision"] = int(item.get("revision") or 0)
                entry["extraCount"] = int(item.get("extraCount") or 0)
            out[key] = entry

        # OpenRR-ASI component
        orr = doc.get("openrr")
        if isinstance(orr, dict):
            ver = str(orr.get("version") or "").strip()
            url = str(orr.get("url") or "")
            sha = str(orr.get("sha256") or "").lower()
            try:
                ls = int(orr.get("layoutSchema", 1))
            except (TypeError, ValueError):
                ls = 0
            if ver and _is_allowed_manifest_target_url("openrr", url, manifest_source_url) and _SHA256_RE.match(sha):
                out["openrr"] = {
                    "version": ver,
                    "layoutSchema": ls,
                    "updated": str(orr.get("updated") or ""),
                    "url": url,
                    "sha256": sha,
                    "minLauncherVersion": str(orr.get("minLauncherVersion") or ""),
                }

        # OpenSR component
        osr = doc.get("opensr")
        if isinstance(osr, dict):
            ver = str(osr.get("version") or "").strip()
            url = str(osr.get("url") or "")
            sha = str(osr.get("sha256") or "").lower()
            try:
                ls = int(osr.get("layoutSchema", 1))
            except (TypeError, ValueError):
                ls = 0
            if ver and _is_allowed_manifest_target_url("opensr", url, manifest_source_url) and _SHA256_RE.match(sha):
                out["opensr"] = {
                    "version": ver,
                    "layoutSchema": ls,
                    "updated": str(osr.get("updated") or ""),
                    "url": url,
                    "sha256": sha,
                    "minLauncherVersion": str(osr.get("minLauncherVersion") or ""),
                }

        # CameraFilters component
        cf = doc.get("cameraFilters")
        if isinstance(cf, dict):
            ver = str(cf.get("version") or "").strip()
            url = str(cf.get("url") or "")
            sha = str(cf.get("sha256") or "").lower()
            try:
                ls = int(cf.get("layoutSchema", 1))
            except (TypeError, ValueError):
                ls = 0
            if ver and _is_allowed_manifest_target_url("cameraFilters", url, manifest_source_url) and _SHA256_RE.match(sha):
                entry = {
                    "version": ver,
                    "layoutSchema": ls,
                    "updated": str(cf.get("updated") or ""),
                    "url": url,
                    "sha256": sha,
                    "minLauncherVersion": str(cf.get("minLauncherVersion") or ""),
                }
                url7z = str(cf.get("url7z") or "")
                sha7z = str(cf.get("sha256_7z") or "").lower()
                if url7z and sha7z and _is_allowed_manifest_target_url("cameraFilters", url7z, manifest_source_url) and _SHA256_RE.match(sha7z):
                    entry["url7z"] = url7z
                    entry["sha256_7z"] = sha7z
                out["cameraFilters"] = entry

        # RTX Remix Minecraft AMD Patch component
        rtx = doc.get("rtxRemixMc")
        if isinstance(rtx, dict):
            ver = str(rtx.get("version") or "").strip()
            url = str(rtx.get("url") or "")
            sha = str(rtx.get("sha256") or "").lower()
            try:
                ls = int(rtx.get("layoutSchema", 1))
            except (TypeError, ValueError):
                ls = 0
            if ver and _is_allowed_manifest_target_url("rtxRemixMc", url, manifest_source_url) and _SHA256_RE.match(sha):
                out["rtxRemixMc"] = {
                    "version": ver,
                    "layoutSchema": ls,
                    "updated": str(rtx.get("updated") or ""),
                    "url": url,
                    "sha256": sha,
                    "minLauncherVersion": str(rtx.get("minLauncherVersion") or ""),
                }

        # Community presets (Style Workshop) manifest block
        cp = doc.get("communityPresets")
        if isinstance(cp, dict) and cp.get("schema") == 1:
            idx_urls = [str(u).strip() for u in (cp.get("indexUrls") or ()) if isinstance(u, str) and u.strip().startswith("https://")]
            out["communityPresets"] = {
                "schema": 1,
                "enabled": bool(cp.get("enabled", False)),
                "indexUrls": idx_urls,
                "tagsUrl": str(cp.get("tagsUrl") or "").strip(),
                "aliasesUrl": str(cp.get("aliasesUrl") or "").strip(),
                "relayEndpoint": str(cp.get("relayEndpoint") or "").strip(),
                "minLauncherVersion": str(cp.get("minLauncherVersion") or "").strip(),
            }

        # DLSSNR-AMD (mochizuki) component
        dnr = doc.get("dlssnr")
        if isinstance(dnr, dict):
            ver = str(dnr.get("version") or "").strip()
            u64 = str(dnr.get("linux64Url") or "")
            s64 = str(dnr.get("linux64Sha256") or "").lower()
            u32 = str(dnr.get("linux32Url") or "")
            s32 = str(dnr.get("linux32Sha256") or "").lower()
            try:
                ls = int(dnr.get("layoutSchema", 1))
            except (TypeError, ValueError):
                ls = 0
            entry = {
                "version": ver,
                "layoutSchema": ls,
                "updated": str(dnr.get("updated") or ""),
                "minLauncherVersion": str(dnr.get("minLauncherVersion") or ""),
            }
            has_any = False
            if ver and _is_allowed_manifest_target_url("dlssnr", u64, manifest_source_url) and _SHA256_RE.match(s64):
                entry["linux64Url"] = u64
                entry["linux64Sha256"] = s64
                has_any = True
            if ver and _is_allowed_manifest_target_url("dlssnr", u32, manifest_source_url) and _SHA256_RE.match(s32):
                entry["linux32Url"] = u32
                entry["linux32Sha256"] = s32
                has_any = True
            if has_any:
                out["dlssnr"] = entry
        return out

    def _min_version_ok(self, min_ver: str) -> bool:
        if not min_ver:
            return True
        cur = self.pkg.version if self.pkg else ""
        cmp_val = compare_versions(cur, min_ver)
        return cmp_val is not None and cmp_val >= 0

    def _pkg_dir_writable(self) -> bool:
        if not (self.pkg and self.pkg.root and self.pkg.root.is_dir()):
            return False
        probe = self.pkg.root / f".upd-probe-{os.getpid()}-{secrets.token_hex(4)}"
        try:
            with open(probe, "wb") as f:
                f.write(b"ok")
            probe.unlink()
            return True
        except OSError:
            try:
                probe.unlink()
            except OSError:
                pass
            return False

    def _resolve_launcher_candidate(self, manifest: dict, fallback_stable_tag: Optional[str], include_prerelease: bool) -> dict:
        cur = (self.pkg.version if self.pkg else "") or ""
        launcher = (manifest or {}).get("launcher") or {}
        stable = dict(launcher["stable"]) if "stable" in launcher else None
        pre = dict(launcher["prerelease"]) if "prerelease" in launcher else None
        if fallback_stable_tag:
            fb_ver = fallback_stable_tag.lstrip("vV")
            if stable is None or (compare_versions(fb_ver, stable["version"]) or 0) > 0:
                # A pre-release promoted to a full release on GitHub is still listed under
                # launcher.prerelease in the manifest; that entry carries the update archive.
                if pre is not None and compare_versions(pre["version"], fb_ver) == 0:
                    stable = pre
                else:
                    stable = {
                        "version": fb_ver,
                        "tag": fallback_stable_tag if fallback_stable_tag.startswith("v") else "v" + fb_ver,
                        "url": canonical_release_url(fallback_stable_tag),
                        "summaryZh": "",
                        "summaryEn": "",
                    }
        best = stable
        if include_prerelease and pre is not None:
            cmp_pre = 1 if best is None else (compare_versions(pre["version"], best["version"]) or 0)
            if cmp_pre > 0:
                best = pre
        if best is None:
            return {"available": False, "latest": None, "canSelfUpdate": False}
        cmp_val = compare_versions(best["version"], cur)
        avail = bool(cmp_val is not None and cmp_val > 0)
        can_self = bool(
            avail
            and not self._manifest_url
            and best.get("linuxUpdateUrl")
            and best.get("linuxUpdateSha256")
            and self.pkg
            and self.pkg.ok
            and (self.pkg.root / "launcher").is_dir()
        )
        return {
            "available": avail,
            "latest": best["version"],
            "tag": best["tag"],
            "url": best.get("url") or canonical_release_url(best["tag"]),
            "isPrerelease": is_prerelease(best["version"]),
            "summaryZh": best.get("summaryZh") or "",
            "summaryEn": best.get("summaryEn") or "",
            "canSelfUpdate": can_self,
        }

    def status(self, include_prerelease: bool = False) -> dict:
        """Instant non-blocking snapshot of launcher & hot-update status."""
        with self._lock:
            manifest = self._state.get("manifest") or {}
            fb_tag = self._state.get("fallbackStableTag")
            launcher_info = self._resolve_launcher_candidate(manifest, fb_tag, include_prerelease)

            # DLSSNR-AMD (mochizuki)
            dnr_supported = bool(self.pkg and self.pkg.ok)
            dnr_bundled = (self.pkg.upstream_version if self.pkg else "") or "0.1.0m9"
            dnr_ov = self.active_dlssnr_override()
            dnr_active_ver = dnr_ov["version"] if dnr_ov else dnr_bundled
            dnr_cfg_src = self._dlssnr_source or ""
            dnr_active_src = str((dnr_ov or {}).get("source") or "")
            dnr_src_err = (self._dlssnr_source_error or "") if dnr_cfg_src else ""
            remote_dnr = manifest.get("dlssnr") if isinstance(manifest, dict) else None
            if remote_dnr and str(remote_dnr.get("source") or "").lower() != dnr_cfg_src.lower():
                remote_dnr = None
            dnr_arch_ok = bool(
                remote_dnr
                and (
                    (self.pkg and self.pkg.bits == 64 and remote_dnr.get("linux64Url"))
                    or (self.pkg and self.pkg.bits == 32 and remote_dnr.get("linux32Url"))
                )
            )
            dnr_compat = False if dnr_src_err else (
                self._min_version_ok((remote_dnr or {}).get("minLauncherVersion") or "")
                and self.is_layout_schema_supported("dlssnr", (remote_dnr or {}).get("layoutSchema", 1))
            )
            dnr_cmp = compare_component_versions(
                (remote_dnr or {}).get("version") or "", dnr_active_ver
            ) if remote_dnr else None
            dnr_src_changed = bool(remote_dnr) and (dnr_cfg_src.lower() != dnr_active_src.lower())
            dnr_avail = bool(
                dnr_supported
                and dnr_arch_ok
                and dnr_compat
                and not dnr_src_err
                and (dnr_src_changed or (dnr_cmp is not None and dnr_cmp > 0))
            )

            # OpenRR-ASI (64-bit only)
            orr_supported = bool(self.pkg and self.pkg.bits == 64 and self.pkg.has_openrr)
            orr_bundled = (self.pkg.openrr_version if self.pkg else "") or ""
            orr_ov = self.active_openrr_override()
            orr_active_ver = orr_ov["version"] if orr_ov else orr_bundled
            remote_orr = manifest.get("openrr") if isinstance(manifest, dict) else None
            orr_compat = self._min_version_ok((remote_orr or {}).get("minLauncherVersion") or "") and self.is_layout_schema_supported("openrr", (remote_orr or {}).get("layoutSchema", 1))
            orr_cmp = compare_component_versions(
                (remote_orr or {}).get("version") or "", orr_active_ver
            ) if (remote_orr and orr_active_ver) else None
            orr_avail = bool(orr_supported and remote_orr and orr_compat and orr_cmp is not None and orr_cmp > 0)

            # OpenSR (64-bit only)
            osr_supported = bool(self.pkg and self.pkg.bits == 64 and self.pkg.has_opensr)
            osr_bundled = (self.pkg.opensr_version if self.pkg else "") or ""
            osr_ov = self.active_opensr_override()
            osr_active_ver = osr_ov["version"] if osr_ov else osr_bundled
            remote_osr = manifest.get("opensr") if isinstance(manifest, dict) else None
            osr_compat = self._min_version_ok((remote_osr or {}).get("minLauncherVersion") or "") and self.is_layout_schema_supported("opensr", (remote_osr or {}).get("layoutSchema", 1))
            osr_cmp = compare_component_versions(
                (remote_osr or {}).get("version") or "", osr_active_ver
            ) if (remote_osr and osr_active_ver) else None
            osr_avail = bool(osr_supported and remote_osr and osr_compat and osr_cmp is not None and osr_cmp > 0)

            # CameraFilters (64-bit only)
            cf_supported = bool(self.pkg and self.pkg.bits == 64 and self.pkg.has_camera_filters)
            cf_bundled = (self.pkg.camera_filters_version if self.pkg else "") or ""
            cf_ov = self.active_camera_filters_override()
            cf_active_ver = cf_ov["version"] if cf_ov else cf_bundled
            cf_cfg_src = self._camera_filters_source or ""
            cf_active_src = str((cf_ov or {}).get("source") or "")
            cf_src_err = (self._camera_filters_source_error or "") if cf_cfg_src else ""
            remote_cf = manifest.get("cameraFilters") if isinstance(manifest, dict) else None
            if remote_cf and str(remote_cf.get("source") or "").lower() != cf_cfg_src.lower():
                remote_cf = None
            cf_compat = False if cf_src_err else (
                self._min_version_ok((remote_cf or {}).get("minLauncherVersion") or "")
                and self.is_layout_schema_supported("cameraFilters", (remote_cf or {}).get("layoutSchema", 1))
            )
            cf_cmp = compare_component_versions(
                (remote_cf or {}).get("version") or "", cf_active_ver
            ) if (remote_cf and cf_active_ver) else None
            cf_src_changed = bool(remote_cf) and (cf_cfg_src.lower() != cf_active_src.lower())
            cf_avail = bool(
                cf_supported
                and remote_cf
                and cf_compat
                and not cf_src_err
                and (cf_src_changed or (cf_cmp is not None and cf_cmp > 0))
            )

            # RTX Remix Minecraft AMD Patch (64-bit only; experimental Wine/Proton)
            rtx_supported = bool(self.pkg and self.pkg.bits == 64 and self.pkg.has_rtx_remix_mc)
            rtx_bundled = (self.pkg.rtx_remix_mc_version if self.pkg else "") or ""
            rtx_ov = self.active_rtx_mc_override()
            rtx_active_ver = rtx_ov["version"] if rtx_ov else rtx_bundled
            remote_rtx = manifest.get("rtxRemixMc") if isinstance(manifest, dict) else None
            rtx_compat = self._min_version_ok((remote_rtx or {}).get("minLauncherVersion") or "") and self.is_layout_schema_supported("rtxRemixMc", (remote_rtx or {}).get("layoutSchema", 1))
            rtx_cmp = compare_component_versions(
                (remote_rtx or {}).get("version") or "", rtx_active_ver
            ) if (remote_rtx and rtx_active_ver) else None
            rtx_avail = bool(rtx_supported and remote_rtx and rtx_compat and rtx_cmp is not None and rtx_cmp > 0)

            # OptiPatcher (64-bit only)
            op_supported = bool(self.pkg and self.pkg.bits == 64 and self.pkg.has_optiscaler)
            bundled_op = self._bundled_optipatcher_path()
            cached_op = self.active_optipatcher_path()
            active_op = cached_op or bundled_op
            active_op_sha = _sha256_file(active_op) if active_op else ""
            remote_op = manifest.get("optipatcher") if isinstance(manifest, dict) else None
            op_meta = {}
            if cached_op and self._optipatcher_meta.is_file():
                try:
                    op_meta = json.loads(self._optipatcher_meta.read_text(encoding="utf-8"))
                except (OSError, ValueError):
                    pass
            op_compat = self._min_version_ok((remote_op or {}).get("minLauncherVersion") or "")
            stale_static_op = bool(
                remote_op
                and (not bool(self._manifest_url) or is_default_optipatcher_rolling_url(remote_op.get("url")))
                and is_optipatcher_static_fallback_stale(remote_op, active_op, str(op_meta.get("updated") or ""))
            )
            op_avail = bool(
                op_supported
                and remote_op
                and op_compat
                and not stale_static_op
                and active_op_sha
                and remote_op.get("sha256")
                and active_op_sha.lower() != remote_op["sha256"].lower()
            )

            # Presets overlay
            overlay_path = self.active_presets_overlay_path()
            active_rev = presets_mod.BASE_REVISION
            extra_count = 0
            if overlay_path:
                try:
                    ov_doc = json.loads(overlay_path.read_text(encoding="utf-8"))
                    active_rev = int(ov_doc.get("revision") or presets_mod.BASE_REVISION)
                    extra_count = len(ov_doc.get("presets") or [])
                except (OSError, ValueError):
                    pass
            remote_pr = manifest.get("presetsOverlay") if isinstance(manifest, dict) else None
            pr_compat = self._min_version_ok((remote_pr or {}).get("minLauncherVersion") or "")
            pr_avail = bool(
                remote_pr
                and pr_compat
                and int(remote_pr.get("revision") or 0) > active_rev
            )

            return {
                "currentVersion": (self.pkg.version if self.pkg else "") or "",
                "checkedAt": self._state.get("checkedAt") or 0,
                "state": self._state.get("lastStatus") or "idle",
                "error": self._state.get("lastError") or "",
                "configuredManifestUrl": self._manifest_url or "",
                "launcher": launcher_info,
                "items": {
                    "dlssnr": {
                        "supported": dnr_supported,
                        "hasOverride": bool(dnr_ov),
                        "bundledVersion": dnr_bundled,
                        "activeVersion": dnr_active_ver,
                        "remoteVersion": (remote_dnr.get("version") or "") if (remote_dnr and not dnr_src_err) else "",
                        "remoteUpdated": (remote_dnr.get("updated") or "") if (remote_dnr and not dnr_src_err) else "",
                        "configuredSource": dnr_cfg_src,
                        "activeSource": dnr_active_src,
                        "sourceError": dnr_src_err,
                        "compatible": dnr_compat,
                        "updateAvailable": dnr_avail,
                    },
                    "openrr": {
                        "supported": orr_supported,
                        "hasOverride": bool(orr_ov),
                        "bundledVersion": orr_bundled,
                        "activeVersion": orr_active_ver,
                        "remoteVersion": (remote_orr.get("version") or "") if remote_orr else "",
                        "remoteUpdated": (remote_orr.get("updated") or "") if remote_orr else "",
                        "compatible": orr_compat,
                        "updateAvailable": orr_avail,
                    },
                    "opensr": {
                        "supported": osr_supported,
                        "hasOverride": bool(osr_ov),
                        "bundledVersion": osr_bundled,
                        "activeVersion": osr_active_ver,
                        "remoteVersion": (remote_osr.get("version") or "") if remote_osr else "",
                        "remoteUpdated": (remote_osr.get("updated") or "") if remote_osr else "",
                        "compatible": osr_compat,
                        "updateAvailable": osr_avail,
                    },
                    "cameraFilters": {
                        "supported": cf_supported,
                        "hasOverride": bool(cf_ov),
                        "bundledVersion": cf_bundled,
                        "activeVersion": cf_active_ver,
                        "remoteVersion": (remote_cf.get("version") or "") if (remote_cf and not cf_src_err) else "",
                        "remoteUpdated": (remote_cf.get("updated") or "") if (remote_cf and not cf_src_err) else "",
                        "configuredSource": cf_cfg_src,
                        "activeSource": cf_active_src,
                        "sourceError": cf_src_err,
                        "compatible": cf_compat,
                        "updateAvailable": cf_avail,
                    },
                    "rtxRemixMc": {
                        "supported": rtx_supported,
                        "hasOverride": bool(rtx_ov),
                        "bundledVersion": rtx_bundled,
                        "activeVersion": rtx_active_ver,
                        "remoteVersion": (remote_rtx.get("version") or "") if remote_rtx else "",
                        "remoteUpdated": (remote_rtx.get("updated") or "") if remote_rtx else "",
                        "compatible": rtx_compat,
                        "updateAvailable": rtx_avail,
                    },
                    "optipatcher": {
                        "supported": op_supported,
                        "hasOverride": bool(cached_op),
                        "localSha": active_op_sha[:12] if active_op_sha else "",
                        "remoteSha": (remote_op.get("sha256") or "")[:12] if remote_op else "",
                        "remoteVersion": (remote_op.get("version") or "") if remote_op else "",
                        "remoteUpdated": (remote_op.get("updated") or "") if remote_op else "",
                        "overrideUpdated": str(op_meta.get("updated") or ""),
                        "compatible": op_compat,
                        "updateAvailable": op_avail,
                    },
                    "presetsOverlay": {
                        "supported": True,
                        "hasOverride": bool(overlay_path),
                        "baseRevision": presets_mod.BASE_REVISION,
                        "activeRevision": active_rev,
                        "remoteRevision": int(remote_pr.get("revision") or 0) if remote_pr else 0,
                        "totalCount": len(presets_mod.public_list(overlay_path)),
                        "extraCount": extra_count,
                        "compatible": pr_compat,
                        "updateAvailable": pr_avail,
                    },
                },
            }

    def _resolve_direct_component_source(
        self,
        component: str,
        configured_source: str,
        include_prerelease: bool,
        clean_proxy: dict,
    ) -> tuple[Optional[dict], str]:
        repo_url = resolve_component_repo_url(component, configured_source)
        m = _FORGE_REPO_RE.match(repo_url or "")
        if not m:
            return None, "Invalid component source repository."
        host = m.group(1).lower()
        repo_path = m.group(2).strip("/")
        if repo_path.lower().endswith(".git"):
            repo_path = repo_path[:-4].strip("/")
        arch = (self.pkg.arch if self.pkg else "x86_64") or "x86_64"
        prefix = "linux32" if arch == "i686" else "linux64"

        def dlssnr_entry(assets, version, updated):
            selected = _select_dlssnr_linux_asset(assets, arch)
            if not selected or not _is_allowed_manifest_target_url("dlssnr", selected["url"], repo_url):
                return None
            entry = {
                "version": version, "layoutSchema": 1, "updated": updated, "minLauncherVersion": "",
                "source": configured_source,
                prefix + "Url": selected["url"],
                prefix + "Sha256": selected.get("sha256") or "",
            }
            fallback = selected.get("fallback")
            if fallback and _is_allowed_manifest_target_url("dlssnr", fallback["url"], repo_url):
                entry[prefix + "FallbackUrl"] = fallback["url"]
                entry[prefix + "FallbackSha256"] = fallback.get("sha256") or ""
            return entry

        try:
            if host == "github.com":
                api_url = f"https://api.github.com/repos/{repo_path}/releases?per_page=8"
                raw = self._download_with_fallback(
                    api_url, MAX_JSON_BYTES, 15.0, "", clean_proxy, allow_custom_origin=True
                )
                rels = json.loads(raw.decode("utf-8"))
                if not isinstance(rels, list) or not rels:
                    return None, "No releases found on GitHub repository."
                passes = (0,) if include_prerelease else (0, 1)
                for p in passes:
                    for rel in rels:
                        if not isinstance(rel, dict) or rel.get("draft"):
                            continue
                        if p == 0 and not include_prerelease and rel.get("prerelease"):
                            continue
                        tag = str(rel.get("tag_name") or "").strip()
                        if not tag or len(tag) > 64 or "/" in tag or "\\" in tag or ".." in tag:
                            continue
                        ver = tag.lstrip("vV")
                        if not ver:
                            continue
                        updated = str(rel.get("published_at") or "")[:10]
                        cands = []
                        for a in rel.get("assets") or ():
                            if not isinstance(a, dict):
                                continue
                            sha = ""
                            dig = str(a.get("digest") or "")
                            if dig.lower().startswith("sha256:"):
                                h = dig[7:].strip().lower()
                                if _SHA256_RE.match(h):
                                    sha = h
                            cands.append({
                                "name": str(a.get("name") or ""),
                                "url": str(a.get("browser_download_url") or ""),
                                "sha256": sha,
                            })
                        if component == "dlssnr":
                            entry = dlssnr_entry(cands, ver, updated)
                            if entry:
                                return entry, ""
                        else:
                            sel = _select_camera_filters_asset(cands)
                            if sel and _is_allowed_manifest_target_url("cameraFilters", sel["url"], repo_url):
                                entry = {
                                    "version": ver,
                                    "layoutSchema": 1,
                                    "updated": updated,
                                    "url": sel["url"],
                                    "sha256": sel.get("sha256") or "",
                                    "minLauncherVersion": "",
                                    "source": configured_source,
                                }
                                sel7z = _select_camera_filters_7z_asset(cands)
                                if sel7z and _is_allowed_manifest_target_url("cameraFilters", sel7z["url"], repo_url):
                                    entry["url7z"] = sel7z["url"]
                                    entry["sha256_7z"] = sel7z.get("sha256") or ""
                                return entry, ""
                return None, "No compatible archive found in GitHub releases."

            gl_url = f"https://gitlab.com/api/v4/projects/{urllib.parse.quote(repo_path, safe='')}/releases?per_page=8"
            raw = self._download_with_fallback(
                gl_url, MAX_JSON_BYTES, 15.0, "", clean_proxy, allow_custom_origin=True
            )
            rels = json.loads(raw.decode("utf-8"))
            if not isinstance(rels, list) or not rels:
                return None, "No releases found on GitLab repository."
            for rel in rels:
                if not isinstance(rel, dict):
                    continue
                tag = str(rel.get("tag_name") or "").strip()
                if not tag or len(tag) > 64 or "/" in tag or "\\" in tag or ".." in tag:
                    continue
                ver = tag.lstrip("vV")
                if not ver:
                    continue
                updated = str(rel.get("released_at") or "")[:10]
                links = ((rel.get("assets") or {}).get("links") or ()) if isinstance(rel.get("assets"), dict) else ()
                cands = []
                for l in links:
                    if not isinstance(l, dict):
                        continue
                    u = str(l.get("url") or l.get("direct_asset_url") or "")
                    nm = str(l.get("name") or "").strip()
                    if not nm and u:
                        nm = Path(urllib.parse.urlsplit(u).path).name
                    cands.append({"name": nm, "url": u, "sha256": ""})
                if component == "dlssnr":
                    entry = dlssnr_entry(cands, ver, updated)
                    if entry:
                        return entry, ""
                else:
                    sel = _select_camera_filters_asset(cands)
                    if sel and _is_allowed_manifest_target_url("cameraFilters", sel["url"], repo_url):
                        entry = {
                            "version": ver,
                            "layoutSchema": 1,
                            "updated": updated,
                            "url": sel["url"],
                            "sha256": "",
                            "minLauncherVersion": "",
                            "source": configured_source,
                        }
                        sel7z = _select_camera_filters_7z_asset(cands)
                        if sel7z and _is_allowed_manifest_target_url("cameraFilters", sel7z["url"], repo_url):
                            entry["url7z"] = sel7z["url"]
                            entry["sha256_7z"] = ""
                        return entry, ""
            return None, "No compatible archive found in GitLab releases."
        except Exception as e:
            return None, str(e)

    def _resolve_live_optipatcher_rolling(
        self,
        prev_etag: str,
        prev_live: Optional[dict],
        clean_proxy: dict,
    ) -> tuple[Optional[dict], str]:
        new_etag = prev_etag or ""
        try:
            st, raw, hdrs = _http_get_bytes(
                OPTIPATCHER_ROLLING_API_URL,
                MAX_JSON_BYTES,
                timeout=12.0,
                etag=prev_etag or "",
                proxy=clean_proxy,
                allow_custom_origin=True,
                same_host_only=True,
            )
            if st == 304 and isinstance(prev_live, dict):
                prev_sha = str(prev_live.get("sha256") or "").lower()
                prev_url = str(prev_live.get("url") or "")
                if _SHA256_RE.match(prev_sha) and _is_allowed_manifest_target_url("optipatcher", prev_url, ""):
                    return {
                        "version": str(prev_live.get("version") or ""),
                        "updated": str(prev_live.get("updated") or ""),
                        "url": prev_url,
                        "sha256": prev_sha,
                        "minLauncherVersion": str(prev_live.get("minLauncherVersion") or ""),
                        "source": OPTIPATCHER_LIVE_SOURCE_TAG,
                    }, new_etag
            elif st == 200 and raw is not None:
                parsed = parse_optipatcher_rolling_release_json(raw.decode("utf-8"))
                if parsed is not None:
                    ret_etag = hdrs.get("ETag") or hdrs.get("etag") or ""
                    return parsed, ret_etag
        except Exception:
            pass
        return None, new_etag

    def check(
        self,
        force: bool = False,
        include_prerelease: bool = False,
        mirror: str = "",
        proxy: Optional[dict] = None,
    ) -> dict:
        """Check GitHub / custom sources for launcher & component hot-update metadata."""
        sanitize_mirror(mirror)
        clean_proxy = sanitize_proxy((proxy or {}).get("mode"), (proxy or {}).get("host"), (proxy or {}).get("port"))
        with self._lock:
            now = int(time.time())
            last = int(self._state.get("checkedAt") or 0)
            custom_manifest = self._manifest_url
            dnr_src = self._dlssnr_source
            cf_src = self._camera_filters_source
            prev_op_etag = str(self._state.get("optiPatcherEtag") or "")
            prev_op_live = self._state.get("optiPatcherLive")
            if not force and last > 0 and (now - last) < COOLDOWN_SECONDS and self._state.get("lastStatus") == "ok":
                return self.status(include_prerelease=include_prerelease)

        if _network_disabled():
            with self._lock:
                self._state["lastStatus"] = "offline"
                self._state["lastError"] = "network disabled"
                return self.status(include_prerelease=include_prerelease)

        manifest = None
        cur_launcher_ver = (self.pkg.version if self.pkg else "") or ""
        etag_valid = bool(cur_launcher_ver and (self._state.get("manifestLauncherVersion") or "") == cur_launcher_ver)
        etag_used = (self._state.get("manifestEtag") or "") if etag_valid else ""
        new_etag = etag_used
        err_msg = ""
        is_custom_manifest = bool(custom_manifest)
        fetch_manifest_url = custom_manifest or MANIFEST_URL

        try:
            try:
                st, raw, hdrs = _http_get_bytes(
                    fetch_manifest_url, MAX_JSON_BYTES, timeout=12.0, etag=etag_used,
                    proxy=clean_proxy, allow_custom_origin=is_custom_manifest, same_host_only=True,
                )
            except Exception as primary_err:
                if (
                    is_custom_manifest
                    or str(primary_err) not in ("HTTP 404", "HTTP 410")
                    or ALT_MANIFEST_URL.lower() == fetch_manifest_url.lower()
                ):
                    raise
                st, raw, hdrs = _http_get_bytes(
                    ALT_MANIFEST_URL, MAX_JSON_BYTES, timeout=12.0, etag="",
                    proxy=clean_proxy, allow_custom_origin=False, same_host_only=True,
                )
            if st == 304 and self._state.get("manifest"):
                manifest = self._state["manifest"]
            elif st == 200 and raw is not None:
                doc = json.loads(raw.decode("utf-8"))
                manifest = self._validate_manifest(doc, custom_manifest)
                new_etag = hdrs.get("ETag") or hdrs.get("etag") or ""
        except Exception as e:
            err_msg = str(e)

        fb_tag = None
        if not is_custom_manifest:
            try:
                fb_tag = _head_releases_latest_tag(timeout=12.0, proxy=clean_proxy)
            except Exception:
                pass

        base_op = manifest.get("optipatcher") if isinstance(manifest, dict) else None
        live_op = None
        new_op_etag = prev_op_etag
        if manifest is not None and not is_custom_manifest and (
            not isinstance(base_op, dict)
            or not str(base_op.get("url") or "").strip()
            or is_default_optipatcher_rolling_url(base_op.get("url"))
        ):
            live_op, new_op_etag = self._resolve_live_optipatcher_rolling(prev_op_etag, prev_op_live, clean_proxy)

        manifest_fetched = manifest is not None
        direct_dnr = None
        direct_cf = None
        dnr_err = ""
        cf_err = ""
        if dnr_src:
            direct_dnr, dnr_err = self._resolve_direct_component_source(
                "dlssnr", dnr_src, include_prerelease, clean_proxy
            )
        if cf_src:
            direct_cf, cf_err = self._resolve_direct_component_source(
                "cameraFilters", cf_src, include_prerelease, clean_proxy
            )

        with self._lock:
            if (
                self._manifest_url.lower() != custom_manifest.lower()
                or self._dlssnr_source.lower() != dnr_src.lower()
                or self._camera_filters_source.lower() != cf_src.lower()
            ):
                return self.status(include_prerelease=include_prerelease)
            self._dlssnr_source_error = dnr_err
            self._camera_filters_source_error = cf_err
            if manifest is None and (direct_dnr is not None or direct_cf is not None or live_op is not None):
                manifest = dict(self._state.get("manifest") or {"schema": 1, "launcher": {}})
            if live_op is not None:
                live_op = dict(live_op)
                existing_op = manifest.get("optipatcher") if isinstance(manifest, dict) else None
                min_ver = (
                    str(existing_op.get("minLauncherVersion") or "")
                    if isinstance(existing_op, dict) and existing_op.get("minLauncherVersion")
                    else str(live_op.get("minLauncherVersion") or "")
                )
                live_op["minLauncherVersion"] = min_ver
                self._state["optiPatcherLive"] = live_op
                self._state["optiPatcherEtag"] = new_op_etag
            if manifest is not None:
                manifest = dict(manifest)
                if dnr_src:
                    if direct_dnr is not None:
                        manifest["dlssnr"] = direct_dnr
                    else:
                        manifest.pop("dlssnr", None)
                if cf_src:
                    if direct_cf is not None:
                        manifest["cameraFilters"] = direct_cf
                    else:
                        manifest.pop("cameraFilters", None)
                if live_op is not None:
                    manifest["optipatcher"] = live_op

            if manifest is not None:
                self._state["manifest"] = manifest
                self._state["manifestEtag"] = new_etag
                self._state["manifestLauncherVersion"] = cur_launcher_ver
            if fb_tag is not None:
                self._state["fallbackStableTag"] = fb_tag
            if manifest_fetched:
                self._state["checkedAt"] = int(time.time())
                self._state["lastStatus"] = "ok"
                self._state["lastError"] = ""
            else:
                self._state["lastStatus"] = "offline" if err_msg else "error"
                self._state["lastError"] = err_msg or "Unable to reach GitHub."
            self._state["sourceManifestUrl"] = custom_manifest
            self._state["sourceDlssnr"] = dnr_src
            self._state["sourceCameraFilters"] = cf_src
            self._save_state()
            return self.status(include_prerelease=include_prerelease)

    def _download_with_fallback(
        self,
        url: str,
        max_bytes: int,
        timeout: Optional[float],
        clean_mirror: str,
        clean_proxy: dict,
        allow_custom_origin: bool = False,
        same_host_only: bool = False,
        transfer: Optional[UpdateTransfer] = None,
    ) -> bytes:
        transfer_args = {"transfer": transfer} if transfer is not None else {}
        try:
            st, payload, _ = _http_get_bytes(
                url,
                max_bytes,
                timeout=timeout,
                mirror=clean_mirror,
                proxy=clean_proxy,
                allow_custom_origin=allow_custom_origin,
                same_host_only=same_host_only,
                **transfer_args,
            )
            if st == 200 and payload is not None:
                return payload
            raise RuntimeError(f"HTTP {st}")
        except DownloadCancelled:
            raise
        except Exception:
            if not clean_mirror:
                raise
            st, payload, _ = _http_get_bytes(
                url,
                max_bytes,
                timeout=timeout,
                mirror="",
                proxy=clean_proxy,
                allow_custom_origin=allow_custom_origin,
                same_host_only=same_host_only,
                **transfer_args,
            )
            if st == 200 and payload is not None:
                return payload
            raise RuntimeError(f"HTTP {st}")

    def _prune_old_dirs(self, comp_root: Path, keep_dir: str) -> None:
        if not comp_root.is_dir():
            return
        for child in comp_root.iterdir():
            if child.name in ("active.json", keep_dir):
                continue
            if child.is_dir() and not child.is_symlink():
                shutil.rmtree(child, ignore_errors=True)

    def sweep_stale_updates(self) -> int:
        """Remove orphan staging dirs, invalid/unreferenced cache dirs, and caches superseded by bundled versions."""
        removed = 0
        with self._lock:
            roots = (
                (self._openrr_root, getattr(self.pkg, "openrr_version", "") or ""),
                (self._opensr_root, getattr(self.pkg, "opensr_version", "") or ""),
                (self._camera_filters_root, getattr(self.pkg, "camera_filters_version", "") or ""),
                (self._dlssnr_root, getattr(self.pkg, "upstream_version", "") or ""),
                (self._rtx_mc_root, getattr(self.pkg, "rtx_remix_mc_version", "") or ""),
            )
            for comp_root, bundled_ver in roots:
                if not comp_root.is_dir() or comp_root.is_symlink():
                    continue
                for child in list(comp_root.iterdir()):
                    if child.is_dir() and not child.is_symlink() and child.name.startswith((".stage-", ".stage32-", ".outer-")):
                        shutil.rmtree(child, ignore_errors=True)
                        if not child.exists():
                            removed += 1
                ptr = self._read_active_pointer(comp_root)
                if ptr is None:
                    shutil.rmtree(comp_root, ignore_errors=True)
                    if not comp_root.exists():
                        removed += 1
                    continue
                if _superseded_by_bundled(ptr, bundled_ver):
                    shutil.rmtree(comp_root, ignore_errors=True)
                    if not comp_root.exists():
                        removed += 1
                    continue
                before = [c for c in comp_root.iterdir() if c.is_dir() and not c.is_symlink() and c.name != ptr["dir"]]
                self._prune_old_dirs(comp_root, ptr["dir"])
                for c in before:
                    if not c.exists():
                        removed += 1
        return removed

    def apply(
        self,
        target: str,
        mirror: str = "",
        include_prerelease: bool = False,
        proxy: Optional[dict] = None,
        force_check: bool = False,
        transfer: Optional[UpdateTransfer] = None,
    ) -> dict:
        """Download, SHA-256 verify, validate, and atomically apply a hot-update target."""
        if target not in ("dlssnr", "openrr", "opensr", "cameraFilters", "rtxRemixMc", "optipatcher", "presetsOverlay", "all"):
            raise ValueError(f"Unsupported update target: {target}")
        clean_mirror = sanitize_mirror(mirror)
        clean_proxy = sanitize_proxy((proxy or {}).get("mode"), (proxy or {}).get("host"), (proxy or {}).get("port"))
        if _network_disabled():
            raise RuntimeError("Network is disabled.")

        pre_status = self.status(include_prerelease=include_prerelease)
        pre_items = pre_status.get("items") or {}
        should_force_check = (
            bool(force_check)
            or not self._state.get("manifest")
            or not self._state.get("checkedAt")
            or pre_status.get("state") != "ok"
            or target in ("all", "optipatcher")
            or not bool((pre_items.get(target) or {}).get("updateAvailable"))
        )
        if should_force_check:
            checked = self.check(force=True, include_prerelease=include_prerelease, mirror=clean_mirror, proxy=clean_proxy)
            if transfer is not None:
                transfer.check()
            if checked.get("state") in ("offline", "error") and (
                target == "all" or not bool(((checked.get("items") or {}).get(target) or {}).get("updateAvailable"))
            ):
                raise RuntimeError(checked.get("error") or "Unable to reach GitHub.")

        if target == "all":
            targets = ["dlssnr", "openrr", "opensr", "cameraFilters", "rtxRemixMc", "presetsOverlay", "optipatcher"]
        else:
            targets = [target]
        updated = []
        skipped = []
        errors = {}
        cancelled = False

        for index, item_key in enumerate(targets):
            try:
                if transfer is not None:
                    if index:
                        transfer.begin_next_target()
                    else:
                        transfer.check()
                changed = self._apply_one(item_key, clean_mirror, clean_proxy, transfer=transfer, bulk=target == "all")
                if changed:
                    updated.append(item_key)
                else:
                    skipped.append(item_key)
            except DownloadCancelled:
                cancelled = True
                break
            except Exception as e:
                if target != "all":
                    raise
                errors[item_key] = str(e)

        if transfer is not None:
            try:
                transfer.finish()
            except DownloadCancelled:
                cancelled = True

        return {
            "updated": updated,
            "skipped": skipped,
            "errors": errors,
            **({"cancelled": True} if cancelled else {}),
            "status": self.status(include_prerelease=include_prerelease),
        }

    def _apply_one(self, item_key: str, clean_mirror: str, clean_proxy: dict, transfer=None, *, bulk: bool = False) -> bool:
        def download(url, max_bytes, timeout, mirror, proxy, **kwargs):
            if transfer is not None:
                transfer.check()
                kwargs["transfer"] = transfer
            data = self._download_with_fallback(url, max_bytes, timeout, mirror, proxy, **kwargs)
            if transfer is not None:
                transfer.check()
            return data

        with self._lock:
            manifest = self._state.get("manifest") or {}
            spec = manifest.get(item_key)
            manifest_url = self._manifest_url
            dnr_cfg_src = self._dlssnr_source
            cf_cfg_src = self._camera_filters_source
            dnr_src_err = self._dlssnr_source_error
            cf_src_err = self._camera_filters_source_error
        is_custom_manifest = bool(manifest_url)
        if item_key == "dlssnr" and dnr_src_err and dnr_cfg_src:
            raise ValueError(dnr_src_err)
        if item_key == "cameraFilters" and cf_src_err and cf_cfg_src:
            raise ValueError(cf_src_err)
        if not isinstance(spec, dict):
            if item_key in ("openrr", "opensr", "cameraFilters"):
                if item_key in manifest:
                    raise ValueError(f"Invalid manifest entry for {item_key}.")
                if bulk:
                    return False
            raise ValueError(f"No manifest entry for {item_key}. Check for updates first.")
        if not self._min_version_ok(spec.get("minLauncherVersion") or ""):
            raise ValueError(f"{item_key} requires launcher >= {spec['minLauncherVersion']}.")

        if item_key in ("openrr", "opensr", "cameraFilters", "dlssnr", "rtxRemixMc") and not self.is_layout_schema_supported(item_key, spec.get("layoutSchema", 1)):
            raise ValueError(f"{item_key} layoutSchema {spec.get('layoutSchema')} is not supported by this launcher; please update the launcher first.")

        if item_key == "optipatcher":
            if not (self.pkg and self.pkg.bits == 64 and self.pkg.has_optiscaler):
                if not self.pkg or self.pkg.bits != 64:
                    return False
                raise ValueError("OptiPatcher is only supported on 64-bit (x86_64) packages.")
            url = str(spec.get("url") or "")
            expected_sha = str(spec.get("sha256") or "").lower()
            if not _is_allowed_manifest_target_url("optipatcher", url, manifest_url) or not _SHA256_RE.match(expected_sha):
                raise ValueError("Invalid OptiPatcher manifest entry.")
            cached_op = self.active_optipatcher_path()
            active_op = cached_op or self._bundled_optipatcher_path()
            if active_op and _sha256_file(active_op).lower() == expected_sha:
                return False
            op_meta_updated = ""
            if cached_op and self._optipatcher_meta.is_file():
                try:
                    op_meta_updated = str(json.loads(self._optipatcher_meta.read_text(encoding="utf-8")).get("updated") or "")
                except (OSError, ValueError):
                    pass
            if (not is_custom_manifest or is_default_optipatcher_rolling_url(url)) and is_optipatcher_static_fallback_stale(
                spec, active_op, op_meta_updated
            ):
                return False
            data = download(
                url, MAX_ASI_BYTES, None, clean_mirror, clean_proxy, allow_custom_origin=is_custom_manifest
            )
            actual_sha = hashlib.sha256(data).hexdigest().lower()
            if actual_sha != expected_sha:
                raise ValueError("OptiPatcher.asi SHA-256 mismatch (upstream rolling build may have updated).")
            if not is_valid_asi_pe64(data):
                raise ValueError("Downloaded OptiPatcher.asi failed 64-bit DLL PE validation.")
            with self._lock:
                _begin_update_commit(transfer)
                _atomic_write_bytes(self._optipatcher_path, data)
                meta = {
                    "sha256": actual_sha,
                    "version": spec.get("version") or "",
                    "updated": spec.get("updated") or "",
                    "downloadedAt": int(time.time()),
                    "viaMirror": bool(clean_mirror),
                }
                _atomic_write_bytes(
                    self._optipatcher_meta,
                    (json.dumps(meta, ensure_ascii=False, indent=2) + "\n").encode("utf-8"),
                )
            return True

        if item_key == "presetsOverlay":
            url = spec["url"]
            expected_sha = spec["sha256"].lower()
            if not _is_allowed_manifest_target_url("presetsOverlay", url, manifest_url) or not _SHA256_RE.match(expected_sha):
                raise ValueError("Invalid presetsOverlay manifest entry.")
            cur_path = self.active_presets_overlay_path()
            if cur_path and _sha256_file(cur_path).lower() == expected_sha:
                return False
            active_rev = presets_mod.BASE_REVISION
            if cur_path:
                try:
                    active_rev = int(json.loads(cur_path.read_text(encoding="utf-8")).get("revision") or presets_mod.BASE_REVISION)
                except (OSError, ValueError):
                    pass
            if int(spec.get("revision") or 0) <= active_rev:
                return False
            data = download(
                url, MAX_JSON_BYTES, 15.0, clean_mirror, clean_proxy, allow_custom_origin=is_custom_manifest
            )
            actual_sha = hashlib.sha256(data).hexdigest().lower()
            if actual_sha != expected_sha:
                raise ValueError("Presets overlay SHA-256 mismatch.")
            doc = json.loads(data.decode("utf-8"))
            if presets_mod.validate_overlay(doc) is None:
                raise ValueError("Downloaded presets overlay failed schema validation.")
            if int(doc.get("revision") or 0) <= presets_mod.BASE_REVISION and not (doc.get("presets") or []):
                return False
            with self._lock:
                _begin_update_commit(transfer)
                _atomic_write_bytes(self._presets_overlay_path, data)
            return True

        if item_key == "openrr":
            if not (self.pkg and self.pkg.bits == 64 and self.pkg.has_openrr):
                return False
            remote_ver = str(spec.get("version") or "").strip()
            cur_ov = self.active_openrr_override()
            cur_ver = cur_ov["version"] if cur_ov else (self.pkg.openrr_version or "")
            if cur_ver and (compare_component_versions(remote_ver, cur_ver) or 0) <= 0:
                return False
            url = str(spec.get("url") or "")
            expected_sha = str(spec.get("sha256") or "").lower()
            if not _is_allowed_manifest_target_url("openrr", url, manifest_url) or not _SHA256_RE.match(expected_sha):
                raise ValueError("Invalid OtterRR manifest entry.")
            data = download(
                url, MAX_COMPONENT_ARCHIVE_BYTES, None, clean_mirror, clean_proxy, allow_custom_origin=is_custom_manifest
            )
            actual_sha = hashlib.sha256(data).hexdigest().lower()
            if actual_sha != expected_sha:
                raise ValueError("OtterRR archive SHA-256 mismatch.")
            return self._stage_openrr_archive(data, remote_ver, actual_sha, str(spec.get("updated") or ""), transfer=transfer)

        if item_key == "opensr":
            if not (self.pkg and self.pkg.bits == 64 and self.pkg.has_opensr):
                return False
            remote_ver = str(spec.get("version") or "").strip()
            cur_ov = self.active_opensr_override()
            cur_ver = cur_ov["version"] if cur_ov else (self.pkg.opensr_version or "")
            if cur_ver and (compare_component_versions(remote_ver, cur_ver) or 0) <= 0:
                return False
            url = str(spec.get("url") or "")
            expected_sha = str(spec.get("sha256") or "").lower()
            if not _is_allowed_manifest_target_url("opensr", url, manifest_url) or not _SHA256_RE.match(expected_sha):
                raise ValueError("Invalid OpenSR manifest entry.")
            data = download(
                url, MAX_COMPONENT_ARCHIVE_BYTES, None, clean_mirror, clean_proxy, allow_custom_origin=is_custom_manifest
            )
            actual_sha = hashlib.sha256(data).hexdigest().lower()
            if actual_sha != expected_sha:
                raise ValueError("OpenSR archive SHA-256 mismatch.")
            return self._stage_opensr_archive(data, remote_ver, actual_sha, str(spec.get("updated") or ""), transfer=transfer)

        if item_key == "cameraFilters":
            if not (self.pkg and self.pkg.bits == 64 and self.pkg.has_camera_filters):
                return False
            spec_source = str(spec.get("source") or "")
            if spec_source.lower() != cf_cfg_src.lower():
                raise ValueError("CameraFilters update source changed; check for updates first.")
            remote_ver = str(spec.get("version") or "").strip()
            cur_ov = self.active_camera_filters_override()
            cur_ver = cur_ov["version"] if cur_ov else (self.pkg.camera_filters_version or "")
            src_changed = spec_source.lower() != str((cur_ov or {}).get("source") or "").lower()
            if not src_changed and cur_ver and (compare_component_versions(remote_ver, cur_ver) or 0) <= 0:
                return False
            url = str(spec.get("url") or "")
            expected_sha = str(spec.get("sha256") or "").lower()
            is_direct = bool(spec_source)
            url_ref = resolve_component_repo_url("cameraFilters", spec_source) if is_direct else manifest_url
            has_sha = bool(expected_sha)
            if not _is_allowed_manifest_target_url("cameraFilters", url, url_ref) or (
                not _SHA256_RE.match(expected_sha) if has_sha else not is_direct
            ):
                raise ValueError("Invalid CameraFilters manifest entry.")
            expected_schema = 0 if is_direct else int(spec.get("layoutSchema") or 0)
            url7z = str(spec.get("url7z") or "")
            expected_sha7z = str(spec.get("sha256_7z") or "").lower()
            has_sha7z = bool(expected_sha7z)
            allow_7z = (
                bool(_find_7z_cli())
                and bool(url7z)
                and _is_allowed_manifest_target_url("cameraFilters", url7z, url_ref)
                and (_SHA256_RE.match(expected_sha7z) if has_sha7z else is_direct)
            )
            if allow_7z:
                try:
                    data7z = download(
                        url7z, MAX_COMPONENT_ARCHIVE_BYTES, None, "" if is_direct else clean_mirror, clean_proxy,
                        allow_custom_origin=is_direct or is_custom_manifest, same_host_only=not has_sha7z,
                    )
                    actual_sha7z = hashlib.sha256(data7z).hexdigest().lower()
                    if has_sha7z and actual_sha7z != expected_sha7z:
                        raise ValueError("CameraFilters .7z archive SHA-256 mismatch.")
                    return self._stage_camera_filters_archive(
                        data7z, remote_ver, actual_sha7z, str(spec.get("updated") or ""),
                        source=spec_source, transfer=transfer, expected_layout_schema=expected_schema, is_7z=True,
                    )
                except (ValueError, OSError, urllib.error.URLError, http.client.HTTPException, TimeoutError, subprocess.SubprocessError):
                    if transfer is not None and not getattr(transfer, "_accepting_cancel", True):
                        raise
            data = download(
                url, MAX_COMPONENT_ARCHIVE_BYTES, None, "" if is_direct else clean_mirror, clean_proxy,
                allow_custom_origin=is_direct or is_custom_manifest, same_host_only=not has_sha,
            )
            actual_sha = hashlib.sha256(data).hexdigest().lower()
            if has_sha and actual_sha != expected_sha:
                raise ValueError("CameraFilters archive SHA-256 mismatch.")
            return self._stage_camera_filters_archive(
                data, remote_ver, actual_sha, str(spec.get("updated") or ""),
                source=spec_source, transfer=transfer, expected_layout_schema=expected_schema, is_7z=False,
            )

        if item_key == "rtxRemixMc":
            if not (self.pkg and self.pkg.bits == 64 and self.pkg.has_rtx_remix_mc):
                return False
            remote_ver = str(spec.get("version") or "").strip()
            cur_ov = self.active_rtx_mc_override()
            cur_ver = cur_ov["version"] if cur_ov else (self.pkg.rtx_remix_mc_version or "")
            if cur_ver and (compare_component_versions(remote_ver, cur_ver) or 0) <= 0:
                return False
            url = str(spec.get("url") or "")
            expected_sha = str(spec.get("sha256") or "").lower()
            if not _is_allowed_manifest_target_url("rtxRemixMc", url, manifest_url) or not _SHA256_RE.match(expected_sha):
                raise ValueError("Invalid RTX Remix Minecraft manifest entry.")
            data = download(
                url, MAX_COMPONENT_ARCHIVE_BYTES, None, clean_mirror, clean_proxy, allow_custom_origin=is_custom_manifest
            )
            actual_sha = hashlib.sha256(data).hexdigest().lower()
            if actual_sha != expected_sha:
                raise ValueError("RTX Remix Minecraft archive SHA-256 mismatch.")
            return self._stage_rtx_mc_archive(
                data,
                remote_ver,
                actual_sha,
                str(spec.get("updated") or ""),
                transfer=transfer,
                expected_layout_schema=int(spec.get("layoutSchema") or 0),
            )

        if item_key == "dlssnr":
            if not (self.pkg and self.pkg.ok):
                raise ValueError("Package root not found.")
            spec_source = str(spec.get("source") or "")
            if spec_source.lower() != dnr_cfg_src.lower():
                raise ValueError("DLSSNR-AMD update source changed; check for updates first.")
            remote_ver = str(spec.get("version") or "").strip()
            cur_ov = self.active_dlssnr_override()
            cur_ver = cur_ov["version"] if cur_ov else (self.pkg.upstream_version or "")
            src_changed = spec_source.lower() != str((cur_ov or {}).get("source") or "").lower()
            if not src_changed and cur_ver and (compare_component_versions(remote_ver, cur_ver) or 0) <= 0:
                return False
            prefix = "linux64" if self.pkg.bits == 64 else "linux32"
            is_direct = bool(spec_source)
            url_ref = resolve_component_repo_url("dlssnr", spec_source) if is_direct else manifest_url
            activation_started = False

            def before_activation():
                nonlocal activation_started
                activation_started = True

            def apply_asset(asset):
                url = str(spec.get(asset + "Url") or "")
                expected_sha = str(spec.get(asset + "Sha256") or "").lower()
                if not _is_allowed_manifest_target_url("dlssnr", url, url_ref) or (
                    not _SHA256_RE.match(expected_sha) if expected_sha else not is_direct
                ):
                    raise ValueError("Invalid DLSSNR-AMD manifest entry for this architecture.")
                data = download(
                    url, MAX_DLSSNR_ARCHIVE_BYTES, None, "" if is_direct else clean_mirror, clean_proxy,
                    allow_custom_origin=is_direct or is_custom_manifest, same_host_only=not expected_sha,
                )
                actual_sha = hashlib.sha256(data).hexdigest()
                if expected_sha and actual_sha != expected_sha:
                    raise ValueError("DLSSNR-AMD archive SHA-256 mismatch.")
                return self._stage_dlssnr_archive(
                    data, remote_ver, actual_sha, str(spec.get("updated") or ""), source=spec_source,
                    transfer=transfer, before_activation=before_activation,
                )

            try:
                return apply_asset(prefix)
            except (ValueError, OSError, RuntimeError, tarfile.TarError):
                if activation_started or not is_direct or not spec.get(prefix + "FallbackUrl"):
                    raise
            return apply_asset(prefix + "Fallback")

        raise ValueError(f"Unknown target: {item_key}")

    SUPPORTED_LAYOUT_SCHEMAS = {
        "dlssnr": (1, 2, 3),
        "openrr": (1, 2),
        "opensr": (1, 2),
        "cameraFilters": (1, 2),
        "rtxRemixMc": (1, 2),
    }

    @classmethod
    def is_layout_schema_supported(cls, component: str, schema) -> bool:
        allowed = cls.SUPPORTED_LAYOUT_SCHEMAS.get(component)
        if not allowed:
            return True
        if schema is None or schema == "":
            return 1 in allowed
        try:
            val = int(schema)
        except (TypeError, ValueError):
            return False
        return val in allowed

    def _verify_archive_compat(self, stage: Path, component: str, *, expected_layout_schema: int = 0) -> int:
        compat_path: Optional[Path] = None
        if component == "cameraFilters":
            cf_candidates = (
                stage / "compat.json",
                stage / "OptiScaler" / "plugins" / "compat.json",
                stage / "plugins" / "compat.json",
                stage / "CameraFilters" / "compat.json",
                stage / "OptiScaler" / "plugins" / "CameraFilters" / "compat.json",
                stage / "plugins" / "CameraFilters" / "compat.json",
            )
            compat_path = next((p for p in cf_candidates if p.exists() or p.is_symlink()), None)
        else:
            root_compat = stage / "compat.json"
            if root_compat.exists() or root_compat.is_symlink():
                compat_path = root_compat
            else:
                sub_map = {
                    "opensr": stage / "opensr-amd" / "compat.json",
                    "openrr": stage / "OtterRR" / "compat.json",
                }
                fallback = sub_map.get(component)
                if fallback is not None and (fallback.exists() or fallback.is_symlink()):
                    compat_path = fallback
        if compat_path is None:
            if component == "rtxRemixMc" and expected_layout_schema >= 2:
                raise ValueError("rtxRemixMc archive missing required compat.json for layoutSchema >= 2.")
            return max(1, int(expected_layout_schema)) if expected_layout_schema > 0 else 1
        if compat_path.is_symlink() or not compat_path.is_file() or compat_path.stat().st_size > 16384:
            raise ValueError(f"{component} archive contains invalid compat.json.")
        try:
            doc = json.loads(compat_path.read_text(encoding="utf-8"))
        except Exception as exc:
            raise ValueError(f"{component} archive compat.json is not valid JSON: {exc}")
        if not isinstance(doc, dict):
            raise ValueError(f"{component} archive compat.json must be a JSON object.")
        decl_comp = str(doc.get("component") or "").strip()
        if decl_comp and decl_comp.lower() != component.lower():
            raise ValueError(f"Archive compat.json component mismatch: expected {component}, got {decl_comp}.")
        if "layoutSchema" in doc and not self.is_layout_schema_supported(component, doc.get("layoutSchema")):
            raise ValueError(f"{component} archive layoutSchema {doc.get('layoutSchema')} is not supported by this launcher.")
        min_ver = str(doc.get("minLauncherVersion") or "").strip()
        if min_ver and not self._min_version_ok(min_ver):
            raise ValueError(f"{component} archive requires launcher >= {min_ver}.")
        raw_schema = doc.get("layoutSchema")
        has_explicit = raw_schema is not None and raw_schema != ""
        compat_schema = int(raw_schema) if has_explicit else 1
        if has_explicit and expected_layout_schema > 0 and compat_schema != expected_layout_schema:
            raise ValueError(
                f"{component} archive layoutSchema {compat_schema} does not match manifest layoutSchema {expected_layout_schema}."
            )
        return max(compat_schema, int(expected_layout_schema)) if expected_layout_schema > 0 else compat_schema

    def _stage_rtx_mc_archive(
        self,
        zip_bytes: bytes,
        version: str,
        sha256_hex: str,
        updated: str,
        transfer=None,
        expected_layout_schema: int = 0,
    ) -> bool:
        sha12 = sha256_hex[:12]
        self._rtx_mc_root.mkdir(parents=True, exist_ok=True)
        stage = self._rtx_mc_root / f".stage-{sha12}-{secrets.token_hex(4)}"
        final_dir = self._rtx_mc_root / sha12
        try:
            safe_extract_zip(zip_bytes, stage, strip_single_root=True)
            self._verify_archive_compat(stage, "rtxRemixMc", expected_layout_schema=expected_layout_schema)
            dll = stage / "remixbridge.dll"
            if not dll.is_file():
                dll = stage / "rtx-remix-mc" / "remixbridge.dll"
            if not _is_valid_pe_file(dll, bits=64):
                raise ValueError("RTX Remix Minecraft archive missing valid 64-bit remixbridge.dll.")
            with self._lock:
                _begin_update_commit(transfer)
                if final_dir.exists():
                    shutil.rmtree(final_dir)
                os.replace(stage, final_dir)
                ptr = {
                    "dir": sha12,
                    "version": version,
                    "sha256": sha256_hex,
                    "updated": updated,
                    "installedAt": int(time.time()),
                }
                _atomic_write_bytes(
                    self._rtx_mc_root / "active.json",
                    (json.dumps(ptr, ensure_ascii=False, indent=2) + "\n").encode("utf-8"),
                )
                self._prune_old_dirs(self._rtx_mc_root, sha12)
            return True
        except BaseException:
            shutil.rmtree(stage, ignore_errors=True)
            raise

    def _stage_openrr_archive(self, zip_bytes: bytes, version: str, sha256_hex: str, updated: str, transfer=None) -> bool:
        sha12 = sha256_hex[:12]
        self._openrr_root.mkdir(parents=True, exist_ok=True)
        stage = self._openrr_root / f".stage-{sha12}-{secrets.token_hex(4)}"
        final_dir = self._openrr_root / sha12
        try:
            safe_extract_zip(zip_bytes, stage, skip_prefixes=("otterrr/aco", "openrr-amd/aco"), strip_single_root=False)
            self._verify_archive_compat(stage, "openrr")
            compat_schema = None
            compat_path = stage / "compat.json"
            if compat_path.is_file():
                try:
                    compat_schema = json.loads(compat_path.read_text(encoding="utf-8")).get("layoutSchema")
                except Exception:
                    compat_schema = None
            found = self._find_openrr_stage_layout(stage)
            if not found:
                raise ValueError("OtterRR / OpenRR archive missing valid 64-bit OtterRR.asi + OtterRR/ (or legacy openrr-amd.asi + openrr-amd/).")
            if compat_schema == 2 and found[3] != 2:
                raise ValueError("OtterRR layoutSchema 2 archive missing OtterRR.asi + OtterRR/.")
            with self._lock:
                _begin_update_commit(transfer)
                if final_dir.exists():
                    shutil.rmtree(final_dir)
                os.replace(stage, final_dir)
                ptr = {
                    "dir": sha12,
                    "version": version,
                    "sha256": sha256_hex,
                    "updated": updated,
                    "installedAt": int(time.time()),
                }
                _atomic_write_bytes(
                    self._openrr_root / "active.json",
                    (json.dumps(ptr, ensure_ascii=False, indent=2) + "\n").encode("utf-8"),
                )
                self._prune_old_dirs(self._openrr_root, sha12)
            return True
        except BaseException:
            shutil.rmtree(stage, ignore_errors=True)
            raise

    def _stage_opensr_archive(self, zip_bytes: bytes, version: str, sha256_hex: str, updated: str, transfer=None) -> bool:
        sha12 = sha256_hex[:12]
        self._opensr_root.mkdir(parents=True, exist_ok=True)
        stage = self._opensr_root / f".stage-{sha12}-{secrets.token_hex(4)}"
        final_dir = self._opensr_root / sha12
        try:
            safe_extract_zip(zip_bytes, stage, strip_single_root=False)
            compat_schema = self._verify_archive_compat(stage, "opensr")
            if not self._find_opensr_stage_layout(stage):
                raise ValueError("OpenSR archive missing valid 64-bit opensr-amd.asi or shaders.")
            if compat_schema >= 2:
                for target in ("gfx1200", "gfx1201"):
                    aco_dir = stage / "opensr-amd" / "aco" / target
                    if not aco_dir.is_dir() or not any(p.is_file() and p.suffix.lower() == ".osra" for p in aco_dir.iterdir()):
                        raise ValueError(f"OpenSR layoutSchema 2 archive missing opensr-amd/aco/{target}/*.osra.")
            with self._lock:
                _begin_update_commit(transfer)
                if final_dir.exists():
                    shutil.rmtree(final_dir)
                os.replace(stage, final_dir)
                ptr = {
                    "dir": sha12,
                    "version": version,
                    "sha256": sha256_hex,
                    "updated": updated,
                    "installedAt": int(time.time()),
                }
                _atomic_write_bytes(
                    self._opensr_root / "active.json",
                    (json.dumps(ptr, ensure_ascii=False, indent=2) + "\n").encode("utf-8"),
                )
                self._prune_old_dirs(self._opensr_root, sha12)
            return True
        except BaseException:
            shutil.rmtree(stage, ignore_errors=True)
            raise

    def _stage_camera_filters_archive(
        self, zip_bytes: bytes, version: str, sha256_hex: str, updated: str,
        source: str = "", transfer=None, expected_layout_schema: int = 0, is_7z: bool = False,
    ) -> bool:
        sha12 = sha256_hex[:12]
        self._camera_filters_root.mkdir(parents=True, exist_ok=True)
        stage = self._camera_filters_root / f".stage-{sha12}-{secrets.token_hex(4)}"
        final_dir = self._camera_filters_root / sha12
        try:
            if is_7z:
                safe_extract_7z(zip_bytes, stage, strip_single_root=True)
            else:
                safe_extract_zip(zip_bytes, stage, strip_single_root=True)
            effective_schema = self._verify_archive_compat(stage, "cameraFilters", expected_layout_schema=expected_layout_schema)
            found = self._find_camera_filters_stage_layout(stage)
            if not found:
                raise ValueError("CameraFilters archive missing valid 64-bit CameraFilters.asi.")
            _asi, data_dir = found
            if effective_schema >= 2 and data_dir is None:
                raise ValueError("CameraFilters layoutSchema 2 archive missing CameraFilters/ data directory.")
            with self._lock:
                _begin_update_commit(transfer)
                if final_dir.exists():
                    shutil.rmtree(final_dir)
                os.replace(stage, final_dir)
                ptr = {
                    "dir": sha12,
                    "version": version,
                    "sha256": sha256_hex,
                    "updated": updated,
                    "installedAt": int(time.time()),
                    "layoutSchema": effective_schema,
                    "source": source or "",
                    "bundledAtInstall": self.pkg.camera_filters_version if source else "",
                }
                _atomic_write_bytes(
                    self._camera_filters_root / "active.json",
                    (json.dumps(ptr, ensure_ascii=False, indent=2) + "\n").encode("utf-8"),
                )
                self._prune_old_dirs(self._camera_filters_root, sha12)
            return True
        except BaseException:
            shutil.rmtree(stage, ignore_errors=True)
            raise

    def _stage_dlssnr_archive(
        self, tgz_bytes: bytes, version: str, sha256_hex: str, updated: str, source: str = "",
        transfer=None, before_activation=None,
    ) -> bool:
        sha12 = sha256_hex[:12]
        self._dlssnr_root.mkdir(parents=True, exist_ok=True)
        stage = self._dlssnr_root / f".stage-{sha12}-{secrets.token_hex(4)}"
        final_dir = self._dlssnr_root / sha12
        try:
            safe_extract_tar_gz(
                tgz_bytes,
                stage,
                strip_single_root=True,
                max_bytes=MAX_DLSSNR_EXTRACTED_BYTES,
                max_entries=MAX_DLSSNR_ENTRIES,
            )
            compat_schema = self._verify_archive_compat(stage, "dlssnr")
            if compat_schema >= 2 and (stage / "int4").exists():
                raise ValueError("DLSSNR-AMD layoutSchema 2+ Linux archive must not contain retired int4/ directory.")
            if not (stage / "install.sh").is_file() or not (stage / "dlssnr-amd").is_dir():
                raise ValueError("DLSSNR-AMD archive missing install.sh or dlssnr-amd/.")
            if self.pkg.bits == 64:
                if not _is_valid_pe_file(stage / "reshade" / "dlssnr_amd.addon64", bits=64):
                    raise ValueError("DLSSNR-AMD x86_64 archive missing valid dlssnr_amd.addon64.")
                if not _is_valid_pe_file(stage / "optiscaler" / "asi" / "dlssnr-amd.asi", bits=64):
                    raise ValueError("DLSSNR-AMD x86_64 archive missing valid dlssnr-amd.asi.")
            else:
                if not _is_valid_pe_file(stage / "reshade" / "dlssnr_amd.addon32", bits=32):
                    raise ValueError("DLSSNR-AMD i686 archive missing valid dlssnr_amd.addon32.")

            # Overlay bundled optiscaler/release/ and CJK dlssnr-amd/lang/ so upstream install.sh works seamlessly
            if self.pkg.root:
                bundled_opti_rel = self.pkg.root / "optiscaler" / "release"
                if self.pkg.bits == 64 and bundled_opti_rel.is_dir() and not (stage / "optiscaler" / "release").is_dir():
                    shutil.copytree(bundled_opti_rel, stage / "optiscaler" / "release")
                bundled_lang = self.pkg.root / "dlssnr-amd" / "lang"
                if bundled_lang.is_dir():
                    dst_lang = stage / "dlssnr-amd" / "lang"
                    dst_lang.mkdir(parents=True, exist_ok=True)
                    for root_d, _dirs, files in os.walk(bundled_lang):
                        rel_d = Path(root_d).relative_to(bundled_lang)
                        (dst_lang / rel_d).mkdir(parents=True, exist_ok=True)
                        for fn in files:
                            src_f = Path(root_d) / fn
                            dst_f = dst_lang / rel_d / fn
                            if not dst_f.exists() and not src_f.is_symlink():
                                shutil.copy2(src_f, dst_f)

            required = DLSSNR_REQUIRED_FILES
            if self.pkg.bits == 64:
                required += ("optiscaler/release/OptiScaler.dll",)
            for rel in required:
                if not (stage / rel).is_file():
                    raise ValueError(f"DLSSNR-AMD archive missing {rel}.")

            # Ensure executable scripts/tools have +x
            for exe_rel in ("install.sh", "model-tools/extract_model.sh", "model-tools/delta_weights.py", "int4/dlssnr-int4-weights"):
                p = stage / exe_rel
                if p.is_file() and not p.is_symlink():
                    os.chmod(p, 0o755)

            with self._lock:
                _begin_update_commit(transfer)
                if before_activation is not None:
                    before_activation()
                if final_dir.exists():
                    shutil.rmtree(final_dir)
                os.replace(stage, final_dir)
                ptr = {
                    "dir": sha12,
                    "version": version,
                    "arch": self.pkg.arch,
                    "sha256": sha256_hex,
                    "updated": updated,
                    "installedAt": int(time.time()),
                    "source": source or "",
                    "bundledAtInstall": self.pkg.upstream_version if source else "",
                }
                _atomic_write_bytes(
                    self._dlssnr_root / "active.json",
                    (json.dumps(ptr, ensure_ascii=False, indent=2) + "\n").encode("utf-8"),
                )
                self._prune_old_dirs(self._dlssnr_root, sha12)
            return True
        except BaseException:
            shutil.rmtree(stage, ignore_errors=True)
            raise

    def prepare_dlssnr_install_sh(self) -> Path:
        """Return active hot-updated ``install.sh`` (linking cached user models read-only) or bundled ``install.sh``."""
        ov = self.active_dlssnr_override()
        if not ov:
            return self.pkg.install_sh
        ov_root = ov["path"]
        # Link user's cached model weights from bundled package into active dir without moving/deleting originals
        if self.pkg.root:
            src_models = self.pkg.root / "dlssnr-amd"
            dst_models = ov_root / "dlssnr-amd"
            for name in ("CC_SILVER_AARDWOLD.bin", "CC_SMALL_FP8.bin"):
                s = src_models / name
                d = dst_models / name
                if s.is_file() and not s.is_symlink() and not d.exists():
                    try:
                        os.symlink(s, d)
                    except OSError:
                        shutil.copy2(s, d)
        return ov_root / "install.sh"

    def sync_extracted_models_back(self) -> None:
        """If ``--dll`` extracted new model weights into a hot-updated DLSSNR dir, persist them to package root."""
        ov = self.active_dlssnr_override()
        if not ov or not self.pkg.root:
            return
        ov_models = ov["path"] / "dlssnr-amd"
        pkg_models = self.pkg.root / "dlssnr-amd"
        for name in ("CC_SILVER_AARDWOLD.bin", "CC_SMALL_FP8.bin"):
            src = ov_models / name
            dst = pkg_models / name
            if src.is_file() and not src.is_symlink() and not dst.exists():
                try:
                    pkg_models.mkdir(parents=True, exist_ok=True)
                    shutil.copy2(src, dst)
                except OSError:
                    pass

    def self_update_launcher(
        self,
        include_prerelease: bool = False,
        mirror: str = "",
        proxy: Optional[dict] = None,
        transfer: Optional[UpdateTransfer] = None,
    ) -> dict:
        """Download, verify, and atomically swap Linux launcher files (NEVER touches upstream ``install.sh``)."""
        if not (self.pkg and self.pkg.ok and self.pkg.root and (self.pkg.root / "launcher").is_dir()):
            raise ValueError("Self-update is only available when running from an extracted Linux package.")
        if not self._pkg_dir_writable():
            raise PermissionError("Package folder is read-only; please download the release archive manually.")
        clean_mirror = sanitize_mirror(mirror)
        clean_proxy = sanitize_proxy((proxy or {}).get("mode"), (proxy or {}).get("host"), (proxy or {}).get("port"))
        if _network_disabled():
            raise RuntimeError("Network is disabled.")

        with self._lock:
            if self._manifest_url:
                raise ValueError("In-app launcher self-update is disabled when using a custom update manifest.")
            manifest = self._state.get("manifest") or {}
            fb_tag = self._state.get("fallbackStableTag")
        launcher_info = self._resolve_launcher_candidate(manifest, fb_tag, include_prerelease)
        if not launcher_info.get("available"):
            raise ValueError("Launcher is already up to date.")

        # Resolve exact channel entry containing linuxUpdateUrl + linuxUpdateSha256
        launcher_map = (manifest or {}).get("launcher") or {}
        chosen = None
        for ch in ("prerelease", "stable"):
            cand = launcher_map.get(ch)
            if isinstance(cand, dict) and cand.get("version") == launcher_info.get("latest"):
                chosen = cand
                break
        if not chosen or not chosen.get("linuxUpdateUrl") or not chosen.get("linuxUpdateSha256"):
            raise ValueError("No in-app Linux launcher update archive is published for this version.")

        url = str(chosen["linuxUpdateUrl"])
        expected_sha = str(chosen["linuxUpdateSha256"]).lower()
        if not _is_allowed_manifest_target_url("launcherArchive", url) or not _SHA256_RE.match(expected_sha):
            raise ValueError("Invalid launcher self-update manifest entry.")

        transfer_args = {"transfer": transfer} if transfer is not None else {}
        data = self._download_with_fallback(url, MAX_LAUNCHER_ARCHIVE_BYTES, None, clean_mirror, clean_proxy, **transfer_args)
        actual_sha = hashlib.sha256(data).hexdigest().lower()
        if actual_sha != expected_sha:
            raise ValueError("Launcher update archive SHA-256 mismatch.")
        if transfer is not None:
            transfer.check()
        return self.apply_launcher_tarball(data, launcher_info["latest"], transfer=transfer)

    def apply_launcher_tarball(self, tgz_bytes: bytes, new_version: str, transfer=None) -> dict:
        """Atomically stage and swap a verified Linux launcher update tarball with full rollback on error."""
        root = self.pkg.root
        if not root or not (root / "launcher").is_dir():
            raise ValueError("Package root missing launcher/.")
        tok = secrets.token_hex(4)
        stage = root / f".launcher-stage-{tok}"
        backup = root / f".launcher-backup-{tok}"
        try:
            written = safe_extract_tar_gz(
                tgz_bytes,
                stage,
                allow_re=_LAUNCHER_ALLOWED_RE,
                strip_single_root=False,
                max_bytes=MAX_LAUNCHER_ARCHIVE_BYTES,
                max_entries=200,
            )
            for req in ("launcher/__main__.py", "launcher/updates.py", "launcher/web/app.js", "VERSION"):
                if req not in written:
                    raise ValueError(f"Launcher update archive missing required file: {req}")
            # Pre-swap smoke check: syntax-compile every module, import launcher.app, and when
            # main() is present verify `--version` exits 0 with a recognizable banner (CheckRuns
            # pattern adapted from OpenNR-Installer, MIT).
            subprocess.run(
                [sys.executable, "-IB", "-c",
                 "import contextlib, io, sys; from pathlib import Path; "
                 "[compile(p.read_bytes(), str(p), 'exec') for p in Path('launcher').glob('*.py')]; "
                 "sys.path.insert(0, '.'); import launcher.app as _app\n"
                 "if hasattr(_app, 'main'):\n"
                 "    _buf = io.StringIO()\n"
                 "    with contextlib.redirect_stdout(_buf):\n"
                 "        _rc = _app.main(['--version', '--package', sys.argv[1]])\n"
                 "    _out = _buf.getvalue().strip()\n"
                 "    if _rc != 0 or not any(k in _out for k in ('RedOtter', 'OptiScaler')):\n"
                 "        sys.exit(2)\n",
                 str(root)],
                cwd=stage, check=True, timeout=30, capture_output=True,
            )

            _begin_update_commit(transfer)
            return self._swap_launcher_stage(root, stage, backup, new_version)
        finally:
            shutil.rmtree(stage, ignore_errors=True)

    def _swap_launcher_stage(self, root, stage, backup, new_version):
        try:
            # Backup current launcher/ and root scripts
            backup.mkdir(parents=True, exist_ok=True)
            for fn in _LAUNCHER_ROOT_FILES:
                cur_f = root / fn
                if cur_f.is_file() or cur_f.is_symlink():
                    shutil.copy2(cur_f, backup / fn, follow_symlinks=False)
            (root / "launcher").rename(backup / "launcher")

            # Swap staged files into place
            (stage / "launcher").rename(root / "launcher")
            for fn in ("OptiScalerNR-Launcher.sh", "uninstall.sh", "VERSION"):
                src_f = stage / fn
                if src_f.is_file():
                    mode = 0o755 if fn.endswith(".sh") else 0o644
                    _atomic_write_bytes(root / fn, src_f.read_bytes(), mode=mode)

            # Purge stale __pycache__ so updated .py always loads cleanly
            shutil.rmtree(root / "launcher" / "__pycache__", ignore_errors=True)

            # Atomically update OptiScaler-NR-package.json version only (preserving arch/bits/upstreamVersion/openrrVersion)
            meta_path = root / "OptiScaler-NR-package.json"
            if meta_path.is_file() and not meta_path.is_symlink():
                try:
                    meta = json.loads(meta_path.read_text(encoding="utf-8"))
                    if isinstance(meta, dict):
                        meta["version"] = new_version
                        _atomic_write_bytes(
                            meta_path,
                            (json.dumps(meta, ensure_ascii=False, indent=2) + "\n").encode("utf-8"),
                        )
                except (OSError, ValueError):
                    pass

            return {"ok": True, "version": new_version, "backup": backup.name}
        except BaseException:
            if (backup / "launcher").is_dir():
                self.restore_launcher_backup(root, backup.name)
            else:
                shutil.rmtree(backup, ignore_errors=True)
            raise

    @staticmethod
    def restore_launcher_backup(root: Path, name: str) -> None:
        if not LAUNCHER_BACKUP_RE.fullmatch(name):
            raise ValueError("Invalid launcher backup name.")
        backup = root / name
        if not (backup / "launcher").is_dir():
            raise ValueError("Launcher backup is missing.")
        for fn in _LAUNCHER_ROOT_FILES:
            src, dst = backup / fn, root / fn
            if src.is_symlink():
                dst.unlink(missing_ok=True)
                dst.symlink_to(os.readlink(src))
            elif src.is_file():
                _atomic_write_bytes(dst, src.read_bytes(), src.stat().st_mode & 0o777)
            else:
                dst.unlink(missing_ok=True)
        if (root / "launcher").exists():
            shutil.rmtree(root / "launcher")
        (backup / "launcher").rename(root / "launcher")
        shutil.rmtree(backup, ignore_errors=True)

    def reset(self, target: str, include_prerelease: bool = False) -> dict:
        """Remove a cached hot-update override and fall back to the bundled copy."""
        if target not in ("dlssnr", "openrr", "opensr", "cameraFilters", "rtxRemixMc", "optipatcher", "presetsOverlay"):
            raise ValueError(f"Unsupported reset target: {target}")
        with self._lock:
            if target == "optipatcher":
                for p in (self._optipatcher_path, self._optipatcher_meta):
                    try:
                        if p.exists() or p.is_symlink():
                            p.unlink()
                    except OSError:
                        pass
            elif target == "presetsOverlay":
                try:
                    if self._presets_overlay_path.exists() or self._presets_overlay_path.is_symlink():
                        self._presets_overlay_path.unlink()
                except OSError:
                    pass
            elif target == "openrr":
                shutil.rmtree(self._openrr_root, ignore_errors=True)
            elif target == "opensr":
                shutil.rmtree(self._opensr_root, ignore_errors=True)
            elif target == "cameraFilters":
                shutil.rmtree(self._camera_filters_root, ignore_errors=True)
            elif target == "rtxRemixMc":
                shutil.rmtree(self._rtx_mc_root, ignore_errors=True)
            elif target == "dlssnr":
                shutil.rmtree(self._dlssnr_root, ignore_errors=True)
            return {"reset": target, "status": self.status(include_prerelease=include_prerelease)}
