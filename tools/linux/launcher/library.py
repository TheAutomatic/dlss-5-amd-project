"""Game library discovery for Linux: Steam, Heroic, Lutris and manually added folders.

Also: a tiny VDF (Valve KeyValues) parser, the "where is the real game exe" heuristic, PE
bitness detection and detection of an existing DLSSNR-AMD installation in a game folder.
Everything here is best effort: a broken launcher config must never break the library.
"""
from __future__ import annotations

import hashlib
import json
import os
import re
import struct
import time
from pathlib import Path

MANIFEST = "dlssnr-amd-install.txt"

# ---------------------------------------------------------------------------------------------
# VDF
# ---------------------------------------------------------------------------------------------
_VDF_TOKEN = re.compile(r'\s*(?:(//[^\n]*)|"((?:[^"\\]|\\.)*)"|(\{)|(\})|([^\s{}"]+))', re.S)
_VDF_ESC = {"n": "\n", "t": "\t", "\\": "\\", '"': '"'}


def parse_vdf(text: str) -> dict:
    """Parse text KeyValues into nested dicts. Keys are lower-cased (Steam is case-insensitive);
    later duplicates win. Conditional suffixes like ``[$WIN32]`` are kept as plain tokens."""
    root: dict = {}
    stack = [root]
    key = None
    pos = 0
    n = len(text)
    while pos < n:
        m = _VDF_TOKEN.match(text, pos)
        if not m or m.end() == pos:
            break
        pos = m.end()
        comment, quoted, open_b, close_b, bare = m.groups()
        if comment is not None:
            continue
        if open_b:
            child: dict = {}
            if key is not None:
                stack[-1][key.lower()] = child
            stack.append(child)
            key = None
            continue
        if close_b:
            if len(stack) > 1:
                stack.pop()
            key = None
            continue
        tok = quoted if quoted is not None else bare
        if tok is None:
            continue
        if quoted is not None:
            tok = re.sub(r"\\(.)", lambda mm: _VDF_ESC.get(mm.group(1), "\\" + mm.group(1)), tok)
        elif tok.startswith("[$") and key is None:
            continue  # conditional after a value
        if key is None:
            key = tok
        else:
            stack[-1][key.lower()] = tok
            key = None
    return root


def _read_vdf(path: Path) -> dict:
    try:
        return parse_vdf(path.read_text(encoding="utf-8", errors="replace"))
    except OSError:
        return {}


# ---------------------------------------------------------------------------------------------
# PE bitness
# ---------------------------------------------------------------------------------------------
PE_MACHINES = {0x14C: 32, 0x8664: 64, 0xAA64: 64}


def pe_bits(path) -> int | None:
    """32 / 64 for a Windows PE image, None when unreadable or not PE."""
    try:
        with open(path, "rb") as f:
            head = f.read(4096)
            if len(head) < 0x40 or head[:2] != b"MZ":
                return None
            off = struct.unpack_from("<I", head, 0x3C)[0]
            if off + 6 > len(head):
                f.seek(off)
                sig = f.read(6)
            else:
                sig = head[off:off + 6]
            if len(sig) < 6 or sig[:4] != b"PE\0\0":
                return None
            return PE_MACHINES.get(struct.unpack_from("<H", sig, 4)[0])
    except (OSError, struct.error):
        return None


def folder_bits(folder: Path) -> list:
    """Bitness of every *.exe directly in folder (what install.sh itself looks at)."""
    seen = set()
    try:
        for e in os.scandir(folder):
            if e.is_file() and e.name.lower().endswith(".exe"):
                b = pe_bits(e.path)
                if b:
                    seen.add(b)
    except OSError:
        pass
    return sorted(seen)


# ---------------------------------------------------------------------------------------------
# Finding the folder with the real game exe
# ---------------------------------------------------------------------------------------------
_SKIP_EXE = re.compile(
    r"(?i)^(unins\d*|.*setup.*|.*install.*|vc_?redist.*|dxwebsetup|dxsetup|.*crash.*|.*report.*|"
    r".*launcher.*|.*redist.*|.*uploader.*|easyanticheat.*|eac.*|battleye.*|be_service.*|.*prereq.*|"
    r"dotnet.*|ndp\d+.*|physx.*|oalinst|.*cefprocess.*|.*helper.*|.*updater?.*|.*patcher.*|7z.*|"
    r"unitycrashhandler.*|quicksfv|.*touchup.*|.*cleanup.*|cefsharp.*|crs-.*|zfgamebrowser|"
    r"subprocess|python.*|steamerrorreporter.*|steamservice|"
    r"otterrr-cap-check.*|openrr-cap-check.*|nr_present_probe.*|person-worker.*|dlssnr_extract_model.*|dlssnr-int4-weights.*|redotter.*|optiscalernr\.?launcher.*|"
    r".*trainer.*|.*cheatengine.*|(?:.*[_\-\s.])?cheats?(?:[_\-\s.\d].*)?)\.exe$")
_SKIP_DIRS = {
    "_commonredist", "commonredist", "redist", "_redist", "redistributables", "__installer", "installer",
    "installers", "directx", "vcredist", "easyanticheat", "battleye", "support", "prerequisites",
    "dotnetfx", "physx", "thirdparty", "extras", "__macosx", "crashreportclient", "dxsetup", "eac",
    "steamworks shared", "binaries_linux", "linux", "mono", "monobleedingedge", "jre", "java",
    "optiscaler", "optiscaler-compat-backup", "otterrr", "openrr-amd", "opennr-rr", "opensr-amd",
    "dlssnr-amd", "dlssnr-amd-backup", "lmxxf-modules", "person-model", "vk-override", "reshade-shaders",
    "model-tools",
}
_MAX_DEPTH = 4
_MAX_ENTRIES = 6000
_exe_cache: dict = {}


