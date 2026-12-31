"""3-kind INI profile manager for Linux RedOtter (mirrors IniProfiles.cs)."""
from __future__ import annotations

import json
import os
import re
import time
from pathlib import Path
from typing import Optional

from . import addons

MAX_INI_BYTES = 1024 * 1024

KIND_FILES = {
    "dlssnr": "dlssnr-amd.ini",
    "camerafilters": "CameraFilters.ini",
    "optiscaler": "OptiScaler.ini",
}
KIND_DIRS = {
    "dlssnr": "dlssnr-profiles",
    "camerafilters": "camerafilters-profiles",
    "optiscaler": "ini-profiles",
}

_HEADER_RE = re.compile(r"^\s*\[([^\]]+)\]\s*(?:[;#].*)?$")
_KEY_RE = re.compile(r"^(\s*)([^=;#]+?)(\s*=\s*)(.*)$")
_RESERVED_RE = re.compile(r"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", re.I)

_DLSSNR_SECTIONS = frozenset({"renodx", "wilsjo2", "nrcontrol", "network", "preprocess", "hudfix", "antilatency", "cc_silver_aardwold_optimized", "cc_small_fp8_optimized"})
_OPTISCALER_SECTIONS = frozenset({"optiscaler", "upscalers", "plugins", "spoofing", "frameregen", "framegen", "menu", "cas", "sharpness", "dx11withdx12", "dx12", "vulkan", "dlss", "fsr", "xess"})
_OPENRR_SECTIONS = frozenset({"otterrr", "openrr"})


class ProfileError(ValueError):
    """Profile operation error carrying the Windows error code."""

    def __init__(self, code: str, message: str = ""):
        super().__init__(message or code)
        self.code = code


def clean_name(name: str) -> str:
    value = re.sub(r'[\\/:*?"<>|\x00-\x1f]', "_", (name or "").strip())
    value = re.sub(r"\s+", " ", value)[:80].strip(". ")
    if not value:
        raise ProfileError("name", "Invalid profile name.")
    if _RESERVED_RE.match(value.split(".", 1)[0]):
        value = "_" + value
    return value


def decode_ini_bytes(raw: bytes) -> tuple[str, str, bytes]:
    if raw.startswith(b"\xef\xbb\xbf"):
        enc, pre = "utf-8", raw[:3]
    elif raw.startswith(b"\xff\xfe"):
        enc, pre = "utf-16-le", raw[:2]
    elif raw.startswith(b"\xfe\xff"):
        enc, pre = "utf-16-be", raw[:2]
    else:
        enc, pre = "utf-8", b""
    try:
        return raw[len(pre):].decode(enc, errors="strict"), enc, pre
    except UnicodeDecodeError as exc:
        raise ProfileError("encoding", "Unsupported INI encoding.") from exc


def detect_ini_kind(text: str) -> str:
    sections: set[str] = set()
    for line in (text or "").splitlines():
        hm = _HEADER_RE.match(line)
        if hm:
            sections.add(hm.group(1).strip().lower())
    if not sections:
        return ""
    if "camerafilters" in sections:
        return "camerafilters"
    if sections & _OPENRR_SECTIONS:
        return "openrr"
    if sections & _OPTISCALER_SECTIONS:
        return "optiscaler"
    if (sections & _DLSSNR_SECTIONS) or any(re.match(r"^layer\d+$", s) for s in sections):
        return "dlssnr"
    if "preset" in sections:
        return "preset"
    return ""


def validate_ini_kind(kind: str, text: str) -> None:
    if kind not in KIND_FILES:
        raise ProfileError("kind", f"Unknown profile kind: {kind}")
    detected = detect_ini_kind(text)
    if detected == "preset":
        raise ProfileError("wrongkind", "14-slider [Preset] file cannot be imported as a full INI profile.")
    if detected and detected != kind:
        raise ProfileError("wrongkind", f"INI looks like '{detected}', expected '{kind}'.")
    if kind == "camerafilters" and detected != "camerafilters":
        raise ProfileError("wrongkind", "CameraFilters.ini must contain a [CameraFilters] section.")


