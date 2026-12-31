"""Linux AMD GPU / Mesa RADV detection, game log triage, and diagnostic ZIP packer."""
from __future__ import annotations

import datetime
import json
import os
import re
import shutil
import subprocess
import tempfile
import zipfile
from pathlib import Path
from typing import Optional

_LOG_TAIL_BYTES = 512 * 1024
_ZIP_LOG_CAP = 2 * 1024 * 1024
_ZIP_INI_CAP = 512 * 1024

_PACK_LOGS = (
    "OptiScaler.log", "dlssnr-amd.log", "OtterRR.log", "openrr-amd.log",
    "opensr-amd.log", "CameraFilters.log", "ReShade.log", "dlssnr-amd-install.txt",
)
_PACK_INIS = (
    "OptiScaler.ini", "dlssnr-amd.ini", "OtterRR.ini", "openrr-amd.ini",
    "CameraFilters.ini", "ReShade.ini",
)
_ERROR_RE = re.compile(
    r"\b(?:FATAL|ERROR|failed to load|VK_ERROR_DEVICE_LOST|access violation|Unhandled exception|Init failed)\b",
    re.IGNORECASE,
)


def classify_amd_pci(device_id: str) -> str:
    """Classify an AMD PCI device ID (hex string) into rdna4 / rdna3 / rdna2 / other."""
    raw = (device_id or "").strip().lower()
    if raw.startswith("0x"):
        raw = raw[2:]
    try:
        did = int(raw, 16)
    except ValueError:
        return "unknown"
    hi8 = (did >> 8) & 0xFF
    if hi8 == 0x75:
        return "rdna4"
    if did in (0x744C, 0x747E, 0x7480, 0x7470, 0x7448, 0x744A, 0x745E, 0x7460, 0x7461,
               0x15BF, 0x15C8, 0x150E, 0x1586, 0x1900, 0x1901):
        return "rdna3"
    if hi8 == 0x74 and ((did >> 4) & 0xF) in (0x4, 0x5, 0x6, 0x7, 0x8, 0x9):
        return "rdna3"
    if did in (0x164D, 0x1681):
        return "rdna2"
    if hi8 == 0x74 and ((did >> 4) & 0xF) in (0x2, 0x3):
        return "rdna2"
    if hi8 == 0x73 and ((did >> 4) & 0xF) in (0xA, 0xB, 0xC, 0xD, 0xE, 0xF):
        return "rdna2"
    return "other"


def classify_gpu_name(name: str) -> str:
    up = (name or "").upper()
    if re.search(r"\bRX\s*90\d{2}", up):
        return "rdna4"
    if re.search(r"\bRX\s*7\d{3}", up) or any(tok in up for tok in ("890M", "880M", "780M", "760M", "8060S", "8050S", "8040S")):
        return "rdna3"
    if re.search(r"\bRX\s*6\d{3}", up) or "680M" in up or "660M" in up:
        return "rdna2"
    return ""


def parse_mesa_version(text: str) -> tuple[str, Optional[tuple[int, int, int]]]:
    m = re.search(r"Mesa\s+(\d+)\.(\d+)(?:\.(\d+))?", text or "", re.IGNORECASE)
    if not m:
        return "", None
    maj, mn = int(m.group(1)), int(m.group(2))
    pat = int(m.group(3) or 0)
    ver_str = f"{maj}.{mn}.{pat}" if m.group(3) is not None else f"{maj}.{mn}"
    return ver_str, (maj, mn, pat)


def _read_cpu_and_ram() -> tuple[str, int]:
    cpu = ""
    mem_gb = 0
    try:
        for line in Path("/proc/cpuinfo").read_text(encoding="utf-8", errors="replace").splitlines():
            if line.startswith("model name") and ":" in line:
                cpu = line.split(":", 1)[1].strip()
                break
    except OSError:
        pass
    try:
        for line in Path("/proc/meminfo").read_text(encoding="utf-8", errors="replace").splitlines():
            if line.startswith("MemTotal:"):
                parts = line.split()
                if len(parts) >= 2 and parts[1].isdigit():
                    kb = int(parts[1])
                    mem_gb = max(1, round(kb / (1024 * 1024)))
                break
    except OSError:
        pass
    return cpu, mem_gb


