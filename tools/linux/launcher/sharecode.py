"""MZ4 / MZ5 / MZ6 visual style share-code codec (wire-compatible with MochizukiShareCode.cs)."""
from __future__ import annotations

import base64
import hashlib
import os
import re
import tempfile
import time
from dataclasses import dataclass, field
from decimal import Decimal, InvalidOperation
from pathlib import Path
from typing import Iterable, Optional

from . import presets


class CodeError(ValueError):
    """Share-code parse/validation error carrying the Windows reason code."""

    def __init__(self, reason: str):
        super().__init__(reason)
        self.reason = reason


_RENODX_KEYS = (
    "NeuralUplift", "NRHookPoint", "NRIntensity", "NRStyle", "NRLocalTone", "NRLocalStructure",
    "NRSkinStructure", "NRAutoMask", "NRSkinIndependent", "NRPassesMode", "NRFastMethod",
    "NRFastExtrapolationPasses", "NRFastExtrapolationHaloLimit", "NRFastExtrapolationFine",
    "NRFastFeedbackPasses", "NRFastFeedbackHaloLimit", "NRFastFeedbackFine",
    "NRFastHybridPasses", "NRFastHybridHaloLimit", "NRFastHybridFine", "NRFastEditStrength",
    "NRFastInterleavedPasses", "NRFastInterleavedPreset", "NRFastInterleavedDepthDisocclusion",
    "NRPasses", "NRUnlockPasses", "NRChainedHistory", "NRNoiseEveryFrame", "NRPreHistory", "NRPostHistory",
    "NRPass2Transfer", "NRPass2Color", "NRPass2Intensity", "NRPass2FollowPass1", "NRPass2Style",
    "NRPass2LocalTone", "NRPass2Structure", "NRPass2Skin", "NRPass2AutoMask",
    "NRPass3Transfer", "NRPass3Color", "NRPass3Intensity", "NRPass3FollowPass1", "NRPass3Style",
    "NRPass3LocalTone", "NRPass3Structure", "NRPass3Skin", "NRPass3AutoMask",
    "NRPass4Transfer", "NRPass4Color", "NRPass4Intensity", "NRPass4FollowPass1", "NRPass4Style",
    "NRPass4LocalTone", "NRPass4Structure", "NRPass4Skin", "NRPass4AutoMask",
    "NRColorStrength", "NRTransferStrength", "NRChromaClamp", "NRTransferMode",
    "NRStyleHighlightGuard", "NRDetailStability", "NRResolutionScale", "NRFollowInputRes",
    "NRLookUpsample", "NRLookMode", "NRLookStrength", "NRLookBrighten", "NRLookDarken",
    "NRLookColour", "NRLookHue", "NRLookShadows", "NRLookMidtones", "NRLookHighlights",
    "NRLookMaxBrighten", "NRLookMaxDarken", "NRLookMaxColour", "NRLookTone", "NRLookDetail",
    "NRLookDetailRadius", "NRLookHalo", "NRLookHaloBrightSide", "NRLookStabilize",
    "NRLookStabilizeMs", "NRLookStabilizeDetail", "NRSdrBlackRestore", "NRDisplayPedestal",
    "NRCodecMode", "NRNeuralFloorGuard", "NRSourceEncoding", "NRLinearUnitNits",
    "NRProxyAnchor", "NRPaperWhiteScale", "NRDiffuseWhiteNits", "NRPQCalibration",
    "NRFeedMode", "NRPresentEncoding", "NRPresentWhiteNits", "NRPresentWhiteSource",
    "NRNormGovernor", "NRNormCutAware", "NRNormAttackStops", "NRNormReleaseStops",
    "NRNormSlewStops", "NRPresentGuides", "NRDepthMode", "NRMVecScaleX", "NRMVecScaleY",
    "NROutputRect", "NRPresentFrames", "NRPresentFgSource", "NRSpatialCompression",
    "NRSpatialCenterX", "NRSpatialCenterY", "NRSpatialWorkX", "NRSpatialWorkY",
    "NRSpatialOffsetX", "NRSpatialOffsetY", "NRSpatialShiftX", "NRSpatialShiftY",
    "NRSpatialUpsample",
)

_WILSJO_KEYS = (
    "RunBeforeSR", "Passes", "UnlockPasses", "History", "PreHistory", "PostHistory", "Preset", "Style",
    "Intensity", "LocalStructure", "LocalTone", "SkinStructure", "AutoMask", "NoiseEveryFrame",
    "TransferStrength", "ColourStrength", "MaxRatio", "ReversibleMode", "ReplaceDetailStrength",
    "WorkingScale", "Transfer", "ScalingDownscaler", "SpatialCompression", "SpatialCenterX",
    "SpatialCenterY", "SpatialWorkX", "SpatialWorkY", "SpatialOffsetX", "SpatialOffsetY",
    "SpatialShiftX", "SpatialShiftY", "WhitePointSource", "WhitePointScale", "WhitePointTrim",
    "ExposureTrimAnchors", "AutoExposureTrim", "AutoExposureHighlightProtection", "AutoExposureTrimAnchors",
    "SkinProtection", "SkinDetail", "SkinColour", "EnvironmentDetail", "EnvironmentColour",
    "ClassicScaler", "Downscale", "PassesMode", "FastMethod", "FastEditStrength", "ColourLimit",
    "FastExtrapolationPasses", "FastExtrapolationHaloLimit", "FastExtrapolationFine",
    "FastFeedbackPasses", "FastFeedbackHaloLimit", "FastFeedbackFine",
    "FastHybridPasses", "FastHybridHaloLimit", "FastHybridFine", "FastInterleavedPasses", "FastInterleavedPreset",
    "FastInterleavedDepthDisocclusion",
)

