"""Online launcher version checks and hot-updates (OptiPatcher.asi & presets-overlay.json).

Zero GitHub API rate-limit design:
- Primary source: static ``assets/updates/manifest.json`` on ``raw.githubusercontent.com`` (plus
  ``HEAD https://github.com/.../releases/latest`` 302 Location fallback for stable releases).
- Optional user-supplied HTTPS GitHub mirror prefix with strict SSRF / private-IP / DNS-rebinding /
  redirect validation; direct ``raw.githubusercontent.com`` is tried first for the tiny manifest.
- Mandatory 64-hex SHA-256 verification (fail-closed) + PE64+DLL / schema validation before atomic
  writes into the launcher's isolated cache directory. Never mutates user model weights.
"""
from __future__ import annotations

import datetime
import hashlib
import ipaddress
import json
import os
import re
import socket
import struct
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path
from typing import Optional

from . import presets as presets_mod

REPO_OWNER = "TheAutomatic"
REPO_NAME = "dlss-5-amd-project"
REPO_BRANCH = "v2.0"

MANIFEST_URL = f"https://raw.githubusercontent.com/{REPO_OWNER}/{REPO_NAME}/{REPO_BRANCH}/assets/updates/manifest.json"
RELEASES_LATEST_URL = f"https://github.com/{REPO_OWNER}/{REPO_NAME}/releases/latest"
RELEASES_TAG_PREFIX = f"https://github.com/{REPO_OWNER}/{REPO_NAME}/releases/tag/"

COOLDOWN_SECONDS = 6 * 3600
MAX_JSON_BYTES = 512 * 1024
MAX_ASI_BYTES = 8 * 1024 * 1024
MIN_ASI_BYTES = 4096
MAX_REDIRECTS = 5

_GITHUB_ORIGIN_HOSTS = frozenset({
    "github.com",
    "raw.githubusercontent.com",
    "objects.githubusercontent.com",
    "release-assets.githubusercontent.com",
    "github-releases.githubusercontent.com",
})

_TAG_RE = re.compile(r"^v?([0-9]+(?:\.[0-9]+){2,3}(?:-[0-9A-Za-z][0-9A-Za-z.-]*)?)$")
_SHA256_RE = re.compile(r"^[0-9a-fA-F]{64}$")
_CORE_RE = re.compile(r"^v?([0-9]+)\.([0-9]+)(?:\.([0-9]+))?(?:\.([0-9]+))?(?:-([0-9A-Za-z][0-9A-Za-z.-]*))?(?:\+.*)?$")
_TOKEN_SPLIT_RE = re.compile(r"([0-9]+|[A-Za-z]+)")
_PRERELEASE_RANK = {"dev": 0, "a": 1, "alpha": 1, "b": 2, "beta": 2, "pre": 3, "rc": 4}


def _network_disabled() -> bool:
    return (
        os.environ.get("OPTISCALER_NO_NETWORK", "").strip().lower() in ("1", "true", "yes")
        or os.environ.get("OPTSCALER_NO_NETWORK", "").strip().lower() in ("1", "true", "yes")
    )


# ---------------------------------------------------------------------------
# Natural SemVer + prerelease ordering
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
    """Compare two version strings with natural numeric prerelease order (-1, 0, 1, or None)."""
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
# Mirror sanitization & safe HTTPS transport
# ---------------------------------------------------------------------------

def _is_blocked_ip(ip_str: str) -> bool:
    try:
        ip = ipaddress.ip_address(ip_str.strip("[]"))
    except ValueError:
        return False
    if isinstance(ip, ipaddress.IPv6Address) and ip.ipv4_mapped is not None:
        ip = ip.ipv4_mapped
    # Block private, loopback, link-local, multicast, unspecified, reserved, CGNAT (100.64.0.0/10)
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


