"""OpenRR (DLSS Ray Reconstruction) and OptiPatcher addon deployment for the Linux x86_64 OptiScaler route.

Upstream Mochizuki's ``install.sh`` stays byte-identical to upstream and handles OptiScaler + DLSSNR-AMD
(Mochizuki NR). On x86_64 packages, this module overlays ``openrr-amd.asi`` (+ ``openrr-amd/`` +
``openrr-amd.ini``) and ``OptiPatcher.asi`` into ``OptiScaler/plugins/``, caches/copies the user-supplied
``nvngx_dlssd.dll``, patches ``OptiScaler.ini`` spoofing/plugin keys, and appends OpenRR's paths to
``dlssnr-amd-install.txt`` so upstream ``install.sh <game> remove`` and ``uninstall.sh`` remove everything
cleanly.

It can also deploy OptiScaler + OpenRR without Mochizuki NR (when the user turns NR off and does not have
``nvngx_dlssnr.dll``), writing the same ``dlssnr-amd-install.txt`` manifest format.
"""
from __future__ import annotations

import datetime
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path
from typing import Callable, Optional

from .package import Package

MANIFEST = "dlssnr-amd-install.txt"
BACKUP_DIR = "dlssnr-amd-backup"
_DEFAULT_OPENRR_VULKAN_AUTO_EXES = ("TheGreatCircle.exe", "DOOMTheDarkAges.exe", "yysls.exe", "wwm.exe")
_DEFAULT_OPENRR_FULL_SPOOF_EXES = ("CrimsonDesert.exe",)
_OVERRIDE_JSON_CACHE: dict[str, tuple[int, int, dict]] = {}


def _load_override_exe_list(key: str, default: tuple[str, ...], pkg_root: Optional[Path] = None) -> tuple[str, ...]:
    """Read an exe-name list from shared ``launcher-overrides.json``, with built-in fallback."""
    candidates: list[Path] = []
    if pkg_root is not None:
        candidates.append(Path(pkg_root) / "launcher-overrides.json")
    try:
        repo_ov = Path(__file__).resolve().parents[3] / "assets" / "compatibility" / "launcher-overrides.json"
        if repo_ov not in candidates:
            candidates.append(repo_ov)
    except IndexError:
        pass
    for path in candidates:
        try:
            st = path.stat()
        except OSError:
            continue
        cache_key = str(path)
        cached = _OVERRIDE_JSON_CACHE.get(cache_key)
        if cached is not None and cached[0] == st.st_mtime_ns and cached[1] == st.st_size:
            doc = cached[2]
        else:
            try:
                doc = json.loads(path.read_text(encoding="utf-8"))
            except (OSError, ValueError):
                continue
            if not isinstance(doc, dict):
                continue
            _OVERRIDE_JSON_CACHE[cache_key] = (st.st_mtime_ns, st.st_size, doc)
        if isinstance(doc.get(key), list):
            out = []
            for item in doc[key]:
                if isinstance(item, str):
                    name = item.strip()
                    if name and "/" not in name and "\\" not in name and name.lower().endswith(".exe"):
                        out.append(name)
            return tuple(out)
    return default


def _find_override_exe(game_dir: Path, exes: tuple[str, ...]) -> Optional[str]:
    if not exes:
        return None
    wanted = {name.casefold() for name in exes}
    try:
        with os.scandir(game_dir) as it:
            for entry in it:
                if entry.is_file() and entry.name.casefold() in wanted:
                    return entry.name
    except OSError:
        return None
    return None


def load_openrr_vulkan_auto_exes(pkg_root: Optional[Path] = None) -> tuple[str, ...]:
    """Read ``openRrVulkanAutoExes`` from shared ``launcher-overrides.json``, with built-in fallback."""
    return _load_override_exe_list("openRrVulkanAutoExes", _DEFAULT_OPENRR_VULKAN_AUTO_EXES, pkg_root)


def find_openrr_vulkan_auto_exempt_exe(game_dir: Path, pkg_root: Optional[Path] = None) -> Optional[str]:
    """Return the matched exe name if ``game_dir`` contains a Vulkan=auto exempt executable."""
    return _find_override_exe(game_dir, load_openrr_vulkan_auto_exes(pkg_root))


def load_openrr_full_spoof_exes(pkg_root: Optional[Path] = None) -> tuple[str, ...]:
    """Read ``openRrFullSpoofExes`` from shared ``launcher-overrides.json``, with built-in fallback."""
    return _load_override_exe_list("openRrFullSpoofExes", _DEFAULT_OPENRR_FULL_SPOOF_EXES, pkg_root)


def find_openrr_full_spoof_exe(
    game_dir: Optional[Path],
    pkg_root: Optional[Path] = None,
    exe_name: Optional[str] = None,
) -> Optional[str]:
    """Return the matched exe name if the game defaults to OpenRR full GPU spoofing.

    When ``exe_name`` is supplied, match it directly without scanning ``game_dir``.
    """
    exes = load_openrr_full_spoof_exes(pkg_root)
    if not exes:
        return None
    if exe_name:
        wanted = {name.casefold() for name in exes}
        leaf = os.path.basename(exe_name)
        return leaf if leaf.casefold() in wanted else None
    if game_dir is None:
        return None
    return _find_override_exe(game_dir, exes)


def is_pe64_bytes(data: bytes) -> bool:
    """True when ``data`` starts with a valid AMD64 (x86_64) Windows PE header."""
    if len(data) < 0x40 or data[:2] != b"MZ":
        return False
    (pe_off,) = struct.unpack_from("<I", data, 0x3C)
    if pe_off + 6 > len(data) or data[pe_off:pe_off + 4] != b"PE\x00\x00":
        return False
    (machine,) = struct.unpack_from("<H", data, pe_off + 4)
    return machine == 0x8664


def is_pe64_file(path: Path) -> bool:
    try:
        with open(path, "rb") as f:
            head = f.read(4096)
            if len(head) < 0x40 or head[:2] != b"MZ":
                return False
            (pe_off,) = struct.unpack_from("<I", head, 0x3C)
            if pe_off + 6 <= len(head):
                return head[pe_off:pe_off + 4] == b"PE\x00\x00" and struct.unpack_from("<H", head, pe_off + 4)[0] == 0x8664
            f.seek(pe_off)
            sig = f.read(6)
            return len(sig) == 6 and sig[:4] == b"PE\x00\x00" and struct.unpack_from("<H", sig, 4)[0] == 0x8664
    except OSError:
        return False


def _atomic_copy_bytes(data: bytes, dest: Path) -> None:
    dest.parent.mkdir(parents=True, exist_ok=True)
    fd, tmp = tempfile.mkstemp(dir=str(dest.parent), prefix=".tmp-")
    try:
        with os.fdopen(fd, "wb") as f:
            f.write(data)
        os.replace(tmp, dest)
    except Exception:
        try:
            os.unlink(tmp)
        except OSError:
            pass
        raise


def _atomic_copy_file(src: Path, dest: Path) -> None:
    dest.parent.mkdir(parents=True, exist_ok=True)
    fd, tmp = tempfile.mkstemp(dir=str(dest.parent), prefix=".tmp-")
    try:
        with open(src, "rb") as r, os.fdopen(fd, "wb") as w:
            shutil.copyfileobj(r, w)
        os.replace(tmp, dest)
    except Exception:
        try:
            os.unlink(tmp)
        except OSError:
            pass
        raise


