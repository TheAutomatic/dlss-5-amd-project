"""Mochizuki hotkey visualizer and INI editor for Linux RedOtter (mirrors MainController.Hotkeys.cs)."""
from __future__ import annotations

import os
import re
import tempfile
from pathlib import Path
from typing import Optional

from . import profiles

TEMPLATE_FILES = (
    "dlssnr-amd-optiscaler.ini",
    "dlssnr-amd-optiscaler-renodx.ini",
    "dlssnr-amd-standalone.ini",
    "dlssnr-amd-addon.ini",
)

HOTKEY_SPECS = (
    {"section": "NRControl", "key": "MenuKey", "default": "End",
     "titleZh": "打开 / 关闭 NR Control 菜单", "titleEn": "Open / Close NR Control",
     "descZh": "[NRControl] MenuKey · 默认 End（ReShade 模式不适用）", "descEn": "[NRControl] MenuKey · default End (not used in ReShade mode)"},
    {"section": "RenoDX", "key": "NRToggleKey", "default": "F6",
     "titleZh": "开关神经渲染（本局生效）", "titleEn": "Toggle Neural Rendering",
     "descZh": "[RenoDX] NRToggleKey · 默认 F6（切换开 / 关对比）", "descEn": "[RenoDX] NRToggleKey · default F6 (session toggle)"},
    {"section": "RenoDX", "key": "NRScreenshotKey", "default": "F5",
     "titleZh": "对比截图（关 / 开 NR 各一张）", "titleEn": "Before / After Screenshot",
     "descZh": "[RenoDX] NRScreenshotKey · 默认 F5（保存至 NR Screenshots）", "descEn": "[RenoDX] NRScreenshotKey · default F5 (saves to NR Screenshots)"},
    {"section": "Network", "key": "Hotkey", "default": "Ctrl+F11",
     "titleZh": "切换网络模型", "titleEn": "Cycle Network Model",
     "descZh": "[Network] Hotkey · 默认 Ctrl+F11（轮切可用模型）", "descEn": "[Network] Hotkey · default Ctrl+F11 (cycles models)"},
    {"section": "Preprocess", "key": "Hotkey", "default": "Ctrl+F10",
     "titleZh": "开关预处理（本局生效）", "titleEn": "Toggle Preprocess",
     "descZh": "[Preprocess] Hotkey · 默认 Ctrl+F10（色彩 / 曝光前处理）", "descEn": "[Preprocess] Hotkey · default Ctrl+F10 (color / exposure)"},
)

_SPECIAL_VKS = {
    0x2D: "Insert", 0x2E: "Delete", 0x24: "Home", 0x23: "End",
    0x21: "PageUp", 0x22: "PageDown", 0x13: "Pause", 0x91: "ScrollLock",
}
_SPECIAL_BY_LOW = {v.lower(): v for v in _SPECIAL_VKS.values()}
_SECTION_RE = re.compile(r"^\[([^\]]+)\]$")


def vk_to_word(vk: int) -> str:
    if 0x70 <= vk <= 0x87:
        return f"F{vk - 0x70 + 1}"
    if (0x41 <= vk <= 0x5A) or (0x30 <= vk <= 0x39):
        return chr(vk)
    return _SPECIAL_VKS.get(vk, "")


def _normalize_primary(low: str) -> Optional[str]:
    if len(low) == 1:
        ch = low.upper()
        return ch if ("A" <= ch <= "Z" or "0" <= ch <= "9") else None
    if low.startswith("f") and low[1:].isdigit():
        num = int(low[1:])
        if 1 <= num <= 24:
            return f"F{num}"
    return _SPECIAL_BY_LOW.get(low)


def canonicalize_hotkey(raw: Optional[str]) -> Optional[str]:
    if raw is None:
        return ""
    trimmed = raw.strip()
    if not trimmed:
        return ""
    ctrl = shift = alt = False
    key_tok: Optional[str] = None
    for part in trimmed.split("+"):
        low = part.strip().lower()
        if not low:
            return None
        if low in ("ctrl", "control"):
            ctrl = True
        elif low == "shift":
            shift = True
        elif low == "alt":
            alt = True
        else:
            if key_tok is not None:
                return None
            key_tok = _normalize_primary(low)
            if key_tok is None:
                return None
    if key_tok is None:
        return None
    return f"{'Ctrl+' if ctrl else ''}{'Shift+' if shift else ''}{'Alt+' if alt else ''}{key_tok}"