def _is_allowed_manifest_target_url(target: str, url: str) -> bool:
    if not isinstance(url, str) or not url.startswith("https://"):
        return False
    if target == "launcher":
        return url.startswith(f"https://github.com/{REPO_OWNER}/{REPO_NAME}/releases/")
    if target == "optipatcher":
        return (
            url.startswith("https://github.com/optiscaler/OptiPatcher/releases/")
            or url.startswith(f"https://github.com/{REPO_OWNER}/{REPO_NAME}/releases/")
        )
    if target in ("launcherOverrides", "presetsOverlay"):
        return (
            url.startswith(f"https://raw.githubusercontent.com/{REPO_OWNER}/{REPO_NAME}/")
            or url.startswith(f"https://github.com/{REPO_OWNER}/{REPO_NAME}/releases/")
        )
    return False


def rewrite_github_url(url: str, mirror: str) -> str:
    if not mirror:
        return url
    parsed = urllib.parse.urlsplit(url)
    if parsed.scheme.lower() == "https" and (parsed.hostname or "").lower() in _GITHUB_ORIGIN_HOSTS:
        return mirror + url
    return url


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def _open_https_once(url: str, method: str, headers: dict, timeout: float, allowed_mirror_host: str):
    parsed = urllib.parse.urlsplit(url)
    if parsed.scheme.lower() != "https":
        raise ValueError("Refusing non-HTTPS URL.")
    host = (parsed.hostname or "").lower()
    allowed_hosts = set(_GITHUB_ORIGIN_HOSTS)
    if allowed_mirror_host:
        allowed_hosts.add(allowed_mirror_host.lower())
    if host not in allowed_hosts:
        raise ValueError(f"Host not allowlisted: {host}")
    if _host_is_private_or_internal(host, resolve_dns=True):
        raise ValueError(f"Refusing private/internal host: {host}")
    req = urllib.request.Request(url, method=method, headers=headers)
    opener = urllib.request.build_opener(_NoRedirect)
    try:
        resp = opener.open(req, timeout=timeout)
        return resp.status, dict(resp.headers.items()), resp
    except urllib.error.HTTPError as e:
        return e.code, dict(e.headers.items()), e


def _http_get_bytes(url: str, max_bytes: int, timeout: float = 15.0, mirror: str = "", etag: str = ""):
    """Fetch HTTPS resource with manual redirect validation and strict byte limit.
    Returns ``(status, bytes_or_None, headers)``.
    """
    clean_mirror = sanitize_mirror(mirror)
    mirror_host = (urllib.parse.urlsplit(clean_mirror).hostname or "").lower() if clean_mirror else ""
    cur_url = rewrite_github_url(url, clean_mirror)
    req_headers = {"User-Agent": "OptiScalerNR-Launcher-Linux"}
    if etag:
        req_headers["If-None-Match"] = etag

    for _ in range(MAX_REDIRECTS + 1):
        status, resp_headers, resp = _open_https_once(cur_url, "GET", req_headers, timeout, mirror_host)
        try:
            if status in (301, 302, 303, 307, 308):
                loc = resp_headers.get("Location") or resp_headers.get("location") or ""
                if not loc:
                    raise ValueError("Redirect missing Location header.")
                nxt = urllib.parse.urljoin(cur_url, loc)
                cur_url = nxt
                # Drop ETag on cross-host redirect
                req_headers.pop("If-None-Match", None)
                continue
            if status == 304:
                return 304, None, resp_headers
            if status != 200:
                raise ValueError(f"HTTP {status}")
            cl = resp_headers.get("Content-Length") or resp_headers.get("content-length")
            if cl and cl.isdigit() and int(cl) > max_bytes:
                raise ValueError("Response exceeds maximum allowed size.")
            chunks = []
            total = 0
            while True:
                buf = resp.read(16384)
                if not buf:
                    break
                total += len(buf)
                if total > max_bytes:
                    raise ValueError("Response stream exceeded maximum allowed size.")
                chunks.append(buf)
            return 200, b"".join(chunks), resp_headers
        finally:
            try:
                resp.close()
            except Exception:
                pass
    raise ValueError("Too many redirects.")


