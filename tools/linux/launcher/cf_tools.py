"""CameraFilters feedback-v1 analyzer and 14-slider presets.ini manager (mirrors CameraFilterFiles in C#)."""
from __future__ import annotations

import math
import os
import re
import uuid
from pathlib import Path
from typing import Iterable, Optional

SLIDER_BOUNDS: dict[str, tuple[float, float]] = {
    "Exposure": (-3.0, 3.0),
    "Temperature": (-1.0, 1.0),
    "Tint": (-1.0, 1.0),
    "Brightness": (-1.0, 1.0),
    "Contrast": (0.0, 2.0),
    "Saturation": (0.0, 2.0),
    "Gamma": (0.5, 2.0),
    "Sharpen": (0.0, 5.0),
    "Vignette": (0.0, 1.0),
    "Grain": (0.0, 0.5),
    "Highlights": (-1.0, 1.0),
    "Shadows": (-1.0, 1.0),
    "MidtoneContrast": (0.5, 1.5),
    "HueShift": (-1.0, 1.0),
}
SLIDER_KEYS = tuple(SLIDER_BOUNDS.keys())

MAX_FEEDBACK_BYTES = 4 * 1024 * 1024
MAX_PRESETS_BYTES = 1024 * 1024
MAX_SINGLE_PRESET_BYTES = 65536
MAX_FEEDBACK_LINES = 20000
MAX_LINE_LEN = 4096

_HEADER_RE = re.compile(r"^CameraFilters [a-zA-Z0-9.-]+ feedback-v1$")
_DRAW_RE = re.compile(r"^[a-fA-F0-9]+ (draw|indexed|dispatch) ([0-9A-F]{8}) [0-9]+ [0-9]+ [0-9]+ ([0-9]{1,18})$")
_CREATED_PS_RE = re.compile(r"^created_ps [0-9A-F]{8} [0-9]+$")
_FIELD_RE = re.compile(r"(?:^| )([a-z0-9_]+)=([a-zA-Z0-9_./-]{1,64})(?= |$)")
_HLSL_CRC_RE = re.compile(r"0x([a-fA-F0-9]{8})(?![a-fA-F0-9])", re.IGNORECASE)

_DISPLAY_KEYS = frozenset({
    "native_candidate", "exe_version", "elapsed_ms", "backend_state", "reason", "win32",
    "dx11_calls", "dx12_calls", "matched", "replaced", "redirected", "fallbacks", "upgraded",
    "presents", "unknown", "dropped", "created_ps_dropped",
})
_REASONS_ZH = ("", "缺少文件", "校验失败", "运行时链接异常", "配置异常", "上次加载中断", "运行时冲突", "运行时加载失败")
_REASONS_EN = (
    "", "Missing files", "Integrity failure", "Runtime link error",
    "Configuration error", "Interrupted startup", "Runtime conflict", "Runtime load failed",
)


def _format_num(value: float) -> str:
    if value == 0.0:
        return "0"
    if value.is_integer() and abs(value) < 1e15:
        return str(int(value))
    return format(value, ".15g")


def _read_bytes_nofollow_limited(path: Path, limit: int) -> bytes:
    import stat
    p = Path(path)
    flags = os.O_RDONLY | getattr(os, "O_NOFOLLOW", 0)
    try:
        fd = os.open(str(p), flags)
    except OSError as exc:
        raise ValueError("File not found or symlink refused.") from exc
    try:
        st = os.fstat(fd)
        if not stat.S_ISREG(st.st_mode):
            raise ValueError("File not found or symlink refused.")
        if st.st_size > limit:
            raise ValueError(f"File exceeds size limit ({limit} bytes).")
        chunks: list[bytes] = []
        total = 0
        while True:
            chunk = os.read(fd, min(65536, limit + 1 - total))
            if not chunk:
                break
            total += len(chunk)
            if total > limit:
                raise ValueError(f"File exceeds size limit ({limit} bytes).")
            chunks.append(chunk)
        return b"".join(chunks)
    finally:
        os.close(fd)


def read_utf8_limited(path: Path, limit: int) -> str:
    raw = _read_bytes_nofollow_limited(path, limit)
    return raw.decode("utf-8", errors="strict")