def _strip_comment(line: str) -> str:
    idx = len(line)
    for ch in (";", "#"):
        pos = line.find(ch)
        if 0 <= pos < idx:
            idx = pos
    return line[:idx]


def read_ini_key(text: str, section: str, key: str) -> Optional[str]:
    sec_low = section.lower()
    key_low = key.lower()
    cur_sec = ""
    for raw in (text or "").splitlines():
        s = _strip_comment(raw).strip()
        hm = _SECTION_RE.match(s)
        if hm:
            cur_sec = hm.group(1).strip().lower()
            continue
        if cur_sec == sec_low and "=" in s:
            k, v = s.split("=", 1)
            if k.strip().lower() == key_low:
                return v.strip()
    return None


def read_optiscaler_menu_key(game_dir: Path) -> str:
    ini_path = Path(game_dir) / "OptiScaler.ini"
    if not ini_path.is_file():
        return "Insert"
    try:
        ini_text, _, _ = profiles.decode_ini_bytes(ini_path.read_bytes())
        raw = read_ini_key(ini_text, "Menu", "ShortcutKey")
        if not raw:
            return "Insert"
        t = raw.strip()
        low = t.lower()
        if low == "auto":
            return "Insert"
        if low in ("false", "none", "0", "-1"):
            return ""
        if low.startswith("0x"):
            return vk_to_word(int(low[2:], 16))
        if t.isdigit():
            return vk_to_word(int(t))
        return canonicalize_hotkey(t) or "Insert"
    except (OSError, ValueError):
        return "Insert"


def update_ini_text(
    original: str,
    updates: dict[str, str],
    only_existing_sections: bool = False,
    skip_nr_control_when_missing: bool = False,
) -> str:
    nl = "\r\n" if "\r\n" in (original or "") else "\n"
    trailing_nl = (not original) or original.endswith("\n")
    lines: list[str] = []
    if original:
        parts = original.replace("\r\n", "\n").split("\n")
        if parts and parts[-1] == "" and trailing_nl:
            parts.pop()
        for i, p in enumerate(parts):
            lines.append(p.lstrip("\ufeff") if i == 0 else p)

    order: list[str] = []
    formatted: dict[str, str] = {}
    for map_key, val in updates.items():
        if "|" not in map_key:
            continue
        _, key = map_key.split("|", 1)
        order.append(map_key)
        formatted[map_key] = f"{key} =" if not val else f"{key} = {val}"

    formatted_low = {k.lower(): k for k in order}
    handled: set[str] = set()
    sec_end: dict[str, int] = {}
    cur_sec = ""
    track = False
    for i, line in enumerate(lines):
        nc = _strip_comment(line).strip()
        hm = _SECTION_RE.match(nc)
        if hm:
            cur_sec = hm.group(1).strip().lower()
            track = cur_sec not in sec_end
            if track:
                sec_end[cur_sec] = i
            continue
        if not cur_sec:
            continue
        if track and line.strip():
            sec_end[cur_sec] = i
        if "=" in nc:
            k = nc.split("=", 1)[0].strip().lower()
            lk = f"{cur_sec}|{k}"
            if lk in formatted_low:
                canon = formatted_low[lk]
                lines[i] = formatted[canon]
                handled.add(canon)

    insert_at: dict[int, list[str]] = {}
    missing_sec: dict[str, list[str]] = {}
    missing_order: list[str] = []
    for mk in order:
        if mk in handled:
            continue
        sec, _ = mk.split("|", 1)
        sl = sec.lower()
        if sl in sec_end:
            insert_at.setdefault(sec_end[sl] + 1, []).append(formatted[mk])
        elif not only_existing_sections and not (skip_nr_control_when_missing and sl == "nrcontrol"):
            if sl not in missing_sec:
                missing_sec[sl] = [f"[{sec}]"]
                missing_order.append(sl)
            missing_sec[sl].append(formatted[mk])

    for pos in sorted(insert_at.keys(), reverse=True):
        lines[pos:pos] = insert_at[pos]
    for sl in missing_order:
        if lines and lines[-1].strip():
            lines.append("")
        lines.extend(missing_sec[sl])

    joined = nl.join(lines)
    return (joined + nl) if (trailing_nl and joined) else joined