def _scan_drm_gpus(drm_root: Path = Path("/sys/class/drm")) -> list[dict]:
    gpus: list[dict] = []
    if not drm_root.is_dir():
        return gpus
    try:
        entries = sorted(drm_root.iterdir(), key=lambda p: p.name)
    except OSError:
        return gpus
    for card in entries:
        if not re.match(r"^card\d+$", card.name):
            continue
        dev = card / "device"
        vfile = dev / "vendor"
        dfile = dev / "device"
        if not vfile.is_file() or not dfile.is_file():
            continue
        try:
            vendor = vfile.read_text(encoding="utf-8", errors="replace").strip().lower()
            device = dfile.read_text(encoding="utf-8", errors="replace").strip().lower()
        except OSError:
            continue
        arch = classify_amd_pci(device) if vendor == "0x1002" else "other"
        vendor_name = "AMD" if vendor == "0x1002" else ("NVIDIA" if vendor == "0x10de" else ("Intel" if vendor == "0x8086" else vendor))
        gpus.append({"card": card.name, "vendor": vendor_name, "vendorId": vendor, "deviceId": device, "arch": arch, "name": ""})
    return gpus


def detect_linux_hardware(run_vulkaninfo: bool = True, drm_root: Path = Path("/sys/class/drm")) -> dict:
    """Detect CPU, RAM, AMD GPU architecture (via sysfs), and Mesa RADV version (via vulkaninfo)."""
    cpu, mem_gb = _read_cpu_and_ram()
    gpus = _scan_drm_gpus(drm_root)
    mesa_ver = ""
    mesa_tuple: Optional[tuple[int, int, int]] = None
    primary_name = ""

    if run_vulkaninfo and shutil.which("vulkaninfo"):
        try:
            proc = subprocess.run(
                ["vulkaninfo", "--summary"],
                stdin=subprocess.DEVNULL,
                capture_output=True,
                text=True,
                timeout=3.0,
            )
            out = (proc.stdout or "") + "\n" + (proc.stderr or "")
            dev_entries: list[dict[str, str]] = []
            cur_dev: Optional[dict[str, str]] = None
            first_mesa: tuple[str, Optional[tuple[int, int, int]]] = ("", None)
            for line in out.splitlines():
                ls = line.strip()
                if re.match(r"^GPU\d+:$", ls):
                    cur_dev = {"name": "", "mesaStr": "", "mesaTup": None}  # type: ignore[dict-item]
                    dev_entries.append(cur_dev)
                    continue
                if ls.startswith("deviceName"):
                    nm = ls.split("=", 1)[-1].strip() if "=" in ls else ""
                    if nm and "llvmpipe" not in nm.lower():
                        if cur_dev is not None:
                            cur_dev["name"] = nm
                        else:
                            dev_entries.append({"name": nm, "mesaStr": "", "mesaTup": None})  # type: ignore[dict-item]
                elif "driverInfo" in ls or "driverName" in ls:
                    v_str, v_tup = parse_mesa_version(ls)
                    if v_tup is not None:
                        if first_mesa[1] is None:
                            first_mesa = (v_str, v_tup)
                        if cur_dev is not None and not cur_dev.get("mesaTup"):
                            cur_dev["mesaStr"] = v_str
                            cur_dev["mesaTup"] = v_tup  # type: ignore[assignment]
            valid_entries = [e for e in dev_entries if e.get("name")]
            if valid_entries:
                selected = next(
                    (e for e in valid_entries if "AMD" in e["name"].upper() or "RADEON" in e["name"].upper()),
                    valid_entries[0],
                )
                primary_name = selected["name"]
                if selected.get("mesaTup") is not None:
                    mesa_ver, mesa_tuple = selected["mesaStr"], selected["mesaTup"]  # type: ignore[assignment]
                elif first_mesa[1] is not None:
                    mesa_ver, mesa_tuple = first_mesa
                for g in gpus:
                    if g["vendor"] == "AMD" and not g["name"]:
                        g["name"] = primary_name
                        by_name = classify_gpu_name(primary_name)
                        if by_name:
                            g["arch"] = by_name
                        break
                if not gpus:
                    by_name = classify_gpu_name(primary_name)
                    is_amd = "AMD" in primary_name.upper() or "RADEON" in primary_name.upper()
                    gpus.append({
                        "card": "vulkan0",
                        "vendor": "AMD" if is_amd else "other",
                        "vendorId": "0x1002" if is_amd else "",
                        "deviceId": "",
                        "arch": by_name or ("other" if is_amd else "unknown"),
                        "name": primary_name,
                    })
            elif first_mesa[1] is not None:
                mesa_ver, mesa_tuple = first_mesa
        except Exception:
            pass

    primary = next((g for g in gpus if g["vendor"] == "AMD"), gpus[0] if gpus else None)
    vendor = primary["vendor"] if primary else "unknown"
    arch = primary["arch"] if primary else "unknown"
    if not primary_name and primary:
        primary_name = primary["name"] or f"{vendor} {primary['deviceId']}".strip()
    mesa_ok: Optional[bool] = (mesa_tuple >= (26, 3, 0)) if mesa_tuple is not None else None
    return {
        "cpu": cpu,
        "memoryGb": mem_gb,
        "gpus": gpus,
        "primaryGpu": primary_name,
        "vendor": vendor,
        "arch": arch,
        "mesaVersion": mesa_ver,
        "mesaMeetsOpenRr": mesa_ok,
    }