def extract_dlssd(src: Path, dest: Path) -> Path:
    """Validate and copy ``nvngx_dlssd.dll`` from a ``.dll`` file or a ``.zip`` containing it."""
    src = Path(src)
    if not src.is_file():
        raise ValueError("nvngx_dlssd.dll source not found: %s" % src)
    low = src.suffix.lower()
    if low == ".dll":
        if not is_pe64_file(src):
            raise ValueError("Not a valid 64-bit Windows DLL: %s" % src)
        _atomic_copy_file(src, dest)
        return dest
    if low == ".zip":
        try:
            with zipfile.ZipFile(src) as z:
                matches = [
                    info for info in z.infolist()
                    if not info.is_dir() and info.filename.rsplit("/", 1)[-1].lower() == "nvngx_dlssd.dll"
                ]
                if not matches:
                    raise ValueError("Zip archive does not contain nvngx_dlssd.dll: %s" % src)
                data = z.read(matches[0])
        except zipfile.BadZipFile as e:
            raise ValueError("Invalid zip archive: %s (%s)" % (src, e))
        if not is_pe64_bytes(data):
            raise ValueError("nvngx_dlssd.dll inside zip is not a valid 64-bit Windows DLL: %s" % src)
        _atomic_copy_bytes(data, dest)
        return dest
    raise ValueError("Expected an nvngx_dlssd.dll or .zip file: %s" % src)


def _strip_ini_value(raw: str) -> str:
    val = raw.strip()
    if len(val) >= 2 and ((val[0] == '"' and val[-1] == '"') or (val[0] == "'" and val[-1] == "'")):
        return val[1:-1].strip()
    return val


def _is_unset_ini_value(raw: Optional[str]) -> bool:
    if raw is None:
        return True
    val = _strip_ini_value(raw)
    if not val:
        return True
    return bool(re.match(r"^auto(?:\s*[;#].*)?$", val, re.IGNORECASE))


def _read_openrr_language(ini_path: Path) -> str:
    if not ini_path.is_file():
        return ""
    sec = None
    try:
        text = ini_path.read_text(encoding="utf-8", errors="replace")
    except OSError:
        return ""
    for line in text.splitlines():
        m = re.match(r"^\s*\[([^\]]+)\]", line.lstrip("\ufeff"))
        if m:
            sec = m.group(1).casefold()
            continue
        if sec in ("otterrr", "openrr"):
            e = re.match(r"^\s*Language\s*=(.*)$", line, re.IGNORECASE)
            if e:
                val = re.split(r"[;#]", e.group(1), maxsplit=1)[0]
                return _strip_ini_value(val)
    return ""


def _to_wine_path(path: Path) -> str:
    s = str(path.resolve())
    if s.startswith("/"):
        return "Z:" + s.replace("/", "\\")
    return s


def _ensure_ini_keys(lines: list[str], section: str, pairs: list[tuple[str, str]]) -> None:
    if not pairs:
        return
    start = next(
        (i for i, line in enumerate(lines)
         if re.match(r"^\s*\[" + re.escape(section) + r"\]\s*$", line.lstrip("\ufeff"), re.IGNORECASE)),
        None,
    )
    if start is None:
        if lines and lines[-1] != "":
            lines.append("")
        lines.append("[%s]" % section)
        end = len(lines)
    else:
        end = next(
            (i for i in range(start + 1, len(lines)) if re.match(r"^\s*\[", lines[i])),
            len(lines),
        )
    lines[end:end] = ["%s=%s" % (key, val) for key, val in pairs]


def _set_ini_key(ini_path: Path, section: str, key: str, value: str) -> None:
    if not ini_path.is_file():
        return
    raw = ini_path.read_bytes().decode("utf-8", errors="surrogateescape")
    nl = "\r\n" if "\r\n" in raw else "\n"
    lines = raw.split(nl)
    sec = None
    updated = False
    for i, line in enumerate(lines):
        m = re.match(r"^\s*\[([^\]]+)\]", line.lstrip("\ufeff"))
        if m:
            sec = m.group(1).casefold()
            continue
        if sec == section.casefold():
            e = re.match(r"^\s*(" + re.escape(key) + r")\s*=", line, re.IGNORECASE)
            if e:
                lines[i] = "%s = %s" % (e.group(1), value)
                updated = True
                break
    if not updated:
        _ensure_ini_keys(lines, section, [(key, value)])
    ini_path.write_bytes(nl.join(lines).encode("utf-8", errors="surrogateescape"))


def apply_plugin_language(
    game_dir: Path,
    lang: str,
    want_nr: bool = True,
    want_openrr: bool = False,
    want_opensr: bool = False,
) -> None:
    """For Chinese users (lang == 'zh'), automatically set plugin INIs to zh-CN; others stay English."""
    if (lang or "").casefold() != "zh":
        return
    game = Path(game_dir)
    if want_nr:
        dlssnr_ini = game / "dlssnr-amd.ini"
        if dlssnr_ini.is_file():
            _set_ini_key(dlssnr_ini, "NRControl", "Language", "zh-CN")
            default_ini = game / "dlssnr-amd" / "dlssnr-amd.default.ini"
            if default_ini.is_file():
                _set_ini_key(default_ini, "NRControl", "Language", "zh-CN")
    if want_openrr:
        otter_ini = game / "OtterRR.ini"
        openrr_ini = game / "openrr-amd.ini"
        if otter_ini.is_file():
            _set_ini_key(otter_ini, "OtterRR", "Language", "zh-CN")
        elif openrr_ini.is_file():
            _set_ini_key(openrr_ini, "OpenRR", "Language", "zh-CN")
    if want_opensr and (game / "OptiScaler.ini").is_file():
        _set_ini_key(game / "OptiScaler.ini", "Plugin.opensr-amd", "Language", "zh-CN")


def _is_dangling_font_path(raw_val: Optional[str], base_dir: Path) -> bool:
    """Return True when TTFFontPath points to a provably missing file on the Linux host or relative to base_dir.

    Non-Z: Windows drive paths (e.g. ``C:\\Windows\\Fonts\\...`` or custom Wine ``D:\\Game\\OptiScaler\\fonts\\...``)
    cannot be reliably resolved without scanning arbitrary Wine prefix dosdevices mappings, so they are always preserved.
    """
    if _is_unset_ini_value(raw_val):
        return False
    val = _strip_ini_value(raw_val or "")
    cleaned = re.sub(r"\s+[;#].*$", "", val).strip()
    cleaned = _strip_ini_value(cleaned)
    candidates = [c for c in (val, cleaned) if c]
    managed_re = re.compile(
        r"(?:^|[\\/])(?:openrr-amd|otterrr|opensr-amd|dlssnr-amd)[\\/]lang[\\/]fonts[\\/]"
        r"|(?:^|[\\/])optiscaler[\\/]fonts[\\/]",
        re.IGNORECASE,
    )
    verifiable_missing = False
    for cand in candidates:
        if re.match(r"^[zZ]:[\\/]", cand):
            posix = "/" + cand[2:].replace("\\", "/").lstrip("/")
            if Path(posix).is_file():
                return False
            verifiable_missing = True
            continue
        if re.match(r"^[A-Ya-y]:[\\/]", cand):
            # Non-Z: Wine drive mapping — cannot confirm nonexistent on host, preserve user config.
            return False
        if cand.startswith("/"):
            if Path(cand).is_file():
                return False
            verifiable_missing = True
            continue
        if managed_re.search(cand):
            rel_posix = cand.replace("\\", "/").lstrip("/")
            if (base_dir / rel_posix).is_file():
                return False
            verifiable_missing = True
            continue
        if (base_dir / cand.replace("\\", "/")).is_file():
            return False
        # Unrecognized relative path on host -> preserve unless proven missing under Z:/POSIX/managed.
        return False
    return verifiable_missing