def _shipping_exe(root: Path):
    """Unreal Engine: <project>/Binaries/Win64|Win32/*-Shipping.exe (not Engine/)."""
    best = None
    try:
        for proj in os.scandir(root):
            if not proj.is_dir() or proj.name.lower() == "engine":
                continue
            for arch in ("Win64", "WinGDK", "Win32"):
                d = Path(proj.path) / "Binaries" / arch
                try:
                    for e in os.scandir(d):
                        if e.is_file() and e.name.lower().endswith("-shipping.exe"):
                            size = e.stat().st_size
                            if best is None or size > best[1]:
                                best = (Path(e.path), size)
                except OSError:
                    continue
    except OSError:
        pass
    return best[0] if best else None


def find_game_exe(install_dir) -> Path | None:
    """Return the exe that most likely is the game (its folder is where to install).

    Prefer an Unreal ``*-Shipping.exe``; otherwise walk a few levels and take the largest exe that
    is not a redistributable / launcher / crash handler (falling back to the largest of all).
    """
    root = Path(install_dir)
    try:
        st = root.stat()
    except OSError:
        return None
    key = (str(root), st.st_mtime_ns)
    if key in _exe_cache:
        return _exe_cache[key]
    exe = _shipping_exe(root)
    if exe is None:
        good, anyexe = None, None
        count = 0
        stack = [(root, 0)]
        while stack and count < _MAX_ENTRIES:
            d, depth = stack.pop()
            try:
                entries = list(os.scandir(d))
            except OSError:
                continue
            for e in entries:
                count += 1
                try:
                    if e.is_dir(follow_symlinks=False):
                        low = e.name.lower()
                        if depth < _MAX_DEPTH and low not in _SKIP_DIRS and not low.startswith("backup-amd-presr") and not e.name.startswith("."):
                            if not (low == "engine" and depth == 0):
                                stack.append((Path(e.path), depth + 1))
                    elif e.name.lower().endswith(".exe") and e.is_file():
                        size = e.stat().st_size
                        cand = (size, -depth, Path(e.path))
                        if anyexe is None or cand[:2] > anyexe[:2]:
                            anyexe = cand
                        if not _SKIP_EXE.match(e.name) and (good is None or cand[:2] > good[:2]):
                            good = cand
                except OSError:
                    continue
        pick = good or anyexe
        exe = pick[2] if pick else None
    _exe_cache[key] = exe
    return exe


def direct_exe(folder: Path):
    """(exe, looks_like_the_game) for the largest exe directly in folder; (None, False) if there is none."""
    direct = []
    try:
        for e in os.scandir(folder):
            if e.is_file() and e.name.lower().endswith(".exe"):
                direct.append((e.stat().st_size, Path(e.path)))
    except OSError:
        return None, False
    if not direct:
        return None, False
    good = [d for d in direct if not _SKIP_EXE.match(d[1].name)]
    return (max(good)[1], True) if good else (max(direct)[1], False)


def is_rtx_remix_mc_sdk(path: Path) -> bool:
    """True when ``path`` looks like an RTX Remix for Minecraft ``remix-sdk/`` directory."""
    try:
        p = Path(path)
        if not p.is_dir():
            return False
        if not (p / "d3d9.dll").is_file():
            return False
        return (
            (p / "remixbridge.dll").is_file()
            or (p / "dlssnr-amd-backup" / "remixbridge.dll").is_file()
        )
    except OSError:
        return False


def find_rtx_remix_mc_sdk(path: Path) -> Path | None:
    """Locate ``remix-sdk/`` directly in ``path`` or inside a standard Minecraft / Prism instance dir."""
    base = Path(path)
    for cand in (base, base / "remix-sdk", base / ".minecraft" / "remix-sdk", base / "minecraft" / "remix-sdk"):
        if is_rtx_remix_mc_sdk(cand):
            return cand
    return None


_MC_SEMVER_RE = re.compile(r"^\s*v?(\d+)\.(\d+)\.(\d+)(?!\d)", re.I)
_MC_JAR_MC_SEG_RE = re.compile(r"(?:^|[-_.])mc\d+\.\d+(?:\.\d+)?(?=$|[-_.])", re.I)
_MC_JAR_VER_RE = re.compile(r"(?:^|[-_])(\d+\.\d+\.\d+)(?=$|[-_.])")
_MC_FABRIC_ID_RE = re.compile(r'"id"\s*:\s*"rtx[-_]remix[-_]renderer"', re.I)
_MC_FABRIC_VER_RE = re.compile(r'"version"\s*:\s*"([^"]+)"', re.I)
_MC_TOML_ID_RE = re.compile(r'modId\s*=\s*"rtx[-_]remix[-_]renderer"', re.I)
_MC_TOML_VER_RE = re.compile(r'version\s*=\s*"([^"]+)"', re.I)


def _parse_mc_semver(text: str) -> tuple[int, int, int] | None:
    if not text:
        return None
    m = _MC_SEMVER_RE.match(text)
    if not m:
        return None
    return (int(m.group(1)), int(m.group(2)), int(m.group(3)))


def _fmt_mc_semver(ver: tuple[int, int, int]) -> str:
    return f"{ver[0]}.{ver[1]}.{ver[2]}"


def _extract_mc_jar_version(jar_path: Path) -> tuple[int, int, int] | None:
    import zipfile

    stem = jar_path.name[:-4] if jar_path.name.lower().endswith(".jar") else jar_path.name
    stripped = _MC_JAR_MC_SEG_RE.sub("-", stem)
    m = _MC_JAR_VER_RE.search(stripped)
    if m:
        parsed = _parse_mc_semver(m.group(1))
        if parsed is not None:
            return parsed
    try:
        with zipfile.ZipFile(jar_path, "r") as zf:
            names = set(zf.namelist())
            if "fabric.mod.json" in names:
                info = zf.getinfo("fabric.mod.json")
                if 0 < info.file_size <= 65536:
                    txt = zf.read(info).decode("utf-8", errors="replace")
                    if _MC_FABRIC_ID_RE.search(txt):
                        vm = _MC_FABRIC_VER_RE.search(txt)
                        if vm:
                            parsed = _parse_mc_semver(vm.group(1))
                            if parsed is not None:
                                return parsed
            for toml_name in ("META-INF/neoforge.mods.toml", "META-INF/mods.toml"):
                if toml_name in names:
                    info = zf.getinfo(toml_name)
                    if 0 < info.file_size <= 65536:
                        txt = zf.read(info).decode("utf-8", errors="replace")
                        if _MC_TOML_ID_RE.search(txt):
                            vm = _MC_TOML_VER_RE.search(txt)
                            if vm:
                                parsed = _parse_mc_semver(vm.group(1))
                                if parsed is not None:
                                    return parsed
    except (OSError, zipfile.BadZipFile, KeyError, ValueError):
        pass
    return None