_SPATIAL_COMPRESSION = "NRSpatialCompression"

_RENODX_BOOL_KEYS = frozenset({
    "NeuralUplift", "NRAutoMask", "NRSkinIndependent",
    "NRUnlockPasses", "NRChainedHistory", "NRNoiseEveryFrame",
    "NRPreHistory", "NRFastInterleavedDepthDisocclusion",
    "NRPass2FollowPass1", "NRPass2AutoMask", "NRPass3FollowPass1",
    "NRPass3AutoMask", "NRPass4FollowPass1", "NRPass4AutoMask",
    "NRLookMode", "NRLookStabilizeDetail", "NRNeuralFloorGuard",
    "NRNormCutAware", _SPATIAL_COMPRESSION,
    "NRFastExtrapolationHaloLimit", "NRFastFeedbackHaloLimit",
    "NRFastHybridHaloLimit",
})

_WILSJO_BOOL_KEYS = frozenset({
    "RunBeforeSR", "UnlockPasses", "AutoMask", "NoiseEveryFrame",
    "PreHistory", "FastInterleavedDepthDisocclusion",
    "SpatialCompression", "SkinProtection", "ColourLimit",
    "FastExtrapolationHaloLimit", "FastFeedbackHaloLimit", "FastHybridHaloLimit",
})

_WILSJO_STR_KEYS = frozenset({
    "ExposureTrimAnchors", "AutoExposureTrimAnchors",
    "ClassicScaler", "Downscale", "PassesMode", "FastMethod",
})


def _dynamic_pass_keys() -> tuple[str, ...]:
    keys: list[str] = []
    fields = ("Preset", "Style", "Intensity", "LocalStructure", "LocalTone", "SkinStructure", "AutoMask")
    for p in range(2, 31):
        for f in fields:
            if f == "Preset" and p > 3:
                continue
            keys.append(f"Pass{p}{f}")
    return tuple(keys)


_DYNAMIC_PASS_KEYS = _dynamic_pass_keys()


def _kind_of_renodx(key: str) -> str:
    if key == "NRPassesMode":
        return "str"
    if key in _RENODX_BOOL_KEYS:
        return "bool"
    return "num"


def _kind_of_wilsjo(key: str) -> str:
    if key.lower().endswith("automask"):
        return "bool"
    if key in _WILSJO_STR_KEYS:
        return "str"
    if key in _WILSJO_BOOL_KEYS:
        return "bool"
    return "num"


def _build_global_fields() -> dict[tuple[str, str], str]:
    out: dict[tuple[str, str], str] = {}

    def add(sec: str, key: str, kind: str) -> None:
        out[(sec.lower(), key.lower())] = kind

    add("Network", "Model", "str")
    add("Network", "Motion Without Depth", "bool")
    add("Network", "Resize History", "bool")
    add("Network", "History Precision", "history")
    add("Network", "Style Grade", "bool")
    add("Network", "Style Grade Acceleration", "bool")
    add("Network", "OptimizedLayers", "optimized_layers")
    add("CC_SILVER_AARDWOLD_OPTIMIZED", "Layers", "optimized_layers")
    add("CC_SMALL_FP8_OPTIMIZED", "Layers", "optimized_layers")
    add("RenoDX", "Enabled", "bool")
    for k in ("Enabled", "Exposure", "ExposureBias", "Curve", "Contrast", "Saturation", "Inverse"):
        kind = "bool" if k in ("Enabled", "Inverse") else ("str" if k in ("Exposure", "Curve") else "num")
        add("Preprocess", k, kind)
    for k in _RENODX_KEYS:
        add("RenoDX", k, _kind_of_renodx(k))
    for k in _WILSJO_KEYS:
        add("wilsjo2", k, _kind_of_wilsjo(k))
    for k in _DYNAMIC_PASS_KEYS:
        add("wilsjo2", k, _kind_of_wilsjo(k))
    add("HudFix", "Mode", "hudfix")
    add("NRControl", "Layers", "bool")
    return out


def _build_layer_fields() -> dict[str, str]:
    out: dict[str, str] = {}
    for k in ("Enabled", "Processing", "Placement", "Network"):
        out[k.lower()] = "bool" if k == "Enabled" else ("placement" if k == "Placement" else "str")
    for k in _RENODX_KEYS:
        out[k.lower()] = _kind_of_renodx(k)
    for k in _WILSJO_KEYS:
        out[k.lower()] = _kind_of_wilsjo(k)
    for k in _DYNAMIC_PASS_KEYS:
        out[k.lower()] = _kind_of_wilsjo(k)
    return out


GLOBAL_FIELDS = _build_global_fields()
LAYER_FIELDS = _build_layer_fields()