def _repair_optiscaler_ini(text: str, game_dir: Path) -> str:
    nl = "\r\n" if "\r\n" in text else "\n"
    trailing = not text or text.endswith(("\n", "\r"))
    lines = text.replace("\r\n", "\n").splitlines()
    out: list[str] = []
    cur_sec = ""
    found_plugins = False
    wrote_load_asi = False

    def flush_plugins() -> None:
        nonlocal wrote_load_asi
        if not wrote_load_asi:
            out.append("LoadAsiPlugins = true")
            wrote_load_asi = True

    font_candidates = (
        game_dir / "dlssnr-amd" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf",
        game_dir / "OtterRR" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf",
        game_dir / "opensr-amd" / "lang" / "fonts" / "NotoSansCJKsc-Regular.ttf",
        game_dir / "OptiScaler" / "fonts" / "NotoSansCJKsc-Regular.ttf",
    )
    local_font = next((p for p in font_candidates if p.is_file()), None)
    for line in lines:
        hm = _HEADER_RE.match(line)
        if hm:
            if cur_sec == "plugins":
                flush_plugins()
            cur_sec = hm.group(1).strip().lower()
            if cur_sec == "plugins":
                found_plugins = True
            out.append(line)
            continue
        km = _KEY_RE.match(line)
        if km:
            key_low = km.group(2).strip().lower()
            if cur_sec == "plugins" and key_low == "loadasiplugins":
                out.append("LoadAsiPlugins = true")
                wrote_load_asi = True
                continue
            if cur_sec == "menu" and key_low == "ttffontpath":
                val = km.group(4).strip()
                if val and val.lower() != "auto" and addons._is_dangling_font_path(val, game_dir):
                    repl = addons._to_wine_path(local_font) if local_font is not None else "auto"
                    out.append(f"TTFFontPath = {repl}")
                    continue
        out.append(line)
    if cur_sec == "plugins":
        flush_plugins()
    if not found_plugins:
        if out and out[-1].strip():
            out.append("")
        out.append("[Plugins]")
        out.append("LoadAsiPlugins = true")
    return nl.join(out) + (nl if trailing else "")