def _rva_to_file_offset(data: bytes, sec_table_off: int, sec_count: int, rva: int) -> int:
    for i in range(sec_count):
        off = sec_table_off + i * 40
        if off + 40 > len(data):
            return 0
        virt_size, virt_addr, raw_size, raw_ptr = struct.unpack_from("<IIII", data, off + 8)
        span = virt_size if virt_size > raw_size else raw_size
        if virt_addr <= rva < virt_addr + span:
            delta = rva - virt_addr
            if delta >= raw_size:
                return 0
            fo = raw_ptr + delta
            return fo if fo < len(data) else 0
    return 0


def _read_asciiz(data: bytes, offset: int, max_len: int = 256) -> str:
    if offset <= 0 or offset >= len(data):
        return ""
    limit = min(len(data), offset + max_len)
    end = data.find(b"\x00", offset, limit)
    if end < 0:
        return ""
    return data[offset:end].decode("ascii", errors="ignore")


def _is_pe64_legacy_remixbridge_01x(dll_path: Path) -> bool:
    try:
        st = dll_path.stat()
        if st.st_size < 0x100 or st.st_size > 32 * 1024 * 1024:
            return False
        data = dll_path.read_bytes()
        if len(data) < 0x100 or data[:2] != b"MZ":
            return False
        if b"optiscaler.dll" in data.lower():
            return False
        (pe_off,) = struct.unpack_from("<i", data, 0x3C)
        if pe_off <= 0 or pe_off + 24 > len(data) or data[pe_off : pe_off + 4] != b"PE\x00\x00":
            return False
        machine, sec_count = struct.unpack_from("<HH", data, pe_off + 4)
        (opt_size,) = struct.unpack_from("<H", data, pe_off + 20)
        if machine != 0x8664 or opt_size < 120:
            return False
        opt_off = pe_off + 24
        if opt_off + opt_size > len(data):
            return False
        (opt_magic,) = struct.unpack_from("<H", data, opt_off)
        if opt_magic != 0x020B:
            return False
        (num_rvas,) = struct.unpack_from("<I", data, opt_off + 108)
        if num_rvas < 1:
            return False
        export_rva, export_size = struct.unpack_from("<II", data, opt_off + 112)
        if export_rva == 0 or export_size < 40:
            return False
        sec_table_off = opt_off + opt_size
        exp_off = _rva_to_file_offset(data, sec_table_off, sec_count, export_rva)
        if exp_off == 0 or exp_off + 40 > len(data):
            return False
        (name_count,) = struct.unpack_from("<I", data, exp_off + 24)
        (names_rva,) = struct.unpack_from("<I", data, exp_off + 32)
        if name_count == 0 or name_count > 16384 or names_rva == 0:
            return False
        names_off = _rva_to_file_offset(data, sec_table_off, sec_count, names_rva)
        if names_off == 0 or names_off + name_count * 4 > len(data):
            return False
        has_init = False
        has_v020 = False
        for i in range(name_count):
            (nrva,) = struct.unpack_from("<I", data, names_off + i * 4)
            noff = _rva_to_file_offset(data, sec_table_off, sec_count, nrva)
            nm = _read_asciiz(data, noff, 256)
            if nm == "Java_com_nvidia_rtxremix_RemixBridge_initialize":
                has_init = True
            elif nm in (
                "Java_com_nvidia_rtxremix_RemixBridge_waterNormalsTextureSize",
                "Java_com_nvidia_rtxremix_RemixBridge_setCrashDirectory",
            ):
                has_v020 = True
        return has_init and not has_v020
    except (OSError, struct.error, ValueError):
        return False


def inspect_rtx_remix_mc_version(sdk_dir: Path | str, patch_version: str = "") -> dict:
    """3-layer RTX Remix MC version check matching Windows GamePaths.InspectRtxRemixMcVersion."""
    info = {
        "markerVersion": "",
        "modVersion": "",
        "peLegacy01x": False,
        "warningKind": "",
        "detectedVersion": "",
    }
    try:
        sdk = Path(sdk_dir)
        if not sdk.is_dir():
            return info
        parent = sdk.parent if sdk.parent != sdk else None
        mc_dir = None
        if parent and (
            sdk.name.lower() == "remix-sdk"
            or (parent / ".rtx-remix-version").is_file()
            or (parent / "mods").is_dir()
        ):
            mc_dir = parent

        marker_ver = None
        mod_ver = None
        if mc_dir is not None:
            marker_path = mc_dir / ".rtx-remix-version"
            if marker_path.is_file():
                try:
                    raw = marker_path.read_bytes()
                    if 0 < len(raw) <= 4096:
                        txt = raw.decode("utf-8", errors="replace").strip()
                        token = txt.split("|", 1)[0]
                        marker_ver = _parse_mc_semver(token)
                        if marker_ver is not None:
                            info["markerVersion"] = _fmt_mc_semver(marker_ver)
                except OSError:
                    pass
            mods_dir = mc_dir / "mods"
            if mods_dir.is_dir():
                try:
                    for entry in mods_dir.iterdir():
                        low = entry.name.lower()
                        if not entry.is_file():
                            continue
                        if not (low.startswith("rtx-remix-renderer-") and low.endswith(".jar")):
                            continue
                        ver = _extract_mc_jar_version(entry)
                        if ver is not None and (mod_ver is None or ver > mod_ver):
                            mod_ver = ver
                            info["modVersion"] = _fmt_mc_semver(ver)
                except OSError:
                    pass

        if marker_ver is None and mod_ver is None:
            bak_dll = sdk / "dlssnr-amd-backup" / "remixbridge.dll"
            live_dll = sdk / "remixbridge.dll"
            if bak_dll.is_file():
                info["peLegacy01x"] = _is_pe64_legacy_remixbridge_01x(bak_dll)
            elif live_dll.is_file():
                info["peLegacy01x"] = _is_pe64_legacy_remixbridge_01x(live_dll)

        patch_ver = _parse_mc_semver(patch_version or "")
        patch_is_020_plus = patch_ver is not None and patch_ver >= (0, 2, 0)
        effective = (
            info["modVersion"]
            or info["markerVersion"]
            or ("0.1.x" if info["peLegacy01x"] else "")
        )
        info["detectedVersion"] = effective

        if patch_is_020_plus and effective in ("0.1.0", "0.1.1", "0.1.x"):
            info["warningKind"] = "legacy_01x"
        elif (
            mod_ver is not None
            and marker_ver is not None
            and mod_ver != marker_ver
            and mod_ver >= (0, 2, 0)
        ):
            info["warningKind"] = "unlaunched_upgrade"
    except OSError:
        pass
    return info