def parse_presets_ini(text: str) -> list[dict[str, str]]:
    """Parse a CameraFilters 14-slider ``presets.ini`` strictly."""
    if not text:
        return []
    if len(text.encode("utf-8", errors="strict")) > MAX_PRESETS_BYTES:
        raise ValueError("presets.ini exceeds 1 MB limit.")
    rows: list[dict[str, str]] = []
    current: Optional[dict[str, str]] = None
    body = text.lstrip("\ufeff")
    for raw in body.split("\n"):
        line = raw.strip()
        if "\x00" in line:
            raise ValueError("Null byte in presets.ini.")
        if not line or line.startswith((";", "#")):
            continue
        if line == "[Preset]":
            current = {}
            rows.append(current)
            continue
        split = line.find("=")
        if current is None or split < 1:
            raise ValueError("Malformed line in presets.ini.")
        key = line[:split].strip()
        val = line[split + 1:].strip()
        if key in current:
            raise ValueError(f"Duplicate key '{key}' in [Preset].")
        if key == "Name":
            if not val or len(val.encode("utf-8")) > 63 or any(ord(ch) < 32 or ord(ch) == 127 for ch in val):
                raise ValueError("Invalid preset Name (must be 1-63 UTF-8 bytes without control chars).")
            current[key] = val
        else:
            bounds = SLIDER_BOUNDS.get(key)
            if bounds is None:
                raise ValueError(f"Unknown CameraFilters preset key: {key}")
            try:
                num = float(val)
            except ValueError as exc:
                raise ValueError(f"Invalid numeric value for {key}.") from exc
            if math.isnan(num) or math.isinf(num) or num < bounds[0] or num > bounds[1]:
                raise ValueError(f"Value for {key} is out of bounds [{bounds[0]}, {bounds[1]}].")
            current[key] = _format_num(num)
    for row in rows:
        if "Name" not in row or len(row) < 2:
            raise ValueError("Each [Preset] must include Name and at least one slider.")
    return rows


def encode_preset(row: dict[str, str]) -> str:
    if "Name" not in row or not str(row["Name"]).strip():
        raise ValueError("Preset Name is required.")
    lines = ["[Preset]", f"Name={row['Name']}"]
    for key in SLIDER_KEYS:
        if key in row:
            lines.append(f"{key}={row[key]}")
    return "\n".join(lines) + "\n"


def _prune_legacy_tmp_backups(path: Path) -> None:
    try:
        prefix = path.name + "."
        for entry in os.scandir(path.parent):
            if entry.is_file(follow_symlinks=False) and entry.name.startswith(prefix) and entry.name.endswith(".tmp.bak"):
                try:
                    os.unlink(entry.path)
                except OSError:
                    pass
    except OSError:
        pass


def append_preset(path: Path, snapshot: str, row: dict[str, str]) -> list[dict[str, str]]:
    """Validate and atomically append a single preset to ``presets.ini`` with ``.bak`` backup."""
    target = Path(path)
    if target.is_symlink():
        raise ValueError("Refusing to write to symlinked presets.ini.")
    rows = parse_presets_ini(snapshot)
    name = row.get("Name", "")
    if any(p["Name"].casefold() == name.casefold() for p in rows):
        raise ValueError("Preset name already exists.")
    encoded = encode_preset(row)
    next_text = (snapshot + "\n" if snapshot else "") + encoded
    next_bytes = next_text.encode("utf-8", errors="strict")
    if len(next_bytes) > MAX_PRESETS_BYTES:
        raise ValueError("Resulting presets.ini exceeds 1 MB limit.")
    parsed_next = parse_presets_ini(next_text)
    if len(parsed_next) != len(rows) + 1:
        raise ValueError("Internal preset validation mismatch.")

    target.parent.mkdir(parents=True, exist_ok=True)
    tmp = target.parent / f".{target.name}.{uuid.uuid4().hex}.tmp"
    bak = target.parent / f"{target.name}.bak"
    try:
        with open(tmp, "wb") as f:
            f.write(next_bytes)
            f.flush()
            os.fsync(f.fileno())
        if target.exists():
            current_bytes = _read_bytes_nofollow_limited(target, MAX_PRESETS_BYTES)
            current = current_bytes.decode("utf-8", errors="strict")
            if current != snapshot:
                raise OSError("presets.ini changed on disk; please refresh and retry.")
            if not bak.is_symlink():
                bak_tmp = target.parent / f".{bak.name}.{uuid.uuid4().hex}.tmp"
                try:
                    bak_tmp.write_bytes(current_bytes)
                    os.replace(bak_tmp, bak)
                finally:
                    if bak_tmp.exists():
                        try:
                            bak_tmp.unlink()
                        except OSError:
                            pass
        elif snapshot:
            raise OSError("presets.ini was removed on disk; please refresh and retry.")
        os.replace(tmp, target)
        _prune_legacy_tmp_backups(target)
    finally:
        if tmp.exists():
            try:
                tmp.unlink()
            except OSError:
                pass
    return parsed_next