MAX_CF_ENTRIES = 512
_CF_KEY_RE = re.compile(r"^[A-Za-z0-9_.-]{1,64}$")
_CF_NUM_RE = re.compile(r"^[+-]?(?:[0-9]+(?:\.[0-9]+)?|\.[0-9]+)$")
_MZ6_ONLY_NR_KEYS = frozenset(k.lower() for k in (
    "Style Grade Acceleration",
    "NRSpatialCenterX", "NRSpatialCenterY", "NRSpatialWorkX", "NRSpatialWorkY",
    "NRSpatialOffsetX", "NRSpatialOffsetY", "NRSpatialShiftX", "NRSpatialShiftY",
    "NRSpatialUpsample",
))
_DISALLOWED_CF_KEYS = frozenset(k.lower() for k in (
    "Language", "CjkFontPath", "AutoApplyPreset", "LutPath",
    "ShaderDump", "ShaderHotReload", "PerfLog",
    "GpuTiming", "HdrHistogram", "DebugView", "HudDebug",
))
_IGNORED_LOCAL_CF_KEYS = frozenset(k.lower() for k in (
    "FilterGuard", "CompareFKey", "SkipVulkanHooks",
    "GameHdrProbe11", "GameHdrLayout11", "GameHdrGraphTrace",
    "UeTraceLut", "UeUiSurvey", "UeDump",
))

_HEADER_RE = re.compile(r"^\s*\[([^\]]+)\]\s*(?:[;#].*)?$")
_ASSIGN_RE = re.compile(r"^(\s*)([^=;#]+?)(\s*=\s*)([^;#]*)(.*)$")
_VERSION_PREFIX_RE = re.compile(r"^MZ([1-9]\d*):")
_CODE_IN_TEXT_RE = re.compile(r"MZ[1-9]\d*:[^\r\n]*?;[0-9A-Fa-f]{4}(?![0-9A-Fa-f])")
_LINE_SPLIT_RE = re.compile(r"[^\r\n]*(?:\r\n|\r|\n|$)")


@dataclass
class Entry:
    layer: int = 0
    section: str = ""
    key: str = ""
    value: str = ""
    old_value: str = ""
    reset: bool = False
    is_camera_filters: bool = False


@dataclass
class DecodedCode:
    version: int = 5
    entries: list[Entry] = field(default_factory=list)
    cf_entries: list[Entry] = field(default_factory=list)
    layer_numbers: list[int] = field(default_factory=list)
    game_tag: str = ""
    note: str = ""

    @property
    def has_dlssnr(self) -> bool:
        return self.version < 6 or len(self.entries) > 0

    @property
    def has_camera_filters(self) -> bool:
        return len(self.cf_entries) > 0

    @property
    def community_kind(self) -> str:
        if self.has_camera_filters:
            return "dlssnr-cf-mz6" if self.has_dlssnr else "camerafilters-mz6"
        return "dlssnr-mz6" if self.version >= 6 else "dlssnr-mz5"

    @property
    def layer_count(self) -> int:
        return len(self.layer_numbers)

    @property
    def layers_enabled(self) -> bool:
        for e in self.entries:
            if e.layer == 0 and e.section.lower() == "nrcontrol" and e.key.lower() == "layers":
                return _is_true(e.value)
        return False

    @property
    def first_layer(self) -> int:
        return self.layer_numbers[0] if self.layer_numbers else 0

    @property
    def network(self) -> str:
        for e in self.entries:
            if e.layer == 0 and e.key.lower() == "model":
                return e.value
        return ""


def crc16(payload: str) -> int:
    crc = 0xFFFF
    for b in payload.encode("utf-8"):
        crc ^= b << 8
        for _ in range(8):
            crc = ((crc << 1) ^ 0x1021) & 0xFFFF if (crc & 0x8000) else (crc << 1) & 0xFFFF
    return crc


def normalize_game_tag(game: Optional[str]) -> str:
    if not game:
        return ""
    trimmed = str(game).strip()
    sep = max(trimmed.rfind("\\"), trimmed.rfind("/"))
    name = trimmed[sep + 1:] if sep >= 0 else trimmed
    return name[:-4] if name.lower().endswith(".exe") else name


def sanitize_note(note: Optional[str]) -> str:
    if not note:
        return ""
    clean: list[str] = []
    for ch in str(note).strip():
        if ord(ch) < 0x20 or ord(ch) == 0x7F:
            continue
        clean.append(ch)
        if len(clean) >= 60:
            break
    return "".join(clean).strip()


def _escape_field(value: Optional[str]) -> str:
    if not value:
        return ""
    return value.replace("~", "~7E").replace("|", "~7C").replace(";", "~3B")


def _unescape_field(value: Optional[str]) -> str:
    if not value:
        return ""
    return value.replace("~3B", ";").replace("~7C", "|").replace("~7E", "~")


def _has_forbidden_ctrl(value: str) -> bool:
    return any(ord(ch) < 0x20 or ord(ch) == 0x7F for ch in value)


def _is_true(value: Optional[str]) -> bool:
    return (value or "").strip().lower() in ("1", "true", "yes", "on")


def _is_layer_section(name: str) -> int | None:
    if len(name) < 6 or not name.lower().startswith("layer"):
        return None
    tail = name[5:]
    if not tail.isdigit():
        return None
    num = int(tail)
    return num if num > 0 else None


def _read_doc(raw: bytes) -> tuple[str, str, bytes]:
    if raw.startswith(b"\xef\xbb\xbf"):
        enc, pre = "utf-8", raw[:3]
    elif raw.startswith(b"\xff\xfe"):
        enc, pre = "utf-16-le", raw[:2]
    elif raw.startswith(b"\xfe\xff"):
        enc, pre = "utf-16-be", raw[:2]
    else:
        enc, pre = "utf-8", b""
    try:
        text = raw[len(pre):].decode(enc, errors="strict")
    except UnicodeDecodeError as exc:
        raise CodeError("encoding") from exc
    return text, enc, pre


def _encode_doc(text: str, enc: str, pre: bytes) -> bytes:
    return pre + text.encode(enc)