def _read_tail_text(path: Path, limit: int = _LOG_TAIL_BYTES) -> str:
    if not path.is_file() or path.is_symlink():
        return ""
    try:
        size = path.stat().st_size
        with open(path, "rb") as f:
            head = f.read(2)
            is_utf16_le = head == b"\xff\xfe"
            if size > limit:
                seek_pos = size - limit
                if is_utf16_le:
                    seek_pos = max(2, seek_pos - (seek_pos % 2))
                f.seek(seek_pos)
                raw = f.read(limit)
            else:
                f.seek(0)
                raw = f.read(limit)
        if is_utf16_le:
            body = raw[2:] if (size <= limit and raw.startswith(b"\xff\xfe")) else raw
            return body.decode("utf-16-le", errors="replace")
        return raw[3:].decode("utf-8", errors="replace") if raw.startswith(b"\xef\xbb\xbf") else raw.decode("utf-8", errors="replace")
    except OSError:
        return ""


def _ini_val(text: str, section: str, key: str) -> Optional[str]:
    cur = ""
    ws, wk = section.casefold(), key.casefold()
    for raw in (text or "").splitlines():
        s = raw.strip()
        if not s or s[0] in ";#":
            continue
        if s.startswith("[") and s.endswith("]"):
            cur = s[1:-1].strip().casefold()
            continue
        if cur == ws and "=" in s:
            k, v = s.split("=", 1)
            if k.strip().casefold() == wk:
                return v.split(";", 1)[0].split("#", 1)[0].strip()
    return None


def _finding(severity: str, code: str, title_zh: str, title_en: str, detail_zh: str, detail_en: str, evidence: str = "") -> dict:
    return {
        "severity": severity,
        "code": code,
        "titleZh": title_zh,
        "titleEn": title_en,
        "detailZh": detail_zh,
        "detailEn": detail_en,
        "evidence": evidence,
    }