def resolve_game_folder(path) -> tuple:
    """(folder, exe) for a user-picked folder: RTX Remix MC remix-sdk/ first; then a real exe directly in it
    wins unless it is the top folder of an Unreal game; otherwise the game exe found below it; else whatever exe is there."""
    folder = Path(path)
    rtx_sdk = find_rtx_remix_mc_sdk(folder)
    if rtx_sdk is not None:
        return rtx_sdk, None
    shipping = _shipping_exe(folder)
    if shipping:
        return shipping.parent, shipping
    exe, good = direct_exe(folder)
    if exe and good:
        return folder, exe
    deep = find_game_exe(folder)
    if deep and not _SKIP_EXE.match(deep.name):
        return deep.parent, deep
    if exe:
        return folder, exe
    return (deep.parent if deep else folder), deep


# ---------------------------------------------------------------------------------------------
# Installation detection
# ---------------------------------------------------------------------------------------------
RUNTIME_FILES = {
    "OptiScaler.log",
    "OptiScaler.dred",
    "dlssnr-amd.log",
    "ReShade.log",
    "OtterRR.log",
    "OtterRR.dred",
    "OtterRR-crash.dmp",
    "openrr-amd.log",
    "openrr-amd.dred",
    "openrr-control.bin",
    "openrr-amd-crash.dmp",
    "CameraFilters.log",
    "opensr-amd.log",
    "opensr-amd-crash.dmp",
}


def read_manifest(folder: Path) -> list:
    try:
        text = (Path(folder) / MANIFEST).read_text(encoding="utf-8", errors="replace")
    except OSError:
        return []
    out = []
    for raw in text.splitlines():
        line = raw.lstrip("\ufeff").strip()
        if not line or line.startswith("#"):
            continue
        if len(line) >= 3 and line[1] == " " and line[0] in ("F", "D", "M", "L", "B"):
            kind, rel = line[0], line[2:].strip()
            if kind == "B" or not rel:
                continue
            out.append(rel + "/" if kind in ("D", "M") and not rel.endswith("/") else rel)
        else:
            out.append(line)
    return out


def ini_value(text: str, section: str, key: str) -> str | None:
    """First ``key = value`` inside ``[section]`` (line based; ';' / '#' lines are comments)."""
    current = None
    want_sec = section.casefold()
    want_key = key.casefold()
    for raw in text.splitlines():
        line = raw.strip()
        if not line or line[0] in ";#":
            continue
        if line.startswith("[") and line.endswith("]"):
            current = line[1:-1].strip().casefold()
            continue
        if current == want_sec and "=" in line:
            k, v = line.split("=", 1)
            if k.strip().casefold() == want_key:
                return v.strip()
    return None


def has_native_dlssd(folder, install_dir=None) -> bool:
    """True when the game itself ships a native nvngx_dlssd.dll (excluding our own openrr-amd/ copy)."""
    roots = []
    if folder:
        roots.append(Path(folder))
    if install_dir:
        inst = Path(install_dir)
        if not roots or inst != roots[0]:
            roots.append(inst)
    checked = set()
    for base in roots:
        if not base.is_dir():
            continue
        stack = [(base, 0)]
        seen = 0
        while stack and seen < 800:
            d, depth = stack.pop()
            key = str(d)
            if key in checked:
                continue
            checked.add(key)
            try:
                entries = list(os.scandir(d))
            except OSError:
                continue
            for e in entries:
                seen += 1
                low = e.name.lower()
                try:
                    if e.is_file(follow_symlinks=False) and low == "nvngx_dlssd.dll":
                        return True
                    if (
                        e.is_dir(follow_symlinks=False)
                        and depth < 4
                        and low not in ("otterrr", "openrr-amd", "opennr-rr", "opensr-amd", "dlssnr-amd", "optiscaler", ".git")
                        and not e.name.startswith(".")
                    ):
                        stack.append((Path(e.path), depth + 1))
                except OSError:
                    continue
    return False


