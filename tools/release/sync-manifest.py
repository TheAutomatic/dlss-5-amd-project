#!/usr/bin/env python3
"""Sync assets/updates/manifest.json from upstream GitHub Releases (Python 3 stdlib only).

Designed for GitHub Actions (.github/workflows/sync-manifest.yml) triggered by either
repository_dispatch (instant on upstream release) or 30-min cron polling.

Safety invariants:
- Never modifies `components.optiscaler`; `launcher` only follows this repo's own published releases.
- Never silently downgrades `layoutSchema` or removes `minLauncherVersion`.
- Validates archive payloads fail-closed (PE64 headers, required paths for layoutSchema 2,
  and SHA-256 digest match against GitHub API digest / .sha256 sidecar when present).
- Idempotent: only updates `generated` and writes manifest.json when a real change occurred.
"""
from __future__ import annotations

import argparse
import copy
import datetime as dt
import hashlib
import io
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile
import urllib.error
import urllib.parse
import urllib.request
import zipfile
from pathlib import Path
from typing import Any, Callable, Optional

USER_AGENT = "RedOtter-ManifestSync/1.0"
ALLOWED_DOWNLOAD_HOSTS = frozenset({
    "api.github.com",
    "github.com",
    "objects.githubusercontent.com",
    "release-assets.githubusercontent.com",
    "github-releases.githubusercontent.com",
})
SHA256_RE = re.compile(r"^[0-9a-f]{64}$")
FORBIDDEN_FILE_RE = re.compile(
    r"^(nvngx.*\.dll|dlssnr_amd_pass.*\.dll|dlssnr_on_amd_weights\.bin|"
    r"dlssnr(?:-int4|-small)?\.bin|"
    r"CC_(?:SMALL_FP8|SMALL_FP8_EXPERIMENTAL|SMALL_FP8_OPTIMIZED|SMALL_FP8_OPTIMIZED_RDNA4|SMALL_FP8_OPTIMIZED_INT4|"
    r"SMALL_FP8_OPTIMIZED_INT4_SINK|SILVER_AARDWOLD|SILVER_AARDWOLD_OPTIMIZED|SILVER_AARDWOLD_OPTIMIZED_RDNA4|"
    r"SILVER_AARDWOLD_OPTIMIZED_INT4)\.bin|pipeline\.cache|version\.dll|dlssnr_on_amd_setup\.exe)$",
    re.I,
)
MAX_API_BYTES = 4 * 1024 * 1024
MAX_ASSET_BYTES = 512 * 1024 * 1024

COMPONENT_ORDER = (
    "launcher",
    "optipatcher",
    "dlssnr",
    "openrr",
    "opensr",
    "cameraFilters",
    "rtxRemixMc",
    "redrt",
)

UPSTREAM_REPOS = {
    "optipatcher": ("optiscaler", "OptiPatcher"),
    "dlssnr": ("TheAutomatic", "DLSSNR-AMD"),
    "openrr": ("TheAutomatic", "OtterRR"),
    "opensr": ("TheAutomatic", "OpenSR-ACO"),
    "cameraFilters": ("D-PhoebeFOX", "CameraFilters"),
    "rtxRemixMc": ("TheAutomatic", "rtx-remix-minecraft-amd-patch"),
    "redrt": ("TheAutomatic", "RedRT"),
}


LAUNCHER_REPO = ("TheAutomatic", "dlss-5-amd-project")
# (manifest field prefix, release asset name) of the launcher self-update archives.
LAUNCHER_UPDATE_ASSETS = (
    ("win", "OptiScalerNR-Launcher-Update-Windows.zip"),
    ("linux", "OptiScalerNR-Launcher-Update-Linux.tar.gz"),
)


def utc_today() -> str:
    return dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%d")


def iso_date_prefix(val: Optional[str]) -> str:
    if isinstance(val, str) and len(val) >= 10 and re.match(r"^\d{4}-\d{2}-\d{2}", val):
        return val[:10]
    return utc_today()


def strip_v_prefix(tag: str) -> str:
    t = (tag or "").strip()
    if len(t) >= 2 and t[0] in ("v", "V") and t[1].isdigit():
        return t[1:]
    return t


def parse_api_digest(asset: dict) -> str:
    raw = str(asset.get("digest") or "").strip().lower()
    if raw.startswith("sha256:"):
        h = raw[7:].strip()
        if SHA256_RE.match(h):
            return h
    return ""


def is_valid_pe64(data: bytes) -> bool:
    if len(data) < 0x100 or data[:2] != b"MZ":
        return False
    (pe_off,) = struct.unpack_from("<I", data, 0x3C)
    if pe_off <= 0 or pe_off + 6 > len(data) or data[pe_off : pe_off + 4] != b"PE\x00\x00":
        return False
    (machine,) = struct.unpack_from("<H", data, pe_off + 4)
    return machine == 0x8664


def is_valid_pe32(data: bytes) -> bool:
    if len(data) < 0x100 or data[:2] != b"MZ":
        return False
    (pe_off,) = struct.unpack_from("<I", data, 0x3C)
    if pe_off <= 0 or pe_off + 26 > len(data) or data[pe_off : pe_off + 4] != b"PE\x00\x00":
        return False
    (machine,) = struct.unpack_from("<H", data, pe_off + 4)
    (opt_magic,) = struct.unpack_from("<H", data, pe_off + 24)
    return machine == 0x014C and opt_magic == 0x010B