def patch_optiscaler_ini(
    ini_path: Path,
    want_nr: bool,
    want_openrr: bool,
    openrr_spoof: str = "auto",
    prior_openrr: bool = False,
    cjk_font_path: Optional[str] = None,
    vulkan_auto: bool = False,
    want_opensr: bool = False,
) -> None:
    """Patch ``OptiScaler.ini`` in-place while preserving line endings and existing comments."""
    raw = ini_path.read_bytes().decode("utf-8", errors="surrogateescape")
    nl = "\r\n" if "\r\n" in raw else "\n"
    lines = raw.split(nl)

    wanted = {("Plugins", "LoadAsiPlugins"): "true"}
    if want_opensr:
        wanted[("Upscalers", "Dx12Upscaler")] = "OpenSR"
    if want_nr:
        wanted[("Menu", "FGShortcutKey")] = "-1"
    if want_openrr:
        is_full = openrr_spoof == "full"
        spoof_vals = {
            "Dxgi": "true" if is_full else "auto",
            "Vulkan": "true" if is_full else ("auto" if vulkan_auto else "true"),
            "VulkanExtensionSpoofing": "true",
        }
    elif prior_openrr:
        spoof_vals = {"Dxgi": "auto", "Vulkan": "auto", "VulkanExtensionSpoofing": "auto"}
    else:
        spoof_vals = {}
    for key, val in spoof_vals.items():
        wanted[("Spoofing", key)] = val

    # Inspect existing [Menu] font settings before rewriting so custom fonts/sizes are never clobbered,
    # while dangling RedOtter-managed or missing Z:/POSIX TTFFontPath values are repaired or reset to auto.
    cur_menu_ttf: Optional[str] = None
    cur_menu_font_size: Optional[str] = None
    sec_scan = None
    for line in lines:
        m = re.match(r"^\s*\[([^\]]+)\]", line.lstrip("\ufeff"))
        if m:
            sec_scan = m.group(1).casefold()
            continue
        if sec_scan == "menu":
            e = re.match(r"^\s*([A-Za-z0-9_]+)\s*=(.*)$", line)
            if e:
                k_low = e.group(1).casefold()
                if k_low == "ttffontpath" and cur_menu_ttf is None:
                    cur_menu_ttf = e.group(2)
                elif k_low == "fontsize" and cur_menu_font_size is None:
                    cur_menu_font_size = e.group(2)
    is_dangling_ttf = _is_dangling_font_path(cur_menu_ttf, ini_path.parent)
    if cjk_font_path:
        if _is_unset_ini_value(cur_menu_ttf) or is_dangling_ttf:
            wanted[("Menu", "UseHQFont")] = "true"
            wanted[("Menu", "TTFFontPath")] = cjk_font_path
            if _is_unset_ini_value(cur_menu_font_size):
                wanted[("Menu", "FontSize")] = "16"
    elif is_dangling_ttf:
        wanted[("Menu", "TTFFontPath")] = "auto"

    lookup = {(s.casefold(), k.casefold()): v for (s, k), v in wanted.items()}
    sec = None
    seen = set()
    for i, line in enumerate(lines):
        m = re.match(r"^\s*\[([^\]]+)\]", line.lstrip("\ufeff"))
        if m:
            sec = m.group(1).casefold()
            continue
        e = re.match(r"^\s*([A-Za-z0-9_]+)\s*=(.*)$", line)
        if e and sec:
            key_name, key_val = e.group(1), e.group(2)
            k = (sec, key_name.casefold())
            # Sanitize legacy OpenRR <= v0.1.7plus6 host DLL paths in [Libraries] NvngxPath.
            if k == ("libraries", "nvngxpath") and "openrr-ngx-host" in key_val.casefold():
                lines[i] = "%s=auto" % key_name
                seen.add(k)
                continue
            if k in lookup and k not in seen:
                lines[i] = "%s=%s" % (key_name, lookup[k])
                seen.add(k)

    # Ensure [Spoofing] keys exist even if a stripped/custom INI omitted them.
    if spoof_vals:
        missing_spoof = [
            (key, spoof_vals[key]) for key in ("Dxgi", "Vulkan", "VulkanExtensionSpoofing")
            if ("spoofing", key.casefold()) not in seen
        ]
        _ensure_ini_keys(lines, "Spoofing", missing_spoof)

    if want_opensr and ("upscalers", "dx12upscaler") not in seen:
        _ensure_ini_keys(lines, "Upscalers", [("Dx12Upscaler", "OpenSR")])

    # Ensure [Menu] CJK font keys exist when configuring the default font.
    missing_menu = [
        (key, wanted[("Menu", key)])
        for key in ("UseHQFont", "TTFFontPath", "FontSize")
        if ("Menu", key) in wanted and ("menu", key.casefold()) not in seen
    ]
    _ensure_ini_keys(lines, "Menu", missing_menu)

    ini_path.write_bytes(nl.join(lines).encode("utf-8", errors="surrogateescape"))


def _norm_rel(rel: str) -> str:
    return rel.replace("\\", "/").strip("/")


def _load_manifest_state(manifest: Path) -> tuple[set[str], set[str], list[str]]:
    """Return (owned_targets, owned_dirs, existing_lines) parsed from an install manifest."""
    owned: set[str] = set()
    owned_dirs: set[str] = set()
    lines: list[str] = []
    if not manifest.is_file():
        return owned, owned_dirs, lines
    for raw in manifest.read_text(encoding="utf-8", errors="replace").splitlines():
        s = raw.lstrip("\ufeff").strip()
        if not s:
            continue
        lines.append(s)
        if s.startswith("#"):
            continue
        if len(s) >= 3 and s[1] == " " and s[0] in ("F", "D", "M", "L", "B"):
            kind, rel = s[0], _norm_rel(s[2:])
            if not rel:
                continue
            if kind in ("F", "D", "L"):
                owned.add(rel)
            if kind in ("D", "M"):
                owned_dirs.add(rel)
        else:
            rel = _norm_rel(s)
            if s.endswith("/"):
                owned_dirs.add(rel)
            owned.add(rel)
    return owned, owned_dirs, lines


def _append_manifest(game: Path, entries: list[str]) -> None:
    if not entries:
        return
    manifest = game / MANIFEST
    existing: set[str] = set()
    if manifest.is_file():
        existing = {
            line.strip()
            for line in manifest.read_text(encoding="utf-8", errors="replace").splitlines()
            if line.strip()
        }
    add = []
    for e in entries:
        if e not in existing:
            add.append(e)
            existing.add(e)
    if not add:
        return
    with open(manifest, "a", encoding="utf-8") as f:
        for e in add:
            f.write(e + "\n")


def _files_equal(a: Path, b: Path) -> bool:
    if a.is_symlink() or b.is_symlink() or not a.is_file() or not b.is_file():
        return False
    if a.stat().st_size != b.stat().st_size:
        return False
    with open(a, "rb") as fa, open(b, "rb") as fb:
        while True:
            ca = fa.read(65536)
            cb = fb.read(65536)
            if ca != cb:
                return False
            if not ca:
                return True


def _save_existing(game: Path, rel: str, entries: list[str], owned: set[str]) -> None:
    rel = _norm_rel(rel)
    if not rel or rel in owned:
        return
    target = game / rel
    if not target.exists() and not target.is_symlink():
        return
    bak = game / BACKUP_DIR / rel
    bak.parent.mkdir(parents=True, exist_ok=True)
    if (bak.exists() or bak.is_symlink()) and not _files_equal(target, bak):
        stamp = datetime.datetime.now().strftime("%Y%m%d%H%M%S")
        conflict = bak.with_name(f"{bak.name}.conflict-{stamp}")
        idx = 1
        while conflict.exists() or conflict.is_symlink():
            idx += 1
            conflict = bak.with_name(f"{bak.name}.conflict-{stamp}-{idx}")
        shutil.move(str(bak), str(conflict))
    if bak.exists() or bak.is_symlink():
        if target.is_dir() and not target.is_symlink():
            shutil.rmtree(target)
        else:
            target.unlink()
    else:
        shutil.move(str(target), str(bak))
    entries.append("B " + rel)