def detect_install(folder) -> dict:
    """Detect the installed route and plugins in this folder.

    ``installed`` follows the installer's manifest. The route is inferred from the files:
    dxgi.dll + OptiScaler.ini => optiscaler, vulkan-1.dll + winevulkan.dll => vulkan (dx9 when the
    preset carries the D3D9 depth direction), dxgi.dll + ReShade.ini => reshade-feeder.
    ``foreign`` flags a proxy DLL that is not ours (another mod) - the installer would overwrite it.
    """
    folder = Path(folder)
    entries = read_manifest(folder)
    has = lambda n: (folder / n).exists()  # noqa: E731
    route = None
    installed_proxy = None
    proxy_names = ("dxgi.dll", "d3d12.dll", "winmm.dll", "winhttp.dll", "wininet.dll", "dbghelp.dll", "version.dll")
    if entries:
        names = {e.rstrip("/") for e in entries}
        for pname in proxy_names:
            if pname in names and has(pname):
                installed_proxy = pname
                break
        if is_rtx_remix_mc_sdk(folder) and ("OptiScaler.dll" in names or "remixbridge.dll" in names):
            route = "rtx-remix-mc"
        elif "OptiScaler.ini" in names or (installed_proxy and has("OptiScaler.ini")):
            route = "optiscaler"
        elif "winevulkan.dll" in names or ("vulkan-1.dll" in names and has("winevulkan.dll")):
            route = "reshade-feeder-vulkan"
            try:
                preset = (folder / "ReShadePreset.ini").read_text(encoding="utf-8", errors="replace")
                if "RESHADE_DEPTH_INPUT_IS_REVERSED=0" in preset:
                    route = "reshade-feeder-dx9"
            except OSError:
                pass
        elif "ReShade.ini" in names or (has("dxgi.dll") and has("ReShade.ini")):
            route = "reshade-feeder"
    foreign = None
    if not entries:
        for name in ("dxgi.dll", "d3d11.dll", "d3d12.dll", "dinput8.dll", "winmm.dll", "winhttp.dll", "wininet.dll", "dbghelp.dll", "version.dll", "vulkan-1.dll"):
            if has(name):
                foreign = name
                break
    model = None
    style = None
    try:
        ini = (folder / "dlssnr-amd.ini").read_text(encoding="utf-8", errors="replace")
        model = ini_value(ini, "Network", "Model")
        # every route's ini: [RenoDX] Enabled = 1 is the RenoDX style, 0 the wilsjo2 style
        enabled = ini_value(ini, "RenoDX", "Enabled")
        style = {"1": "renodx", "0": "wilsjo2"}.get(enabled or "")
    except OSError:
        pass
    nr = bool(entries) and (
        route not in ("optiscaler", "rtx-remix-mc") or (folder / "OptiScaler" / "plugins" / "dlssnr-amd.asi").is_file()
    )
    openrr = bool(entries) and (
        (folder / "OptiScaler" / "plugins" / "OtterRR.asi").is_file()
        or (folder / "OptiScaler" / "plugins" / "openrr-amd.asi").is_file()
    )
    opensr = bool(entries) and (folder / "OptiScaler" / "plugins" / "opensr-amd.asi").is_file()
    camera_filters = bool(entries) and (folder / "OptiScaler" / "plugins" / "CameraFilters.asi").is_file()
    optipatcher = bool(entries) and (folder / "OptiScaler" / "plugins" / "OptiPatcher.asi").is_file()
    openrr_spoof = "auto"
    if openrr:
        try:
            oini = (folder / "OptiScaler.ini").read_text(encoding="utf-8", errors="replace")
            dxgi = (ini_value(oini, "Spoofing", "Dxgi") or "").lower()
            if dxgi == "true":
                openrr_spoof = "full"
        except OSError:
            pass
    return {
        "installed": bool(entries),
        "route": route,
        "proxy": installed_proxy,
        "entries": len(entries),
        "foreign": foreign,
        "model": model,
        "style": style,
        "nr": nr,
        "openrr": openrr,
        "opensr": opensr,
        "cameraFilters": camera_filters,
        "optipatcher": optipatcher,
        "openrrSpoof": openrr_spoof,
    }


# ---------------------------------------------------------------------------------------------
# Steam
# ---------------------------------------------------------------------------------------------
# Tools and runtimes that are not games
_STEAM_SKIP_APPIDS = {"228980", "1070560", "1391110", "1628350", "1493710", "1887720", "2180100", "2348590",
                      "1161040", "1580130", "961940", "1420170", "1245040", "1113280", "1054830", "858280",
                      "930400", "2805730", "3658110"}
_STEAM_SKIP_NAME = re.compile(r"(?i)^(proton\b|steam linux runtime|steamworks common|steamvr|"
                              r"proton easyanticheat|proton battleye|steam audio)")


def steam_roots(home: Path) -> list:
    cands = [
        home / ".steam" / "steam",
        home / ".steam" / "root",
        home / ".local" / "share" / "Steam",
        home / ".var" / "app" / "com.valvesoftware.Steam" / ".local" / "share" / "Steam",
        home / ".var" / "app" / "com.valvesoftware.Steam" / "data" / "Steam",
        home / "snap" / "steam" / "common" / ".local" / "share" / "Steam",
    ]
    out, seen = [], set()
    for c in cands:
        try:
            if not (c / "steamapps").is_dir():
                continue
            real = c.resolve()
        except OSError:
            continue
        if real not in seen:
            seen.add(real)
            out.append(real)
    return out


def steam_libraries(root: Path) -> list:
    libs = [root]
    for vdf in (root / "steamapps" / "libraryfolders.vdf", root / "config" / "libraryfolders.vdf"):
        data = _read_vdf(vdf).get("libraryfolders", {})
        if not isinstance(data, dict):
            continue
        for k, v in data.items():
            path = None
            if isinstance(v, dict):
                path = v.get("path")
            elif isinstance(v, str) and k.isdigit():
                path = v  # pre-2021 format: "1" "/path"
            if path:
                libs.append(Path(path))
    out, seen = [], set()
    for lib in libs:
        try:
            if not (lib / "steamapps").is_dir():
                continue
            real = lib.resolve()
        except OSError:
            continue
        if real not in seen:
            seen.add(real)
            out.append(real)
    return out