def _split_lines(text: str) -> list[str]:
    return [m.group(0) for m in _LINE_SPLIT_RE.finditer(text) if m.group(0)]


def _detect_nl(text: str) -> str:
    if "\r\n" in text:
        return "\r\n"
    if "\n" in text:
        return "\n"
    if "\r" in text:
        return "\r"
    return "\n"


def _is_safe_cf_value(value: str) -> bool:
    if not value or len(value) > 32:
        return False
    low = value.lower()
    if low in ("true", "false"):
        return True
    if not _CF_NUM_RE.match(value):
        return False
    try:
        d = Decimal(value)
        return d.is_finite()
    except InvalidOperation:
        return False


def _validate_value(kind: str, value: str) -> None:
    if value is None:
        raise CodeError("value")
    v = value.strip()
    if not v:
        raise CodeError("value")
    low = v.lower()
    if low == "auto" or kind == "str":
        return
    if kind == "bool":
        if low in ("0", "1", "true", "false", "yes", "no", "on", "off"):
            return
        raise CodeError("value")
    if kind == "history":
        if low in ("16", "fp16", "half", "rgba16f", "32", "fp32", "full", "rgba32f"):
            return
        raise CodeError("value")
    if kind == "optimized_layers":
        if low in ("0", "1", "2", "3", "quality", "balanced", "performance", "ultra", "ultra performance", "ultra_performance"):
            return
        raise CodeError("value")
    if kind == "processing":
        if low in ("renodx", "wilsjo2"):
            return
        raise CodeError("value")
    if kind == "hudfix":
        if low in ("off", "auto", "game", "captured", "estimated", "0", "1", "2", "3", "4"):
            return
        raise CodeError("value")
    if kind == "placement":
        if low in ("before", "after", "present", "true", "false", "0", "1"):
            return
        raise CodeError("value")
    try:
        d = Decimal(v)
        if not d.is_finite():
            raise CodeError("value")
    except InvalidOperation as exc:
        raise CodeError("value") from exc


def _read_cf_style(raw: Optional[bytes]) -> list[tuple[str, str]]:
    if not raw:
        return []
    text, _, _ = _read_doc(raw)
    order: list[str] = []
    values: dict[str, tuple[str, str]] = {}
    in_sec = False
    for line in _split_lines(text):
        s = line.rstrip("\r\n")
        hm = _HEADER_RE.match(s)
        if hm:
            in_sec = hm.group(1).strip().lower() == "camerafilters"
            continue
        if not in_sec:
            continue
        am = _ASSIGN_RE.match(s)
        if not am:
            continue
        key = am.group(2).strip()
        val = am.group(4).strip()
        kl = key.lower()
        if not _CF_KEY_RE.match(key) or kl in _DISALLOWED_CF_KEYS or kl in _IGNORED_LOCAL_CF_KEYS:
            continue
        if not _is_safe_cf_value(val):
            continue
        if kl not in values:
            order.append(kl)
        values[kl] = (key, val)
    return [values[kl] for kl in order]


def _read_nr_style(raw: bytes) -> dict[str, str]:
    text, _, _ = _read_doc(raw)
    values: dict[str, str] = {}
    section: Optional[str] = None
    for line in _split_lines(text):
        s = line.rstrip("\r\n")
        hm = _HEADER_RE.match(s)
        if hm:
            section = hm.group(1).strip()
            layer_no = _is_layer_section(section)
            if layer_no is not None:
                prefix = f"l{layer_no}:"
                for k in [ek for ek in values if ek.lower().startswith(prefix)]:
                    del values[k]
            continue
        if section is None:
            continue
        am = _ASSIGN_RE.match(s)
        if not am:
            continue
        key = am.group(2).strip()
        val = am.group(4).strip()
        layer_no = _is_layer_section(section)
        if layer_no is not None:
            if key.lower() not in LAYER_FIELDS:
                continue
            values[f"L{layer_no}:{key.lower()}"] = val
        else:
            if (section.lower(), key.lower()) not in GLOBAL_FIELDS:
                continue
            values[f"G:{section.upper()}:{key.lower()}"] = val
    return values


def _migrate_mz4_value(entry: Entry) -> None:
    if entry.key.lower() not in ("nrfastmethod", "fastmethod"):
        return
    mapping = {"0": "1", "1": "2", "2": "3", "3": "4", "4": "0"}
    entry.value = mapping.get(entry.value.strip(), entry.value)


def _migrate_legacy_entry(entry: Entry) -> None:
    is_model = (
        (entry.layer == 0 and entry.section.lower() == "network" and entry.key.lower() == "model")
        or (entry.layer > 0 and entry.key.lower() == "network")
    )
    if is_model and entry.value.strip().lower() == "cc_small_fp8_experimental":
        entry.value = "CC_SMALL_FP8_OPTIMIZED"


def _migrate_legacy_optimized_layers(entries: list[Entry]) -> None:
    has_silver = any(
        e.layer == 0 and e.section.lower() == "cc_silver_aardwold_optimized" and e.key.lower() == "layers"
        for e in entries
    )
    for i in range(len(entries) - 1, -1, -1):
        e = entries[i]
        if e.layer == 0 and e.section.lower() == "network" and e.key.lower() == "optimizedlayers":
            if has_silver:
                entries.pop(i)
            else:
                e.section = "CC_SILVER_AARDWOLD_OPTIMIZED"
                e.key = "Layers"
                has_silver = True