def _head_releases_latest_tag(timeout: float = 10.0, mirror: str = "") -> Optional[str]:
    """Zero-rate-limit stable release check via ``HEAD /releases/latest`` 302 Location."""
    clean_mirror = sanitize_mirror(mirror)
    mirror_host = (urllib.parse.urlsplit(clean_mirror).hostname or "").lower() if clean_mirror else ""
    url = rewrite_github_url(RELEASES_LATEST_URL, clean_mirror)
    status, headers, resp = _open_https_once(url, "HEAD", {"User-Agent": "OptiScalerNR-Launcher-Linux"}, timeout, mirror_host)
    try:
        if status not in (301, 302, 303, 307, 308):
            return None
        loc = headers.get("Location") or headers.get("location") or ""
        marker = f"/{REPO_OWNER}/{REPO_NAME}/releases/tag/"
        idx = loc.find(marker)
        if idx < 0:
            return None
        tag = loc[idx + len(marker):].split("?", 1)[0].split("#", 1)[0].strip("/")
        if _TAG_RE.match(tag):
            return tag
        return None
    finally:
        try:
            resp.close()
        except Exception:
            pass


# ---------------------------------------------------------------------------
# PE64 + DLL verification & file helpers
# ---------------------------------------------------------------------------

def is_valid_asi_pe64(data: bytes) -> bool:
    """Verify ``data`` is a valid 64-bit Windows DLL (AMD64 PE32+ with IMAGE_FILE_DLL)."""
    if not isinstance(data, (bytes, bytearray)):
        return False
    n = len(data)
    if n < MIN_ASI_BYTES or n > MAX_ASI_BYTES or data[:2] != b"MZ":
        return False
    (e_lfanew,) = struct.unpack_from("<I", data, 0x3C)
    if e_lfanew < 0x40 or e_lfanew + 26 > n:
        return False
    if data[e_lfanew:e_lfanew + 4] != b"PE\x00\x00":
        return False
    machine, _sections, _ts, _sym, _nsym, opt_size, chars = struct.unpack_from("<HHIIIHH", data, e_lfanew + 4)
    if machine != 0x8664:
        return False
    if (chars & 0x2000) == 0:  # IMAGE_FILE_DLL
        return False
    if opt_size < 2 or e_lfanew + 24 + 2 > n:
        return False
    (opt_magic,) = struct.unpack_from("<H", data, e_lfanew + 24)
    return opt_magic == 0x020B  # PE32+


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


def _atomic_write_bytes(dest: Path, data: bytes) -> None:
    if dest.is_symlink():
        raise ValueError(f"Refusing to overwrite symlink: {dest}")
    dest.parent.mkdir(parents=True, exist_ok=True)
    fd, tmp = tempfile.mkstemp(prefix=".upd-", dir=str(dest.parent))
    try:
        with os.fdopen(fd, "wb") as f:
            f.write(data)
        os.chmod(tmp, 0o644)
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


# ---------------------------------------------------------------------------
# UpdateManager
# ---------------------------------------------------------------------------