_ART_NAMES = {
    "hero": ("library_hero.jpg", "library_hero.png", "header.jpg", "library_header.jpg", "capsule_616x353.jpg"),
    "thumb": ("library_600x900.jpg", "library_capsule.jpg", "header.jpg", "library_header.jpg", "capsule_231x87.jpg"),
}


def steam_art(root: Path, appid: str) -> dict:
    """Locate cached library art. New Steam: librarycache/<appid>/[<hash>/]name; old: <appid>_name."""
    cache = root / "appcache" / "librarycache"
    found = {}
    files = {}
    d = cache / appid
    try:
        if d.is_dir():
            for e in os.scandir(d):
                if e.is_file():
                    files.setdefault(e.name.lower(), Path(e.path))
                elif e.is_dir():
                    try:
                        for e2 in os.scandir(e.path):
                            if e2.is_file():
                                files.setdefault(e2.name.lower(), Path(e2.path))
                    except OSError:
                        pass
    except OSError:
        pass
    for kind, names in _ART_NAMES.items():
        for name in names:
            p = files.get(name)
            if p is None:
                flat = cache / ("%s_%s" % (appid, name))
                if flat.is_file():
                    p = flat
            if p is not None:
                found[kind] = str(p)
                break
    return found


def scan_steam(home: Path) -> list:
    games, seen = [], set()
    for root in steam_roots(home):
        for lib in steam_libraries(root):
            try:
                acfs = sorted((lib / "steamapps").glob("appmanifest_*.acf"))
            except OSError:
                continue
            for acf in acfs:
                app = _read_vdf(acf).get("appstate", {})
                if not isinstance(app, dict):
                    continue
                appid = str(app.get("appid", "")).strip()
                name = str(app.get("name") or "").strip()
                installdir = str(app.get("installdir") or "").strip()
                if not appid or not installdir or appid in seen:
                    continue
                if appid in _STEAM_SKIP_APPIDS or _STEAM_SKIP_NAME.match(name):
                    continue
                inst = lib / "steamapps" / "common" / installdir
                if not inst.is_dir():
                    continue
                seen.add(appid)
                games.append({
                    "id": "steam:" + appid,
                    "source": "steam",
                    "appid": appid,
                    "name": name or installdir,
                    "installDir": str(inst),
                    "art": steam_art(root, appid),
                })
    return games


# ---------------------------------------------------------------------------------------------
# Heroic (Epic via legendary, GOG, Amazon via nile) and Lutris - best effort
# ---------------------------------------------------------------------------------------------
def _load_json(path: Path):
    try:
        return json.loads(path.read_text(encoding="utf-8", errors="replace"))
    except (OSError, ValueError):
        return None


def _heroic_roots(home: Path) -> list:
    return [p for p in (home / ".config" / "heroic",
                        home / ".var" / "app" / "com.heroicgameslauncher.hgl" / "config" / "heroic") if p.is_dir()]


def scan_heroic(home: Path) -> list:
    games, seen = [], set()

    def add(app, title, path, store):
        if not path or app in seen:
            return
        p = Path(path)
        if not p.is_dir():
            return
        seen.add(app)
        games.append({"id": "heroic:%s" % app, "source": "heroic", "store": store,
                      "name": title or p.name, "installDir": str(p), "art": {}})

    legendary_files = [home / ".config" / "legendary" / "installed.json"]
    for root in _heroic_roots(home):
        legendary_files.insert(0, root / "legendaryConfig" / "legendary" / "installed.json")
        gog_titles = {}
        lib = _load_json(root / "store_cache" / "gog_library.json") or {}
        for g in (lib.get("games") or []) if isinstance(lib, dict) else []:
            if isinstance(g, dict) and g.get("app_name"):
                gog_titles[str(g["app_name"])] = g.get("title")
        gog = _load_json(root / "gog_store" / "installed.json") or {}
        for g in (gog.get("installed") or []) if isinstance(gog, dict) else []:
            if isinstance(g, dict) and g.get("platform", "windows") == "windows":
                app = str(g.get("appName") or "")
                add("gog-" + app, gog_titles.get(app), g.get("install_path"), "gog")
        nile = _load_json(root / "nile_config" / "nile" / "installed.json")
        for g in nile if isinstance(nile, list) else []:
            if isinstance(g, dict):
                add("amazon-" + str(g.get("id")), None, g.get("path"), "amazon")
    for f in legendary_files:
        data = _load_json(f)
        if isinstance(data, dict):
            for app, g in data.items():
                if isinstance(g, dict) and g.get("platform", "Windows") in ("Windows", "Win32"):
                    add("epic-" + str(app), g.get("title"), g.get("install_path"), "epic")
    return games


def scan_lutris(home: Path) -> list:
    """Lutris keeps games in pga.db; Wine games' exe path is in games/<configpath>.yml."""
    games = []
    db_paths = [home / ".local" / "share" / "lutris" / "pga.db",
                home / ".var" / "app" / "net.lutris.Lutris" / "data" / "lutris" / "pga.db"]
    for db in db_paths:
        if not db.is_file():
            continue
        try:
            import sqlite3
            con = sqlite3.connect("file:%s?mode=ro" % db, uri=True, timeout=1)
            try:
                rows = con.execute("SELECT slug, name, runner, directory, configpath FROM games WHERE installed = 1").fetchall()
            finally:
                con.close()
        except Exception:  # sqlite3 missing, locked or schema changed
            continue
        cfg_dirs = [db.parent / "games", home / ".config" / "lutris" / "games",
                    db.parent.parent.parent / "config" / "lutris" / "games"]
        for slug, name, runner, directory, configpath in rows:
            if runner and runner not in ("wine", "proton", "umu"):
                continue
            exe_dir = None
            for cd in cfg_dirs:
                yml = cd / ("%s.yml" % configpath) if configpath else None
                if yml and yml.is_file():
                    try:
                        m = re.search(r"^\s+exe:\s*['\"]?(.+?)['\"]?\s*$", yml.read_text(encoding="utf-8", errors="replace"), re.M)
                    except OSError:
                        m = None
                    if m:
                        exe = Path(os.path.expanduser(m.group(1)))
                        if not exe.is_absolute() and directory:
                            exe = Path(directory) / exe
                        if exe.is_file():
                            exe_dir = exe.parent
                    break
            inst = exe_dir or (Path(directory) if directory else None)
            if inst and inst.is_dir():
                games.append({"id": "lutris:%s" % slug, "source": "lutris", "name": name or slug,
                              "installDir": str(inst), "art": {}, "exeHint": bool(exe_dir)})
    return games