def extract_hlsl_crcs(filenames: Iterable[str]) -> set[str]:
    crcs: set[str] = set()
    for name in filenames or ():
        m = _HLSL_CRC_RE.search(str(name))
        if m:
            crcs.add(m.group(1).upper())
    return crcs


def analyze_feedback(text: str, zh: bool = True, known_crcs: Optional[Iterable[str]] = None) -> dict:
    """Analyze a ``CameraFilters-Feedback-*.txt`` report strictly and return summary + structured stats."""
    if not isinstance(text, str):
        raise ValueError("Feedback text must be a string.")
    if len(text.encode("utf-8", errors="ignore")) > MAX_FEEDBACK_BYTES:
        raise ValueError("Feedback file exceeds 4 MB limit.")
    if text.count("\n") > MAX_FEEDBACK_LINES:
        raise ValueError("Feedback file exceeds 20,000 lines.")
    lines = [ln.strip() for ln in text.lstrip("\ufeff").split("\n")]
    if not lines or not _HEADER_RE.match(lines[0]):
        raise ValueError("Missing valid CameraFilters feedback-v1 header.")
    if not any(ln.startswith("begin backend_state=") for ln in lines):
        raise ValueError("Missing 'begin backend_state=' marker.")
    if not any(ln.startswith("end backend_state=") for ln in lines):
        raise ValueError("Missing 'end backend_state=' marker.")

    known: Optional[set[str]] = None
    if known_crcs is not None:
        known = {str(c).strip().upper() for c in known_crcs if re.match(r"^[0-9A-Fa-f]{8}$", str(c).strip())}

    summary_lines = [lines[0]]
    calls: dict[str, int] = {}
    created: set[str] = set()
    fields: dict[str, str] = {}
    rows = 0
    expected = -1
    incomplete = False

    for line in lines:
        if len(line) > MAX_LINE_LEN:
            raise ValueError("Feedback line exceeds 4,096 characters.")
        m = _DRAW_RE.match(line)
        if m:
            h = m.group(2)
            calls[h] = calls.get(h, 0) + int(m.group(3))
            rows += 1
        elif line.startswith("created_ps ") and _CREATED_PS_RE.match(line):
            created.add(line[11:19])
        elif line.startswith((
            "end backend_state=",
            "native_candidate=",
            "elapsed_ms=",
            "presents=",
            "created_ps_dropped=",
            "exe_version=",
        )):
            for fm in _FIELD_RE.finditer(line):
                k, v = fm.group(1), fm.group(2)
                if k == "reason" and v != "0":
                    reasons = _REASONS_ZH if zh else _REASONS_EN
                    try:
                        idx = int(v)
                    except ValueError:
                        idx = -1
                    if 0 < idx < len(reasons):
                        summary_lines.append(reasons[idx])
                if k == "rows":
                    try:
                        expected = int(v)
                    except ValueError:
                        pass
                if k == "presents" and v == "0":
                    incomplete = True
                if k in ("unknown", "dropped", "created_ps_dropped") and v != "0":
                    incomplete = True
                if k in _DISPLAY_KEYS:
                    fields[k] = v
                    summary_lines.append(f"{k} = {v}")

    if rows == 0:
        summary_lines.append(
            "没有原生绘制记录，不能据此判断不兼容。" if zh else "No native draw rows. Compatibility is unknown."
        )
    if incomplete or (expected != rows and (rows != 0 or expected >= 0)):
        summary_lines.append(
            "记录缺失或不完整。" if zh else "Some records are missing or incomplete."
        )
    total_calls = sum(calls.values())
    created_only = len(created - set(calls.keys()))
    summary_lines.append(("绘制与计算调用 " if zh else "Draw and dispatch calls ") + str(total_calls))
    summary_lines.append(("仅创建的着色器 " if zh else "Created only ") + str(created_only))

    matched_count = None
    unseen_count = None
    if known is not None:
        matched_count = sum(1 for h in calls if h in known)
        unseen_count = len(known - set(calls.keys()) - created)
        summary_lines.append(("匹配的 CRC " if zh else "Matched CRCs ") + str(matched_count))
        summary_lines.append(("未观察到的源 CRC " if zh else "Unseen source CRCs ") + str(unseen_count))

    summary_lines.append(
        "调用次数最高的 CRC（* 表示匹配）" if zh else "Top CRCs by calls (* = match)"
    )
    top_crcs = []
    for h, cnt in sorted(calls.items(), key=lambda kv: (-kv[1], kv[0]))[:30]:
        hit = known is not None and h in known
        top_crcs.append({"crc": h, "calls": cnt, "matched": hit})
        summary_lines.append(f"{h}  {cnt}{' *' if hit else ''}")

    return {
        "header": lines[0],
        "fields": fields,
        "rows": rows,
        "expectedRows": expected,
        "incomplete": incomplete or (expected != rows and (rows != 0 or expected >= 0)),
        "totalCalls": total_calls,
        "createdOnly": created_only,
        "matchedCrcs": matched_count,
        "unseenCrcs": unseen_count,
        "topCrcs": top_crcs,
        "summary": "\n".join(summary_lines) + "\n",
    }