DLSSNR_WIN32_COMPAT_FILES = (
    "reshade/reshade32.dll",
    "reshade/dlssnr_amd.addon32",
    "reshade/vk-override/implicit_layer/reshade32.json",
    "dxvk/x86/d3d9.dll",
    "dxvk/x86/dxgi.dll",
    "vulkan/x86/vulkan-1.dll",
    "vulkan/x86/vulkan-loader-license.txt",
    "vulkan/x86/vulkan-loader-patches.diff",
)
DLSSNR_WIN32_COMPAT_PE_FILES = frozenset({
    "reshade/reshade32.dll",
    "reshade/dlssnr_amd.addon32",
    "dxvk/x86/d3d9.dll",
    "dxvk/x86/dxgi.dll",
    "vulkan/x86/vulkan-1.dll",
})


def validate_https_url(url: str) -> str:
    parsed = urllib.parse.urlparse(url)
    host = (parsed.hostname or "").lower()
    if parsed.scheme != "https" or host not in ALLOWED_DOWNLOAD_HOSTS:
        raise ValueError(f"Disallowed URL or host: {url}")
    return url


class _SafeRedirectHandler(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        resolved = urllib.parse.urljoin(req.full_url, newurl)
        validate_https_url(resolved)
        next_req = super().redirect_request(req, fp, code, msg, headers, resolved)
        if next_req is not None:
            # Strip GitHub Authorization header when redirecting off api.github.com / github.com
            next_host = (urllib.parse.urlparse(resolved).hostname or "").lower()
            if next_host not in ("api.github.com", "github.com"):
                next_req.remove_header("Authorization")
                next_req.remove_header("authorization")
        return next_req


class GitHubClient:
    def __init__(self, token: Optional[str] = None, timeout: float = 30.0):
        self.token = (token or os.environ.get("GITHUB_TOKEN") or "").strip()
        self.timeout = timeout
        self._opener = urllib.request.build_opener(_SafeRedirectHandler())

    def _headers(self, url: str, accept: str) -> dict[str, str]:
        h = {"User-Agent": USER_AGENT, "Accept": accept}
        host = (urllib.parse.urlparse(url).hostname or "").lower()
        if self.token and host in ("api.github.com", "github.com"):
            h["Authorization"] = f"Bearer {self.token}"
        return h

    def get_json(self, url: str) -> Any:
        validate_https_url(url)
        req = urllib.request.Request(url, headers=self._headers(url, "application/vnd.github+json"))
        with self._opener.open(req, timeout=self.timeout) as resp:
            data = resp.read(MAX_API_BYTES + 1)
            if len(data) > MAX_API_BYTES:
                raise ValueError(f"API response exceeded limit: {url}")
            return json.loads(data.decode("utf-8"))

    def download_to_file(self, url: str, dest: Path) -> str:
        validate_https_url(url)
        req = urllib.request.Request(url, headers=self._headers(url, "application/octet-stream"))
        h = hashlib.sha256()
        total = 0
        with self._opener.open(req, timeout=max(self.timeout, 120.0)) as resp, dest.open("wb") as out:
            while True:
                chunk = resp.read(1024 * 1024)
                if not chunk:
                    break
                total += len(chunk)
                if total > MAX_ASSET_BYTES:
                    raise ValueError(f"Asset exceeded max size ({MAX_ASSET_BYTES} B): {url}")
                h.update(chunk)
                out.write(chunk)
        return h.hexdigest().lower()

    def get_text(self, url: str, max_bytes: int = 65536) -> str:
        validate_https_url(url)
        req = urllib.request.Request(url, headers=self._headers(url, "application/octet-stream"))
        with self._opener.open(req, timeout=self.timeout) as resp:
            return resp.read(max_bytes).decode("utf-8", errors="replace")


def pick_latest_release(releases: list[dict]) -> Optional[dict]:
    """Select the newest published non-draft release (including prereleases, matching RedOtter components)."""
    for rel in releases or ():
        if not isinstance(rel, dict):
            continue
        if rel.get("draft"):
            continue
        if not rel.get("tag_name"):
            continue
        return rel
    return None


def find_sidecar_sha256(client: GitHubClient, assets: list[dict], asset_name: str) -> str:
    target = asset_name.lower()
    for a in assets:
        nm = str(a.get("name") or "")
        if nm.lower() == target + ".sha256" and a.get("browser_download_url"):
            try:
                txt = client.get_text(str(a["browser_download_url"]))
                m = re.search(r"\b([0-9a-fA-F]{64})\b", txt)
                if m:
                    return m.group(1).lower()
            except Exception:
                return ""
    return ""


def download_and_verify_asset(
    client: GitHubClient,
    asset: dict,
    assets_list: list[dict],
    tmp_dir: Path,
    validator: Optional[Callable[[Path], None]] = None,
) -> tuple[str, str]:
    url = str(asset.get("browser_download_url") or "").strip()
    name = str(asset.get("name") or "").strip()
    if not url or not name:
        raise ValueError("Release asset missing name or browser_download_url")
    validate_https_url(url)
    expected_digest = parse_api_digest(asset)
    sidecar_digest = find_sidecar_sha256(client, assets_list, name)
    if expected_digest and sidecar_digest and expected_digest != sidecar_digest:
        raise ValueError(f"Digest mismatch between GitHub API and .sha256 sidecar for {name}")
    want_digest = expected_digest or sidecar_digest

    dest = tmp_dir / re.sub(r"[^A-Za-z0-9._-]+", "_", name)
    actual = client.download_to_file(url, dest)
    if want_digest and actual != want_digest:
        raise ValueError(f"SHA-256 mismatch for {name}: expected {want_digest}, got {actual}")
    if validator is not None:
        validator(dest)
    return url, actual


def _zip_entries(path: Path) -> tuple[dict[str, str], zipfile.ZipFile]:
    zf = zipfile.ZipFile(path, "r")
    by_lower: dict[str, str] = {}
    for info in zf.infolist():
        if info.is_dir():
            continue
        rel = info.filename.replace("\\", "/").lstrip("/")
        by_lower[rel.lower()] = info.filename
    return by_lower, zf


def _read_compat_schema(by_lower: dict[str, str], zf: zipfile.ZipFile) -> Optional[int]:
    for low, orig in by_lower.items():
        if low == "compat.json" or low.endswith("/compat.json"):
            try:
                doc = json.loads(zf.read(orig).decode("utf-8"))
                ls = doc.get("layoutSchema")
                if isinstance(ls, int):
                    return ls
            except Exception:
                raise ValueError("Invalid compat.json inside archive")
    return None


def validate_optipatcher_file(path: Path) -> None:
    if not is_valid_pe64(path.read_bytes()):
        raise ValueError("OptiPatcher.asi is not a valid AMD64 PE file")


def validate_openrr_zip(path: Path, expected_schema: int) -> None:
    by_lower, zf = _zip_entries(path)
    try:
        compat_schema = _read_compat_schema(by_lower, zf)
        if compat_schema is not None and compat_schema != expected_schema:
            raise ValueError(f"openrr compat.json layoutSchema={compat_schema} != expected {expected_schema}")
        if expected_schema >= 2:
            asi_key = next((k for k in by_lower if k in ("optiscaler/plugins/otterrr.asi", "otterrr.asi")), None)
            has_legacy = any(k in ("optiscaler/plugins/openrr-amd.asi", "openrr-amd.asi") for k in by_lower)
            has_shaders = any(k.startswith("otterrr/shaders/") for k in by_lower)
            if not asi_key or not has_shaders or has_legacy:
                raise ValueError("openrr layoutSchema 2 archive must contain OtterRR.asi + OtterRR/shaders/ without legacy openrr-amd.asi")
            if not is_valid_pe64(zf.read(by_lower[asi_key])):
                raise ValueError("OtterRR.asi inside archive is not a valid AMD64 PE file")
        else:
            asi_key = next((k for k in by_lower if k in ("optiscaler/plugins/openrr-amd.asi", "openrr-amd.asi")), None)
            has_shaders = any(k.startswith("openrr-amd/shaders/") for k in by_lower)
            if not asi_key or not has_shaders:
                raise ValueError("openrr layoutSchema 1 archive missing openrr-amd.asi or openrr-amd/shaders/")
            if not is_valid_pe64(zf.read(by_lower[asi_key])):
                raise ValueError("openrr-amd.asi inside archive is not a valid AMD64 PE file")
    finally:
        zf.close()


def validate_dlssnr_win64_zip(path: Path, expected_schema: int) -> bool:
    by_lower, zf = _zip_entries(path)
    try:
        for low in by_lower:
            base = low.rsplit("/", 1)[-1]
            if FORBIDDEN_FILE_RE.match(base):
                raise ValueError(f"dlssnr win64 zip contains forbidden file: {by_lower[low]}")
        compat_schema = _read_compat_schema(by_lower, zf)
        if compat_schema is not None and compat_schema != expected_schema:
            raise ValueError(f"dlssnr win64 compat.json layoutSchema={compat_schema} != expected {expected_schema}")
        asi_key = next((k for k in by_lower if k.endswith("/dlssnr-amd.asi") or k == "dlssnr-amd.asi"), None)
        if not asi_key or not is_valid_pe64(zf.read(by_lower[asi_key])):
            raise ValueError("dlssnr win64 zip missing valid AMD64 dlssnr-amd.asi")
        if expected_schema >= 2:
            has_rdna4 = any(k.endswith("dlssnr-amd/aco/rdna4/d3d12_outer.nra") for k in by_lower)
            has_rdna3 = any(k.endswith("dlssnr-amd/aco/rdna3/d3d12_outer.nra") for k in by_lower)
            if not (has_rdna4 and has_rdna3):
                raise ValueError(f"dlssnr layoutSchema {expected_schema} win64 zip missing dlssnr-amd/aco/{{rdna4,rdna3}}/d3d12_outer.nra")
            if any(k.endswith("dlssnr-amd/aco/d3d12_outer.nra") for k in by_lower):
                raise ValueError(f"dlssnr layoutSchema {expected_schema} win64 zip contains legacy dlssnr-amd/aco/d3d12_outer.nra")
        if expected_schema >= 3:
            req3 = (
                "model-tools/gpu-ids.txt",
                "cc_small_fp8_optimized/cc_small_fp8_optimized.delta",
                "cc_small_fp8_optimized/cc_small_fp8_optimized.bin.sha256",
                "cc_small_fp8_optimized/rdna3/cc_small_fp8_optimized.delta",
                "cc_small_fp8_optimized/rdna3/cc_small_fp8_optimized.bin.sha256",
                "cc_silver_aardwold_optimized/cc_silver_aardwold_optimized.delta",
                "cc_silver_aardwold_optimized/cc_silver_aardwold_optimized.bin.sha256",
                "cc_silver_aardwold_optimized/rdna3/cc_silver_aardwold_optimized.delta",
                "cc_silver_aardwold_optimized/rdna3/cc_silver_aardwold_optimized.bin.sha256",
            )
            for req in req3:
                if not any(k == req or k.endswith("/" + req) for k in by_lower):
                    raise ValueError(f"dlssnr layoutSchema {expected_schema} win64 zip missing {req}")
            for banned in ("dlssnr-amd/aco/rdna4/int4/", "dlssnr-amd/cc_small_fp8_optimized-performance/"):
                if any(banned in k for k in by_lower):
                    raise ValueError(f"dlssnr layoutSchema {expected_schema} win64 zip contains retired path {banned}")
        # Return True iff all 8 32-bit compat files are bundled with valid PE32 headers.
        for rel in DLSSNR_WIN32_COMPAT_FILES:
            key = next((k for k in by_lower if k == rel or k.endswith("/" + rel)), None)
            if not key:
                return False
            if rel in DLSSNR_WIN32_COMPAT_PE_FILES and not is_valid_pe32(zf.read(by_lower[key])):
                return False
        return True
    finally:
        zf.close()


def validate_dlssnr_linux64_tar(path: Path) -> None:
    with tarfile.open(path, "r:gz") as tf:
        members = tf.getmembers()
        file_members = [m for m in members if m.isfile()]
        names = [m.name.replace("\\", "/").lstrip("/").lower() for m in file_members]
        for n in names:
            base = n.rsplit("/", 1)[-1]
            if FORBIDDEN_FILE_RE.match(base):
                raise ValueError(f"dlssnr linux64 tar.gz contains forbidden file: {n}")
        has_asi = any(n.endswith("/dlssnr-amd.asi") or n == "dlssnr-amd.asi" for n in names)
        has_install = any(n.endswith("/install.sh") or n == "install.sh" for n in names)
        if not (has_asi and has_install):
            raise ValueError("dlssnr linux64 tar.gz missing dlssnr-amd.asi or install.sh")
        compat_schema = None
        for m in file_members:
            norm = m.name.replace("\\", "/").lstrip("/").lower()
            if norm == "compat.json" or norm.endswith("/compat.json"):
                fp = tf.extractfile(m)
                if fp is not None:
                    try:
                        doc = json.loads(fp.read().decode("utf-8"))
                        ls = doc.get("layoutSchema")
                        if isinstance(ls, int):
                            compat_schema = ls
                    except Exception:
                        raise ValueError("Invalid compat.json inside linux64 tar.gz")
                break
        if compat_schema is not None and compat_schema >= 2:
            all_paths = [m.name.replace("\\", "/").lstrip("/").lower() for m in members]
            for p in all_paths:
                parts = [seg for seg in p.split("/") if seg]
                if "int4" in parts:
                    raise ValueError(f"dlssnr linux64 layoutSchema {compat_schema} tar.gz contains retired int4/ entry: {p}")


def validate_opensr_zip(path: Path, expected_schema: int = 1) -> None:
    by_lower, zf = _zip_entries(path)
    try:
        compat_schema = _read_compat_schema(by_lower, zf)
        if compat_schema is not None and compat_schema != expected_schema:
            raise ValueError(f"opensr compat.json layoutSchema={compat_schema} != expected {expected_schema}")
        if expected_schema >= 2:
            if compat_schema is None:
                raise ValueError("opensr layoutSchema 2 archive missing compat.json")
            for target in ("gfx1200", "gfx1201"):
                prefix = f"opensr-amd/aco/{target}/"
                if not any(k.startswith(prefix) and k.endswith(".osra") for k in by_lower):
                    raise ValueError(f"opensr layoutSchema 2 archive missing {prefix}*.osra")
        asi_key = next((k for k in by_lower if k in ("optiscaler/plugins/opensr-amd.asi", "opensr-amd.asi")), None)
        has_shaders = any(k.startswith("opensr-amd/shaders/") for k in by_lower)
        if not asi_key or not has_shaders or not is_valid_pe64(zf.read(by_lower[asi_key])):
            raise ValueError("opensr zip missing valid opensr-amd.asi or opensr-amd/shaders/")
    finally:
        zf.close()


def validate_camera_filters_zip(path: Path, expected_schema: int = 1) -> None:
    by_lower, zf = _zip_entries(path)
    try:
        compat_schema = _read_compat_schema(by_lower, zf)
        if compat_schema is not None and compat_schema != expected_schema:
            raise ValueError(f"cameraFilters compat.json layoutSchema={compat_schema} != expected {expected_schema}")
        asi_key = next((k for k in by_lower if k.endswith("/camerafilters.asi") or k == "camerafilters.asi"), None)
        if not asi_key or not is_valid_pe64(zf.read(by_lower[asi_key])):
            raise ValueError("cameraFilters zip missing valid AMD64 CameraFilters.asi")
        if expected_schema >= 2:
            if compat_schema is None:
                raise ValueError("cameraFilters layoutSchema 2 archive missing compat.json")
            has_data = any(
                (k.startswith("camerafilters/") or k.startswith("plugins/camerafilters/") or k.startswith("optiscaler/plugins/camerafilters/"))
                and not k.endswith("/compat.json")
                for k in by_lower
            )
            if not has_data:
                raise ValueError("cameraFilters layoutSchema 2 archive missing CameraFilters/ data directory")
    finally:
        zf.close()


def validate_rtx_mc_zip(path: Path, expected_schema: int = 1) -> None:
    by_lower, zf = _zip_entries(path)
    try:
        compat_schema = _read_compat_schema(by_lower, zf)
        if compat_schema is not None and compat_schema != expected_schema:
            raise ValueError(f"rtxRemixMc compat.json layoutSchema={compat_schema} != expected {expected_schema}")
        if expected_schema >= 2 and compat_schema is None:
            raise ValueError("rtxRemixMc layoutSchema 2 archive missing compat.json")
        dll_key = next((k for k in by_lower if k.endswith("/remixbridge.dll") or k == "remixbridge.dll"), None)
        if not dll_key or not is_valid_pe64(zf.read(by_lower[dll_key])):
            raise ValueError("rtxRemixMc zip missing valid AMD64 remixbridge.dll")
    finally:
        zf.close()


def validate_redrt_zip(path: Path) -> None:
    by_lower, zf = _zip_entries(path)
    try:
        dll_key = next((k for k in by_lower if k.endswith(".dll")), None)
        json_key = next((k for k in by_lower if k.endswith(".json")), None)
        if not dll_key or not json_key or not is_valid_pe64(zf.read(by_lower[dll_key])):
            raise ValueError("redrt zip missing valid AMD64 layer DLL or JSON manifest")
    finally:
        zf.close()


def select_dlssnr_assets(assets: list[dict]) -> dict[str, Optional[dict]]:
    win64_ro = win64_slim = win64_full = win32 = None
    lin64_ro = lin64_slim = lin64_full = lin32 = None
    for a in assets or ():
        name = str(a.get("name") or "")
        low = name.lower()
        if "lang-cjk" in low or "optiscaler" in low or low.endswith(".sha256"):
            continue
        if low.endswith(".zip"):
            if "linux" in low:
                continue
            if "i686" in low or "win32" in low or "x86." in low:
                win32 = win32 or a
            elif low.startswith("redotter-dlssnr-win64-"):
                win64_ro = a
            elif "launcher" in low and ("x86_64" in low or "x64" in low or "win64" in low):
                win64_slim = a
            elif "x86_64" in low or "x64" in low or "win64" in low:
                win64_full = win64_full or a
        elif low.endswith(".tar.gz"):
            if "windows" in low or "win64" in low or "win32" in low:
                continue
            if "i686" in low:
                lin32 = lin32 or a
            elif low.startswith("redotter-dlssnr-linux64-"):
                lin64_ro = a
            elif "launcher" in low and ("x86_64" in low or "linux64" in low):
                lin64_slim = a
            elif "x86_64" in low or "linux64" in low:
                lin64_full = lin64_full or a
    return {
        "win64": win64_ro or win64_slim or win64_full,
        "win32": win32,
        "linux64": lin64_ro or lin64_slim or lin64_full,
        "linux32": lin32,
    }


def _match_single_asset(assets: list[dict], pattern: str) -> Optional[dict]:
    rx = re.compile(pattern, re.I)
    for a in assets or ():
        name = str(a.get("name") or "")
        if name.lower().endswith(".sha256"):
            continue
        if rx.match(name):
            return a
    return None


def sync_optipatcher(client: GitHubClient, cur: dict, tmp_dir: Path) -> dict:
    owner, repo = UPSTREAM_REPOS["optipatcher"]
    rel = client.get_json(f"https://api.github.com/repos/{owner}/{repo}/releases/tags/rolling")
    if not isinstance(rel, dict) or rel.get("draft"):
        raise ValueError("OptiPatcher rolling release unavailable or draft")
    assets = rel.get("assets") or []
    asset = _match_single_asset(assets, r"^OptiPatcher\.asi$")
    if not asset:
        raise ValueError("OptiPatcher.asi asset not found in rolling release")
    api_digest = parse_api_digest(asset)
    url = str(asset.get("browser_download_url") or "")
    updated = iso_date_prefix(asset.get("updated_at") or rel.get("published_at"))
    cur_sha = str(cur.get("sha256") or "").lower()
    if url == cur.get("url") and SHA256_RE.match(cur_sha):
        if api_digest and api_digest == cur_sha:
            out = copy.deepcopy(cur)
            out["updated"] = updated
            return out
        if not api_digest and updated == cur.get("updated"):
            return copy.deepcopy(cur)
    url, sha = download_and_verify_asset(client, asset, assets, tmp_dir, validate_optipatcher_file)
    out = copy.deepcopy(cur)
    out["version"] = cur.get("version") or "v0.42-rolling"
    out["updated"] = updated
    out["url"] = url
    out["sha256"] = sha
    out["minLauncherVersion"] = cur.get("minLauncherVersion") or "2.1.1-alpha4"
    return out


def sync_dlssnr(client: GitHubClient, cur: dict, tmp_dir: Path) -> tuple[dict, str]:
    owner, repo = UPSTREAM_REPOS["dlssnr"]
    releases = client.get_json(f"https://api.github.com/repos/{owner}/{repo}/releases?per_page=10")
    rel = pick_latest_release(releases)
    if not rel:
        raise ValueError("No published release found for dlssnr")
    tag = str(rel["tag_name"])
    ver = strip_v_prefix(tag)
    assets = rel.get("assets") or []
    picked = select_dlssnr_assets(assets)
    if not picked["win64"] or not picked["linux64"]:
        raise ValueError(f"dlssnr release {tag} missing required win64 or linux64 asset")

    expected_schema = int(cur.get("layoutSchema") or 3)
    min_ver = cur.get("minLauncherVersion") or ("2.3.8-alpha1" if expected_schema >= 3 else ("2.3.1-alpha1" if expected_schema >= 2 else "2.2.0-alpha2"))
    out = copy.deepcopy(cur)
    out["version"] = ver
    out["layoutSchema"] = expected_schema
    out["updated"] = iso_date_prefix(rel.get("published_at"))
    out["releaseUrl"] = f"https://github.com/{owner}/{repo}/releases/tag/{tag}"
    out["minLauncherVersion"] = min_ver

    win64_bundles_win32 = False

    def _validate_win64(p: Path) -> None:
        nonlocal win64_bundles_win32
        win64_bundles_win32 = validate_dlssnr_win64_zip(p, expected_schema)

    slot_specs = [
        ("win64", "win64Url", "win64Sha256", _validate_win64),
        ("win32", "win32Url", "win32Sha256", None),
        ("linux64", "linux64Url", "linux64Sha256", validate_dlssnr_linux64_tar),
        ("linux32", "linux32Url", "linux32Sha256", None),
    ]
    for slot, url_key, sha_key, validator in slot_specs:
        if slot == "win32" and win64_bundles_win32:
            out.pop("win32Url", None)
            out.pop("win32Sha256", None)
            continue
        asset = picked[slot]
        if not asset:
            if slot in ("win32", "linux32"):
                out.pop(url_key, None)
                out.pop(sha_key, None)
            continue
        url = str(asset.get("browser_download_url") or "")
        api_digest = parse_api_digest(asset)
        cur_sha = str(cur.get(sha_key) or "").lower()
        if url == cur.get(url_key) and SHA256_RE.match(cur_sha):
            if api_digest and api_digest == cur_sha:
                out[url_key] = url
                out[sha_key] = api_digest
                if slot == "win64":
                    win64_bundles_win32 = not cur.get("win32Url")
                continue
            if not api_digest and ver == cur.get("version") and out["updated"] == cur.get("updated"):
                out[url_key] = url
                out[sha_key] = cur_sha
                if slot == "win64":
                    win64_bundles_win32 = not cur.get("win32Url")
                continue
        dl_url, sha = download_and_verify_asset(client, asset, assets, tmp_dir, validator)
        out[url_key] = dl_url
        out[sha_key] = sha
    return out, ver


def find_sha256sums_entry(client: GitHubClient, assets: list[dict], asset_name: str) -> str:
    target = asset_name.lower()
    for a in assets:
        nm = str(a.get("name") or "")
        if nm.lower() == "sha256sums.txt" and a.get("browser_download_url"):
            try:
                txt = client.get_text(str(a["browser_download_url"]))
            except Exception:
                return ""
            for line in txt.splitlines():
                m = re.match(r"^\s*([0-9a-fA-F]{64})\s+\*?(.+?)\s*$", line)
                if m and Path(m.group(2).replace("\\", "/")).name.lower() == target:
                    return m.group(1).lower()
            return ""
    return ""


def _resolve_camera_filters_7z(
    client: GitHubClient,
    assets: list[dict],
    cur: dict,
    ver: str,
    updated: str,
    tmp_dir: Path,
) -> Optional[tuple[str, str]]:
    asset7z = _match_single_asset(assets, r"^CameraFilters-.*-win64\.7z$")
    if not asset7z:
        return None
    url7z = str(asset7z.get("browser_download_url") or "").strip()
    name7z = str(asset7z.get("name") or "").strip()
    if not url7z or not name7z:
        return None
    validate_https_url(url7z)
    api_digest = parse_api_digest(asset7z)
    cur_url7z = str(cur.get("url7z") or "")
    cur_sha7z = str(cur.get("sha256_7z") or "").lower()
    if url7z == cur_url7z and SHA256_RE.match(cur_sha7z):
        if api_digest and api_digest == cur_sha7z:
            return url7z, api_digest
        if not api_digest and ver == cur.get("version") and updated == cur.get("updated"):
            return url7z, cur_sha7z
    sums_digest = find_sha256sums_entry(client, assets, name7z)
    if api_digest and sums_digest and api_digest != sums_digest:
        raise ValueError(f"Digest mismatch between GitHub API and SHA256SUMS.txt for {name7z}")
    if api_digest:
        return url7z, api_digest
    if sums_digest:
        return url7z, sums_digest
    sevenz = shutil.which("7z") or shutil.which("7zz") or shutil.which("7za")

    def _validate_7z(p: Path) -> None:
        if sevenz:
            res = subprocess.run([sevenz, "t", "-bd", "--", str(p)], capture_output=True, text=True, timeout=60)
            if res.returncode != 0:
                raise ValueError(f"CameraFilters .7z archive integrity test failed: {name7z}")

    return download_and_verify_asset(client, asset7z, assets, tmp_dir, _validate_7z)


def sync_single_zip_component(
    client: GitHubClient,
    comp: str,
    cur: dict,
    tmp_dir: Path,
) -> tuple[dict, str]:
    owner, repo = UPSTREAM_REPOS[comp]
    releases = client.get_json(f"https://api.github.com/repos/{owner}/{repo}/releases?per_page=10")
    rel = pick_latest_release(releases)
    if not rel:
        raise ValueError(f"No published release found for {comp}")
    tag = str(rel["tag_name"])
    ver = strip_v_prefix(tag)
    assets = rel.get("assets") or []

    expected_schema = int(cur.get("layoutSchema") or (2 if comp == "openrr" else 1))
    if comp == "openrr":
        prefix = "OtterRR" if expected_schema >= 2 else "(?:OtterRR|OpenRR)"
        pat = rf"^{prefix}-{re.escape(tag)}(?:-OptiScaler)?\.zip$"
        validator: Callable[[Path], None] = lambda p: validate_openrr_zip(p, expected_schema)
        default_min = "2.3.1-alpha1" if expected_schema >= 2 else "2.1.1-alpha5"
    elif comp == "opensr":
        pat = rf"^OpenSR-{re.escape(tag)}(?:-OptiScaler)?\.zip$"
        validator = lambda p: validate_opensr_zip(p, expected_schema)
        default_min = "2.4.0" if expected_schema >= 2 else "2.1.1-alpha6"
    elif comp == "cameraFilters":
        pat = r"^CameraFilters-.*-win64\.zip$"
        validator = lambda p: validate_camera_filters_zip(p, expected_schema)
        default_min = "2.4.1" if expected_schema >= 2 else "2.2.0-alpha"
    elif comp == "rtxRemixMc":
        pat = r"^rtx-remix-minecraft-.*-amd-patch\.zip$"
        validator = lambda p: validate_rtx_mc_zip(p, expected_schema)
        default_min = "2.5.0" if expected_schema >= 2 else "2.1.1-alpha5"
    elif comp == "redrt":
        pat = r"^RedRT-.*-win64\.zip$"
        validator = validate_redrt_zip
        default_min = "2.2.0-alpha5"
    else:
        raise ValueError(f"Unsupported component: {comp}")

    asset = _match_single_asset(assets, pat)
    if not asset:
        raise ValueError(f"{comp} release {tag} has no asset matching {pat}")

    url = str(asset.get("browser_download_url") or "")
    api_digest = parse_api_digest(asset)
    out = copy.deepcopy(cur)
    out["version"] = ver
    out["layoutSchema"] = expected_schema
    out["updated"] = iso_date_prefix(rel.get("published_at"))
    out["releaseUrl"] = f"https://github.com/{owner}/{repo}/releases/tag/{tag}"
    out["minLauncherVersion"] = cur.get("minLauncherVersion") or default_min

    cur_sha = str(cur.get("sha256") or "").lower()
    if url == cur.get("url") and SHA256_RE.match(cur_sha):
        if api_digest and api_digest == cur_sha:
            out["url"] = url
            out["sha256"] = api_digest
        elif not api_digest and ver == cur.get("version") and out["updated"] == cur.get("updated"):
            out["url"] = url
            out["sha256"] = cur_sha
        else:
            dl_url, sha = download_and_verify_asset(client, asset, assets, tmp_dir, validator)
            out["url"] = dl_url
            out["sha256"] = sha
    else:
        dl_url, sha = download_and_verify_asset(client, asset, assets, tmp_dir, validator)
        out["url"] = dl_url
        out["sha256"] = sha

    if comp == "cameraFilters":
        resolved_7z = _resolve_camera_filters_7z(client, assets, cur, ver, out["updated"], tmp_dir)
        if resolved_7z is not None:
            out["url7z"], out["sha256_7z"] = resolved_7z
        else:
            out.pop("url7z", None)
            out.pop("sha256_7z", None)
    return out, ver


def _launcher_entry(client: GitHubClient, rel: dict, cur: dict, tmp_dir: Path) -> dict:
    tag = str(rel["tag_name"])
    ver = strip_v_prefix(tag)
    assets = rel.get("assets") or []
    out = {
        "version": ver,
        "tag": tag,
        "url": f"https://github.com/{LAUNCHER_REPO[0]}/{LAUNCHER_REPO[1]}/releases/tag/{tag}",
    }
    # The one-line summaries are hand-written; keep them only while they describe this version.
    if cur.get("version") == ver:
        for key in ("summaryZh", "summaryEn"):
            if cur.get(key):
                out[key] = cur[key]
    for prefix, name in LAUNCHER_UPDATE_ASSETS:
        asset = next(a for a in assets if a.get("name") == name)
        url = str(asset.get("browser_download_url") or "")
        sha = parse_api_digest(asset)
        cur_sha = str(cur.get(prefix + "UpdateSha256") or "").lower()
        if not sha and url == cur.get(prefix + "UpdateUrl") and SHA256_RE.match(cur_sha):
            sha = cur_sha
        if not sha:
            url, sha = download_and_verify_asset(client, asset, assets, tmp_dir)
        out[prefix + "UpdateUrl"] = validate_https_url(url)
        out[prefix + "UpdateSha256"] = sha
    return out


def sync_launcher(client: GitHubClient, cur: dict, tmp_dir: Path) -> dict:
    """`prerelease` follows the newest launcher release of any kind, `stable` the newest full one.

    Only releases carrying both self-update archives count, so Linux-only hotfix tags are skipped.
    """
    owner, repo = LAUNCHER_REPO
    releases = client.get_json(f"https://api.github.com/repos/{owner}/{repo}/releases?per_page=10")
    wanted = {name for _, name in LAUNCHER_UPDATE_ASSETS}
    candidates = [
        rel
        for rel in releases or ()
        if isinstance(rel, dict)
        and not rel.get("draft")
        and rel.get("tag_name")
        and wanted <= {a.get("name") for a in rel.get("assets") or ()}
    ]
    if not candidates:
        raise ValueError("No published launcher release carries both self-update archives")
    out = copy.deepcopy(cur)
    slots = {"prerelease": candidates[0], "stable": next((r for r in candidates if not r.get("prerelease")), None)}
    for slot, rel in slots.items():
        if rel is not None:
            cur_entry = cur.get(slot) if isinstance(cur.get(slot), dict) else {}
            out[slot] = _launcher_entry(client, rel, cur_entry, tmp_dir)
    return out


def _next_revision(cur_rev: int, file_rev: Optional[int], today: str) -> int:
    if isinstance(file_rev, int) and file_rev > cur_rev:
        return file_rev
    today_base = int(today.replace("-", "") + "01")
    return max(today_base, cur_rev + 1)


def sync_local_data_overlays(manifest: dict, repo_root: Path, today: str) -> list[str]:
    changed: list[str] = []
    # 1. launcherOverrides
    ov_path = repo_root / "assets" / "compatibility" / "launcher-overrides.json"
    if ov_path.is_file() and isinstance(manifest.get("launcherOverrides"), dict):
        raw = ov_path.read_bytes()
        sha = hashlib.sha256(raw).hexdigest().lower()
        cur = manifest["launcherOverrides"]
        if sha != str(cur.get("sha256") or "").lower():
            doc = json.loads(raw.decode("utf-8"))
            count = len(doc.get("profiles") or doc.get("games") or doc.get("openRrVulkanAutoExes") or [])
            cur["sha256"] = sha
            cur["updated"] = today
            cur["revision"] = _next_revision(int(cur.get("revision") or 0), doc.get("revision"), today)
            if count:
                cur["count"] = count
            changed.append("launcherOverrides")

    # 2. presetsOverlay
    pr_path = repo_root / "assets" / "updates" / "presets-overlay.json"
    if pr_path.is_file() and isinstance(manifest.get("presetsOverlay"), dict):
        raw = pr_path.read_bytes()
        sha = hashlib.sha256(raw).hexdigest().lower()
        cur = manifest["presetsOverlay"]
        if sha != str(cur.get("sha256") or "").lower():
            doc = json.loads(raw.decode("utf-8"))
            cur["sha256"] = sha
            cur["updated"] = today
            cur["revision"] = _next_revision(int(cur.get("revision") or 0), doc.get("revision"), today)
            if isinstance(doc.get("presets"), list):
                cur["extraCount"] = len(doc["presets"])
            changed.append("presetsOverlay")
    return changed


def sync_manifest(
    manifest: dict,
    client: GitHubClient,
    repo_root: Path,
    component: str = "all",
    today: Optional[str] = None,
) -> tuple[dict, list[str], list[str]]:
    """Return (updated_manifest, changed_keys, error_messages)."""
    today_str = today or utc_today()
    updated = copy.deepcopy(manifest)
    components_map = updated.setdefault("components", {})
    changed: list[str] = []
    errors: list[str] = []

    targets = list(COMPONENT_ORDER) if component == "all" else ([component] if component in COMPONENT_ORDER else [])
    with tempfile.TemporaryDirectory(prefix="redotter-sync-") as td:
        tmp_dir = Path(td)
        for comp in targets:
            cur = manifest.get(comp) if isinstance(manifest.get(comp), dict) else {}
            try:
                if comp == "launcher":
                    nxt = sync_launcher(client, cur, tmp_dir)
                    if nxt != cur:
                        updated[comp] = nxt
                        changed.append(comp)
                elif comp == "optipatcher":
                    nxt = sync_optipatcher(client, cur, tmp_dir)
                    if nxt != cur:
                        updated[comp] = nxt
                        changed.append(comp)
                elif comp == "dlssnr":
                    nxt, ver = sync_dlssnr(client, cur, tmp_dir)
                    if nxt != cur or components_map.get(comp) != ver:
                        updated[comp] = nxt
                        components_map[comp] = ver
                        changed.append(comp)
                else:
                    nxt, ver = sync_single_zip_component(client, comp, cur, tmp_dir)
                    if nxt != cur or components_map.get(comp) != ver:
                        updated[comp] = nxt
                        components_map[comp] = ver
                        changed.append(comp)
            except Exception as e:
                errors.append(f"{comp}: {e}")

    if component in ("all", "data"):
        changed.extend(sync_local_data_overlays(updated, repo_root, today_str))

    if changed:
        updated["generated"] = today_str

    return updated, changed, errors


def main(argv: Optional[list[str]] = None) -> int:
    default_root = Path(__file__).resolve().parents[2]
    ap = argparse.ArgumentParser(description="Sync RedOtter assets/updates/manifest.json from upstream releases.")
    ap.add_argument("--manifest", default="", help="Path to manifest.json (default: <repo>/assets/updates/manifest.json)")
    ap.add_argument("--repo-root", default=str(default_root), help="Repository root directory")
    ap.add_argument(
        "--component",
        default="all",
        choices=("all", "data") + COMPONENT_ORDER,
        help="Component to sync (default: all)",
    )
    ap.add_argument("--dry-run", action="store_true", help="Check and report changes without writing manifest.json")
    ap.add_argument("--strict", action="store_true", help="Exit non-zero if any component failed to sync")
    args = ap.parse_args(argv)

    repo_root = Path(args.repo_root).resolve()
    manifest_path = Path(args.manifest).resolve() if args.manifest else (repo_root / "assets" / "updates" / "manifest.json")
    cur_manifest = json.loads(manifest_path.read_text(encoding="utf-8"))

    client = GitHubClient()
    nxt_manifest, changed, errors = sync_manifest(cur_manifest, client, repo_root, component=args.component)

    for err in errors:
        print(f"[warn] {err}", file=sys.stderr)

    if changed:
        print(f"Changed: {', '.join(changed)}")
        if not args.dry_run:
            manifest_path.write_text(json.dumps(nxt_manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
            print(f"Updated {manifest_path}")
        else:
            print("(dry-run: manifest.json not modified)")
    else:
        print("No manifest changes.")

    if errors and (args.strict or args.component != "all" or not changed):
        # Surface errors when strict, targeting a single component, or when nothing succeeded.
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