def read_hotkeys(game_dir: Optional[Path], pkg_root: Optional[Path]) -> dict:
    ini_path = Path(game_dir) / "dlssnr-amd.ini" if game_dir else None
    text = ""
    source = "default"
    if ini_path and ini_path.is_file():
        try:
            text, _, _ = profiles.decode_ini_bytes(ini_path.read_bytes())
            source = "game"
        except (OSError, ValueError):
            text = ""
    elif pkg_root:
        for name in TEMPLATE_FILES:
            cand = Path(pkg_root) / "ini" / name
            if cand.is_file():
                try:
                    text, _, _ = profiles.decode_ini_bytes(cand.read_bytes())
                    source = "template"
                    break
                except (OSError, ValueError):
                    continue
    values: dict[str, str] = {}
    for spec in HOTKEY_SPECS:
        mk = f"{spec['section']}|{spec['key']}"
        val = read_ini_key(text, spec["section"], spec["key"]) if text else None
        values[mk] = spec["default"] if val is None else val
    return {
        "source": source,
        "hasGameIni": bool(ini_path and ini_path.is_file()),
        "optiMenuKey": read_optiscaler_menu_key(Path(game_dir)) if game_dir else "Insert",
        "specs": list(HOTKEY_SPECS),
        "values": values,
    }


def save_hotkeys(game_dir: Optional[Path], pkg_root: Optional[Path], updates_map: dict[str, str], apply_to_templates: bool = False) -> dict:
    valid_keys = {f"{s['section']}|{s['key']}" for s in HOTKEY_SPECS}
    clean: dict[str, str] = {}
    for k, v in (updates_map or {}).items():
        if k not in valid_keys:
            continue
        canon = canonicalize_hotkey(str(v))
        if canon is None:
            raise ValueError(f"Invalid hotkey for {k}: {v}")
        clean[k] = canon
    if not clean:
        raise ValueError("No valid hotkey fields provided.")

    def _atomic_write_bytes(target: Path, data: bytes) -> None:
        fd, tmp_name = tempfile.mkstemp(dir=str(target.parent), prefix=f".{target.name}.", suffix=".tmp")
        try:
            with os.fdopen(fd, "wb") as f:
                f.write(data)
            os.replace(tmp_name, target)
        except BaseException:
            try:
                os.unlink(tmp_name)
            except OSError:
                pass
            raise

    targets: list[tuple[Path, bytes]] = []
    if game_dir:
        ini_path = Path(game_dir) / "dlssnr-amd.ini"
        if ini_path.is_file() and not ini_path.is_symlink():
            orig, enc, pre = profiles.decode_ini_bytes(ini_path.read_bytes())
            updated = update_ini_text(orig, clean, only_existing_sections=False, skip_nr_control_when_missing=False)
            targets.append((ini_path, pre + updated.encode(enc)))
    if apply_to_templates and pkg_root:
        for name in TEMPLATE_FILES:
            cand = Path(pkg_root) / "ini" / name
            if cand.is_file() and not cand.is_symlink():
                orig, enc, pre = profiles.decode_ini_bytes(cand.read_bytes())
                skip_nrc = "addon" in name
                updated = update_ini_text(orig, clean, only_existing_sections=False, skip_nr_control_when_missing=skip_nrc)
                targets.append((cand, pre + updated.encode(enc)))
    if not targets:
        raise FileNotFoundError("No dlssnr-amd.ini found to update.")
    written: list[str] = []
    for target, data in targets:
        _atomic_write_bytes(target, data)
        written.append(str(target))
    return {"written": written, "values": clean}