def _put_dir(game: Path, rel: str, entries: list[str], owned: set[str], owned_dirs: set[str]) -> None:
    """Create a shared directory without claiming its prior contents (recorded as ``M <rel>``)."""
    rel = _norm_rel(rel)
    if not rel:
        return
    parent = _norm_rel(str(Path(rel).parent))
    if parent and parent != ".":
        _put_dir(game, parent, entries, owned, owned_dirs)
    target = game / rel
    if target.is_dir():
        return
    if target.exists() or target.is_symlink():
        _save_existing(game, rel, entries, owned)
    target.mkdir()
    if rel not in owned_dirs:
        entries.append("M " + rel)
        owned_dirs.add(rel)


def _put_file(
    game: Path,
    src: Path,
    rel: str,
    entries: list[str],
    owned: set[str],
    owned_dirs: set[str],
) -> None:
    rel = _norm_rel(rel)
    parent = _norm_rel(str(Path(rel).parent))
    if parent and parent != ".":
        _put_dir(game, parent, entries, owned, owned_dirs)
    _save_existing(game, rel, entries, owned)
    dst = game / rel
    dst.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(src, dst)
    entries.append("F " + rel)
    owned.add(rel)


def _put_files(
    game: Path,
    src_dir: Path,
    dst_rel: str,
    entries: list[str],
    owned: set[str],
    owned_dirs: set[str],
    skip_rel: Optional[set[str]] = None,
) -> None:
    _put_dir(game, dst_rel, entries, owned, owned_dirs)
    items = sorted(os.scandir(src_dir), key=lambda x: x.name)
    for item in items:
        child_rel = _norm_rel(f"{dst_rel}/{item.name}")
        if skip_rel and child_rel in skip_rel:
            continue
        p = Path(item.path)
        if item.is_dir(follow_symlinks=False):
            _put_files(game, p, child_rel, entries, owned, owned_dirs, skip_rel=skip_rel)
        else:
            _put_file(game, p, child_rel, entries, owned, owned_dirs)


def _put_camera_filters_data(
    game: Path,
    src_dir: Path,
    dst_rel: str,
    entries: list[str],
    owned: set[str],
    owned_dirs: set[str],
) -> int:
    """Copy CameraFilters v5 companion data using per-file manifest entries (M dirs + F files).
    Skips runtime/user state files (.flag/.log/.dat/.asi/.exe/.dmp and non-catalog .ini) and refuses symlinks."""
    if not src_dir.is_dir() or src_dir.is_symlink():
        raise ValueError("Invalid or symlinked CameraFilters data directory: %s" % src_dir)
    target_root = game / dst_rel
    if target_root.is_symlink():
        raise ValueError("Refusing symlinked CameraFilters target directory: %s" % target_root)
    if src_dir.resolve() == target_root.resolve():
        return 0
    _put_dir(game, dst_rel, entries, owned, owned_dirs)
    copied = 0
    for item in sorted(os.scandir(src_dir), key=lambda x: x.name):
        if item.is_symlink():
            raise ValueError("Refusing symlinked CameraFilters entry: %s" % item.path)
        name = item.name
        child_rel = _norm_rel(f"{dst_rel}/{name}")
        p = Path(item.path)
        if item.is_dir(follow_symlinks=False):
            copied += _put_camera_filters_data(game, p, child_rel, entries, owned, owned_dirs)
            continue
        low = name.lower()
        if low.endswith((".flag", ".log", ".dat", ".asi", ".exe", ".dmp")):
            continue
        if low.endswith(".ini") and low not in ("catalog.ini", "native50.ini"):
            continue
        dst_path = game / child_rel
        if dst_path.is_symlink():
            raise ValueError("Refusing symlinked CameraFilters target file: %s" % dst_path)
        _put_file(game, p, child_rel, entries, owned, owned_dirs)
        copied += 1
    return copied


def _record_logs(game: Path, rels, entries: list[str], owned: set[str]) -> None:
    for rel in rels:
        rel = _norm_rel(rel)
        _save_existing(game, rel, entries, owned)
        entries.append("F " + rel)
        owned.add(rel)


def _copy_tree_filtered(src: Path, dst: Path, skip_top=()) -> None:
    dst.mkdir(parents=True, exist_ok=True)
    skip = set(skip_top)
    for item in os.scandir(src):
        if item.name in skip:
            continue
        target = dst / item.name
        if item.is_dir(follow_symlinks=False):
            shutil.copytree(item.path, target, dirs_exist_ok=True)
        else:
            shutil.copy2(item.path, target)


def snapshot_openrr_user_state(game_dir: Path) -> Optional[Path]:
    """Snapshot existing OtterRR/openrr-amd nvngx_dlssd.dll and user INIs before ``install.sh remove`` wipes them."""
    game = Path(game_dir)
    dlssd_src: Optional[Path] = None
    for cand in (game / "OtterRR" / "nvngx_dlssd.dll", game / "openrr-amd" / "nvngx_dlssd.dll"):
        if cand.is_file() and not cand.is_symlink() and is_pe64_file(cand):
            dlssd_src = cand
            break
    ini_files = [
        name for name in ("OtterRR.ini", "openrr-amd.ini")
        if (game / name).is_file() and not (game / name).is_symlink()
    ]
    if dlssd_src is None and not ini_files:
        return None
    snap_dir = Path(tempfile.mkdtemp(prefix="otterrr-snap-"))
    try:
        if dlssd_src is not None:
            shutil.copy2(dlssd_src, snap_dir / "nvngx_dlssd.dll")
        for name in ini_files:
            shutil.copy2(game / name, snap_dir / name)
        return snap_dir
    except Exception:
        shutil.rmtree(snap_dir, ignore_errors=True)
        return None


def cleanup_openrr_snapshot(snap_dir: Optional[Path]) -> None:
    if snap_dir:
        shutil.rmtree(snap_dir, ignore_errors=True)


_ALLOWED_PROXIES = frozenset({
    "dxgi.dll", "d3d12.dll", "winmm.dll", "winhttp.dll", "wininet.dll", "dbghelp.dll", "version.dll",
})


def normalize_proxy_name(proxy: Optional[str]) -> str:
    val = (proxy or "dxgi.dll").strip().lower()
    if val not in _ALLOWED_PROXIES:
        raise ValueError("Unsupported OptiScaler proxy DLL: %s" % val)
    return val