def triage_game_logs(game_dir: Path, hardware: Optional[dict] = None) -> dict:
    """Analyze installed plugins, INIs, logs, and Linux hardware to return structured bilingual findings."""
    game = Path(game_dir)
    hw = hardware if isinstance(hardware, dict) else detect_linux_hardware(run_vulkaninfo=False)
    findings: list[dict] = []
    plugins = game / "OptiScaler" / "plugins"
    has_otter_rr = (plugins / "OtterRR.asi").is_file() or (plugins / "openrr-amd.asi").is_file()
    has_nr = (plugins / "dlssnr-amd.asi").is_file()
    is_mc = (game / "d3d9.dll").is_file() and (game / "remixbridge.dll").is_file()
    opti_ini = _read_tail_text(game / "OptiScaler.ini")
    log_files: list[str] = []

    if hw.get("arch") == "rdna2":
        findings.append(_finding(
            "warn", "rdna2_unsupported",
            "检测到 RDNA 2 显卡（不在目标支持范围内）",
            "RDNA 2 GPU detected (outside target support)",
            "本套装插件面向 RDNA 3 / 3.5 / 4；RX 6000 系列可能报错或无法运行。",
            "These plugins target RDNA 3 / 3.5 / 4 GPUs; RX 6000 cards may fail or error out.",
            str(hw.get("primaryGpu") or "RDNA 2"),
        ))

    if has_otter_rr and hw.get("mesaMeetsOpenRr") is False:
        findings.append(_finding(
            "warn", "mesa_too_old",
            "Mesa RADV 版本低于 26.3",
            "Mesa RADV older than 26.3",
            f"检测到 Mesa {hw.get('mesaVersion')}，OtterRR 建议 Mesa RADV ≥ 26.3。",
            f"Detected Mesa {hw.get('mesaVersion')}; OtterRR recommends Mesa RADV ≥ 26.3.",
            f"Mesa {hw.get('mesaVersion')}",
        ))

    if has_otter_rr:
        has_dlssd = any(
            p.is_file() for p in (
                game / "OtterRR" / "nvngx_dlssd.dll",
                game / "openrr-amd" / "nvngx_dlssd.dll",
                game / "nvngx_dlssd.dll",
            )
        )
        if not has_dlssd:
            findings.append(_finding(
                "error", "missing_dlssd",
                "缺少 nvngx_dlssd.dll",
                "Missing nvngx_dlssd.dll",
                "已安装 OtterRR 插件，但未在 OtterRR/ 或游戏目录中找到 nvngx_dlssd.dll。",
                "OtterRR is installed, but nvngx_dlssd.dll was not found in OtterRR/ or the game folder.",
            ))

    if has_nr:
        nr_dir = game / "dlssnr-amd"
        has_bin = False
        if nr_dir.is_dir():
            try:
                has_bin = any(p.is_file() and p.name.startswith("CC_") and p.name.endswith(".bin") for p in nr_dir.iterdir())
            except OSError:
                has_bin = False
        if not has_bin:
            findings.append(_finding(
                "error", "missing_dlssnr_model",
                "缺少 dlssnr-amd 模型文件",
                "Missing dlssnr-amd model files",
                "已安装 dlssnr-amd.asi，但 dlssnr-amd/ 下没有 CC_*.bin 模型文件。",
                "dlssnr-amd.asi is installed, but no CC_*.bin model files exist in dlssnr-amd/.",
            ))

    if opti_ini:
        load_asi = _ini_val(opti_ini, "Plugins", "LoadAsiPlugins")
        if load_asi and load_asi.lower() == "false":
            findings.append(_finding(
                "error", "load_asi_disabled",
                "LoadAsiPlugins 已被禁用",
                "LoadAsiPlugins is disabled",
                "OptiScaler.ini 中 [Plugins] LoadAsiPlugins = false，插件不会被加载。请设为 true 或重新应用配置。",
                "[Plugins] LoadAsiPlugins = false in OptiScaler.ini prevents ASI plugins from loading.",
                "LoadAsiPlugins = false",
            ))
        if is_mc:
            vk_ext = _ini_val(opti_ini, "Spoofing", "VulkanExtensionSpoofing")
            if (vk_ext or "").lower() != "true":
                findings.append(_finding(
                    "error", "mc_vulkan_spoof_missing",
                    "RTX Remix MC 缺少 Vulkan 扩展伪装",
                    "VulkanExtensionSpoofing disabled for RTX Remix MC",
                    "remix-sdk/ 下 OptiScaler.ini 必须开启 [Spoofing] VulkanExtensionSpoofing = true。",
                    "OptiScaler.ini inside remix-sdk/ requires [Spoofing] VulkanExtensionSpoofing = true.",
                    f"VulkanExtensionSpoofing = {vk_ext or '(unset)'}",
                ))

    remix_hit = ""
    err_lines: list[str] = []
    for log_name in _PACK_LOGS:
        if log_name == "dlssnr-amd-install.txt":
            continue
        lp = game / log_name
        if not lp.is_file() or lp.is_symlink():
            continue
        log_files.append(log_name)
        txt = _read_tail_text(lp)
        for line in txt.splitlines():
            s = line.strip()
            if not s:
                continue
            if not remix_hit and re.search(
                r"(?:REMIXAPI[^\n]{0,80}(?:mismatch|incompatible|error|fail|unsupported|0\.1[0-8]\.)|"
                r"remixbridge[^\n]{0,80}(?:mismatch|incompatible|error|fail|unsupported|0\.1\.))",
                s,
                re.IGNORECASE,
            ):
                remix_hit = f"{log_name}: {s[:200]}"
            if len(err_lines) < 6 and _ERROR_RE.search(s):
                err_lines.append(f"{log_name}: {s[:200]}")

    if remix_hit:
        findings.append(_finding(
            "error", "remixapi_mismatch",
            "检测到 REMIXAPI / remixbridge 版本异常",
            "REMIXAPI / remixbridge mismatch detected",
            "日志中出现 REMIXAPI 或 remixbridge 兼容异常。请确认 RTX Remix MC 模组与补丁版本匹配（>= 0.2.0）。",
            "Log indicates a REMIXAPI or remixbridge mismatch. Ensure mod and patch versions match (>= 0.2.0).",
            remix_hit,
        ))

    if err_lines:
        findings.append(_finding(
            "warn", "log_init_errors",
            f"日志中发现 {len(err_lines)} 条错误记录",
            f"Found {len(err_lines)} error line(s) in logs",
            "最近的游戏日志包含错误或崩溃关键字，请查看下方证据或打包诊断信息。",
            "Recent logs contain error or failure lines; inspect the evidence below or pack a diagnostic ZIP.",
            "\n".join(err_lines),
        ))

    if not any(f["severity"] in ("error", "warn") for f in findings):
        findings.append(_finding(
            "ok", "healthy",
            "未发现明显配置或日志异常",
            "No obvious configuration or log issues found",
            "当前关键依赖、INI 开关及近期日志均正常。",
            "Key dependencies, INI flags, and recent logs look clean.",
        ))

    return {"findings": findings, "logFiles": log_files, "hardware": hw}