def encode(dlssnr_ini: Optional[bytes], cf_ini: Optional[bytes] = None, game: str = "", note: str = "") -> str:
    if dlssnr_ini is None and cf_ini is None:
        raise CodeError("format")
    lines: list[str] = []
    uses_mz6_nr = False
    if dlssnr_ini is not None:
        text, _, _ = _read_doc(dlssnr_ini)
        globals_map: dict[str, tuple[str, str, str]] = {}
        global_order: list[str] = []
        layer_vals: dict[int, dict[str, tuple[str, str]]] = {}
        layer_order: dict[int, list[str]] = {}
        section: Optional[str] = None
        for raw_line in _split_lines(text):
            s = raw_line.rstrip("\r\n")
            hm = _HEADER_RE.match(s)
            if hm:
                section = hm.group(1).strip()
                layer_no = _is_layer_section(section)
                if layer_no is not None:
                    layer_vals.pop(layer_no, None)
                    layer_order.pop(layer_no, None)
                continue
            if section is None:
                continue
            am = _ASSIGN_RE.match(s)
            if not am:
                continue
            key = am.group(2).strip()
            val = am.group(4).strip()
            layer_no = _is_layer_section(section)
            if layer_no is not None:
                if key.lower() not in LAYER_FIELDS:
                    continue
                bucket = layer_vals.setdefault(layer_no, {})
                order = layer_order.setdefault(layer_no, [])
                kid = key.lower()
                if kid not in bucket:
                    order.append(kid)
                bucket[kid] = (key, val)
            else:
                if (section.lower(), key.lower()) not in GLOBAL_FIELDS:
                    continue
                gid = f"{section.upper()}\t{key.upper()}"
                if gid not in globals_map:
                    global_order.append(gid)
                globals_map[gid] = (section, key, val)

        for gid in global_order:
            sec, k, v = globals_map[gid]
            if _has_forbidden_ctrl(sec) or _has_forbidden_ctrl(k) or _has_forbidden_ctrl(v):
                raise CodeError("value")
            if k.lower() in _MZ6_ONLY_NR_KEYS:
                uses_mz6_nr = True
            lines.append(f"G\t{sec}\t{k}\t{v}")
        for lno in sorted(layer_vals):
            for kid in layer_order[lno]:
                k, v = layer_vals[lno][kid]
                if _has_forbidden_ctrl(k) or _has_forbidden_ctrl(v):
                    raise CodeError("value")
                if k.lower() in _MZ6_ONLY_NR_KEYS:
                    uses_mz6_nr = True
                lines.append(f"L\t{lno}\t{k}\t{v}")

    cf_lines: list[str] = []
    if cf_ini is not None:
        cf_items = _read_cf_style(cf_ini)
        if len(cf_items) > MAX_CF_ENTRIES:
            raise CodeError("range")
        for k, v in cf_items:
            cf_lines.append(f"C\tCameraFilters\t{k}\t{v}")

    if not cf_lines:
        if dlssnr_ini is None:
            raise CodeError("empty")
        prefix = "MZ6:" if uses_mz6_nr else "MZ5:"
    else:
        lines.extend(cf_lines)
        prefix = "MZ6:"

    b64 = base64.b64encode("\n".join(lines).encode("utf-8")).decode("ascii")
    payload = f"1|{_escape_field(normalize_game_tag(game))}|{_escape_field(sanitize_note(note))}|{b64}"
    return f"{prefix}{payload};{crc16(payload):04X}"


def extract_code(text: Optional[str]) -> Optional[str]:
    if not text:
        return None
    m = _CODE_IN_TEXT_RE.search(text)
    return m.group(0) if m else None