def scan_rtx_remix_mc(home: Path) -> list:
    """Best-effort scan for RTX Remix for Minecraft (Windows PrismLauncher / .minecraft) inside Wine / Bottles prefixes."""
    games, seen = [], set()
    prefixes = []
    for base in (
        home / ".local" / "share" / "bottles" / "bottles",
        home / ".var" / "app" / "com.usebottles.bottles" / "data" / "bottles" / "bottles",
    ):
        if base.is_dir():
            try:
                for b in sorted(os.scandir(base), key=lambda x: x.name.casefold()):
                    if b.is_dir():
                        dc = Path(b.path) / "drive_c"
                        if dc.is_dir():
                            prefixes.append((b.name, dc))
            except OSError:
                pass
    wine_dc = home / ".wine" / "drive_c"
    if wine_dc.is_dir():
        prefixes.append(("Wine", wine_dc))

    def _add(sdk: Path, title: str):
        try:
            key = str(sdk.resolve())
        except OSError:
            key = str(sdk)
        if key in seen or not is_rtx_remix_mc_sdk(sdk):
            return
        seen.add(key)
        gid = "rtxmc:" + hashlib.sha1(key.encode("utf-8")).hexdigest()[:12]
        games.append({
            "id": gid,
            "source": "wine",
            "name": title,
            "installDir": str(sdk),
            "art": {},
        })

    for pfx_name, dc in prefixes:
        users_dir = dc / "users"
        if not users_dir.is_dir():
            continue
        try:
            users = list(os.scandir(users_dir))
        except OSError:
            continue
        for u in users:
            if not u.is_dir() or u.name.lower() == "public":
                continue
            roaming = Path(u.path) / "AppData" / "Roaming"
            if not roaming.is_dir():
                continue
            # Standard .minecraft\remix-sdk
            std_sdk = roaming / ".minecraft" / "remix-sdk"
            if is_rtx_remix_mc_sdk(std_sdk):
                _add(std_sdk, f"NVIDIA RTX Remix Minecraft ({pfx_name})")
            # PrismLauncher instances
            prism_inst = roaming / "PrismLauncher" / "instances"
            if prism_inst.is_dir():
                try:
                    for inst in sorted(os.scandir(prism_inst), key=lambda x: x.name.casefold()):
                        if not inst.is_dir():
                            continue
                        for sub in (".minecraft", "minecraft"):
                            sdk = Path(inst.path) / sub / "remix-sdk"
                            if is_rtx_remix_mc_sdk(sdk):
                                _add(sdk, f"NVIDIA RTX Remix Minecraft ({inst.name})")
                                break
                except OSError:
                    pass
    return games


_GENERIC_SUBDIRS = frozenset({
    "bin", "binaries", "win64", "win64r", "win32", "wingdk",
    "x64", "x86", "x64_dx12", "dx12", "dx11", "shipping",
    "release", "retail", "windows", "windowsnoeditor",
    "engine", "client", "content", "platform", "game",
})

_LIBRARY_CONTAINERS = frozenset({
    "common", "steamapps", "steam", "steamlibrary", "games", "pcgames",
    "epic games", "gog games", "xboxgames", "program files", "program files (x86)",
    "users", "desktop", "downloads", "documents",
})


def manual_game(path: str) -> dict:
    p = Path(path)
    gid = "manual:" + hashlib.sha1(str(p).encode("utf-8")).hexdigest()[:12]
    name = p.name or str(p)
    if p.name.lower() == "remix-sdk" and p.parent.name:
        par = p.parent
        label = par.parent.name if par.name.lower() in (".minecraft", "minecraft") and par.parent.name else par.name
        name = f"NVIDIA RTX Remix Minecraft ({label})"
    elif p.name.lower() in _GENERIC_SUBDIRS:
        cur = p
        for _ in range(4):
            parent = cur.parent
            if parent == cur or not parent.name:
                break
            cur = parent
            if cur.name.lower() in _GENERIC_SUBDIRS:
                continue
            if cur.name.lower() not in _LIBRARY_CONTAINERS:
                name = cur.name
            break
    return {"id": gid, "source": "manual", "name": name, "installDir": str(p), "art": {}, "manual": True}


# ---------------------------------------------------------------------------------------------
# The whole library
# ---------------------------------------------------------------------------------------------
def scan_all(home: Path | None = None, manual: list = (), overrides: dict | None = None) -> list:
    home = Path(home) if home else Path.home()
    overrides = overrides or {}
    raw = []
    for scanner in (scan_steam, scan_heroic, scan_lutris, scan_rtx_remix_mc):
        try:
            raw.extend(scanner(home))
        except Exception:  # never let one launcher break the library
            pass
    for m in manual:
        raw.append(manual_game(m))
    games = []
    seen_folders = set()
    for g in raw:
        enrich(g, overrides.get(g["id"]))
        key = g["folder"]
        if key in seen_folders and g["source"] == "manual":
            continue  # a manual entry duplicating a scanned game
        seen_folders.add(key)
        games.append(g)
    games.sort(key=lambda g: (g["name"].casefold(), g["id"]))
    return games


# ---------------------------------------------------------------------------------------------
# 13-engine anti-cheat name/directory detector (depth-4 BFS, zero file reads).
# Adapted from OpenNR-Installer (Copyright (c) 2026 cLohan, MIT License).
# ---------------------------------------------------------------------------------------------
def _ac_re(pattern: str) -> re.Pattern:
    return re.compile(r"^(?:" + pattern + r")$", re.IGNORECASE)