def _scrub_home(text: str) -> str:
    home_str = str(Path.home())
    if home_str and home_str != "/":
        text = text.replace(home_str, "/home/<user_redacted>")
        text = text.replace(home_str.replace("/", "\\"), "\\home\\<user_redacted>")
    user = os.environ.get("USER") or ""
    if user and len(user) >= 2:
        text = re.sub(r"([/\\]home[/\\])" + re.escape(user) + r"(?=[/\\]|$)", r"\1<user_redacted>", text)
    return text


def _read_capped_bytes(path: Path, limit: int, scrub: bool = False) -> bytes:
    size = path.stat().st_size
    with open(path, "rb") as f:
        head = f.read(2)
        is_utf16_le = head == b"\xff\xfe"
        if size > limit:
            seek_pos = size - limit
            if is_utf16_le:
                seek_pos = max(2, seek_pos - (seek_pos % 2))
            f.seek(seek_pos)
            data = f.read(limit)
        else:
            f.seek(0)
            data = f.read(limit)
    if scrub:
        if is_utf16_le:
            body = data[2:] if (size <= limit and data.startswith(b"\xff\xfe")) else data
            txt = body.decode("utf-16-le", errors="replace")
            return b"\xff\xfe" + _scrub_home(txt).encode("utf-16-le")
        txt = data.decode("utf-8", errors="replace")
        return _scrub_home(txt).encode("utf-8")
    return data


def pack_diagnostic_zip(game_dir: Path, out_dir: Path, hardware: Optional[dict] = None, lang: str = "en") -> Path:
    """Pack bounded text logs, sanitized INIs, hardware summary, and triage report into a ZIP."""
    game = Path(game_dir)
    out = Path(out_dir)
    out.mkdir(parents=True, exist_ok=True)
    hw = hardware if isinstance(hardware, dict) else detect_linux_hardware(run_vulkaninfo=False)
    triage = triage_game_logs(game, hw)

    slug = re.sub(r"[^a-zA-Z0-9._-]+", "-", game.name).strip("-")[:48] or "game"
    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    prefix = "红水獭日志包" if lang == "zh" else "RedOtter-logs"
    dest = out / f"{prefix}-{slug}-{stamp}.zip"
    idx = 2
    while dest.exists():
        dest = out / f"{prefix}-{slug}-{stamp}-{idx}.zip"
        idx += 1

    txt_lines = [
        f"RedOtter Linux Diagnostic Report ({stamp})",
        f"CPU: {hw.get('cpu') or 'unknown'} | RAM: {hw.get('memoryGb') or 0} GB",
        f"GPU: {hw.get('primaryGpu') or 'unknown'} | Arch: {hw.get('arch') or 'unknown'} | Mesa: {hw.get('mesaVersion') or 'unknown'}",
        "",
        "Findings:",
    ]
    for f in triage["findings"]:
        txt_lines.append(f"[{f['severity'].upper()}] {f['code']}: {f['titleEn']} / {f['titleZh']}")
        txt_lines.append(f"  {f['detailEn']}")
        if f.get("evidence"):
            for el in str(f["evidence"]).splitlines():
                txt_lines.append(f"    | {el}")

    fd, tmp_name = tempfile.mkstemp(dir=str(out), prefix=".redotter-diag-", suffix=".tmp")
    os.close(fd)
    tmp_path = Path(tmp_name)
    try:
        with zipfile.ZipFile(tmp_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
            zf.writestr("hardware.json", _scrub_home(json.dumps(hw, ensure_ascii=False, indent=2) + "\n"))
            zf.writestr("triage-report.json", _scrub_home(json.dumps(triage, ensure_ascii=False, indent=2) + "\n"))
            zf.writestr("triage-report.txt", _scrub_home("\n".join(txt_lines) + "\n"))
            for name in _PACK_LOGS:
                p = game / name
                if p.is_file() and not p.is_symlink():
                    zf.writestr(f"logs/{name}", _read_capped_bytes(p, _ZIP_LOG_CAP, scrub=True))
            for name in _PACK_INIS:
                p = game / name
                if p.is_file() and not p.is_symlink():
                    zf.writestr(f"ini/{name}", _read_capped_bytes(p, _ZIP_INI_CAP, scrub=True))
        os.replace(tmp_path, dest)
    finally:
        if tmp_path.exists():
            try:
                tmp_path.unlink()
            except OSError:
                pass
    return dest