def decode(code: str) -> DecodedCode:
    if not code:
        raise CodeError("prefix")
    pm = _VERSION_PREFIX_RE.match(code)
    if not pm:
        raise CodeError("prefix")
    ver = int(pm.group(1))
    if ver <= 3:
        raise CodeError("old")
    if ver > 6:
        raise CodeError("version")
    prefix_len = pm.end()
    is_mz4 = ver == 4

    end = code.rfind(";")
    if end < prefix_len or len(code) != end + 5:
        raise CodeError("format")
    crc_hex = code[end + 1:]
    try:
        want_crc = int(crc_hex, 16)
    except ValueError as exc:
        raise CodeError("format") from exc
    payload = code[prefix_len:end]
    if crc16(payload) != want_crc:
        raise CodeError("crc")
    parts = payload.split("|", 3)
    if len(parts) != 4 or parts[0] != "1":
        raise CodeError("version")
    try:
        raw_bytes = base64.b64decode(parts[3], validate=True)
        text = raw_bytes.decode("utf-8", errors="strict")
    except Exception as exc:
        raise CodeError("format") from exc

    decoded = DecodedCode(version=ver, game_tag=_unescape_field(parts[1]), note=_unescape_field(parts[2]))
    seen_globals: set[str] = set()
    seen_layers: set[str] = set()
    seen_cf: set[str] = set()
    layer_nums: set[int] = set()

    if text:
        for line in text.split("\n"):
            if not line:
                continue
            cols = line.split("\t")
            if len(cols) != 4 or any(_has_forbidden_ctrl(c) for c in cols):
                raise CodeError("format")
            tag = cols[0]
            if tag == "C":
                if ver < 6:
                    raise CodeError("version")
                if cols[1].lower() != "camerafilters":
                    raise CodeError("format")
                key, val = cols[2], cols[3]
                kl = key.lower()
                if not _CF_KEY_RE.match(key) or kl in _DISALLOWED_CF_KEYS:
                    raise CodeError("unknown")
                if not _is_safe_cf_value(val):
                    raise CodeError("value")
                if kl in seen_cf:
                    raise CodeError("duplicate")
                seen_cf.add(kl)
                if len(seen_cf) > MAX_CF_ENTRIES:
                    raise CodeError("range")
                if kl in _IGNORED_LOCAL_CF_KEYS:
                    continue
                decoded.cf_entries.append(Entry(layer=0, section="CameraFilters", key=key, value=val, is_camera_filters=True))
                continue

            entry = Entry(value=cols[3])
            if tag == "G":
                entry.layer = 0
                entry.section = cols[1]
                entry.key = cols[2]
                if ver < 6 and entry.key.lower() in _MZ6_ONLY_NR_KEYS:
                    raise CodeError("version")
                gid = f"{entry.section.lower()}\t{entry.key.lower()}"
                if gid in seen_globals:
                    raise CodeError("duplicate")
                seen_globals.add(gid)
                if is_mz4:
                    _migrate_mz4_value(entry)
                _migrate_legacy_entry(entry)
                kind = GLOBAL_FIELDS.get((entry.section.lower(), entry.key.lower()))
                if kind is None:
                    raise CodeError("unknown")
                _validate_value(kind, entry.value)
            elif tag == "L":
                if not cols[1].isdigit():
                    raise CodeError("layer")
                lno = int(cols[1])
                if lno <= 0:
                    raise CodeError("layer")
                entry.layer = lno
                entry.section = f"Layer{lno}"
                entry.key = cols[2]
                if ver < 6 and entry.key.lower() in _MZ6_ONLY_NR_KEYS:
                    raise CodeError("version")
                lid = f"{lno}\t{entry.key.lower()}"
                if lid in seen_layers:
                    raise CodeError("duplicate")
                seen_layers.add(lid)
                if is_mz4:
                    _migrate_mz4_value(entry)
                _migrate_legacy_entry(entry)
                kind = LAYER_FIELDS.get(entry.key.lower())
                if kind is None:
                    raise CodeError("unknown")
                _validate_value(kind, entry.value)
                layer_nums.add(lno)
            else:
                raise CodeError("format")
            decoded.entries.append(entry)

    if ver == 6 and not decoded.entries and not decoded.cf_entries:
        raise CodeError("format")
    _migrate_legacy_optimized_layers(decoded.entries)
    final_seen: set[str] = set()
    for e in decoded.entries:
        fid = f"{e.layer}\t{e.section.lower()}\t{e.key.lower()}"
        if fid in final_seen:
            raise CodeError("duplicate")
        final_seen.add(fid)
    decoded.layer_numbers = sorted(layer_nums)
    return decoded


def content_fingerprint(decoded: DecodedCode) -> str:
    rows: list[str] = []
    for e in decoded.entries:
        k = e.key.strip().lower()
        v = e.value.strip().lower()
        if e.layer > 0:
            rows.append(f"L\t{e.layer}\t{k}\t{v}")
        else:
            rows.append(f"G\t{e.section.strip().lower()}\t{k}\t{v}")
    for e in decoded.cf_entries:
        rows.append(f"C\tcamerafilters\t{e.key.strip().lower()}\t{e.value.strip().lower()}")
    rows.sort()
    return hashlib.sha256("\n".join(rows).encode("utf-8")).hexdigest()


def _entry_val(code: DecodedCode, layer: int, key: str) -> str:
    kl = key.lower()
    for e in code.entries:
        if e.layer == layer and e.key.lower() == kl:
            return e.value
    return ""


def _layer_enabled(code: DecodedCode, layer: int) -> bool:
    v = _entry_val(code, layer, "Enabled").strip().lower()
    return not v or v not in ("0", "false", "no", "off")


def summary(code: DecodedCode, zh: bool = True) -> str:
    if not code.has_dlssnr and code.has_camera_filters:
        txt = f"CameraFilters 滤镜 · {len(code.cf_entries)} 项参数" if zh else f"CameraFilters · {len(code.cf_entries)} settings"
        if code.game_tag:
            txt += (f" · 来自 {code.game_tag}" if zh else f" · from {code.game_tag}")
        return txt
    active: list[int] = []
    if code.layer_numbers:
        if code.layers_enabled:
            active = [lno for lno in code.layer_numbers if _layer_enabled(code, lno)]
        elif _layer_enabled(code, code.first_layer):
            active = [code.first_layer]
    eff_layer = active[0] if active else 0
    model = (_entry_val(code, eff_layer, "Network") if active else code.network) or code.network or ("未指定网络" if zh else "no network")
    parts = [
        f"{'ASI 画面' if zh else 'ASI look'} · {model} · {len(active)} {'个图层' if zh else 'layer(s)'}",
    ]
    if code.game_tag:
        parts.append(f"{'来自 ' if zh else 'from '}{code.game_tag}")
    if code.has_camera_filters:
        parts.append(f"CameraFilters ({len(code.cf_entries)})")
    return " · ".join(parts)


def build_cf_ini_text(decoded: DecodedCode) -> str:
    if not decoded.has_camera_filters:
        return ""
    lines = ["[CameraFilters]"] + [f"{e.key}={e.value}" for e in decoded.cf_entries]
    return "\r\n".join(lines) + "\r\n"


def _preserve_spatial(key: str, layer: int, scopes: set[int]) -> bool:
    return key.lower() == _SPATIAL_COMPRESSION.lower() and layer not in scopes