_ANTI_CHEAT_RULES: tuple[tuple[str, re.Pattern | None, re.Pattern], ...] = (
    ("Easy Anti-Cheat", _ac_re(r"easyanticheat(_eos)?"),
     _ac_re(r"easyanticheat.*|eac(_?launcher)?\.exe|.*_eac(_eos)?\.exe|start_protected_game\.exe")),
    ("BattlEye", _ac_re(r"battleye"),
     _ac_re(r"beservice(_x64)?\.exe|beclient(_x64)?\.dll|bedaisy\.sys|.*_be\.exe")),
    ("Riot Vanguard", _ac_re(r"riot vanguard"),
     _ac_re(r"vgk\.sys|vgc\.exe|valorant(-win64-shipping)?\.exe|league of legends\.exe")),
    ("nProtect GameGuard", _ac_re(r"gameguard"),
     _ac_re(r"gamemon(64)?\.des|gameguard\.des|npgg.*\.erl|npggnt\.des")),
    ("XIGNCODE3", _ac_re(r"xigncode3?"),
     _ac_re(r"x3\.xem|xhunter1\.sys|xxd-0\.xem")),
    ("Ricochet", None, _ac_re(r"(atvi-)?randgrid.*\.sys")),
    ("ACE", _ac_re(r"anticheatexpert"),
     _ac_re(r"ace-(base|tray|guard|safe).*|sguard(svc)?(64)?\.exe")),
    ("mhyprot", None, _ac_re(r"mhyprot\d*\.sys|hoyokprotect\.sys")),
    ("FACEIT", _ac_re(r"faceit( ac)?"),
     _ac_re(r"faceit(ac|client)?\.(exe|sys)")),
    ("EA Javelin", _ac_re(r"eaanticheat"), _ac_re(r"eaanticheat\..*")),
    ("PunkBuster", None, _ac_re(r"pnkbstr[ab]\.exe|pbsvc\.exe")),
    ("NetEase Anti-Cheat", None, _ac_re(r"neacsafe.*\.sys|neac(client)?\.exe")),
    ("EQU8", _ac_re(r"equ8"), _ac_re(r"equ8.*\.(exe|dll|sys)")),
)
_ANTI_CHEAT_MAX_DEPTH = 4
_ANTI_CHEAT_MAX_ENTRIES = 20000


def _walk_anti_cheat(root: Path, found: set[str], seen: list[int]) -> None:
    try:
        if root.is_symlink() or not root.is_dir():
            return
    except OSError:
        return
    queue: list[tuple[Path, int]] = [(root, 0)]
    head = 0
    while head < len(queue) and seen[0] < _ANTI_CHEAT_MAX_ENTRIES:
        cur, depth = queue[head]
        head += 1
        try:
            with os.scandir(cur) as it:
                entries = list(it)
        except OSError:
            continue
        for entry in entries:
            seen[0] += 1
            if seen[0] > _ANTI_CHEAT_MAX_ENTRIES:
                return
            try:
                is_link = entry.is_symlink()
                is_dir = entry.is_dir(follow_symlinks=False)
            except OSError:
                continue
            name = entry.name
            for ac_name, dir_pat, file_pat in _ANTI_CHEAT_RULES:
                if is_dir:
                    if dir_pat is not None and dir_pat.match(name):
                        found.add(ac_name)
                elif file_pat.match(name):
                    found.add(ac_name)
            if is_dir and depth + 1 < _ANTI_CHEAT_MAX_DEPTH and not is_link:
                queue.append((Path(entry.path), depth + 1))


def detect_anti_cheats(folder, executable=None) -> list[str]:
    """Return anti-cheat engines detected by file/dir name under ``folder`` (and ``executable``'s dir if outside)."""
    found: set[str] = set()
    seen = [0]
    root_real = None
    if folder:
        root = Path(folder)
        _walk_anti_cheat(root, found, seen)
        try:
            root_real = os.path.realpath(root)
        except OSError:
            root_real = str(root)
    if executable:
        exe_p = Path(executable)
        beside = exe_p if exe_p.is_dir() else exe_p.parent
        try:
            beside_real = os.path.realpath(beside)
        except OSError:
            beside_real = str(beside)
        if not root_real or (beside_real != root_real and not beside_real.startswith(root_real.rstrip(os.sep) + os.sep)):
            _walk_anti_cheat(beside, found, seen)
    return [name for name, _, _ in _ANTI_CHEAT_RULES if name in found]


def enrich(g: dict, override: str | None = None) -> dict:
    """Add folder / exe / bitness / install status to a raw library entry."""
    started = time.monotonic()
    if override and Path(override).is_dir():
        folder = Path(override)  # the user's explicit choice is used as is
        exe = direct_exe(folder)[0]
        g["override"] = override
    elif g.get("source") in ("manual", "lutris", "wine"):
        folder, exe = resolve_game_folder(g["installDir"])
    else:
        exe = find_game_exe(g["installDir"])
        folder = exe.parent if exe else Path(g["installDir"])
    rtx_mc = is_rtx_remix_mc_sdk(folder)
    g["folder"] = str(folder)
    g["exe"] = exe.name if exe else None
    g["exeBits"] = pe_bits(exe) if exe else (64 if rtx_mc else None)
    g["folderBits"] = folder_bits(folder)
    g["isRtxRemixMc"] = rtx_mc
    if rtx_mc:
        g["rtxMcVersion"] = inspect_rtx_remix_mc_version(folder)
    g["status"] = detect_install(folder)
    g["hasNativeDlssd"] = has_native_dlssd(folder, g.get("installDir"))
    g["antiCheat"] = detect_anti_cheats(g.get("installDir") or folder, folder)
    g["missing"] = not folder.is_dir()
    g["scanMs"] = int((time.monotonic() - started) * 1000)
    return g