class UpdateManager:
    """Manages cached launcher update status & hot-updates inside an isolated ``cache_dir``."""

    def __init__(self, cache_dir: Path, pkg):
        self.cache_dir = Path(cache_dir)
        self.pkg = pkg
        self._lock = threading.RLock()
        self._state_path = self.cache_dir / "updates-state.json"
        self._optipatcher_path = self.cache_dir / "OptiPatcher.asi"
        self._optipatcher_meta = self.cache_dir / "OptiPatcher.meta.json"
        self._presets_overlay_path = self.cache_dir / "presets-overlay.json"
        self._state = self._load_state()

    def _load_state(self) -> dict:
        try:
            raw = json.loads(self._state_path.read_text(encoding="utf-8"))
            if isinstance(raw, dict):
                return raw
        except (OSError, ValueError):
            pass
        return {}

    def _save_state(self) -> None:
        payload = (json.dumps(self._state, ensure_ascii=False, indent=2, sort_keys=True) + "\n").encode("utf-8")
        _atomic_write_bytes(self._state_path, payload)

    def _bundled_optipatcher_path(self) -> Optional[Path]:
        if self.pkg and self.pkg.root and self.pkg.bits == 64:
            p = self.pkg.root / "optiscaler" / "asi" / "OptiPatcher.asi"
            if p.is_file() and not p.is_symlink():
                return p
        return None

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
                # Prevent stale cache from downgrading a newer package build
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

    def _validate_manifest(self, doc: dict) -> dict:
        if not isinstance(doc, dict) or doc.get("schema") != 1:
            raise ValueError("Unsupported update manifest schema.")
        out = {
            "schema": 1,
            "generated": str(doc.get("generated") or ""),
            "launcher": {},
        }
        launcher = doc.get("launcher")
        if isinstance(launcher, dict):
            for ch in ("stable", "prerelease"):
                item = launcher.get(ch)
                if isinstance(item, dict) and parse_version(item.get("version")):
                    tag = str(item.get("tag") or ("v" + str(item["version"]).lstrip("v")))
                    out["launcher"][ch] = {
                        "version": str(item["version"]).lstrip("v"),
                        "tag": tag,
                        "url": canonical_release_url(tag),
                        "summaryZh": str(item.get("summaryZh") or "")[:240],
                        "summaryEn": str(item.get("summaryEn") or "")[:240],
                    }
        for key in ("optipatcher", "presetsOverlay"):
            item = doc.get(key)
            if not isinstance(item, dict):
                continue
            url = str(item.get("url") or "")
            sha = str(item.get("sha256") or "").lower()
            if not _is_allowed_manifest_target_url(key, url) or not _SHA256_RE.match(sha):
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
        return out

    def _min_version_ok(self, min_ver: str) -> bool:
        if not min_ver:
            return True
        cur = self.pkg.version if self.pkg else ""
        cmp_val = compare_versions(cur, min_ver)
        if cmp_val is None:
            return True  # dev build
        return cmp_val >= 0

    def _resolve_launcher_candidate(self, manifest: dict, fallback_stable_tag: Optional[str], include_prerelease: bool) -> dict:
        cur = (self.pkg.version if self.pkg else "") or ""
        launcher = (manifest or {}).get("launcher") or {}
        stable = dict(launcher["stable"]) if "stable" in launcher else None
        if fallback_stable_tag:
            fb_ver = fallback_stable_tag.lstrip("vV")
            if stable is None or (compare_versions(fb_ver, stable["version"]) or 0) > 0:
                stable = {
                    "version": fb_ver,
                    "tag": fallback_stable_tag if fallback_stable_tag.startswith("v") else "v" + fb_ver,
                    "url": canonical_release_url(fallback_stable_tag),
                    "summaryZh": "",
                    "summaryEn": "",
                }
        pre = dict(launcher["prerelease"]) if "prerelease" in launcher else None
        best = stable
        if include_prerelease and pre is not None:
            if best is None or (compare_versions(pre["version"], best["version"]) or 0) > 0:
                best = pre
        if best is None:
            return {"available": False, "latest": None}
        cmp_val = compare_versions(best["version"], cur)
        avail = bool(cmp_val is not None and cmp_val > 0)
        return {
            "available": avail,
            "latest": best["version"],
            "tag": best["tag"],
            "url": canonical_release_url(best["tag"]),
            "isPrerelease": is_prerelease(best["version"]),
            "summaryZh": best.get("summaryZh") or "",
            "summaryEn": best.get("summaryEn") or "",
        }

    def status(self, include_prerelease: bool = False) -> dict:
        """Instant non-blocking snapshot of launcher & hot-update status."""
        with self._lock:
            manifest = self._state.get("manifest") or {}
            fb_tag = self._state.get("fallbackStableTag")
            launcher_info = self._resolve_launcher_candidate(manifest, fb_tag, include_prerelease)

            # OptiPatcher status (64-bit only)
            op_supported = bool(self.pkg and self.pkg.bits == 64 and self.pkg.has_optiscaler)
            bundled_op = self._bundled_optipatcher_path()
            cached_op = self.active_optipatcher_path()
            active_op = cached_op or bundled_op
            active_op_sha = _sha256_file(active_op) if active_op else ""
            remote_op = manifest.get("optipatcher") if isinstance(manifest, dict) else None
            op_compat = self._min_version_ok((remote_op or {}).get("minLauncherVersion") or "")
            op_avail = bool(
                op_supported
                and remote_op
                and op_compat
                and active_op_sha
                and remote_op.get("sha256")
                and active_op_sha.lower() != remote_op["sha256"].lower()
            )
            op_meta = {}
            if cached_op and self._optipatcher_meta.is_file():
                try:
                    op_meta = json.loads(self._optipatcher_meta.read_text(encoding="utf-8"))
                except (OSError, ValueError):
                    pass

            # Presets overlay status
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
                "launcher": launcher_info,
                "items": {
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

    def check(self, force: bool = False, include_prerelease: bool = False, mirror: str = "") -> dict:
        """Check GitHub for launcher & hot-update metadata (respects 6h cooldown unless ``force``)."""
        clean_mirror = sanitize_mirror(mirror)
        with self._lock:
            now = int(time.time())
            last = int(self._state.get("checkedAt") or 0)
            if not force and last > 0 and (now - last) < COOLDOWN_SECONDS and self._state.get("lastStatus") == "ok":
                return self.status(include_prerelease=include_prerelease)

        if _network_disabled():
            with self._lock:
                self._state["lastStatus"] = "offline"
                self._state["lastError"] = "network disabled"
                return self.status(include_prerelease=include_prerelease)

        manifest = None
        etag_used = self._state.get("manifestEtag") or ""
        new_etag = etag_used
        err_msg = ""

        # Try direct raw.githubusercontent.com first (short timeout) to keep manifest trust pinned
        # even when a mirror is configured; fall back to mirror only on network error.
        attempts = [("", 4.5 if clean_mirror else 12.0)]
        if clean_mirror:
            attempts.append((clean_mirror, 12.0))
        for use_mirror, tout in attempts:
            try:
                st, raw, hdrs = _http_get_bytes(
                    MANIFEST_URL, MAX_JSON_BYTES, timeout=tout, mirror=use_mirror,
                    etag="" if use_mirror else etag_used,
                )
                if st == 304 and self._state.get("manifest"):
                    manifest = self._state["manifest"]
                    err_msg = ""
                    break
                if st == 200 and raw is not None:
                    doc = json.loads(raw.decode("utf-8"))
                    manifest = self._validate_manifest(doc)
                    new_etag = hdrs.get("ETag") or hdrs.get("etag") or ""
                    err_msg = ""
                    break
            except Exception as e:
                err_msg = str(e)

        # Zero-rate-limit HEAD /releases/latest fallback for stable tag
        fb_tag = None
        for use_mirror, tout in attempts:
            try:
                fb_tag = _head_releases_latest_tag(timeout=tout, mirror=use_mirror)
                if fb_tag:
                    break
            except Exception:
                pass

        with self._lock:
            if manifest is not None or fb_tag is not None:
                if manifest is not None:
                    self._state["manifest"] = manifest
                    if new_etag:
                        self._state["manifestEtag"] = new_etag
                if fb_tag is not None:
                    self._state["fallbackStableTag"] = fb_tag
                self._state["checkedAt"] = int(time.time())
                self._state["lastStatus"] = "ok"
                self._state["lastError"] = ""
            else:
                self._state["lastStatus"] = "offline" if err_msg else "error"
                self._state["lastError"] = err_msg or "Unable to reach GitHub."
            self._save_state()
            return self.status(include_prerelease=include_prerelease)

    def apply(self, target: str, mirror: str = "", include_prerelease: bool = False) -> dict:
        """Download, SHA-256 verify, validate, and atomically apply a hot-update target."""
        if target not in ("optipatcher", "presetsOverlay", "all"):
            raise ValueError(f"Unsupported update target: {target}")
        clean_mirror = sanitize_mirror(mirror)
        if _network_disabled():
            raise RuntimeError("Network is disabled.")

        # Refresh manifest first if we don't have one cached yet
        if not self._state.get("manifest"):
            self.check(force=True, include_prerelease=include_prerelease, mirror=clean_mirror)

        targets = ["optipatcher", "presetsOverlay"] if target == "all" else [target]
        updated = []
        skipped = []
        errors = {}

        for item_key in targets:
            try:
                changed = self._apply_one(item_key, clean_mirror)
                if changed:
                    updated.append(item_key)
                else:
                    skipped.append(item_key)
            except Exception as e:
                if target != "all":
                    raise
                errors[item_key] = str(e)

        return {
            "updated": updated,
            "skipped": skipped,
            "errors": errors,
            "status": self.status(include_prerelease=include_prerelease),
        }

    def _apply_one(self, item_key: str, clean_mirror: str) -> bool:
        with self._lock:
            manifest = self._state.get("manifest") or {}
            spec = manifest.get(item_key)
        if not isinstance(spec, dict):
            raise ValueError(f"No manifest entry for {item_key}. Check for updates first.")
        if not self._min_version_ok(spec.get("minLauncherVersion") or ""):
            raise ValueError(f"{item_key} requires launcher >= {spec['minLauncherVersion']}.")

        url = spec["url"]
        expected_sha = spec["sha256"].lower()
        if not _is_allowed_manifest_target_url(item_key, url) or not _SHA256_RE.match(expected_sha):
            raise ValueError("Invalid manifest entry URL or SHA-256.")

        def _download_with_fallback(max_bytes: int, timeout: float) -> bytes:
            try:
                st, payload, _ = _http_get_bytes(url, max_bytes, timeout=timeout, mirror=clean_mirror)
                if st == 200 and payload is not None:
                    return payload
                raise RuntimeError(f"HTTP {st}")
            except Exception:
                if not clean_mirror:
                    raise
                st, payload, _ = _http_get_bytes(url, max_bytes, timeout=timeout, mirror="")
                if st == 200 and payload is not None:
                    return payload
                raise RuntimeError(f"HTTP {st}")

        if item_key == "optipatcher":
            if not (self.pkg and self.pkg.bits == 64 and self.pkg.has_optiscaler):
                raise ValueError("OptiPatcher is only supported on 64-bit (x86_64) packages.")
            active_op = self.active_optipatcher_path() or self._bundled_optipatcher_path()
            if active_op and _sha256_file(active_op).lower() == expected_sha:
                return False
            data = _download_with_fallback(MAX_ASI_BYTES, 25.0)
            actual_sha = hashlib.sha256(data).hexdigest().lower()
            if actual_sha != expected_sha:
                raise ValueError("OptiPatcher.asi SHA-256 mismatch (upstream rolling build may have updated; awaiting manifest checksum refresh).")
            if not is_valid_asi_pe64(data):
                raise ValueError("Downloaded OptiPatcher.asi failed 64-bit DLL PE validation.")
            with self._lock:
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
            cur_path = self.active_presets_overlay_path()
            if cur_path and _sha256_file(cur_path).lower() == expected_sha:
                return False
            data = _download_with_fallback(MAX_JSON_BYTES, 15.0)
            actual_sha = hashlib.sha256(data).hexdigest().lower()
            if actual_sha != expected_sha:
                raise ValueError("Presets overlay SHA-256 mismatch.")
            doc = json.loads(data.decode("utf-8"))
            if presets_mod.validate_overlay(doc) is None:
                raise ValueError("Downloaded presets overlay failed schema validation.")
            if int(doc.get("revision") or 0) <= presets_mod.BASE_REVISION and not (doc.get("presets") or []):
                return False
            with self._lock:
                _atomic_write_bytes(self._presets_overlay_path, data)
            return True

        raise ValueError(f"Unknown target: {item_key}")

    def reset(self, target: str, include_prerelease: bool = False) -> dict:
        """Remove a cached hot-update override and fall back to the bundled copy."""
        if target not in ("optipatcher", "presetsOverlay"):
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
            return {"reset": target, "status": self.status(include_prerelease=include_prerelease)}