def apply_dlssnr(ini_bytes: bytes, code: str) -> bytes:
    decoded = decode(code)
    if not decoded.has_dlssnr:
        return ini_bytes
    by_section: dict[str, list[Entry]] = {}
    sec_case: dict[str, str] = {}
    layers: dict[int, list[Entry]] = {}
    spatial_scopes: set[int] = set()
    for e in decoded.entries:
        if e.key.lower() == _SPATIAL_COMPRESSION.lower():
            spatial_scopes.add(e.layer)
        if e.layer == 0:
            sl = e.section.lower()
            sec_case.setdefault(sl, e.section)
            by_section.setdefault(sl, []).append(e)
        else:
            layers.setdefault(e.layer, []).append(e)

    text, enc, pre = _read_doc(ini_bytes)
    nl = _detect_nl(text)
    out: list[str] = []
    layer_locals: dict[int, list[str]] = {}
    section: Optional[str] = None
    in_layer = False
    layer_no = 0
    for raw in _split_lines(text):
        line_no_nl = raw.rstrip("\r\n")
        ending = raw[len(line_no_nl):]
        hm = _HEADER_RE.match(line_no_nl)
        if hm:
            section = hm.group(1).strip()
            ln = _is_layer_section(section)
            if ln is not None:
                in_layer = True
                layer_no = ln
                layer_locals[layer_no] = []
                continue
            in_layer = False
            out.append(line_no_nl + (ending if ending else nl))
            sl = section.lower()
            if sl in by_section:
                for e in by_section.pop(sl):
                    out.append(f"{e.key}={e.value}{nl}")
            continue
        if in_layer:
            am = _ASSIGN_RE.match(line_no_nl)
            if am:
                k = am.group(2).strip()
                if k.lower() not in LAYER_FIELDS or _preserve_spatial(k, layer_no, spatial_scopes):
                    layer_locals[layer_no].append(raw)
            else:
                layer_locals[layer_no].append(raw)
            continue
        if section is not None:
            am = _ASSIGN_RE.match(line_no_nl)
            if am:
                k = am.group(2).strip()
                if (section.lower(), k.lower()) in GLOBAL_FIELDS and not _preserve_spatial(k, 0, spatial_scopes):
                    out.append(f";{line_no_nl}{ending if ending else nl}")
                    continue
        out.append(raw)

    joined = "".join(out)
    if joined and not joined.endswith(("\n", "\r")):
        out.append(nl)
    for sl, entries in by_section.items():
        out.append(f"[{sec_case[sl]}]{nl}")
        for e in entries:
            out.append(f"{e.key}={e.value}{nl}")
    for lno in sorted(set(layer_locals) | set(layers)):
        locals_list = layer_locals.get(lno, [])
        if lno not in layers:
            if not locals_list:
                continue
            out.append(f"; [Layer{lno}] retired; local settings kept (inactive){nl}")
            for raw in locals_list:
                out.append(f"; {raw}" + ("" if raw.endswith(("\n", "\r")) else nl))
            continue
        out.append(f"[Layer{lno}]{nl}")
        for raw in locals_list:
            out.append(raw + ("" if raw.endswith(("\n", "\r")) else nl))
        for e in layers[lno]:
            out.append(f"{e.key}={e.value}{nl}")
    return _encode_doc("".join(out), enc, pre)


def apply_camera_filters(existing_cf_bytes: Optional[bytes], code: str) -> bytes:
    decoded = decode(code)
    if not decoded.has_camera_filters:
        raise CodeError("empty")
    return presets.apply_camera_filters_bytes(existing_cf_bytes, build_cf_ini_text(decoded))


def changed_entries(ini_bytes: bytes, decoded: DecodedCode) -> list[dict]:
    current = _read_nr_style(ini_bytes)
    target_keys: set[str] = set()
    spatial_scopes: set[int] = set()
    changes: list[dict] = []
    for e in decoded.entries:
        if e.key.lower() == _SPATIAL_COMPRESSION.lower():
            spatial_scopes.add(e.layer)
        eid = (f"G:{e.section.upper()}:{e.key.lower()}" if e.layer == 0 else f"L{e.layer}:{e.key.lower()}")
        target_keys.add(eid)
        old = current.get(eid)
        if old is None:
            changes.append({"scope": "global" if e.layer == 0 else f"Layer{e.layer}", "section": e.section, "key": e.key, "old": "", "new": e.value, "reset": False})
        elif old.strip() != e.value.strip():
            changes.append({"scope": "global" if e.layer == 0 else f"Layer{e.layer}", "section": e.section, "key": e.key, "old": old, "new": e.value, "reset": False})
    for k, old in current.items():
        if k in target_keys:
            continue
        if k.startswith("G:"):
            parts = k.split(":", 2)
            if len(parts) == 3 and not _preserve_spatial(parts[2], 0, spatial_scopes):
                changes.append({"scope": "global", "section": parts[1], "key": parts[2], "old": old, "new": "(default)", "reset": True})
        elif k.startswith("L") and ":" in k:
            head, key = k.split(":", 1)
            if head[1:].isdigit() and not _preserve_spatial(key, int(head[1:]), spatial_scopes):
                changes.append({"scope": head, "section": "Layer", "key": key, "old": old, "new": "(default)", "reset": True})
    return changes


def changed_cf_entries(existing_cf_bytes: Optional[bytes], decoded: DecodedCode) -> list[dict]:
    if not decoded.has_camera_filters:
        return []
    cur: dict[str, str] = {}
    if existing_cf_bytes:
        try:
            for k, v in _read_cf_style(existing_cf_bytes):
                cur[k.lower()] = v
        except CodeError:
            pass
    changes: list[dict] = []
    for e in decoded.cf_entries:
        old = cur.get(e.key.lower())
        if old is None or old.strip() != e.value.strip():
            changes.append({"scope": "CameraFilters", "section": "CameraFilters", "key": e.key, "old": old or "", "new": e.value, "reset": False})
    return changes