def _find_prefix_from_game_dir(game_dir: Optional[Path]) -> list[Path]:
    """Best-effort discovery of Wine/Proton/Bottles prefixes for a game directory."""
    if game_dir is None:
        return []
    prefixes: list[Path] = []
    seen: set[str] = set()

    def add(p: Path) -> None:
        try:
            key = str(p.resolve())
        except OSError:
            return
        if key not in seen and (p / "drive_c").is_dir():
            seen.add(key)
            prefixes.append(p)

    # Walk upward looking for a Wine prefix or Steam compatdata folder.
    cur = Path(game_dir)
    for _ in range(8):
        if (cur / "drive_c").is_dir():
            add(cur)
            break
        if (cur / "pfx" / "drive_c").is_dir():
            add(cur / "pfx")
            break
        if cur.name == "common" and (cur.parent / "compatdata").is_dir():
            # Game lives inside steamapps/common/<game>; try matching appmanifest_*.acf -> compatdata/<appid>/pfx
            game_root_name = None
            try:
                rel = Path(game_dir).resolve().relative_to(cur.resolve())
                if rel.parts:
                    game_root_name = rel.parts[0]
            except ValueError:
                pass
            if game_root_name:
                for acf in (cur.parent).glob("appmanifest_*.acf"):
                    try:
                        txt = acf.read_text(encoding="utf-8", errors="replace")
                    except OSError:
                        continue
                    m_dir = re.search(r'"installdir"\s+"([^"]+)"', txt)
                    m_id = re.search(r'"appid"\s+"(\d+)"', txt)
                    if m_dir and m_id and m_dir.group(1) == game_root_name:
                        add(cur.parent / "compatdata" / m_id.group(1) / "pfx")
                        break
            break
        if cur.parent == cur:
            break
        cur = cur.parent
    return prefixes


def discover_cf_presets_ini(game_dir: Optional[Path] = None, home: Optional[Path] = None) -> list[Path]:
    """Find CameraFilters ``presets.ini`` candidates inside the game's Wine/Proton/Bottles prefix(es)."""
    found: list[Path] = []
    seen: set[str] = set()
    rel_paths = (
        Path("drive_c/users/steamuser/AppData/Local/CameraFilters/presets.ini"),
        Path("drive_c/users/steamuser/AppData/Roaming/CameraFilters/presets.ini"),
    )

    def check_prefix(pfx: Path) -> None:
        for rel in rel_paths:
            cand = pfx / rel
            if cand.is_file() and not cand.is_symlink():
                key = str(cand)
                if key not in seen:
                    seen.add(key)
                    found.append(cand)
        # Also inspect non-steamuser Wine usernames under drive_c/users/*
        users_dir = pfx / "drive_c" / "users"
        if users_dir.is_dir():
            try:
                for u in sorted(users_dir.iterdir()):
                    if not u.is_dir() or u.name.lower() in ("public", "steamuser"):
                        continue
                    for sub in ("AppData/Local/CameraFilters/presets.ini", "AppData/Roaming/CameraFilters/presets.ini"):
                        cand = u / sub
                        if cand.is_file() and not cand.is_symlink():
                            key = str(cand)
                            if key not in seen:
                                seen.add(key)
                                found.append(cand)
            except OSError:
                pass

    for pfx in _find_prefix_from_game_dir(game_dir):
        check_prefix(pfx)

    if not found and game_dir is not None:
        # Fallback target path inside first detected prefix so importing creates it cleanly.
        prefixes = _find_prefix_from_game_dir(game_dir)
        if prefixes:
            found.append(prefixes[0] / "drive_c/users/steamuser/AppData/Local/CameraFilters/presets.ini")

    if not found and home is not None:
        h = Path(home)
        for cand_base in (
            h / ".local/share/bottles/bottles",
            h / ".var/app/com.usebottles.bottles/data/bottles/bottles",
            h / ".wine",
        ):
            if (cand_base / "drive_c").is_dir():
                check_prefix(cand_base)
            elif cand_base.is_dir():
                try:
                    for sub in sorted(cand_base.iterdir()):
                        if (sub / "drive_c").is_dir():
                            check_prefix(sub)
                except OSError:
                    pass
    return found