class ProfileStore:
    def __init__(self, state_dir: Path):
        import threading
        self.root = Path(state_dir) / "profiles"
        self.meta_path = Path(state_dir) / "profiles-meta.json"
        self._lock = threading.Lock()

    def _dir(self, kind: str) -> Path:
        if kind not in KIND_DIRS:
            raise ProfileError("kind", f"Unknown profile kind: {kind}")
        return self.root / KIND_DIRS[kind]

    def _profile_path(self, kind: str, name: str) -> Path:
        cleaned = clean_name(name)
        p = self._dir(kind) / f"{cleaned}.ini"
        if p.resolve().parent != self._dir(kind).resolve():
            raise ProfileError("name", "Invalid profile path.")
        return p

    def _load_meta(self) -> dict:
        if not self.meta_path.is_file():
            return {}
        try:
            doc = json.loads(self.meta_path.read_text(encoding="utf-8"))
            return doc if isinstance(doc, dict) else {}
        except (OSError, ValueError):
            return {}

    def _save_meta(self, meta: dict) -> None:
        import tempfile
        self.meta_path.parent.mkdir(parents=True, exist_ok=True)
        fd, tmp_name = tempfile.mkstemp(dir=str(self.meta_path.parent), prefix=f".{self.meta_path.name}.", suffix=".tmp")
        try:
            with os.fdopen(fd, "w", encoding="utf-8") as f:
                f.write(json.dumps(meta, ensure_ascii=False, indent=2) + "\n")
            os.replace(tmp_name, self.meta_path)
        except BaseException:
            try:
                os.unlink(tmp_name)
            except OSError:
                pass
            raise

    def get_selection(self, kind: str, game_key: str) -> str:
        with self._lock:
            meta = self._load_meta()
            return str((meta.get(kind) or {}).get(game_key) or "")

    def set_selection(self, kind: str, game_key: str, name: str) -> None:
        if not game_key:
            return
        with self._lock:
            meta = self._load_meta()
            bucket = meta.setdefault(kind, {})
            bucket[game_key] = name or ""
            self._save_meta(meta)

    def list_profiles(self, kind: str) -> list[str]:
        d = self._dir(kind)
        if not d.is_dir():
            return []
        items = [p for p in d.iterdir() if p.is_file() and not p.is_symlink() and p.suffix.lower() == ".ini"]
        items.sort(key=lambda p: (-p.stat().st_mtime_ns, p.name.lower()))
        return [p.stem for p in items]

    def _write_new(self, kind: str, name: str, data: bytes) -> str:
        d = self._dir(kind)
        d.mkdir(parents=True, exist_ok=True)
        base = clean_name(name)
        cand = base
        idx = 2
        while (d / f"{cand}.ini").exists():
            cand = f"{base} ({idx})"
            idx += 1
        dest = d / f"{cand}.ini"
        dest.write_bytes(data)
        return cand

    def save_from_game(self, kind: str, game_dir: Path, name: str) -> str:
        if kind not in KIND_FILES:
            raise ProfileError("kind")
        src = Path(game_dir) / KIND_FILES[kind]
        if not src.is_file() or src.is_symlink():
            raise ProfileError("missing", f"{KIND_FILES[kind]} not found in game folder.")
        if src.stat().st_size > MAX_INI_BYTES:
            raise ProfileError("size", f"{KIND_FILES[kind]} exceeds 1 MB limit.")
        raw = src.read_bytes()
        text, _, _ = decode_ini_bytes(raw)
        validate_ini_kind(kind, text)
        return self._write_new(kind, name, raw)

    def import_bytes(self, kind: str, raw: bytes, name: str) -> str:
        if len(raw) > MAX_INI_BYTES:
            raise ProfileError("size", "INI payload exceeds 1 MB limit.")
        text, _, _ = decode_ini_bytes(raw)
        validate_ini_kind(kind, text)
        return self._write_new(kind, name, raw)

    def read_profile(self, kind: str, name: str) -> bytes:
        p = self._profile_path(kind, name)
        if not p.is_file() or p.is_symlink():
            raise ProfileError("missing", "Profile not found.")
        return p.read_bytes()

    def rename_profile(self, kind: str, old_name: str, new_name: str) -> str:
        src = self._profile_path(kind, old_name)
        if not src.is_file() or src.is_symlink():
            raise ProfileError("missing", "Profile not found.")
        clean_new = clean_name(new_name)
        if clean_new == src.stem:
            return clean_new
        dst = self._dir(kind) / f"{clean_new}.ini"
        if dst.is_symlink() or dst.resolve().parent != self._dir(kind).resolve():
            raise ProfileError("name", "Invalid target profile path.")
        if dst.exists() and not os.path.samefile(src, dst):
            raise ProfileError("exists", "A profile with that name already exists.")
        src.rename(dst)
        with self._lock:
            meta = self._load_meta()
            bucket = meta.get(kind) or {}
            changed = False
            for k, v in list(bucket.items()):
                if str(v).lower() == src.stem.lower():
                    bucket[k] = clean_new
                    changed = True
            if changed:
                self._save_meta(meta)
        return clean_new

    def delete_profile(self, kind: str, name: str) -> None:
        src = self._profile_path(kind, name)
        if not src.is_file() or src.is_symlink():
            raise ProfileError("missing", "Profile not found.")
        src.unlink()
        with self._lock:
            meta = self._load_meta()
            bucket = meta.get(kind) or {}
            changed = False
            for k, v in list(bucket.items()):
                if str(v).lower() == src.stem.lower():
                    bucket[k] = ""
                    changed = True
            if changed:
                self._save_meta(meta)

    def apply_profile(self, kind: str, game_dir: Path, name: str) -> dict:
        if kind not in KIND_FILES:
            raise ProfileError("kind")
        game = Path(game_dir)
        target = game / KIND_FILES[kind]
        if target.is_symlink():
            raise ProfileError("invalid", f"Refusing to overwrite symlink {target.name}.")
        if not name:
            if not target.is_file():
                raise ProfileError("missing", f"{KIND_FILES[kind]} not found.")
            raw = target.read_bytes()
        else:
            raw = self.read_profile(kind, name)
        text, enc, pre = decode_ini_bytes(raw)
        validate_ini_kind(kind, text)
        if kind == "optiscaler":
            text = _repair_optiscaler_ini(text, game)
            out_bytes = pre + text.encode(enc)
        else:
            out_bytes = raw
        if not target.is_file() and kind != "camerafilters":
            raise ProfileError("missing", f"{KIND_FILES[kind]} not found in game folder.")
        backup_name: Optional[str] = None
        tmp = target.with_name(f"{target.name}.stage-{os.getpid()}-{time.monotonic_ns()}")
        try:
            tmp.write_bytes(out_bytes)
            if target.is_file():
                stamp = time.strftime("%Y%m%d-%H%M%S")
                bak = target.with_name(f"{target.name}.bak-{stamp}")
                idx = 2
                while bak.exists():
                    bak = target.with_name(f"{target.name}.bak-{stamp}-{idx}")
                    idx += 1
                bak.write_bytes(target.read_bytes())
                backup_name = bak.name
            os.replace(tmp, target)
        finally:
            if tmp.exists():
                try:
                    tmp.unlink()
                except OSError:
                    pass
        return {"file": KIND_FILES[kind], "backup": backup_name}