def install_optiscaler_only(
    pkg: Package,
    game_dir: Path,
    log: Callable[[str, str], None],
    proxy: str = "dxgi.dll",
) -> int:
    """Install OptiScaler (without Mochizuki NR) into ``game_dir`` using the same manifest format as upstream ``install.sh``."""
    proxy = normalize_proxy_name(proxy)
    root = pkg.root
    if not root or not pkg.has_optiscaler:
        log("err", "OptiScaler payload is missing from this package.")
        return 1
    game = Path(game_dir)
    manifest = game / MANIFEST
    if manifest.is_file():
        log("out", "Found a previous installation, removing it first.")
        proc = subprocess.run(
            ["bash", str(pkg.install_sh), str(game), "remove"],
            stdin=subprocess.DEVNULL, capture_output=True, text=True,
        )
        for ln in (proc.stdout or "").splitlines():
            log("out", ln)
        for ln in (proc.stderr or "").splitlines():
            log("err", ln)
        if proc.returncode != 0:
            return proc.returncode

    rel = root / "optiscaler" / "release"
    entries = ["# format=v2-per-file", "F " + MANIFEST]
    owned = {MANIFEST}
    owned_dirs: set[str] = set()
    manifest_written = False

    try:
        _put_file(game, rel / "OptiScaler.dll", proxy, entries, owned, owned_dirs)
        _put_file(game, rel / "OptiScaler.ini", "OptiScaler.ini", entries, owned, owned_dirs)
        skip_plugins = {
            "OptiScaler/plugins/dlssnr-amd.asi",
            "OptiScaler/plugins/OtterRR.asi",
            "OptiScaler/plugins/openrr-amd.asi",
            "OptiScaler/plugins/openrr.asi",
            "OptiScaler/plugins/openrr-ngx-host.dll",
            "OptiScaler/plugins/opensr-amd.asi",
            "OptiScaler/plugins/CameraFilters.asi",
            "OptiScaler/plugins/OptiPatcher.asi",
        }
        _put_files(game, rel / "OptiScaler", "OptiScaler", entries, owned, owned_dirs, skip_rel=skip_plugins)
        if (rel / "Licenses").is_dir():
            _put_files(game, rel / "Licenses", "OptiScaler/Licenses", entries, owned, owned_dirs)
        opti_lic = root / "optiscaler" / "OptiScaler_LICENSE.txt"
        if opti_lic.is_file():
            _put_file(game, opti_lic, "OptiScaler/Licenses/OptiScaler_LICENSE.txt", entries, owned, owned_dirs)
        _put_dir(game, "OptiScaler/plugins", entries, owned, owned_dirs)

        if (game / "vulkan-1.dll").exists() or (game / "vulkan-1.dll").is_symlink():
            log("out", "Note: the game folder has a vulkan-1.dll of its own; it is left as it is.")
        elif (root / "optiscaler" / "vulkan-1.dll").is_file():
            _put_file(game, root / "optiscaler" / "vulkan-1.dll", "vulkan-1.dll", entries, owned, owned_dirs)

        patch_ini = root / "optiscaler" / "patch_ini.py"
        if patch_ini.is_file():
            proc = subprocess.run([sys.executable, str(patch_ini), str(game)],
                                  stdin=subprocess.DEVNULL, capture_output=True, text=True)
            for ln in (proc.stdout or "").splitlines():
                log("out", ln)
            for ln in (proc.stderr or "").splitlines():
                log("err", ln)
            if proc.returncode != 0:
                return proc.returncode

        _record_logs(game, ("OptiScaler.log", "OptiScaler.dred"), entries, owned)
        manifest.write_text("\n".join(entries) + "\n", encoding="utf-8")
        manifest_written = True
        log("out", "Installed the optiscaler route into: %s (proxy: %s)" % (game, proxy))
        log("out", 'Steam launch options: WINEDLLOVERRIDES="%s=n,b" %%command%%' % proxy[:-4])
        return 0
    finally:
        # Persist partial manifest on mid-install failure so normal uninstall can clean up
        # deployed files and restore every backed-up original file.
        if not manifest_written and len(entries) > 2:
            try:
                manifest.write_text("\n".join(entries) + "\n", encoding="utf-8")
            except OSError:
                pass


def read_opensr_user_dll(game_dir: Path) -> Optional[bytes | Path]:
    path = game_dir / "opensr-amd" / "nvngx_dlss.dll"
    try:
        if path.is_symlink():
            return path.readlink()
        if is_pe64_file(path):
            return path.read_bytes()
    except OSError:
        pass
    return None


def _relocate_optiscaler_proxy(
    game: Path,
    proxy: str,
    owned: set[str],
    log: Callable[[str, str], None],
) -> None:
    """Relocate OptiScaler's dxgi.dll deployed by upstream install.sh to a custom proxy DLL."""
    import tempfile
    src = game / "dxgi.dll"
    if proxy == "dxgi.dll" or "dxgi.dll" not in owned or not src.is_file() or src.is_symlink():
        return
    manifest = game / MANIFEST
    lines = manifest.read_text(encoding="utf-8", errors="replace").splitlines() if manifest.is_file() else []
    extra_entries: list[str] = []
    dest = game / proxy
    bak_proxy = game / BACKUP_DIR / proxy
    bak_dxgi = game / BACKUP_DIR / "dxgi.dll"
    backed_up_proxy = False
    moved_src_to_dest = False
    restored_orig_dxgi = False
    tmp_path: Optional[Path] = None

    try:
        existed_proxy = dest.exists() or dest.is_symlink()
        _save_existing(game, proxy, extra_entries, owned)
        backed_up_proxy = existed_proxy and (bak_proxy.exists() or bak_proxy.is_symlink())
        os.replace(src, dest)
        moved_src_to_dest = True

        new_lines: list[str] = []
        replaced_entry = False
        for raw in lines:
            s = raw.lstrip("\ufeff").strip()
            if s in ("F dxgi.dll", "dxgi.dll"):
                if not replaced_entry:
                    new_lines.append("F " + proxy)
                    replaced_entry = True
                continue
            if s == "B dxgi.dll":
                if (bak_dxgi.exists() or bak_dxgi.is_symlink()) and not src.exists() and not src.is_symlink():
                    shutil.move(str(bak_dxgi), str(src))
                    restored_orig_dxgi = True
                continue
            new_lines.append(raw)
        if not replaced_entry:
            new_lines.append("F " + proxy)
        for ent in extra_entries:
            if ent not in new_lines:
                new_lines.append(ent)

        fd, tmp_name = tempfile.mkstemp(dir=str(game), prefix=f".{manifest.name}.", suffix=".tmp")
        tmp_path = Path(tmp_name)
        with os.fdopen(fd, "w", encoding="utf-8") as f:
            f.write("\n".join(new_lines) + "\n")
            f.flush()
            os.fsync(f.fileno())
        os.replace(tmp_path, manifest)
        tmp_path = None
    except BaseException:
        if tmp_path is not None and tmp_path.exists():
            try:
                tmp_path.unlink()
            except OSError:
                pass
        if restored_orig_dxgi and (src.exists() or src.is_symlink()):
            try:
                bak_dxgi.parent.mkdir(parents=True, exist_ok=True)
                shutil.move(str(src), str(bak_dxgi))
            except OSError:
                pass
        if moved_src_to_dest and (dest.exists() or dest.is_symlink()):
            try:
                os.replace(dest, src)
            except OSError:
                pass
        if backed_up_proxy and (bak_proxy.exists() or bak_proxy.is_symlink()):
            try:
                shutil.move(str(bak_proxy), str(dest))
            except OSError:
                pass
        raise

    owned.discard("dxgi.dll")
    owned.add(proxy)
    if restored_orig_dxgi:
        log("out", "Restored original game dxgi.dll from backup.")
    log("out", "Relocated OptiScaler proxy: dxgi.dll -> %s." % proxy)
    log("out", 'Steam launch options: WINEDLLOVERRIDES="%s=n,b" %%command%%' % proxy[:-4])