def _unique_backup_path(path: Path, stamp: str) -> Path:
    bak = path.with_name(f"{path.name}.bak-{stamp}")
    idx = 2
    while bak.exists():
        bak = path.with_name(f"{path.name}.bak-{stamp}-{idx}")
        idx += 1
    return bak


def apply_share_code_to_game(game_dir: Path, code: str) -> dict:
    decoded = decode(code)
    game = Path(game_dir)
    if not game.is_dir():
        raise FileNotFoundError(f"Game folder not found: {game}")

    # Phase 1: validate targets and compute all updated payloads in memory before touching disk.
    nr_path: Optional[Path] = None
    nr_orig: Optional[bytes] = None
    nr_new: Optional[bytes] = None
    if decoded.has_dlssnr:
        nr_path = game / "dlssnr-amd.ini"
        if nr_path.is_symlink():
            raise OSError(f"Refusing to write symlink: {nr_path}")
        if not nr_path.is_file():
            raise FileNotFoundError("dlssnr-amd.ini not found in game folder; install Mochizuki NR first.")
        nr_orig = nr_path.read_bytes()
        nr_new = apply_dlssnr(nr_orig, code)

    cf_path: Optional[Path] = None
    cf_orig: Optional[bytes] = None
    cf_new: Optional[bytes] = None
    if decoded.has_camera_filters:
        cf_path = game / "CameraFilters.ini"
        if cf_path.is_symlink():
            raise OSError(f"Refusing to write symlink: {cf_path}")
        cf_orig = cf_path.read_bytes() if cf_path.is_file() else None
        cf_new = apply_camera_filters(cf_orig, code)

    def _write_temp(prefix: str, data: bytes) -> Path:
        fd, tmp_name = tempfile.mkstemp(dir=str(game), prefix=prefix, suffix=".tmp")
        try:
            with os.fdopen(fd, "wb") as f:
                f.write(data)
            return Path(tmp_name)
        except BaseException:
            try:
                os.unlink(tmp_name)
            except OSError:
                pass
            raise

    stamp = time.strftime("%Y%m%d-%H%M%S")
    tmp_nr_bak: Optional[Path] = None
    tmp_cf_bak: Optional[Path] = None
    tmp_nr: Optional[Path] = None
    tmp_cf: Optional[Path] = None
    rb_tmp: Optional[Path] = None
    nr_bak_path: Optional[Path] = None
    cf_bak_path: Optional[Path] = None
    nr_committed = False
    result: dict = {"kind": decoded.community_kind, "backups": {}, "updated": []}

    try:
        # Phase 2: write backups and stage all target temp files before replacing either target.
        if nr_path is not None and nr_orig is not None and nr_new is not None:
            nr_bak_path = _unique_backup_path(nr_path, stamp)
            tmp_nr_bak = _write_temp(".dlssnr-bak-", nr_orig)
            tmp_nr = _write_temp(".dlssnr-stage-", nr_new)
        if cf_path is not None and cf_new is not None:
            if cf_orig is not None:
                cf_bak_path = _unique_backup_path(cf_path, stamp)
                tmp_cf_bak = _write_temp(".cf-bak-", cf_orig)
            tmp_cf = _write_temp(".cf-stage-", cf_new)

        if tmp_nr_bak is not None and nr_bak_path is not None:
            os.replace(tmp_nr_bak, nr_bak_path)
            tmp_nr_bak = None
        if tmp_cf_bak is not None and cf_bak_path is not None:
            os.replace(tmp_cf_bak, cf_bak_path)
            tmp_cf_bak = None

        # Phase 3: commit NR, then CF; roll back NR if CF replacement fails.
        if tmp_nr is not None and nr_path is not None:
            os.replace(tmp_nr, nr_path)
            tmp_nr = None
            nr_committed = True
            result["updated"].append("dlssnr-amd.ini")
            if nr_bak_path is not None:
                result["backups"]["dlssnr-amd.ini"] = nr_bak_path.name
        if tmp_cf is not None and cf_path is not None:
            try:
                os.replace(tmp_cf, cf_path)
                tmp_cf = None
            except Exception as cf_exc:
                if nr_committed and nr_path is not None and nr_orig is not None:
                    try:
                        rb_tmp = _write_temp(".dlssnr-rollback-", nr_orig)
                        os.replace(rb_tmp, nr_path)
                        rb_tmp = None
                    except Exception as rb_exc:
                        bak_hint = nr_bak_path.name if nr_bak_path is not None else "none"
                        raise OSError(
                            f"CameraFilters.ini update failed and dlssnr-amd.ini rollback failed (backup: {bak_hint})"
                        ) from rb_exc
                raise cf_exc
            result["updated"].append("CameraFilters.ini")
            if cf_bak_path is not None:
                result["backups"]["CameraFilters.ini"] = cf_bak_path.name
    finally:
        for leftover in (tmp_nr_bak, tmp_cf_bak, tmp_nr, tmp_cf, rb_tmp):
            if leftover is not None:
                try:
                    leftover.unlink()
                except OSError:
                    pass

    result["hasCameraFiltersPlugin"] = (game / "OptiScaler" / "plugins" / "CameraFilters.asi").is_file()
    return result