def apply_optiscaler_addons(
    pkg: Package,
    game_dir: Path,
    want_nr: bool,
    want_openrr: bool,
    openrr_spoof: str,
    want_optipatcher: bool,
    dlssd_path: Optional[str],
    log: Callable[[str, str], None],
    lang: str = "en",
    optipatcher_override: Optional[Path] = None,
    openrr_override: Optional[dict] = None,
    want_camera_filters: bool = False,
    camera_filters_override: Optional[dict] = None,
    preserved_openrr: Optional[Path] = None,
    want_opensr: bool = False,
    opensr_override: Optional[dict] = None,
    preserved_opensr_dll: Optional[bytes | Path] = None,
    proxy: str = "dxgi.dll",
) -> int:
    """Overlay optional plugins onto an installed OptiScaler game folder."""
    proxy = normalize_proxy_name(proxy)
    root = pkg.root
    if not root:
        log("err", "Package root not found.")
        return 1
    game = Path(game_dir)
    plugins = game / "OptiScaler" / "plugins"
    if not plugins.is_dir():
        log("err", "OptiScaler/plugins not found in %s." % game)
        return 1

    owned, owned_dirs, _ = _load_manifest_state(game / MANIFEST)
    new_entries: list[str] = []
    manifest_appended = False

    try:
        # Proactively remove legacy openrr-ngx-host.dll left over from OpenRR <= v0.1.7plus6.
        for stale_host in (
            plugins / "openrr-ngx-host.dll",
            game / "plugins" / "openrr-ngx-host.dll",
            game / "openrr-ngx-host.dll",
        ):
            if stale_host.is_file():
                try:
                    stale_host.unlink()
                    log("out", "Removed legacy %s." % stale_host.relative_to(game))
                except OSError:
                    pass

        cjk_font_path: Optional[str] = None
        if want_openrr:
            if not pkg.has_openrr:
                log("err", "OtterRR is not bundled in this package (x86_64 only).")
                return 1
            if openrr_override:
                orr_asi_src = Path(openrr_override["asiPath"])
                orr_assets_src = Path(openrr_override["assetsDir"])
                orr_ini_src = openrr_override.get("iniPath")
                orr_is_v2 = (openrr_override.get("layoutSchema") == 2) or (orr_asi_src.name.lower() == "otterrr.asi")
            elif pkg.openrr_is_v2:
                orr_asi_src = root / "optiscaler" / "asi" / "OtterRR.asi"
                orr_assets_src = root / "OtterRR"
                orr_ini_src = root / "OtterRR.ini"
                orr_is_v2 = True
            else:
                orr_asi_src = root / "optiscaler" / "asi" / "openrr-amd.asi"
                orr_assets_src = root / "openrr-amd"
                orr_ini_src = root / "openrr-amd.ini"
                orr_is_v2 = False
            orr_ver_label = (openrr_override or {}).get("version") or pkg.openrr_version or "1.0.0-beta1"
            rr_asi_name = "OtterRR.asi" if orr_is_v2 else "openrr-amd.asi"
            rr_dir_name = "OtterRR" if orr_is_v2 else "openrr-amd"
            rr_ini_name = "OtterRR.ini" if orr_is_v2 else "openrr-amd.ini"

            # Proactively remove stale/legacy ASI and resource dirs when upgrading to OtterRR (prevent dual-load).
            legacy_dlssd_saved: Optional[bytes] = None
            if orr_is_v2:
                for stale_asi in (
                    plugins / "openrr-amd.asi",
                    plugins / "openrr.asi",
                    game / "plugins" / "openrr-amd.asi",
                    game / "plugins" / "openrr.asi",
                ):
                    if stale_asi.is_file() and not stale_asi.is_symlink():
                        try:
                            stale_asi.unlink()
                            log("out", "Removed legacy %s." % stale_asi.relative_to(game))
                        except OSError:
                            pass
                legacy_rr_dlssd = game / "openrr-amd" / "nvngx_dlssd.dll"
                if legacy_rr_dlssd.is_file() and is_pe64_file(legacy_rr_dlssd):
                    try:
                        legacy_dlssd_saved = legacy_rr_dlssd.read_bytes()
                    except OSError:
                        legacy_dlssd_saved = None
                for stale_dir in (game / "openrr-amd", game / "opennr-rr"):
                    if stale_dir.is_dir() and not stale_dir.is_symlink():
                        shutil.rmtree(stale_dir, ignore_errors=True)
                        log("out", "Removed legacy %s/." % stale_dir.name)

            _put_dir(game, "OptiScaler/plugins", new_entries, owned, owned_dirs)
            _put_file(game, Path(orr_asi_src), f"OptiScaler/plugins/{rr_asi_name}", new_entries, owned, owned_dirs)
            _save_existing(game, rr_dir_name, new_entries, owned)
            shutil.rmtree(game / rr_dir_name / "lang", ignore_errors=True)
            _copy_tree_filtered(Path(orr_assets_src), game / rr_dir_name, skip_top=("aco",))
            shutil.rmtree(game / rr_dir_name / "aco", ignore_errors=True)
            new_entries.append(f"D {rr_dir_name}")
            owned.add(rr_dir_name)
            if orr_ini_src and Path(orr_ini_src).is_file():
                snap_otter_ini = (preserved_openrr / "OtterRR.ini") if preserved_openrr else None
                snap_legacy_ini = (preserved_openrr / "openrr-amd.ini") if preserved_openrr else None
                if orr_is_v2:
                    if (game / "OtterRR.ini").is_file() or (game / "openrr-amd.ini").is_file():
                        # Preserve pre-existing unmanaged OtterRR.ini / openrr-amd.ini without shadowing it.
                        pass
                    elif snap_otter_ini is not None and snap_otter_ini.is_file():
                        _put_file(game, snap_otter_ini, "OtterRR.ini", new_entries, owned, owned_dirs)
                    elif snap_legacy_ini is not None and snap_legacy_ini.is_file():
                        _put_file(game, snap_legacy_ini, "openrr-amd.ini", new_entries, owned, owned_dirs)
                        log("out", "Preserved existing user openrr-amd.ini across OtterRR upgrade.")
                    else:
                        _put_file(game, Path(orr_ini_src), rr_ini_name, new_entries, owned, owned_dirs)
                else:
                    if not (game / "openrr-amd.ini").is_file() and snap_legacy_ini is not None and snap_legacy_ini.is_file():
                        _put_file(game, snap_legacy_ini, "openrr-amd.ini", new_entries, owned, owned_dirs)
                    else:
                        _put_file(game, Path(orr_ini_src), rr_ini_name, new_entries, owned, owned_dirs)

            # Resolve nvngx_dlssd.dll: user-provided (cached in package) -> package cache -> game folder -> backed-up -> pre-remove snapshot -> in-place legacy
            pkg_cached_dlssd = root / rr_dir_name / "nvngx_dlssd.dll"
            dlssd_installed = False
            if dlssd_path:
                try:
                    extract_dlssd(Path(dlssd_path), pkg_cached_dlssd)
                    shutil.copy2(pkg_cached_dlssd, game / rr_dir_name / "nvngx_dlssd.dll")
                    dlssd_installed = True
                    log("out", f"Cached nvngx_dlssd.dll into package and copied to {rr_dir_name}/.")
                except ValueError as e:
                    log("err", str(e))
                    return 1
            else:
                dlssd_cands = [
                    root / "OtterRR" / "nvngx_dlssd.dll",
                    root / "openrr-amd" / "nvngx_dlssd.dll",
                    root / "nvngx_dlssd.dll",
                    game / "nvngx_dlssd.dll",
                    game / BACKUP_DIR / "OtterRR" / "nvngx_dlssd.dll",
                    game / BACKUP_DIR / "openrr-amd" / "nvngx_dlssd.dll",
                ]
                if preserved_openrr is not None:
                    dlssd_cands.append(preserved_openrr / "nvngx_dlssd.dll")
                for cand in dlssd_cands:
                    if cand.is_file() and is_pe64_file(cand):
                        shutil.copy2(cand, game / rr_dir_name / "nvngx_dlssd.dll")
                        dlssd_installed = True
                        if preserved_openrr is not None and cand.parent == preserved_openrr:
                            log("out", f"Migrated existing nvngx_dlssd.dll to {rr_dir_name}/ across upgrade.")
                        else:
                            log("out", f"Copied nvngx_dlssd.dll to {rr_dir_name}/ (from %s)." % cand)
                        break
                if not dlssd_installed and legacy_dlssd_saved is not None:
                    _atomic_copy_bytes(legacy_dlssd_saved, game / rr_dir_name / "nvngx_dlssd.dll")
                    dlssd_installed = True
                    log("out", f"Migrated nvngx_dlssd.dll from legacy openrr-amd/ to {rr_dir_name}/.")
            if not dlssd_installed:
                log("out", f"Note: nvngx_dlssd.dll (310.9.1.0 / 310.9.16.0) was not found; place or import it into {rr_dir_name}/ for Ray Reconstruction.")

            # Populate OtterRR's CJK font from the shared dlssnr-amd copy when deduplicated in the package,
            # then configure OptiScaler.ini whenever OtterRR is installed (regardless of language).
            cjk_font = game / rr_dir_name / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf"
            if not cjk_font.is_file():
                for shared_font in (
                    root / "dlssnr-amd" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf",
                    game / "dlssnr-amd" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf",
                ):
                    if shared_font.is_file():
                        cjk_font.parent.mkdir(parents=True, exist_ok=True)
                        shutil.copy2(shared_font, cjk_font)
                        break
            if cjk_font.is_file():
                cjk_font_path = _to_wine_path(cjk_font)

            rr_logs = ("OtterRR.log", "OtterRR.dred", "OtterRR-crash.dmp", "openrr-amd.log", "openrr-amd.dred", "openrr-control.bin", "openrr-amd-crash.dmp") if orr_is_v2 else ("openrr-amd.log", "openrr-control.bin", "openrr-amd-crash.dmp")
            _record_logs(game, rr_logs, new_entries, owned)
            exempt_exe = find_openrr_vulkan_auto_exempt_exe(game, root) if openrr_spoof == "auto" else None
            brand = "OtterRR" if orr_is_v2 else "OpenRR"
            if exempt_exe:
                log("out", "%s %s installed (spoof: auto; CheckQuirks Vulkan=auto exemption matched %s)." % (brand, orr_ver_label, exempt_exe))
            else:
                log("out", "%s %s installed (spoof: %s)." % (brand, orr_ver_label, "auto" if openrr_spoof == "auto" else "full"))
        else:
            exempt_exe = None

        if want_camera_filters:
            if not pkg.has_camera_filters and not camera_filters_override:
                log("err", "CameraFilters is not bundled in this package (x86_64 only).")
                return 1
            cf_asi_src = (camera_filters_override or {}).get("asiPath") or (root / "optiscaler" / "asi" / "CameraFilters.asi")
            cf_ver_label = (camera_filters_override or {}).get("version") or pkg.camera_filters_version or "2.0.0"
            if not Path(cf_asi_src).is_file() or not is_pe64_file(Path(cf_asi_src)):
                log("err", "CameraFilters payload is missing or invalid (CameraFilters.asi).")
                return 1
            _put_dir(game, "OptiScaler/plugins", new_entries, owned, owned_dirs)
            _put_file(game, Path(cf_asi_src), "OptiScaler/plugins/CameraFilters.asi", new_entries, owned, owned_dirs)
            cf_data_src: Optional[Path] = None
            if camera_filters_override:
                raw_data = camera_filters_override.get("dataDir")
                if raw_data:
                    cf_data_src = Path(raw_data)
            else:
                for cand_data in (Path(cf_asi_src).parent / "CameraFilters", root / "optiscaler" / "asi" / "CameraFilters"):
                    if cand_data.is_dir() and not cand_data.is_symlink():
                        cf_data_src = cand_data
                        break
            cf_data_copied = 0
            if cf_data_src is not None and cf_data_src.is_dir():
                try:
                    cf_data_copied = _put_camera_filters_data(
                        game, cf_data_src, "OptiScaler/plugins/CameraFilters", new_entries, owned, owned_dirs
                    )
                except ValueError as exc:
                    log("err", str(exc))
                    return 1
            # Configure OptiScaler's menu CJK font unconditionally (only when TTFFontPath is unset/auto)
            # so zh-CN/zh-TW/zh-HK/ja-JP and in-game language switching work on any Linux locale.
            if cjk_font_path is None:
                for shared_font in (
                    game / "dlssnr-amd" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf",
                    game / "OtterRR" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf",
                    game / "openrr-amd" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf",
                    root / "dlssnr-amd" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf",
                ):
                    if shared_font.is_file():
                        if shared_font.parents[3] == game:
                            cjk_font_path = _to_wine_path(shared_font)
                        else:
                            _put_dir(game, "OptiScaler/fonts", new_entries, owned, owned_dirs)
                            _put_file(game, shared_font, "OptiScaler/fonts/NotoSansCJKsc-Regular.ttf", new_entries, owned, owned_dirs)
                            cjk_font_path = _to_wine_path(game / "OptiScaler" / "fonts" / "NotoSansCJKsc-Regular.ttf")
                        break
            _record_logs(game, ("CameraFilters.log",), new_entries, owned)
            if cf_data_copied > 0:
                log("out", "CameraFilters %s (+ CameraFilters/ companion data, %d files) installed into OptiScaler/plugins/ (LoadAsiPlugins=true)." % (cf_ver_label, cf_data_copied))
            else:
                log("out", "CameraFilters %s installed into OptiScaler/plugins/ (LoadAsiPlugins=true)." % cf_ver_label)

        if want_opensr:
            osr_asi = Path((opensr_override or {}).get("asiPath") or (root / "optiscaler/asi/opensr-amd.asi"))
            osr_assets = Path((opensr_override or {}).get("assetsDir") or (root / "opensr-amd"))
            if not pkg.has_opensr or not is_pe64_file(osr_asi) or not (osr_assets / "shaders").is_dir():
                log("err", "OpenSR payload is missing or invalid (opensr-amd.asi or shaders).")
                return 1
            user_dll = preserved_opensr_dll or read_opensr_user_dll(game)
            _put_dir(game, "OptiScaler/plugins", new_entries, owned, owned_dirs)
            _put_file(game, osr_asi, "OptiScaler/plugins/opensr-amd.asi", new_entries, owned, owned_dirs)
            _save_existing(game, "opensr-amd", new_entries, owned)
            target = game / "opensr-amd"
            new_entries.append("D opensr-amd")
            owned.add("opensr-amd")
            _copy_tree_filtered(osr_assets, target, skip_top=("aco",))
            if isinstance(user_dll, Path):
                dll_path = target / "nvngx_dlss.dll"
                dll_path.unlink(missing_ok=True)
                dll_path.symlink_to(user_dll)
            elif user_dll is not None:
                _atomic_copy_bytes(user_dll, target / "nvngx_dlss.dll")
            osr_font = target / "lang/fonts/NotoSansCJKsc-Regular.ttf"
            shared_font = root / "dlssnr-amd/lang/fonts/NotoSansCJKsc-Regular.ttf"
            if not osr_font.is_file() and shared_font.is_file():
                osr_font.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(shared_font, osr_font)
            if cjk_font_path is None and osr_font.is_file():
                cjk_font_path = _to_wine_path(osr_font)
            _record_logs(game, ("opensr-amd.log", "opensr-amd-crash.dmp"), new_entries, owned)
            osr_version = (opensr_override or {}).get("version") or pkg.opensr_version
            log("out", "OpenSR %s installed (Dx12Upscaler=OpenSR; D3D12 under Proton)." % osr_version)

        apply_plugin_language(game, lang=lang, want_nr=want_nr, want_openrr=want_openrr, want_opensr=want_opensr)

        if want_optipatcher:
            if not pkg.has_optipatcher:
                log("err", "OptiPatcher.asi is not bundled in this package (x86_64 only).")
                return 1
            op_src = root / "optiscaler" / "asi" / "OptiPatcher.asi"
            if optipatcher_override and Path(optipatcher_override).is_file() and not Path(optipatcher_override).is_symlink():
                op_src = Path(optipatcher_override)
            _put_dir(game, "OptiScaler/plugins", new_entries, owned, owned_dirs)
            _put_file(game, op_src, "OptiScaler/plugins/OptiPatcher.asi", new_entries, owned, owned_dirs)
            log("out", "OptiPatcher.asi installed into OptiScaler/plugins/.")

        _append_manifest(game, new_entries)
        manifest_appended = True
        if proxy != "dxgi.dll":
            _relocate_optiscaler_proxy(game, proxy, owned, log)

        ini_path = game / "OptiScaler.ini"
        if ini_path.is_file():
            patch_optiscaler_ini(
                ini_path,
                want_nr=want_nr,
                want_openrr=want_openrr,
                openrr_spoof=openrr_spoof,
                prior_openrr=False,
                cjk_font_path=cjk_font_path,
                vulkan_auto=bool(exempt_exe),
                want_opensr=want_opensr,
            )
        return 0
    finally:
        if not manifest_appended and new_entries:
            try:
                _append_manifest(game, new_entries)
            except OSError:
                pass


def install_rtx_remix_mc(
    pkg: Package,
    game_dir: Path,
    want_nr: bool,
    want_openrr: bool,
    openrr_spoof: str,
    want_optipatcher: bool,
    dlssd_path: Optional[str],
    log: Callable[[str, str], None],
    lang: str = "en",
    optipatcher_override: Optional[Path] = None,
    openrr_override: Optional[dict] = None,
    rtx_mc_override: Optional[dict] = None,
    dlssnr_override: Optional[dict] = None,
    want_camera_filters: bool = False,
    camera_filters_override: Optional[dict] = None,
) -> int:
    """Install RTX Remix for Minecraft AMD patch (OptiScaler.dll + patched remixbridge.dll + optional OpenRR/CameraFilters/NR)
    into a Wine/Proton Windows Minecraft ``remix-sdk/`` directory using the standard v2-per-file manifest."""
    root = pkg.root
    if not root or not pkg.has_rtx_remix_mc:
        log("err", "RTX Remix for Minecraft AMD patch payload is missing from this package (x86_64 only).")
        return 1
    game = Path(game_dir)
    manifest = game / MANIFEST
    openrr_snap = snapshot_openrr_user_state(game) if want_openrr else None
    try:
        if manifest.is_file():
            log("out", "Found a previous installation, removing it first.")
            proc = subprocess.run(
                ["bash", str(pkg.install_sh), str(game), "remove"],
                stdin=subprocess.DEVNULL, capture_output=True, text=True,
            )
            for ln in (proc.stdout or "").splitlines():
                log("out", ln)
            for ln in (proc.stderr or "").splitlines():
                log("err", ln)
            if proc.returncode != 0:
                return proc.returncode

        if not (game / "d3d9.dll").is_file():
            log("err", "Expected remix-sdk/d3d9.dll in %s." % game)
            return 1

        rtx_src = (rtx_mc_override or {}).get("dllPath") or (root / "rtx-remix-mc" / "remixbridge.dll")
        rtx_ver = (rtx_mc_override or {}).get("version") or pkg.rtx_remix_mc_version or "0.2.0-amd.1"
        if not Path(rtx_src).is_file() or not is_pe64_file(Path(rtx_src)):
            log("err", "Patched remixbridge.dll is missing or invalid: %s" % rtx_src)
            return 1

        rel = root / "optiscaler" / "release"
        entries = ["# format=v2-per-file", "F " + MANIFEST]
        owned = {MANIFEST}
        owned_dirs: set[str] = set()
        manifest_written = False

        try:
            # Deploy OptiScaler.dll under its original name (remixbridge.dll loads OptiScaler.dll directly).
            _put_file(game, rel / "OptiScaler.dll", "OptiScaler.dll", entries, owned, owned_dirs)
            _put_file(game, rel / "OptiScaler.ini", "OptiScaler.ini", entries, owned, owned_dirs)
            skip_plugins = {
                "OptiScaler/plugins/dlssnr-amd.asi",
                "OptiScaler/plugins/OtterRR.asi",
                "OptiScaler/plugins/openrr-amd.asi",
                "OptiScaler/plugins/openrr.asi",
                "OptiScaler/plugins/openrr-ngx-host.dll",
                "OptiScaler/plugins/opensr-amd.asi",
                "OptiScaler/plugins/CameraFilters.asi",
                "OptiScaler/plugins/OptiPatcher.asi",
            }
            _put_files(game, rel / "OptiScaler", "OptiScaler", entries, owned, owned_dirs, skip_rel=skip_plugins)
            if (rel / "Licenses").is_dir():
                _put_files(game, rel / "Licenses", "OptiScaler/Licenses", entries, owned, owned_dirs)
            opti_lic = root / "optiscaler" / "OptiScaler_LICENSE.txt"
            if opti_lic.is_file():
                _put_file(game, opti_lic, "OptiScaler/Licenses/OptiScaler_LICENSE.txt", entries, owned, owned_dirs)
            _put_dir(game, "OptiScaler/plugins", entries, owned, owned_dirs)

            # Backup original NVIDIA remixbridge.dll via _put_file -> dlssnr-amd-backup/remixbridge.dll
            # so uninstall restores NVIDIA's original DLL losslessly.
            _put_file(game, Path(rtx_src), "remixbridge.dll", entries, owned, owned_dirs)
            log("out", "Installed RTX Remix Minecraft AMD patch %s (remixbridge.dll backed up for clean uninstall)." % rtx_ver)

            # Optional Mochizuki NR (off by default for MC; supported if explicitly enabled)
            if want_nr:
                dnr_root = Path((dlssnr_override or {}).get("path") or root)
                dnr_asi = dnr_root / "optiscaler" / "asi" / "dlssnr-amd.asi"
                if not dnr_asi.is_file():
                    dnr_asi = root / "optiscaler" / "asi" / "dlssnr-amd.asi"
                if not dnr_asi.is_file():
                    log("err", "dlssnr-amd.asi not found in package.")
                    return 1
                _put_file(game, dnr_asi, "OptiScaler/plugins/dlssnr-amd.asi", entries, owned, owned_dirs)
                _save_existing(game, "dlssnr-amd", entries, owned)
                _copy_tree_filtered(dnr_root / "dlssnr-amd", game / "dlssnr-amd")
                for bin_name in ("CC_SILVER_AARDWOLD.bin", "CC_SMALL_FP8.bin"):
                    pkg_bin = root / "dlssnr-amd" / bin_name
                    if pkg_bin.is_file() and not (game / "dlssnr-amd" / bin_name).is_file():
                        shutil.copy2(pkg_bin, game / "dlssnr-amd" / bin_name)
                entries.append("D dlssnr-amd")
                owned.add("dlssnr-amd")
                ini_src = dnr_root / "ini" / "dlssnr-amd-optiscaler-renodx.ini"
                if not ini_src.is_file():
                    ini_src = root / "ini" / "dlssnr-amd-optiscaler-renodx.ini"
                if ini_src.is_file():
                    _put_file(game, ini_src, "dlssnr-amd.ini", entries, owned, owned_dirs)
                _record_logs(game, ("dlssnr-amd.log",), entries, owned)

            _record_logs(game, ("OptiScaler.log", "OptiScaler.dred"), entries, owned)
            manifest.write_text("\n".join(entries) + "\n", encoding="utf-8")
            manifest_written = True

            rc = apply_optiscaler_addons(
                pkg, game, want_nr=want_nr, want_openrr=want_openrr, openrr_spoof=openrr_spoof,
                want_optipatcher=want_optipatcher, dlssd_path=dlssd_path, log=log,
                lang=lang, optipatcher_override=optipatcher_override, openrr_override=openrr_override,
                want_camera_filters=want_camera_filters, camera_filters_override=camera_filters_override,
                preserved_openrr=openrr_snap,
            )
            if rc != 0:
                return rc

            # RTX Remix for Minecraft ALWAYS requires Vulkan spoofing + ASI plugin loading enabled
            # (even if OpenRR is turned off).
            ini_path = game / "OptiScaler.ini"
            if ini_path.is_file():
                _set_ini_key(ini_path, "Plugins", "LoadAsiPlugins", "true")
                _set_ini_key(ini_path, "Spoofing", "Vulkan", "true")
                _set_ini_key(ini_path, "Spoofing", "VulkanExtensionSpoofing", "true")
                if want_openrr and openrr_spoof == "full":
                    _set_ini_key(ini_path, "Spoofing", "Dxgi", "true")

            log("out", "Installed the rtx-remix-mc route into: %s" % game)
            log("out", "Note (Linux experimental): launch Windows PrismLauncher + Windows Java inside Wine / Proton / Bottles.")
            return 0
        finally:
            if not manifest_written and len(entries) > 2:
                try:
                    manifest.write_text("\n".join(entries) + "\n", encoding="utf-8")
                except OSError:
                    pass
    finally:
        cleanup_openrr_snapshot(openrr_snap)
