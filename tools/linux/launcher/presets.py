"""Built-in dlssnr-amd.ini presets (by Al菲比) for the Linux launcher.

Mirrors the Windows launcher's BuiltInAsiPresets.cs + MochizukiShareCode.Apply merge
semantics: preserves user hotkeys, language, non-style sections and comments, resets
conflicting style globals, writes [Layer1]/[Layer2] with Optimized-Ultra networks,
retires stale higher layers, and creates an atomic backup before replacing the INI.
"""
from __future__ import annotations

import datetime
from decimal import Decimal, InvalidOperation
import json
import os
import re
import secrets
import tempfile
from pathlib import Path
from typing import Optional

_HEADER_RE = re.compile(r"^\s*\[([^\]]+)\]\s*(?:[;#].*)?$")
_ASSIGN_RE = re.compile(r"^(\s*)([^=;#]+?)(\s*=\s*)([^;#]*)(.*)$")
_SPATIAL_COMPRESSION = "nrspatialcompression"

_RENODX_KEYS = {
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
}

_WILSJO_KEYS = {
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
}

_DYNAMIC_PASS_KEYS = {
    "Pass%d%s" % (p, field)
    for p in range(2, 31)
    for field in ("Preset", "Style", "Intensity", "LocalStructure", "LocalTone", "SkinStructure", "AutoMask")
    if not (field == "Preset" and p > 3)
}

_GLOBAL_FIELDS = {
    ("network", "model"),
    ("network", "motion without depth"),
    ("network", "resize history"),
    ("network", "history precision"),
    ("network", "style grade"),
    ("network", "style grade acceleration"),
    ("network", "optimizedlayers"),
    ("cc_silver_aardwold_optimized", "layers"),
    ("cc_small_fp8_optimized", "layers"),
    ("renodx", "enabled"),
    ("hudfix", "mode"),
    ("nrcontrol", "layers"),
}
for _k in ("Enabled", "Exposure", "ExposureBias", "Curve", "Contrast", "Saturation", "Inverse"):
    _GLOBAL_FIELDS.add(("preprocess", _k.casefold()))
for _k in _RENODX_KEYS:
    _GLOBAL_FIELDS.add(("renodx", _k.casefold()))
for _k in _WILSJO_KEYS | _DYNAMIC_PASS_KEYS:
    _GLOBAL_FIELDS.add(("wilsjo2", _k.casefold()))

_LAYER_FIELDS = {
    k.casefold()
    for k in ({"Enabled", "Processing", "Placement", "Network"} | _RENODX_KEYS | _WILSJO_KEYS | _DYNAMIC_PASS_KEYS)
}

CATEGORIES = (
    {"id": 'all', "labelZh": '全部', "labelEn": 'All'},
    {"id": 'universal', "labelZh": '通用', "labelEn": 'General'},
    {"id": 'wuwa', "labelZh": '鸣潮', "labelEn": 'Wuthering Waves'},
    {"id": 'nte', "labelZh": '异环', "labelEn": 'NTE'},
    {"id": 'cp2077', "labelZh": '赛博朋克 2077', "labelEn": 'Cyberpunk 2077'},
    {"id": 'fh6', "labelZh": '地平线 6', "labelEn": 'Forza Horizon 6'},
    {"id": 'wwm', "labelZh": '燕云十六声', "labelEn": 'Where Winds Meet'},
    {"id": 'fallendoll', "labelZh": '堕落玩偶', "labelEn": 'Fallen Doll'},
    {"id": 'witcher3', "labelZh": '巫师 3', "labelEn": 'The Witcher 3'},
    {"id": 'pbz', "labelZh": '影之刃零', "labelEn": 'Phantom Blade Zero'},
    {"id": 'silver-palace', "labelZh": '白银之城', "labelEn": 'Silver Palace'},
    {"id": 'stellar-blade', "labelZh": '剑星', "labelEn": 'Stellar Blade'},
    {"id": 'crimson-desert', "labelZh": '红色沙漠', "labelEn": 'Crimson Desert'},
)

_APPID_TO_CATEGORY = {
    "3513350": "wuwa",
    "4508340": "nte",
    "1091500": "cp2077",
    "2483190": "fh6",
    "3564740": "wwm",
    "3804320": "wwm",
    "1685960": "fallendoll",
    "1810920": "fallendoll",
    "292030": "witcher3",
    "4115450": "pbz",
    "3489700": "stellar-blade",
    "3321460": "crimson-desert",
}

# Game-exclusive EXE names (CN + Global). Generic UE names like client-win64-shipping.exe are excluded.
_EXE_TO_CATEGORY = {
    "ht-win64-shipping.exe": "nte",
    "cyberpunk2077.exe": "cp2077",
    "forzahorizon6.exe": "fh6",
    "forzahorizon6_loader.exe": "fh6",
    "wwm.exe": "wwm",
    "yysls.exe": "wwm",
    "fallendoll-win64-shipping.exe": "fallendoll",
    "fallendoll.exe": "fallendoll",
    "fallendolllauncher.exe": "fallendoll",
    "witcher3.exe": "witcher3",
    "pbz.exe": "pbz",
    "pbz-win64-shipping.exe": "pbz",
    "silverpalaceclient-win64-shipping.exe": "silver-palace",
    "sb-win64-shipping.exe": "stellar-blade",
    "crimsondesert.exe": "crimson-desert",
}

_PATH_AND_TITLE_TOKENS = (
    ("wuthering waves", "wuwa"),
    ("wutheringwaves", "wuwa"),
    ("鸣潮", "wuwa"),
    ("鳴潮", "wuwa"),
    ("silver palace", "silver-palace"),
    ("silverpalace", "silver-palace"),
    ("白银之城", "silver-palace"),
    ("白銀之城", "silver-palace"),
    ("neverness to everness", "nte"),
    ("nevernesstoeverness", "nte"),
    ("neverness-to-everness", "nte"),
    ("异环", "nte"),
    ("異環", "nte"),
    ("/ht/binaries/win64", "nte"),
    ("cyberpunk 2077", "cp2077"),
    ("cyberpunk2077", "cp2077"),
    ("赛博朋克", "cp2077"),
    ("電馭叛客", "cp2077"),
    ("forza horizon 6", "fh6"),
    ("forzahorizon6", "fh6"),
    ("地平线6", "fh6"),
    ("地平线 6", "fh6"),
    ("where winds meet", "wwm"),
    ("wherewindsmeet", "wwm"),
    ("燕云十六声", "wwm"),
    ("燕雲十六聲", "wwm"),
    ("yysls", "wwm"),
    ("fallen doll", "fallendoll"),
    ("fallendoll", "fallendoll"),
    ("operation lovecraft", "fallendoll"),
    ("堕落玩偶", "fallendoll"),
    ("墮落玩偶", "fallendoll"),
    ("the witcher 3", "witcher3"),
    ("witcher 3", "witcher3"),
    ("witcher3", "witcher3"),
    ("巫师3", "witcher3"),
    ("巫师 3", "witcher3"),
    ("巫師3", "witcher3"),
    ("巫師 3", "witcher3"),
    ("phantom blade zero", "pbz"),
    ("phantombladezero", "pbz"),
    ("影之刃零", "pbz"),
    ("stellar blade", "stellar-blade"),
    ("stellarblade", "stellar-blade"),
    ("剑星", "stellar-blade"),
    ("劍星", "stellar-blade"),
    ("crimson desert", "crimson-desert"),
    ("crimsondesert", "crimson-desert"),
    ("红色沙漠", "crimson-desert"),
    ("紅色沙漠", "crimson-desert"),
)

PRESETS = (
    {
        "id": 'al-feibi-general-new',
        "category": 'universal',
        "author": "Al菲比",
        "badgeZh": '通用',
        "badgeEn": 'General',
        "modelTagZh": 'Small',
        "modelTagEn": 'Small',
        "titleZh": '通用 · 单双层参数（新模型）',
        "titleEn": 'General · Dual-Layer (New Model)',
        "subtitleZh": '多游戏通用双层预设（双层 wilsjo2，新模型 Optimized-Ultra）',
        "subtitleEn": 'General-purpose dual-layer preset (dual wilsjo2, Small Optimized-Ultra)',
        "summaryZh": 'ASI 画面 · CC_SMALL_FP8_OPTIMIZED · 2 个图层 · 双层 wilsjo2',
        "summaryEn": 'ASI look · CC_SMALL_FP8_OPTIMIZED · 2 layers · dual wilsjo2',
        "gameNoticeZh": '',
        "gameNoticeEn": '',
        "tipsZh": '调参建议（画面表现不理想时按需微调）：\n1. 人物阴影过黑：优先调低第 2 层（电影风格）的皮肤细节，仍偏黑再调第 1 层皮肤细节；若无效（部分游戏人物阴影归在环境细节中），改调低环境细节。\n2. 人物肤色过红：优先调低第 1 层（标准风格）的皮肤颜色，仍偏红再调第 2 层皮肤颜色；若无效则改调低环境颜色。\n3. 画面强度不够 / 过强：优先调整第 1 层 Pass 次数，再调整第 2 层 Pass 次数。\n4. 人物边缘白边（电影风格 + Fast 叠层特性）：适当降低第 2 层细节强度（会略微降低整体 NR 强度），仍明显再降低第 1 层细节强度。\n5. 分辨率与帧数：为兼顾 4K 与中端配置，第 2 层默认 75% 分辨率（帧数接近单层 100%，效果优于单层）；配置充足可将两层分辨率均调至 100%。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。',
        "tipsEn": 'Tuning guide (adjust if the image looks off in a specific game):\n1. Shadows on characters too dark: Lower Layer 2 (Cinematic) SkinDetail first, then Layer 1 SkinDetail; if ineffective, lower EnvironmentDetail (some games classify character shadows under environment).\n2. Skin tone too red: Lower Layer 1 (Standard) SkinColour first, then Layer 2 SkinColour; if ineffective, lower EnvironmentColour.\n3. Effect too weak or too strong: Adjust Layer 1 Passes first, then Layer 2 Passes.\n4. White edges around characters (Cinematic + Fast stacking): Lower Layer 2 detail strength slightly (reduces overall NR strength a little), then Layer 1 if still visible.\n5. Resolution & FPS: Layer 2 defaults to 75% scale for balanced 4K / mid-range performance (FPS near single-layer 100%, better visuals); raise both layers to 100% if you have GPU headroom.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.',
        "requiredModels": ['CC_SMALL_FP8_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SMALL_FP8_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 1\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = wilsjo2\n'
            'Placement = present\n'
            'WorkingScale = 0.85\n'
            'LocalTone = 0.30\n'
            'PassesMode = fast\n'
            'FastMethod = 1\n'
            'FastExtrapolationHaloLimit = true\n'
            'FastExtrapolationPasses = 2.55\n'
            'AutoMask = 0\n'
            'SkinProtection = 1\n'
            'SkinDetail = 0.69\n'
            'SkinColour = 0.50\n'
            'LocalStructure = 1.05\n'
            'Intensity = 0.78\n'
            'ReplaceDetailStrength = 1.50\n'
            'AutoExposureTrim = 5.00\n'
            'AutoExposureHighlightProtection = 0\n'
            'EnvironmentDetail = 0.80\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'Style = 0\n'
            'SpatialCompression = 1\n'
            'SpatialWorkX = 85.1\n'
            'SpatialWorkY = 85.1\n'
            'Transfer = 1\n'
            'FastExtrapolationFine = 0\n'
            'ColourStrength = 0.95\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = wilsjo2\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'Placement = before\n'
            'WorkingScale = 0.75\n'
            'Style = 2\n'
            'Intensity = 0.91\n'
            'LocalStructure = 1.00\n'
            'LocalTone = 0.30\n'
            'AutoMask = 0\n'
            'SkinProtection = 1\n'
            'PassesMode = fast\n'
            'FastMethod = 1\n'
            'FastExtrapolationPasses = 3.26\n'
            'SkinDetail = 0.80\n'
            'SkinColour = 0.60\n'
        ),
    },
    {
        "id": 'al-feibi-general-old',
        "category": 'universal',
        "author": "Al菲比",
        "badgeZh": '通用',
        "badgeEn": 'General',
        "modelTagZh": 'Silver',
        "modelTagEn": 'Silver',
        "titleZh": '通用 · 单双层参数（旧模型）',
        "titleEn": 'General · Dual-Layer (Legacy Model)',
        "subtitleZh": '多游戏通用双层预设（双层 wilsjo2，旧模型 Optimized-Ultra）',
        "subtitleEn": 'General-purpose dual-layer preset (dual wilsjo2, Silver Optimized-Ultra)',
        "summaryZh": 'ASI 画面 · CC_SILVER_AARDWOLD_OPTIMIZED · 2 个图层 · 双层 wilsjo2',
        "summaryEn": 'ASI look · CC_SILVER_AARDWOLD_OPTIMIZED · 2 layers · dual wilsjo2',
        "gameNoticeZh": '',
        "gameNoticeEn": '',
        "tipsZh": '调参建议（画面表现不理想时按需微调）：\n1. 人物阴影过黑：优先调低第 2 层（电影风格）的皮肤细节，仍偏黑再调第 1 层皮肤细节；若无效（部分游戏人物阴影归在环境细节中），改调低环境细节。\n2. 人物肤色过红：优先调低第 1 层（标准风格）的皮肤颜色，仍偏红再调第 2 层皮肤颜色；若无效则改调低环境颜色。\n3. 画面强度不够 / 过强：优先调整第 1 层 Pass 次数，再调整第 2 层 Pass 次数。\n4. 人物边缘白边（电影风格 + Fast 叠层特性）：适当降低第 2 层细节强度（会略微降低整体 NR 强度），仍明显再降低第 1 层细节强度。\n5. 分辨率与帧数：为兼顾 4K 与中端配置，第 2 层默认 75% 分辨率（帧数接近单层 100%，效果优于单层）；配置充足可将两层分辨率均调至 100%。\n\n模型与显卡说明：预设使用 CC_SILVER_AARDWOLD_OPTIMIZED（Ultra Performance）；RX 9000 与 RX 7000 均原生支持 Ultra Performance（INT4）。',
        "tipsEn": 'Tuning guide (adjust if the image looks off in a specific game):\n1. Shadows on characters too dark: Lower Layer 2 (Cinematic) SkinDetail first, then Layer 1 SkinDetail; if ineffective, lower EnvironmentDetail (some games classify character shadows under environment).\n2. Skin tone too red: Lower Layer 1 (Standard) SkinColour first, then Layer 2 SkinColour; if ineffective, lower EnvironmentColour.\n3. Effect too weak or too strong: Adjust Layer 1 Passes first, then Layer 2 Passes.\n4. White edges around characters (Cinematic + Fast stacking): Lower Layer 2 detail strength slightly (reduces overall NR strength a little), then Layer 1 if still visible.\n5. Resolution & FPS: Layer 2 defaults to 75% scale for balanced 4K / mid-range performance (FPS near single-layer 100%, better visuals); raise both layers to 100% if you have GPU headroom.\n\nModel & GPU note: Uses CC_SILVER_AARDWOLD_OPTIMIZED (Ultra Performance). Both RX 9000 and RX 7000 natively support Ultra Performance (INT4).',
        "requiredModels": ['CC_SILVER_AARDWOLD_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SILVER_AARDWOLD_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 1\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = wilsjo2\n'
            'Placement = present\n'
            'WorkingScale = 1.00\n'
            'LocalTone = 0.25\n'
            'PassesMode = fast\n'
            'FastMethod = 1\n'
            'FastExtrapolationHaloLimit = true\n'
            'FastExtrapolationPasses = 3.23\n'
            'AutoMask = 0\n'
            'SkinProtection = 1\n'
            'SkinDetail = 0.55\n'
            'SkinColour = 0.30\n'
            'LocalStructure = 1.10\n'
            'Intensity = 0.88\n'
            'ReplaceDetailStrength = 1.50\n'
            'AutoExposureTrim = 5.00\n'
            'AutoExposureHighlightProtection = 0\n'
            'EnvironmentDetail = 0.80\n'
            'Network = CC_SILVER_AARDWOLD_OPTIMIZED\n'
            'Style = 0\n'
            'SpatialCompression = 1\n'
            'SpatialWorkX = 85.1\n'
            'SpatialWorkY = 85.1\n'
            'Transfer = 1\n'
            'FastExtrapolationFine = 0\n'
            'ColourStrength = 0.95\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = wilsjo2\n'
            'Network = CC_SILVER_AARDWOLD_OPTIMIZED\n'
            'Placement = before\n'
            'WorkingScale = 0.75\n'
            'Style = 2\n'
            'Intensity = 0.91\n'
            'LocalStructure = 1.00\n'
            'LocalTone = 0.14\n'
            'AutoMask = 0\n'
            'SkinProtection = 1\n'
            'PassesMode = fast\n'
            'FastMethod = 1\n'
            'FastExtrapolationPasses = 3.26\n'
            'SkinDetail = 0.69\n'
            'SkinColour = 0.60\n'
            'EnvironmentDetail = 0.95\n'
        ),
    },
    {
        "id": 'al-feibi-wuwa-hyperreal',
        "category": 'wuwa',
        "author": "Al菲比",
        "badgeZh": '日常',
        "badgeEn": 'Daily',
        "modelTagZh": 'Small',
        "modelTagEn": 'Small',
        "titleZh": '鸣潮 · 单双层超写实质感增强',
        "titleEn": 'Wuthering Waves · Dual-Layer Hyper-Real',
        "subtitleZh": '《鸣潮》日常双层超写实质感预设（wilsjo2 Present + RenoDX Before，新模型 Optimized-Ultra）',
        "subtitleEn": 'Daily dual-layer hyper-real preset for Wuthering Waves (wilsjo2 Present + RenoDX Before, Small Optimized-Ultra)',
        "summaryZh": 'ASI 画面 · CC_SMALL_FP8_OPTIMIZED · 2 个图层 · wilsjo2 (Present) + RenoDX (Before)',
        "summaryEn": 'ASI look · CC_SMALL_FP8_OPTIMIZED · 2 layers · wilsjo2 (Present) + RenoDX (Before)',
        "gameNoticeZh": '本预设为《鸣潮》特调，如果不是《鸣潮》，推荐尝试通用预设或其他预设。',
        "gameNoticeEn": 'This preset is tuned specifically for Wuthering Waves. If this is not Wuthering Waves, try a general preset or another preset instead.',
        "tipsZh": '游戏内滤镜推荐（全局滤镜 → 默认，调色盘 (0, 0)）：\n色温 -643K｜锐化 18｜亮度 -16｜对比度 20｜饱和度 -15｜灰阶 -20｜阴影 20｜泛光 0｜晕影 0｜颗粒 0。\n\n帧数优化建议：如果帧数不够，可适当降低第 1 层 NR 分辨率（0.69–1.0 内对画面影响较小）。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。',
        "tipsEn": 'Recommended in-game filter (Global Filter -> Default, Palette (0, 0)):\nColor Temp -643K | Sharpening 18 | Brightness -16 | Contrast 20 | Saturation -15 | Grayscale -20 | Shadows 20 | Bloom 0 | Vignette 0 | Grain 0.\n\nFPS tip: If FPS is too low, reduce Layer 1 NR resolution scale (0.69-1.0 has minimal visual impact).\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.',
        "requiredModels": ['CC_SMALL_FP8_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SMALL_FP8_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 1\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = wilsjo2\n'
            'Placement = present\n'
            'WorkingScale = 1.00\n'
            'LocalTone = 0.45\n'
            'PassesMode = fast\n'
            'FastMethod = 1\n'
            'FastExtrapolationHaloLimit = true\n'
            'FastExtrapolationPasses = 2.55\n'
            'AutoMask = 0\n'
            'SkinProtection = 1\n'
            'SkinDetail = 0.69\n'
            'SkinColour = 0.30\n'
            'LocalStructure = 1.05\n'
            'Intensity = 0.78\n'
            'ReplaceDetailStrength = 1.50\n'
            'AutoExposureTrim = 5.00\n'
            'AutoExposureHighlightProtection = 0\n'
            'EnvironmentDetail = 0.78\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'Style = 0\n'
            'ColourLimit = false\n'
            'Passes = 2\n'
            'SpatialCompression = 1\n'
            'SpatialCenterX = 80.0\n'
            'SpatialCenterY = 80.0\n'
            'SpatialWorkX = 85.0\n'
            'SpatialWorkY = 85.0\n'
            'PreHistory = 1\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = before\n'
            'NRStyle = 2\n'
            'NRResolutionScale = 0.75\n'
            'NRLocalTone = 0.25\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationHaloLimit = 1\n'
            'NRIntensity = 0.88\n'
            'NRLocalStructure = 0.91\n'
            'NRLookMode = 1\n'
            'NRLookStrength = 1.30\n'
            'NRFastExtrapolationPasses = 2.60\n'
            'NRLookBrighten = 1.35\n'
            'NRLookDarken = 0.55\n'
            'NRLookColour = 0.91\n'
            'NRLookShadows = 0.88\n'
            'NRLookMidtones = 1.25\n'
            'NRLookTone = 0.75\n'
            'NRLookDetail = 0.88\n'
            'NRLookHaloBrightSide = 0.30\n'
            'NRLookHalo = 0.10\n'
            'NRLookHighlights = 0.88\n'
            'NRAutoMask = 0\n'
            'NRFastExtrapolationFine = 0.00\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRFastInterleavedPasses = 2\n'
            'NRDetailStability = 1\n'
        ),
    },
    {
        "id": 'al-feibi-wuwa-photo',
        "category": 'wuwa',
        "author": "Al菲比",
        "badgeZh": '拍照专用',
        "badgeEn": 'Photo',
        "modelTagZh": 'Small',
        "modelTagEn": 'Small',
        "titleZh": '鸣潮 · 单双层超写实（拍照用）',
        "titleEn": 'Wuthering Waves · Hyper-Real (Photo Mode)',
        "subtitleZh": '《鸣潮》极致静态拍照特调（双层 RenoDX，Style Grade=0，不建议日常游玩）',
        "subtitleEn": 'Extreme static photo-mode preset for Wuthering Waves (dual RenoDX, Style Grade=0; not for daily play)',
        "summaryZh": 'ASI 画面 · CC_SMALL_FP8_OPTIMIZED · 2 个图层 · 双层 RenoDX（拍照特调）',
        "summaryEn": 'ASI look · CC_SMALL_FP8_OPTIMIZED · 2 layers · dual RenoDX (photo mode)',
        "gameNoticeZh": '本预设为《鸣潮》静态拍照特调：仅建议搭配阴天/雨天拍照使用，不建议日常游玩（画面很闪眼睛）；非《鸣潮》请尝试其他预设。',
        "gameNoticeEn": 'Photo-mode preset for Wuthering Waves: meant for static cloudy/rainy screenshots only—not recommended for daily gameplay (heavy flicker). For other games, choose another preset.',
        "tipsZh": '适用场景：为特定场景下的极致静态画面调制，建议搭配阴天/雨天拍照使用；日常跑图请切换回「鸣潮 · 单双层超写实质感增强」。\n\n游戏内滤镜推荐（全局滤镜 → 默认，调色盘 (0, 0)）：\n色温 -643K｜锐化 18｜亮度 -16｜对比度 20｜饱和度 -15｜灰阶 -20｜阴影 20｜泛光 0｜晕影 0｜颗粒 0。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。',
        "tipsEn": 'Usage: Tuned for extreme static screenshots in cloudy/rainy scenes; switch back to the Daily Wuthering Waves preset for normal gameplay.\n\nRecommended in-game filter (Global Filter -> Default, Palette (0, 0)):\nColor Temp -643K | Sharpening 18 | Brightness -16 | Contrast 20 | Saturation -15 | Grayscale -20 | Shadows 20 | Bloom 0 | Vignette 0 | Grain 0.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.',
        "requiredModels": ['CC_SMALL_FP8_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SMALL_FP8_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 0\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = present\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRResolutionScale = 0.75\n'
            'NRFastExtrapolationHaloLimit = 1\n'
            'NRLocalTone = 0.50\n'
            'NRLookMode = 1\n'
            'NRLookColour = 0.00\n'
            'NRIntensity = 0.78\n'
            'NRLookDarken = 0.45\n'
            'NRLookStrength = 1.50\n'
            'NRFastExtrapolationPasses = 5.22\n'
            'NRFastExtrapolationFine = 0.00\n'
            'NRLookBrighten = 0.90\n'
            'NRLookShadows = 0.89\n'
            'NRLookMidtones = 1.30\n'
            'NRLookTone = 0.70\n'
            'NRLookHighlights = 0.30\n'
            'NRLookHaloBrightSide = 0.20\n'
            'NRLookHue = 0.00\n'
            'NRStyle = 0\n'
            'NRLookDetail = 1.00\n'
            'NRLookHalo = 0.10\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = before\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRLookMode = 1\n'
            'NRResolutionScale = 0.75\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRStyle = 2\n'
            'NRLocalTone = 0.35\n'
            'NRIntensity = 0.91\n'
            'NRLookHighlights = 0.31\n'
            'NRFastExtrapolationPasses = 4.04\n'
            'NRFastExtrapolationFine = 0.00\n'
            'NRLocalStructure = 1.00\n'
            'NRLookStrength = 1.35\n'
            'NRLookBrighten = 0.79\n'
            'NRLookDarken = 0.40\n'
            'NRLookColour = 0.00\n'
            'NRLookShadows = 1.30\n'
            'NRLookMidtones = 1.50\n'
            'NRLookTone = 1.19\n'
            'NRLookDetail = 0.90\n'
            'NRLookHaloBrightSide = 0.50\n'
            'NRLookHalo = 0.05\n'
            'NRLookHue = 1.00\n'
            'NRFastExtrapolationHaloLimit = 0\n'
        ),
    },
    {
        "id": 'al-feibi-nte-hyperreal',
        "category": 'nte',
        "author": "Al菲比",
        "badgeZh": '日常 1',
        "badgeEn": 'Daily 1',
        "modelTagZh": 'Small',
        "modelTagEn": 'Small',
        "titleZh": '异环 · 单双层超写实质感增强',
        "titleEn": 'NTE · Dual-Layer Hyper-Real',
        "subtitleZh": '《异环》特调双层超写实质感预设（wilsjo2 Present + RenoDX Before，新模型 Optimized-Ultra）',
        "subtitleEn": 'Tuned dual-layer hyper-real preset for Neverness to Everness (wilsjo2 Present + RenoDX Before, Small Optimized-Ultra)',
        "summaryZh": 'ASI 画面 · CC_SMALL_FP8_OPTIMIZED · 2 个图层 · wilsjo2 (Present) + RenoDX (Before)',
        "summaryEn": 'ASI look · CC_SMALL_FP8_OPTIMIZED · 2 layers · wilsjo2 (Present) + RenoDX (Before)',
        "gameNoticeZh": '本预设为《异环》特调，如果不是《异环》，推荐尝试通用预设或其他预设。',
        "gameNoticeEn": 'This preset is tuned specifically for Neverness to Everness (NTE). If this is not NTE, try a general preset or another preset instead.',
        "tipsZh": '帧数优化建议：如果帧数不够，可适当降低第 1、2 层 NR 分辨率（0.69–1.0 内对画面影响较小）。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。',
        "tipsEn": 'FPS tip: If FPS is too low, reduce Layer 1 and Layer 2 NR resolution scale (0.69-1.0 has minimal visual impact).\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.',
        "requiredModels": ['CC_SMALL_FP8_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SMALL_FP8_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 1\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = wilsjo2\n'
            'Placement = present\n'
            'WorkingScale = 0.85\n'
            'LocalTone = 0.30\n'
            'PassesMode = fast\n'
            'FastMethod = 1\n'
            'FastExtrapolationHaloLimit = true\n'
            'FastExtrapolationPasses = 2.55\n'
            'AutoMask = 0\n'
            'SkinProtection = 1\n'
            'SkinDetail = 0.69\n'
            'SkinColour = 0.25\n'
            'LocalStructure = 1.05\n'
            'Intensity = 0.78\n'
            'ReplaceDetailStrength = 1.50\n'
            'AutoExposureTrim = 5.00\n'
            'AutoExposureHighlightProtection = 0\n'
            'EnvironmentDetail = 0.80\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'Style = 0\n'
            'SpatialCompression = 1\n'
            'SpatialWorkX = 85.1\n'
            'SpatialWorkY = 85.1\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = before\n'
            'NRStyle = 2\n'
            'NRResolutionScale = 1.00\n'
            'NRLocalTone = 0.20\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationHaloLimit = 1\n'
            'NRIntensity = 0.88\n'
            'NRLocalStructure = 0.91\n'
            'NRLookMode = 1\n'
            'NRLookStrength = 1.45\n'
            'NRFastExtrapolationPasses = 2.53\n'
            'NRLookBrighten = 1.35\n'
            'NRLookDarken = 0.65\n'
            'NRLookColour = 0.91\n'
            'NRLookShadows = 0.88\n'
            'NRLookMidtones = 1.25\n'
            'NRLookTone = 0.75\n'
            'NRLookDetail = 0.88\n'
            'NRLookHaloBrightSide = 0.30\n'
            'NRLookHalo = 0.10\n'
            'NRLookHighlights = 0.88\n'
            'NRAutoMask = 0\n'
            'NRFastExtrapolationFine = 0.00\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRFastInterleavedPasses = 2\n'
        ),
    },
    {
        "id": 'al-feibi-nte-hyperreal-2',
        "category": 'nte',
        "author": "Al菲比",
        "badgeZh": '日常 2',
        "badgeEn": 'Daily 2',
        "modelTagZh": 'Small',
        "modelTagEn": 'Small',
        "titleZh": '异环 · 单双层超写实质感增强 2',
        "titleEn": 'NTE · Dual-Layer Hyper-Real 2',
        "subtitleZh": '《异环》第二版双层超写实预设（双层 RenoDX，新模型 Optimized-Ultra）',
        "subtitleEn": 'Alternative dual-layer hyper-real preset for Neverness to Everness (dual RenoDX, Small Optimized-Ultra)',
        "summaryZh": 'ASI 画面 · CC_SMALL_FP8_OPTIMIZED · 2 个图层 · 双层 RenoDX',
        "summaryEn": 'ASI look · CC_SMALL_FP8_OPTIMIZED · 2 layers · dual RenoDX',
        "gameNoticeZh": '本预设为《异环》特调，如果不是《异环》，推荐尝试通用预设或其他预设。',
        "gameNoticeEn": 'This preset is tuned specifically for Neverness to Everness (NTE). If this is not NTE, try a general preset or another preset instead.',
        "tipsZh": '说明：《异环》双层超写实第 2 套方案（双层 RenoDX 管线），可与第 1 套对比实机观感按喜好选用。\n帧数不足时可适当下调第 1 层 NR 分辨率（0.69–1.0）。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。',
        "tipsEn": 'Notes: Second hyper-real variant for NTE using a dual RenoDX pipeline; compare in-game against Variant 1.\nReduce Layer 1 NR resolution scale (0.69-1.0) if you need more FPS.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.',
        "requiredModels": ['CC_SMALL_FP8_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SMALL_FP8_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 1\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = present\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRIntensity = 0.91\n'
            'NRStyle = 0\n'
            'NRLocalTone = 0.78\n'
            'NRLocalStructure = 0.95\n'
            'NRSkinStructure = -1.00\n'
            'NRAutoMask = 0\n'
            'NRSkinIndependent = 1\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationPasses = 2.53\n'
            'NRFastExtrapolationHaloLimit = 1\n'
            'NRFastExtrapolationFine = 0.00\n'
            'NRFastFeedbackPasses = 3.00\n'
            'NRFastFeedbackHaloLimit = 0\n'
            'NRFastFeedbackFine = 1.00\n'
            'NRFastHybridPasses = 3.00\n'
            'NRFastHybridHaloLimit = 0\n'
            'NRFastHybridFine = 1.00\n'
            'NRFastEditStrength = 2.00\n'
            'NRFastInterleavedPasses = 3\n'
            'NRFastInterleavedPreset = 1\n'
            'NRPasses = 1\n'
            'NRUnlockPasses = 0\n'
            'NRChainedHistory = 1\n'
            'NRNoiseEveryFrame = 1\n'
            'NRPass2Transfer = 1.00\n'
            'NRPass2Color = 1.00\n'
            'NRPass2Intensity = 1.00\n'
            'NRPass2FollowPass1 = 1\n'
            'NRPass2Style = 0\n'
            'NRPass2LocalTone = 1.00\n'
            'NRPass2Structure = 1.00\n'
            'NRPass2Skin = -1.00\n'
            'NRPass2AutoMask = 0\n'
            'NRPass3Transfer = 1.00\n'
            'NRPass3Color = 1.00\n'
            'NRPass3Intensity = 1.00\n'
            'NRPass3FollowPass1 = 1\n'
            'NRPass3Style = 0\n'
            'NRPass3LocalTone = 1.00\n'
            'NRPass3Structure = 1.00\n'
            'NRPass3Skin = -1.00\n'
            'NRPass3AutoMask = 0\n'
            'NRPass4Transfer = 1.00\n'
            'NRPass4Color = 1.00\n'
            'NRPass4Intensity = 1.00\n'
            'NRPass4FollowPass1 = 1\n'
            'NRPass4Style = 0\n'
            'NRPass4LocalTone = 1.00\n'
            'NRPass4Structure = 1.00\n'
            'NRPass4Skin = -1.00\n'
            'NRPass4AutoMask = 0\n'
            'NRColorStrength = 1.00\n'
            'NRTransferStrength = 1.00\n'
            'NRChromaClamp = 1.00\n'
            'NRTransferMode = 0\n'
            'NRStyleHighlightGuard = 0.00\n'
            'NRDetailStability = 1\n'
            'NRResolutionScale = 0.75\n'
            'NRFollowInputRes = 0\n'
            'NRLookUpsample = 0\n'
            'NRLookMode = 1\n'
            'NRLookStrength = 1.25\n'
            'NRLookBrighten = 1.00\n'
            'NRLookDarken = 0.50\n'
            'NRLookColour = 0.15\n'
            'NRLookHue = 1.00\n'
            'NRLookShadows = 0.85\n'
            'NRLookMidtones = 1.18\n'
            'NRLookHighlights = 1.00\n'
            'NRLookMaxBrighten = 0.00\n'
            'NRLookMaxDarken = 0.00\n'
            'NRLookMaxColour = 0.00\n'
            'NRLookTone = 0.82\n'
            'NRLookDetail = 1.00\n'
            'NRLookDetailRadius = 1.00\n'
            'NRLookHalo = 0.10\n'
            'NRLookHaloBrightSide = 0.35\n'
            'NRLookStabilize = 0\n'
            'NRLookStabilizeMs = 60\n'
            'NRLookStabilizeDetail = 0\n'
            'NRSdrBlackRestore = 0\n'
            'NRDisplayPedestal = 0\n'
            'NRCodecMode = 2\n'
            'NRNeuralFloorGuard = 1\n'
            'NRSourceEncoding = 0\n'
            'NRLinearUnitNits = 0.0\n'
            'NRProxyAnchor = 4.00\n'
            'NRPaperWhiteScale = 2.5375\n'
            'NRDiffuseWhiteNits = 203.0\n'
            'NRPQCalibration = 1.000\n'
            'NRFeedMode = 0\n'
            'NRPresentEncoding = 0\n'
            'NRPresentWhiteNits = 0.0\n'
            'NRPresentWhiteSource = 0\n'
            'NRNormGovernor = 2\n'
            'NRNormCutAware = 1\n'
            'NRNormAttackStops = 4.00\n'
            'NRNormReleaseStops = 0.50\n'
            'NRNormSlewStops = 0.020\n'
            'NRPresentGuides = 0\n'
            'NRDepthMode = 0\n'
            'NRMVecScaleX = 1.000\n'
            'NRMVecScaleY = 1.000\n'
            'NRPresentFrames = 0\n'
            'NRPresentFgSource = 0\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = before\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRResolutionScale = 0.90\n'
            'NRStyle = 2\n'
            'NRLocalTone = 0.15\n'
            'NRLocalStructure = 1.00\n'
            'NRIntensity = 0.91\n'
            'NRLookMode = 1\n'
            'NRLookStrength = 1.50\n'
            'NRPassesMode = fast\n'
            'NRFastInterleavedPasses = 2\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationPasses = 3.50\n'
            'NRFastExtrapolationHaloLimit = 0\n'
            'NRFastExtrapolationFine = 0.00\n'
            'NRLookBrighten = 0.69\n'
            'NRLookDarken = 0.40\n'
            'NRLookHaloBrightSide = 0.35\n'
            'NRLookColour = 0.65\n'
            'NRLookHue = 1.00\n'
            'NRLookShadows = 1.00\n'
            'NRLookHighlights = 0.80\n'
            'NRLookMidtones = 1.20\n'
            'NRLookTone = 0.70\n'
            'NRLookDetail = 0.50\n'
            'NRLookHalo = 0.10\n'
            'NRLookDetailRadius = 1.00\n'
            'NRFollowInputRes = 1\n'
        ),
    },
    {
        "id": 'al-feibi-nte-strong',
        "category": 'nte',
        "author": "Al菲比",
        "badgeZh": '强烈 / 拍照',
        "badgeEn": 'Strong',
        "modelTagZh": 'Small',
        "modelTagEn": 'Small',
        "titleZh": '异环 · 单双层超写实强烈效果',
        "titleEn": 'NTE · Dual-Layer Hyper-Real (Strong)',
        "subtitleZh": '《异环》强烈写实光影预设（双层 RenoDX，适合重口味与拍照）',
        "subtitleEn": 'High-impact dual-layer hyper-real preset for NTE (dual RenoDX, suited for strong looks & screenshots)',
        "summaryZh": 'ASI 画面 · CC_SMALL_FP8_OPTIMIZED · 2 个图层 · 双层 RenoDX（强烈效果）',
        "summaryEn": 'ASI look · CC_SMALL_FP8_OPTIMIZED · 2 layers · dual RenoDX (strong look)',
        "gameNoticeZh": '本预设为《异环》强烈风格特调，适合重口味画面偏好与拍照使用；如果不是《异环》，推荐尝试其他预设。',
        "gameNoticeEn": 'High-impact preset tuned for Neverness to Everness (NTE), suited for dramatic looks and screenshots. For other games, try another preset.',
        "tipsZh": '适用场景：适合重口味画面偏好与截图拍照使用；日常长玩如觉得反差偏强，可切回「异环 · 单双层超写实质感增强 1 / 2」。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。',
        "tipsEn": 'Usage: Best for dramatic tastes and screenshots; switch to NTE Hyper-Real 1 or 2 if you prefer a lighter look for daily play.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.',
        "requiredModels": ['CC_SMALL_FP8_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SMALL_FP8_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 1\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = present\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationHaloLimit = 1\n'
            'NRFastExtrapolationPasses = 2.49\n'
            'NRLookMode = 1\n'
            'NRIntensity = 0.78\n'
            'NRLocalTone = 0.88\n'
            'NRLocalStructure = 1.10\n'
            'NRLookStrength = 1.50\n'
            'NRLookBrighten = 0.85\n'
            'NRLookDarken = 0.78\n'
            'NRLookColour = 1.00\n'
            'NRLookHue = 1.00\n'
            'NRLookShadows = 0.85\n'
            'NRLookMidtones = 1.00\n'
            'NRLookHighlights = 0.49\n'
            'NRLookTone = 1.00\n'
            'NRLookDetail = 0.88\n'
            'NRResolutionScale = 0.75\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = before\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRStyle = 2\n'
            'NRLookMode = 1\n'
            'NRLocalTone = 0.00\n'
            'NRLocalStructure = 0.85\n'
            'NRLookStrength = 1.45\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationHaloLimit = 0\n'
            'NRFastExtrapolationPasses = 2.11\n'
            'NRLookColour = 1.00\n'
            'NRLookHighlights = 0.20\n'
            'NRLookBrighten = 1.10\n'
            'NRLookShadows = 1.10\n'
            'NRLookHue = 1.00\n'
            'NRLookDarken = 0.25\n'
            'NRLookMidtones = 1.00\n'
            'NRLookTone = 1.00\n'
            'NRLookDetail = 0.88\n'
            'NRLookHaloBrightSide = 0.15\n'
            'NRResolutionScale = 0.75\n'
        ),
    },
    {
        "id": 'al-feibi-cp2077-realistic',
        "category": 'cp2077',
        "author": "Al菲比",
        "badgeZh": '写实',
        "badgeEn": 'Realistic',
        "modelTagZh": 'Small',
        "modelTagEn": 'Small',
        "titleZh": '赛博朋克 2077 · 单双层写实',
        "titleEn": 'Cyberpunk 2077 · Dual-Layer Realistic',
        "subtitleZh": '《赛博朋克 2077》写实质感预设（双层 RenoDX，Style Grade=1，新模型 Optimized-Ultra）',
        "subtitleEn": 'Realistic dual-layer preset for Cyberpunk 2077 (dual RenoDX, Style Grade=1, Small Optimized-Ultra)',
        "summaryZh": 'ASI 画面 · CC_SMALL_FP8_OPTIMIZED · 2 个图层 · 双层 RenoDX（写实）',
        "summaryEn": 'ASI look · CC_SMALL_FP8_OPTIMIZED · 2 layers · dual RenoDX (realistic)',
        "gameNoticeZh": '本预设为《赛博朋克 2077》特调，如果不是《赛博朋克 2077》，推荐尝试通用预设或其他预设。',
        "gameNoticeEn": 'This preset is tuned specifically for Cyberpunk 2077. If this is not Cyberpunk 2077, try a general preset or another preset instead.',
        "tipsZh": '风格说明：偏自然写实的夜之城光影与质感增强（开启 Style Grade=1）；偏好更浓艳霓虹色彩可尝试同游戏的「鲜艳」版。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。',
        "tipsEn": 'Style note: Natural realistic lighting and texture enhancement for Night City (Style Grade=1); try the Vivid variant for stronger neon colors.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.',
        "requiredModels": ['CC_SMALL_FP8_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SMALL_FP8_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 1\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = present\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRIntensity = 0.74\n'
            'NRStyle = 0\n'
            'NRLocalTone = 0.43\n'
            'NRLocalStructure = 1.00\n'
            'NRSkinStructure = -1.00\n'
            'NRAutoMask = 0\n'
            'NRSkinIndependent = 1\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationPasses = 3.26\n'
            'NRFastExtrapolationHaloLimit = 1\n'
            'NRFastExtrapolationFine = 0.00\n'
            'NRFastFeedbackPasses = 3.00\n'
            'NRFastFeedbackHaloLimit = 0\n'
            'NRFastFeedbackFine = 1.00\n'
            'NRFastHybridPasses = 3.00\n'
            'NRFastHybridHaloLimit = 0\n'
            'NRFastHybridFine = 1.00\n'
            'NRFastEditStrength = 2.00\n'
            'NRFastInterleavedPasses = 3\n'
            'NRFastInterleavedPreset = 1\n'
            'NRPasses = 1\n'
            'NRUnlockPasses = 0\n'
            'NRChainedHistory = 1\n'
            'NRNoiseEveryFrame = 1\n'
            'NRPass2Transfer = 1.00\n'
            'NRPass2Color = 1.00\n'
            'NRPass2Intensity = 1.00\n'
            'NRPass2FollowPass1 = 1\n'
            'NRPass2Style = 0\n'
            'NRPass2LocalTone = 1.00\n'
            'NRPass2Structure = 1.00\n'
            'NRPass2Skin = -1.00\n'
            'NRPass2AutoMask = 0\n'
            'NRPass3Transfer = 1.00\n'
            'NRPass3Color = 1.00\n'
            'NRPass3Intensity = 1.00\n'
            'NRPass3FollowPass1 = 1\n'
            'NRPass3Style = 0\n'
            'NRPass3LocalTone = 1.00\n'
            'NRPass3Structure = 1.00\n'
            'NRPass3Skin = -1.00\n'
            'NRPass3AutoMask = 0\n'
            'NRPass4Transfer = 1.00\n'
            'NRPass4Color = 1.00\n'
            'NRPass4Intensity = 1.00\n'
            'NRPass4FollowPass1 = 1\n'
            'NRPass4Style = 0\n'
            'NRPass4LocalTone = 1.00\n'
            'NRPass4Structure = 1.00\n'
            'NRPass4Skin = -1.00\n'
            'NRPass4AutoMask = 0\n'
            'NRColorStrength = 1.00\n'
            'NRTransferStrength = 1.00\n'
            'NRChromaClamp = 1.00\n'
            'NRTransferMode = 0\n'
            'NRStyleHighlightGuard = 0.00\n'
            'NRDetailStability = 1\n'
            'NRResolutionScale = 0.75\n'
            'NRFollowInputRes = 0\n'
            'NRLookUpsample = 0\n'
            'NRLookMode = 1\n'
            'NRLookStrength = 1.45\n'
            'NRLookBrighten = 0.78\n'
            'NRLookDarken = 1.10\n'
            'NRLookColour = 0.30\n'
            'NRLookHue = 1.00\n'
            'NRLookShadows = 0.75\n'
            'NRLookMidtones = 1.00\n'
            'NRLookHighlights = 0.60\n'
            'NRLookMaxBrighten = 0.00\n'
            'NRLookMaxDarken = 0.00\n'
            'NRLookMaxColour = 0.00\n'
            'NRLookTone = 1.00\n'
            'NRLookDetail = 0.90\n'
            'NRLookDetailRadius = 1.00\n'
            'NRLookHalo = 0.10\n'
            'NRLookHaloBrightSide = 0.30\n'
            'NRLookStabilize = 0\n'
            'NRLookStabilizeMs = 60\n'
            'NRLookStabilizeDetail = 0\n'
            'NRSdrBlackRestore = 0\n'
            'NRDisplayPedestal = 0\n'
            'NRCodecMode = 2\n'
            'NRNeuralFloorGuard = 1\n'
            'NRSourceEncoding = 0\n'
            'NRLinearUnitNits = 0.0\n'
            'NRProxyAnchor = 4.00\n'
            'NRPaperWhiteScale = 2.5375\n'
            'NRDiffuseWhiteNits = 203.0\n'
            'NRPQCalibration = 1.000\n'
            'NRFeedMode = 0\n'
            'NRPresentEncoding = 0\n'
            'NRPresentWhiteNits = 0.0\n'
            'NRPresentWhiteSource = 0\n'
            'NRNormGovernor = 2\n'
            'NRNormCutAware = 1\n'
            'NRNormAttackStops = 4.00\n'
            'NRNormReleaseStops = 0.50\n'
            'NRNormSlewStops = 0.020\n'
            'NRPresentGuides = 0\n'
            'NRDepthMode = 0\n'
            'NRMVecScaleX = 1.000\n'
            'NRMVecScaleY = 1.000\n'
            'NRPresentFrames = 0\n'
            'NRPresentFgSource = 0\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = before\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRStyle = 2\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationPasses = 3.28\n'
            'NRLocalTone = 0.20\n'
            'NRIntensity = 0.90\n'
            'NRLocalStructure = 0.85\n'
            'NRLookMode = 1\n'
            'NRLookDarken = 0.15\n'
            'NRLookBrighten = 0.80\n'
            'NRLookStrength = 1.45\n'
            'NRLookShadows = 1.10\n'
            'NRLookDetail = 0.80\n'
            'NRLookTone = 0.70\n'
            'NRLookMidtones = 1.30\n'
            'NRLookColour = 0.85\n'
            'NRLookHue = 1.00\n'
            'NRLookHighlights = 0.45\n'
            'NRLookHaloBrightSide = 0.15\n'
            'NRLookHalo = 0.05\n'
            'NRFastExtrapolationHaloLimit = 1\n'
        ),
    },
    {
        "id": 'al-feibi-cp2077-vivid',
        "category": 'cp2077',
        "author": "Al菲比",
        "badgeZh": '鲜艳',
        "badgeEn": 'Vivid',
        "modelTagZh": 'Small',
        "modelTagEn": 'Small',
        "titleZh": '赛博朋克 2077 · 单双层鲜艳',
        "titleEn": 'Cyberpunk 2077 · Dual-Layer Vivid',
        "subtitleZh": '《赛博朋克 2077》鲜艳霓虹预设（双层 RenoDX，Style Grade=0，新模型 Optimized-Ultra）',
        "subtitleEn": 'Vivid neon dual-layer preset for Cyberpunk 2077 (dual RenoDX, Style Grade=0, Small Optimized-Ultra)',
        "summaryZh": 'ASI 画面 · CC_SMALL_FP8_OPTIMIZED · 2 个图层 · 双层 RenoDX（鲜艳）',
        "summaryEn": 'ASI look · CC_SMALL_FP8_OPTIMIZED · 2 layers · dual RenoDX (vivid)',
        "gameNoticeZh": '本预设为《赛博朋克 2077》特调，如果不是《赛博朋克 2077》，推荐尝试通用预设或其他预设。',
        "gameNoticeEn": 'This preset is tuned specifically for Cyberpunk 2077. If this is not Cyberpunk 2077, try a general preset or another preset instead.',
        "tipsZh": '风格说明：关闭 Style Grade（0），突出更鲜艳饱和的霓虹色彩；偏爱写实自然色调可切换同游戏的「写实」版。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。',
        "tipsEn": 'Style note: Style Grade=0 preserves richer, more vibrant neon colors; switch to the Realistic variant for a more natural tone.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.',
        "requiredModels": ['CC_SMALL_FP8_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SMALL_FP8_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 0\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = present\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRIntensity = 0.74\n'
            'NRStyle = 0\n'
            'NRLocalTone = 0.43\n'
            'NRLocalStructure = 1.00\n'
            'NRSkinStructure = -1.00\n'
            'NRAutoMask = 0\n'
            'NRSkinIndependent = 1\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationPasses = 3.26\n'
            'NRFastExtrapolationHaloLimit = 1\n'
            'NRFastExtrapolationFine = 0.00\n'
            'NRFastFeedbackPasses = 3.00\n'
            'NRFastFeedbackHaloLimit = 0\n'
            'NRFastFeedbackFine = 1.00\n'
            'NRFastHybridPasses = 3.00\n'
            'NRFastHybridHaloLimit = 0\n'
            'NRFastHybridFine = 1.00\n'
            'NRFastEditStrength = 2.00\n'
            'NRFastInterleavedPasses = 3\n'
            'NRFastInterleavedPreset = 1\n'
            'NRPasses = 1\n'
            'NRUnlockPasses = 0\n'
            'NRChainedHistory = 1\n'
            'NRNoiseEveryFrame = 1\n'
            'NRPass2Transfer = 1.00\n'
            'NRPass2Color = 1.00\n'
            'NRPass2Intensity = 1.00\n'
            'NRPass2FollowPass1 = 1\n'
            'NRPass2Style = 0\n'
            'NRPass2LocalTone = 1.00\n'
            'NRPass2Structure = 1.00\n'
            'NRPass2Skin = -1.00\n'
            'NRPass2AutoMask = 0\n'
            'NRPass3Transfer = 1.00\n'
            'NRPass3Color = 1.00\n'
            'NRPass3Intensity = 1.00\n'
            'NRPass3FollowPass1 = 1\n'
            'NRPass3Style = 0\n'
            'NRPass3LocalTone = 1.00\n'
            'NRPass3Structure = 1.00\n'
            'NRPass3Skin = -1.00\n'
            'NRPass3AutoMask = 0\n'
            'NRPass4Transfer = 1.00\n'
            'NRPass4Color = 1.00\n'
            'NRPass4Intensity = 1.00\n'
            'NRPass4FollowPass1 = 1\n'
            'NRPass4Style = 0\n'
            'NRPass4LocalTone = 1.00\n'
            'NRPass4Structure = 1.00\n'
            'NRPass4Skin = -1.00\n'
            'NRPass4AutoMask = 0\n'
            'NRColorStrength = 1.00\n'
            'NRTransferStrength = 1.00\n'
            'NRChromaClamp = 1.00\n'
            'NRTransferMode = 0\n'
            'NRStyleHighlightGuard = 0.00\n'
            'NRDetailStability = 1\n'
            'NRResolutionScale = 0.75\n'
            'NRFollowInputRes = 0\n'
            'NRLookUpsample = 0\n'
            'NRLookMode = 1\n'
            'NRLookStrength = 1.45\n'
            'NRLookBrighten = 0.78\n'
            'NRLookDarken = 1.10\n'
            'NRLookColour = 0.30\n'
            'NRLookHue = 1.00\n'
            'NRLookShadows = 0.75\n'
            'NRLookMidtones = 1.00\n'
            'NRLookHighlights = 0.60\n'
            'NRLookMaxBrighten = 0.00\n'
            'NRLookMaxDarken = 0.00\n'
            'NRLookMaxColour = 0.00\n'
            'NRLookTone = 1.00\n'
            'NRLookDetail = 0.90\n'
            'NRLookDetailRadius = 1.00\n'
            'NRLookHalo = 0.10\n'
            'NRLookHaloBrightSide = 0.30\n'
            'NRLookStabilize = 0\n'
            'NRLookStabilizeMs = 60\n'
            'NRLookStabilizeDetail = 0\n'
            'NRSdrBlackRestore = 0\n'
            'NRDisplayPedestal = 0\n'
            'NRCodecMode = 2\n'
            'NRNeuralFloorGuard = 1\n'
            'NRSourceEncoding = 0\n'
            'NRLinearUnitNits = 0.0\n'
            'NRProxyAnchor = 4.00\n'
            'NRPaperWhiteScale = 2.5375\n'
            'NRDiffuseWhiteNits = 203.0\n'
            'NRPQCalibration = 1.000\n'
            'NRFeedMode = 0\n'
            'NRPresentEncoding = 0\n'
            'NRPresentWhiteNits = 0.0\n'
            'NRPresentWhiteSource = 0\n'
            'NRNormGovernor = 2\n'
            'NRNormCutAware = 1\n'
            'NRNormAttackStops = 4.00\n'
            'NRNormReleaseStops = 0.50\n'
            'NRNormSlewStops = 0.020\n'
            'NRPresentGuides = 0\n'
            'NRDepthMode = 0\n'
            'NRMVecScaleX = 1.000\n'
            'NRMVecScaleY = 1.000\n'
            'NRPresentFrames = 0\n'
            'NRPresentFgSource = 0\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = before\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRStyle = 2\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationPasses = 3.28\n'
            'NRLocalTone = 0.20\n'
            'NRIntensity = 0.90\n'
            'NRLocalStructure = 0.85\n'
            'NRLookMode = 1\n'
            'NRLookDarken = 0.15\n'
            'NRLookBrighten = 0.80\n'
            'NRLookStrength = 1.45\n'
            'NRLookShadows = 1.10\n'
            'NRLookDetail = 0.80\n'
            'NRLookTone = 0.70\n'
            'NRLookMidtones = 1.30\n'
            'NRLookColour = 0.85\n'
            'NRLookHue = 1.00\n'
            'NRLookHighlights = 0.45\n'
            'NRLookHaloBrightSide = 0.15\n'
            'NRLookHalo = 0.05\n'
            'NRFastExtrapolationHaloLimit = 1\n'
        ),
    },
    {
        "id": 'al-feibi-fh6-realistic',
        "category": 'fh6',
        "author": "Al菲比",
        "badgeZh": '写实',
        "badgeEn": 'Realistic',
        "modelTagZh": 'Silver',
        "modelTagEn": 'Silver',
        "titleZh": '地平线 6 · 单双层写实',
        "titleEn": 'Forza Horizon 6 · Dual-Layer Realistic',
        "subtitleZh": '《极限竞速：地平线 6》写实预设（双层 RenoDX，Style Grade=1，旧模型 Optimized-Ultra）',
        "subtitleEn": 'Realistic dual-layer preset for Forza Horizon 6 (dual RenoDX, Style Grade=1, Silver Optimized-Ultra)',
        "summaryZh": 'ASI 画面 · CC_SILVER_AARDWOLD_OPTIMIZED · 2 个图层 · 双层 RenoDX（写实）',
        "summaryEn": 'ASI look · CC_SILVER_AARDWOLD_OPTIMIZED · 2 layers · dual RenoDX (realistic)',
        "gameNoticeZh": '本预设为《极限竞速：地平线 6》特调，如果不是《地平线 6》，推荐尝试通用预设或其他预设。',
        "gameNoticeEn": 'This preset is tuned specifically for Forza Horizon 6. If this is not Forza Horizon 6, try a general preset or another preset instead.',
        "tipsZh": '帧数优化建议：配置不够可将第 1 层 NR 分辨率调到 0.75，画面变化不大但帧数更高一些。\n风格说明：偏写实自然车漆与光照（Style Grade=1）；偏好明快色彩可选同游戏的「鲜艳」版。\n\n模型与显卡说明：预设使用 CC_SILVER_AARDWOLD_OPTIMIZED（Ultra Performance）；RX 9000 与 RX 7000 均原生支持 Ultra Performance（INT4）。',
        "tipsEn": 'FPS tip: If performance is tight, lower Layer 1 NR resolution scale to 0.75 for higher FPS with minimal visual difference.\nStyle note: Natural realistic car paint and lighting (Style Grade=1); try the Vivid variant for punchier colors.\n\nModel & GPU note: Uses CC_SILVER_AARDWOLD_OPTIMIZED (Ultra Performance). Both RX 9000 and RX 7000 natively support Ultra Performance (INT4).',
        "requiredModels": ['CC_SILVER_AARDWOLD_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SILVER_AARDWOLD_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 1\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = present\n'
            'Network = CC_SILVER_AARDWOLD_OPTIMIZED\n'
            'NRIntensity = 0.80\n'
            'NRStyle = 0\n'
            'NRLocalTone = 0.10\n'
            'NRLocalStructure = 1.05\n'
            'NRSkinStructure = -1.00\n'
            'NRAutoMask = 0\n'
            'NRSkinIndependent = 1\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationPasses = 4.00\n'
            'NRFastExtrapolationHaloLimit = 1\n'
            'NRFastExtrapolationFine = 0.00\n'
            'NRFastFeedbackPasses = 3.00\n'
            'NRFastFeedbackHaloLimit = 0\n'
            'NRFastFeedbackFine = 1.00\n'
            'NRFastHybridPasses = 3.00\n'
            'NRFastHybridHaloLimit = 0\n'
            'NRFastHybridFine = 1.00\n'
            'NRFastEditStrength = 2.00\n'
            'NRFastInterleavedPasses = 3\n'
            'NRFastInterleavedPreset = 1\n'
            'NRPasses = 1\n'
            'NRUnlockPasses = 0\n'
            'NRChainedHistory = 1\n'
            'NRNoiseEveryFrame = 1\n'
            'NRPass2Transfer = 1.00\n'
            'NRPass2Color = 1.00\n'
            'NRPass2Intensity = 1.00\n'
            'NRPass2FollowPass1 = 1\n'
            'NRPass2Style = 0\n'
            'NRPass2LocalTone = 1.00\n'
            'NRPass2Structure = 1.00\n'
            'NRPass2Skin = -1.00\n'
            'NRPass2AutoMask = 0\n'
            'NRPass3Transfer = 1.00\n'
            'NRPass3Color = 1.00\n'
            'NRPass3Intensity = 1.00\n'
            'NRPass3FollowPass1 = 1\n'
            'NRPass3Style = 0\n'
            'NRPass3LocalTone = 1.00\n'
            'NRPass3Structure = 1.00\n'
            'NRPass3Skin = -1.00\n'
            'NRPass3AutoMask = 0\n'
            'NRPass4Transfer = 1.00\n'
            'NRPass4Color = 1.00\n'
            'NRPass4Intensity = 1.00\n'
            'NRPass4FollowPass1 = 1\n'
            'NRPass4Style = 0\n'
            'NRPass4LocalTone = 1.00\n'
            'NRPass4Structure = 1.00\n'
            'NRPass4Skin = -1.00\n'
            'NRPass4AutoMask = 0\n'
            'NRColorStrength = 1.00\n'
            'NRTransferStrength = 1.00\n'
            'NRChromaClamp = 1.00\n'
            'NRTransferMode = 0\n'
            'NRStyleHighlightGuard = 0.00\n'
            'NRDetailStability = 1\n'
            'NRResolutionScale = 1.00\n'
            'NRFollowInputRes = 0\n'
            'NRLookUpsample = 0\n'
            'NRLookMode = 1\n'
            'NRLookStrength = 1.50\n'
            'NRLookBrighten = 0.65\n'
            'NRLookDarken = 0.80\n'
            'NRLookColour = 1.00\n'
            'NRLookHue = 1.00\n'
            'NRLookShadows = 1.30\n'
            'NRLookMidtones = 1.25\n'
            'NRLookHighlights = 0.50\n'
            'NRLookMaxBrighten = 0.00\n'
            'NRLookMaxDarken = 0.00\n'
            'NRLookMaxColour = 0.00\n'
            'NRLookTone = 0.75\n'
            'NRLookDetail = 1.00\n'
            'NRLookDetailRadius = 1.00\n'
            'NRLookHalo = 0.00\n'
            'NRLookHaloBrightSide = 0.00\n'
            'NRLookStabilize = 0\n'
            'NRLookStabilizeMs = 60\n'
            'NRLookStabilizeDetail = 0\n'
            'NRSdrBlackRestore = 0\n'
            'NRDisplayPedestal = 0\n'
            'NRCodecMode = 2\n'
            'NRNeuralFloorGuard = 1\n'
            'NRSourceEncoding = 0\n'
            'NRLinearUnitNits = 0.0\n'
            'NRProxyAnchor = 4.00\n'
            'NRPaperWhiteScale = 2.5375\n'
            'NRDiffuseWhiteNits = 203.0\n'
            'NRPQCalibration = 1.000\n'
            'NRFeedMode = 0\n'
            'NRPresentEncoding = 0\n'
            'NRPresentWhiteNits = 0.0\n'
            'NRPresentWhiteSource = 0\n'
            'NRNormGovernor = 2\n'
            'NRNormCutAware = 1\n'
            'NRNormAttackStops = 4.00\n'
            'NRNormReleaseStops = 0.50\n'
            'NRNormSlewStops = 0.020\n'
            'NRPresentGuides = 0\n'
            'NRDepthMode = 0\n'
            'NRMVecScaleX = 1.000\n'
            'NRMVecScaleY = 1.000\n'
            'NRPresentFrames = 0\n'
            'NRPresentFgSource = 0\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = before\n'
            'Network = CC_SILVER_AARDWOLD_OPTIMIZED\n'
            'NRPassesMode = fast\n'
            'NRStyle = 2\n'
            'NRLocalTone = 0.00\n'
            'NRLookMode = 1\n'
            'NRFastMethod = 1\n'
            'NRLocalStructure = 0.90\n'
            'NRResolutionScale = 1.00\n'
            'NRFastExtrapolationPasses = 2.55\n'
            'NRLookStrength = 1.60\n'
            'NRLookBrighten = 0.78\n'
            'NRLookDarken = 0.78\n'
            'NRLookColour = 1.25\n'
            'NRLookHue = 1.00\n'
            'NRLookShadows = 0.78\n'
            'NRLookMidtones = 1.30\n'
            'NRLookTone = 0.70\n'
            'NRLookDetail = 1.00\n'
            'NRLookHaloBrightSide = 0.00\n'
            'NRLookHalo = 0.10\n'
            'NRFastExtrapolationHaloLimit = 1\n'
            'NRLookHighlights = 0.50\n'
        ),
    },
    {
        "id": 'al-feibi-fh6-vivid',
        "category": 'fh6',
        "author": "Al菲比",
        "badgeZh": '鲜艳',
        "badgeEn": 'Vivid',
        "modelTagZh": 'Silver',
        "modelTagEn": 'Silver',
        "titleZh": '地平线 6 · 单双层鲜艳',
        "titleEn": 'Forza Horizon 6 · Dual-Layer Vivid',
        "subtitleZh": '《极限竞速：地平线 6》鲜艳预设（双层 RenoDX，Style Grade=0，旧模型 Optimized-Ultra）',
        "subtitleEn": 'Vivid dual-layer preset for Forza Horizon 6 (dual RenoDX, Style Grade=0, Silver Optimized-Ultra)',
        "summaryZh": 'ASI 画面 · CC_SILVER_AARDWOLD_OPTIMIZED · 2 个图层 · 双层 RenoDX（鲜艳）',
        "summaryEn": 'ASI look · CC_SILVER_AARDWOLD_OPTIMIZED · 2 layers · dual RenoDX (vivid)',
        "gameNoticeZh": '本预设为《极限竞速：地平线 6》特调，如果不是《地平线 6》，推荐尝试通用预设或其他预设。',
        "gameNoticeEn": 'This preset is tuned specifically for Forza Horizon 6. If this is not Forza Horizon 6, try a general preset or another preset instead.',
        "tipsZh": '帧数优化建议：配置不够可将第 1 层 NR 分辨率调到 0.75，画面变化不大但帧数更高一些。\n风格说明：色彩更鲜艳明快（Style Grade=0）；偏好自然写实可选同游戏的「写实」版。\n\n模型与显卡说明：预设使用 CC_SILVER_AARDWOLD_OPTIMIZED（Ultra Performance）；RX 9000 与 RX 7000 均原生支持 Ultra Performance（INT4）。',
        "tipsEn": 'FPS tip: If performance is tight, lower Layer 1 NR resolution scale to 0.75 for higher FPS with minimal visual difference.\nStyle note: Brighter, more vibrant colors (Style Grade=0); try the Realistic variant for a more natural look.\n\nModel & GPU note: Uses CC_SILVER_AARDWOLD_OPTIMIZED (Ultra Performance). Both RX 9000 and RX 7000 natively support Ultra Performance (INT4).',
        "requiredModels": ['CC_SILVER_AARDWOLD_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SILVER_AARDWOLD_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 0\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = present\n'
            'Network = CC_SILVER_AARDWOLD_OPTIMIZED\n'
            'NRIntensity = 0.80\n'
            'NRStyle = 0\n'
            'NRLocalTone = 0.10\n'
            'NRLocalStructure = 1.05\n'
            'NRSkinStructure = -1.00\n'
            'NRAutoMask = 0\n'
            'NRSkinIndependent = 1\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationPasses = 4.00\n'
            'NRFastExtrapolationHaloLimit = 1\n'
            'NRFastExtrapolationFine = 0.00\n'
            'NRFastFeedbackPasses = 3.00\n'
            'NRFastFeedbackHaloLimit = 0\n'
            'NRFastFeedbackFine = 1.00\n'
            'NRFastHybridPasses = 3.00\n'
            'NRFastHybridHaloLimit = 0\n'
            'NRFastHybridFine = 1.00\n'
            'NRFastEditStrength = 2.00\n'
            'NRFastInterleavedPasses = 3\n'
            'NRFastInterleavedPreset = 1\n'
            'NRPasses = 1\n'
            'NRUnlockPasses = 0\n'
            'NRChainedHistory = 1\n'
            'NRNoiseEveryFrame = 1\n'
            'NRPass2Transfer = 1.00\n'
            'NRPass2Color = 1.00\n'
            'NRPass2Intensity = 1.00\n'
            'NRPass2FollowPass1 = 1\n'
            'NRPass2Style = 0\n'
            'NRPass2LocalTone = 1.00\n'
            'NRPass2Structure = 1.00\n'
            'NRPass2Skin = -1.00\n'
            'NRPass2AutoMask = 0\n'
            'NRPass3Transfer = 1.00\n'
            'NRPass3Color = 1.00\n'
            'NRPass3Intensity = 1.00\n'
            'NRPass3FollowPass1 = 1\n'
            'NRPass3Style = 0\n'
            'NRPass3LocalTone = 1.00\n'
            'NRPass3Structure = 1.00\n'
            'NRPass3Skin = -1.00\n'
            'NRPass3AutoMask = 0\n'
            'NRPass4Transfer = 1.00\n'
            'NRPass4Color = 1.00\n'
            'NRPass4Intensity = 1.00\n'
            'NRPass4FollowPass1 = 1\n'
            'NRPass4Style = 0\n'
            'NRPass4LocalTone = 1.00\n'
            'NRPass4Structure = 1.00\n'
            'NRPass4Skin = -1.00\n'
            'NRPass4AutoMask = 0\n'
            'NRColorStrength = 1.00\n'
            'NRTransferStrength = 1.00\n'
            'NRChromaClamp = 1.00\n'
            'NRTransferMode = 0\n'
            'NRStyleHighlightGuard = 0.00\n'
            'NRDetailStability = 1\n'
            'NRResolutionScale = 1.00\n'
            'NRFollowInputRes = 0\n'
            'NRLookUpsample = 0\n'
            'NRLookMode = 1\n'
            'NRLookStrength = 1.50\n'
            'NRLookBrighten = 0.65\n'
            'NRLookDarken = 0.60\n'
            'NRLookColour = 1.00\n'
            'NRLookHue = 1.00\n'
            'NRLookShadows = 1.30\n'
            'NRLookMidtones = 1.25\n'
            'NRLookHighlights = 0.50\n'
            'NRLookMaxBrighten = 0.00\n'
            'NRLookMaxDarken = 0.00\n'
            'NRLookMaxColour = 0.00\n'
            'NRLookTone = 0.75\n'
            'NRLookDetail = 1.00\n'
            'NRLookDetailRadius = 1.00\n'
            'NRLookHalo = 0.00\n'
            'NRLookHaloBrightSide = 0.00\n'
            'NRLookStabilize = 0\n'
            'NRLookStabilizeMs = 60\n'
            'NRLookStabilizeDetail = 0\n'
            'NRSdrBlackRestore = 0\n'
            'NRDisplayPedestal = 0\n'
            'NRCodecMode = 2\n'
            'NRNeuralFloorGuard = 1\n'
            'NRSourceEncoding = 0\n'
            'NRLinearUnitNits = 0.0\n'
            'NRProxyAnchor = 4.00\n'
            'NRPaperWhiteScale = 2.5375\n'
            'NRDiffuseWhiteNits = 203.0\n'
            'NRPQCalibration = 1.000\n'
            'NRFeedMode = 0\n'
            'NRPresentEncoding = 0\n'
            'NRPresentWhiteNits = 0.0\n'
            'NRPresentWhiteSource = 0\n'
            'NRNormGovernor = 2\n'
            'NRNormCutAware = 1\n'
            'NRNormAttackStops = 4.00\n'
            'NRNormReleaseStops = 0.50\n'
            'NRNormSlewStops = 0.020\n'
            'NRPresentGuides = 0\n'
            'NRDepthMode = 0\n'
            'NRMVecScaleX = 1.000\n'
            'NRMVecScaleY = 1.000\n'
            'NRPresentFrames = 0\n'
            'NRPresentFgSource = 0\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = before\n'
            'Network = CC_SILVER_AARDWOLD_OPTIMIZED\n'
            'NRPassesMode = fast\n'
            'NRStyle = 2\n'
            'NRLocalTone = 0.00\n'
            'NRLookMode = 1\n'
            'NRFastMethod = 1\n'
            'NRLocalStructure = 0.90\n'
            'NRResolutionScale = 1.00\n'
            'NRFastExtrapolationPasses = 2.55\n'
            'NRLookStrength = 1.60\n'
            'NRLookBrighten = 0.78\n'
            'NRLookDarken = 0.78\n'
            'NRLookColour = 1.20\n'
            'NRLookHue = 1.00\n'
            'NRLookShadows = 0.78\n'
            'NRLookMidtones = 1.30\n'
            'NRLookTone = 0.70\n'
            'NRLookDetail = 1.00\n'
            'NRLookHaloBrightSide = 0.00\n'
            'NRLookHalo = 0.10\n'
            'NRFastExtrapolationHaloLimit = 1\n'
            'NRLookHighlights = 0.50\n'
        ),
    },
    {
        "id": 'al-feibi-wwm-realistic',
        "category": 'wwm',
        "author": "Al菲比",
        "badgeZh": '写实',
        "badgeEn": 'Realistic',
        "modelTagZh": 'Silver',
        "modelTagEn": 'Silver',
        "titleZh": '燕云十六声 · 单双层写实质感增强',
        "titleEn": 'Where Winds Meet · Dual-Layer Realistic',
        "subtitleZh": '《燕云十六声》国风写实质感预设（双层 RenoDX，旧模型 Optimized-Ultra）',
        "subtitleEn": 'Realistic dual-layer preset for Where Winds Meet (dual RenoDX, Silver Optimized-Ultra)',
        "summaryZh": 'ASI 画面 · CC_SILVER_AARDWOLD_OPTIMIZED · 2 个图层 · 双层 RenoDX',
        "summaryEn": 'ASI look · CC_SILVER_AARDWOLD_OPTIMIZED · 2 layers · dual RenoDX',
        "gameNoticeZh": '本预设为《燕云十六声》特调，如果不是《燕云十六声》，推荐尝试通用预设或其他预设。',
        "gameNoticeEn": 'This preset is tuned specifically for Where Winds Meet. If this is not Where Winds Meet, try a general preset or another preset instead.',
        "tipsZh": '游戏内画面风格推荐：进入游戏内「推荐 → 作品 → 画面风格」，选用热门作品「DLSS5专用风格」搭配本预设效果最佳。\n\n模型与显卡说明：预设使用 CC_SILVER_AARDWOLD_OPTIMIZED（Ultra Performance）；RX 9000 与 RX 7000 均原生支持 Ultra Performance（INT4）。',
        "tipsEn": 'Recommended in-game visual style: Open the in-game Gallery (Recommend -> Works -> Visual Style) and apply the popular "DLSS5专用风格" preset alongside this profile.\n\nModel & GPU note: Uses CC_SILVER_AARDWOLD_OPTIMIZED (Ultra Performance). Both RX 9000 and RX 7000 natively support Ultra Performance (INT4).',
        "requiredModels": ['CC_SILVER_AARDWOLD_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SILVER_AARDWOLD_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 1\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = present\n'
            'Network = CC_SILVER_AARDWOLD_OPTIMIZED\n'
            'NRLookMode = 1\n'
            'NRIntensity = 0.53\n'
            'NRLocalTone = 0.48\n'
            'NRLocalStructure = 0.75\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationHaloLimit = 1\n'
            'NRFastExtrapolationPasses = 4.09\n'
            'NRLookStrength = 1.40\n'
            'NRLookDarken = 0.42\n'
            'NRLookBrighten = 1.20\n'
            'NRLookColour = 0.00\n'
            'NRLookHaloBrightSide = 0.50\n'
            'NRLookHalo = 0.10\n'
            'NRLookHighlights = 0.85\n'
            'NRLookMidtones = 1.28\n'
            'NRLookTone = 0.74\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = before\n'
            'Network = CC_SILVER_AARDWOLD_OPTIMIZED\n'
            'NRStyle = 2\n'
            'NRLookMode = 1\n'
            'NRLocalTone = 0.24\n'
            'NRLocalStructure = 0.76\n'
            'NRIntensity = 0.55\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationHaloLimit = 0\n'
            'NRFastExtrapolationPasses = 2.55\n'
            'NRLookDarken = 0.20\n'
            'NRLookShadows = 0.85\n'
            'NRLookHighlights = 0.55\n'
            'NRLookHaloBrightSide = 0.00\n'
            'NRLookStrength = 1.20\n'
            'NRLookBrighten = 0.91\n'
            'NRLookTone = 1.20\n'
            'NRLookMidtones = 0.80\n'
            'NRLookColour = 1.00\n'
        ),
    },
    {
        "id": 'al-feibi-fallendoll-realistic',
        "category": 'fallendoll',
        "author": "Al菲比",
        "badgeZh": '写实',
        "badgeEn": 'Realistic',
        "modelTagZh": 'Small',
        "modelTagEn": 'Small',
        "titleZh": '堕落玩偶 · 单双层写实质感增强',
        "titleEn": 'Fallen Doll · Dual-Layer Realistic',
        "subtitleZh": '《堕落玩偶》写实质感增强预设（wilsjo2 Present + RenoDX Before，新模型 Optimized-Ultra）',
        "subtitleEn": 'Realistic dual-layer preset for Operation Lovecraft: Fallen Doll (wilsjo2 Present + RenoDX Before, Small Optimized-Ultra)',
        "summaryZh": 'ASI 画面 · CC_SMALL_FP8_OPTIMIZED · 2 个图层 · wilsjo2 (Present) + RenoDX (Before)',
        "summaryEn": 'ASI look · CC_SMALL_FP8_OPTIMIZED · 2 layers · wilsjo2 (Present) + RenoDX (Before)',
        "gameNoticeZh": '本预设为《堕落玩偶》特调，如果不是《堕落玩偶》，推荐尝试通用预设或其他预设。',
        "gameNoticeEn": 'This preset is tuned specifically for Operation Lovecraft: Fallen Doll. If this is not Fallen Doll, try a general preset or another preset instead.',
        "tipsZh": '分辨率与性能提示：第 1 层与第 2 层默认分别运行在 0.75 / 0.85 NR 缩放倍率下；若显卡性能富裕，可在 NR Control 中适当调高分辨率倍率。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。',
        "tipsEn": 'Resolution & FPS note: Layer 1 and Layer 2 default to 0.75 / 0.85 NR scale respectively; raise the scale in NR Control if you have GPU headroom.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.',
        "requiredModels": ['CC_SMALL_FP8_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SMALL_FP8_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 1\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = wilsjo2\n'
            'Placement = present\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'SkinProtection = 1\n'
            'SkinDetail = 0.50\n'
            'EnvironmentDetail = 1.00\n'
            'WorkingScale = 0.75\n'
            'SpatialCompression = 1\n'
            'SpatialWorkX = 85.6\n'
            'SpatialWorkY = 85.1\n'
            'SkinColour = 0.35\n'
            'LocalTone = 0.60\n'
            'LocalStructure = 0.95\n'
            'Intensity = 0.72\n'
            'PassesMode = fast\n'
            'FastMethod = 1\n'
            'FastExtrapolationHaloLimit = true\n'
            'FastExtrapolationPasses = 2.59\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = before\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRResolutionScale = 0.85\n'
            'NRStyle = 2\n'
            'NRLocalTone = 0.30\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationPasses = 2.52\n'
            'NRLookMode = 1\n'
            'NRLookDarken = 0.10\n'
            'NRLookStrength = 1.50\n'
            'NRLookBrighten = 0.70\n'
            'NRLookShadows = 0.75\n'
            'NRLookMidtones = 1.20\n'
            'NRLookTone = 0.80\n'
            'NRLookDetail = 0.65\n'
            'NRLookHaloBrightSide = 0.30\n'
            'NRLookHalo = 0.10\n'
        ),
    },
    {
        "id": 'al-feibi-witcher3-realistic',
        "category": 'witcher3',
        "author": "Al菲比",
        "badgeZh": '写实',
        "badgeEn": 'Realistic',
        "modelTagZh": 'Small',
        "modelTagEn": 'Small',
        "titleZh": '巫师 3 · 单双层写实质感增强',
        "titleEn": 'The Witcher 3 · Dual-Layer Realistic',
        "subtitleZh": '《巫师 3：狂猎》写实质感增强预设（wilsjo2 Before + RenoDX Present，新模型 Optimized-Ultra）',
        "subtitleEn": 'Realistic dual-layer preset for The Witcher 3: Wild Hunt (wilsjo2 Before + RenoDX Present, Small Optimized-Ultra)',
        "summaryZh": 'ASI 画面 · CC_SMALL_FP8_OPTIMIZED · 2 个图层 · wilsjo2 (Before) + RenoDX (Present)',
        "summaryEn": 'ASI look · CC_SMALL_FP8_OPTIMIZED · 2 layers · wilsjo2 (Before) + RenoDX (Present)',
        "gameNoticeZh": '本预设为《巫师 3：狂猎》特调，如果不是《巫师 3》，推荐尝试通用预设或其他预设。',
        "gameNoticeEn": 'This preset is tuned specifically for The Witcher 3: Wild Hunt. If this is not The Witcher 3, try a general preset or another preset instead.',
        "tipsZh": '运行提示：请使用 DX12 模式（bin\\x64_dx12）运行《巫师 3：狂猎》以获得最佳兼容性。第 1 层与第 2 层默认运行在 0.85 / 0.75 NR 缩放倍率下，配置富裕可适当调高。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。',
        "tipsEn": 'Usage note: Run The Witcher 3: Wild Hunt in DX12 mode (bin\\x64_dx12) for best compatibility. Layer 1 and Layer 2 default to 0.85 / 0.75 NR scale respectively; raise them if you have GPU headroom.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.',
        "requiredModels": ['CC_SMALL_FP8_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SMALL_FP8_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 1\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = wilsjo2\n'
            'Placement = before\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'SpatialCompression = 1\n'
            'SpatialWorkX = 85.6\n'
            'SpatialWorkY = 85.4\n'
            'WorkingScale = 0.85\n'
            'SkinProtection = 1\n'
            'SkinDetail = 0.75\n'
            'SkinColour = 0.50\n'
            'PassesMode = fast\n'
            'FastMethod = 1\n'
            'FastExtrapolationPasses = 3.52\n'
            'FastExtrapolationHaloLimit = true\n'
            'AutoMask = 0\n'
            'LocalTone = 0.50\n'
            'LocalStructure = 1.00\n'
            'Intensity = 0.80\n'
            'EnvironmentColour = 1.00\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = present\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRResolutionScale = 0.75\n'
            'NRStyle = 2\n'
            'NRLookMode = 1\n'
            'NRPassesMode = fast\n'
            'NRLocalTone = 0.10\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationPasses = 2.48\n'
            'NRLookStrength = 1.46\n'
            'NRLookColour = 0.80\n'
            'NRLookDarken = 0.45\n'
            'NRLookBrighten = 0.90\n'
            'NRLookMidtones = 1.20\n'
            'NRLookTone = 0.80\n'
            'NRIntensity = 0.90\n'
            'NRLocalStructure = 1.10\n'
            'NRLookShadows = 1.15\n'
            'NRLookDetail = 0.85\n'
            'NRLookHaloBrightSide = 0.30\n'
            'NRLookHalo = 0.10\n'
            'NRLookHighlights = 0.79\n'
        ),
    },
    {
        "id": 'al-feibi-pbz-realistic',
        "category": 'pbz',
        "author": "Al菲比",
        "badgeZh": '写实',
        "badgeEn": 'Realistic',
        "modelTagZh": 'Small',
        "modelTagEn": 'Small',
        "titleZh": '影之刃零 · 单双层写实质感增强',
        "titleEn": 'Phantom Blade Zero · Dual-Layer Realistic',
        "subtitleZh": '《影之刃零》双层 Before 写实质感增强预设（wilsjo2 Before + RenoDX Before，新模型 Optimized-Ultra）',
        "subtitleEn": 'Realistic dual-Before preset for Phantom Blade Zero (wilsjo2 Before + RenoDX Before, Small Optimized-Ultra)',
        "summaryZh": 'ASI 画面 · CC_SMALL_FP8_OPTIMIZED · 2 个图层 · wilsjo2 (Before) + RenoDX (Before)',
        "summaryEn": 'ASI look · CC_SMALL_FP8_OPTIMIZED · 2 layers · wilsjo2 (Before) + RenoDX (Before)',
        "gameNoticeZh": '本预设为《影之刃零》特调，如果不是《影之刃零》，推荐尝试通用预设或其他预设。',
        "gameNoticeEn": 'This preset is tuned specifically for Phantom Blade Zero. If this is not Phantom Blade Zero, try a general preset or another preset instead.',
        "tipsZh": '分辨率与性能提示（原作者建议）：为兼顾中低配置流畅度，双层均运行在超分前（Before）且 NR 分辨率默认设为 0.75 / 0.85（帧数与画质均优于单层 Present 方案）；若显卡性能有富裕，可将两层 NR 分辨率重置回 1.0 获得更佳画面。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。',
        "tipsEn": 'Resolution & FPS tip (author note): Both layers run Before upscaling at 0.75 / 0.85 NR scale for higher FPS and better visuals than a single Present layer on mid/low-spec GPUs. If you have GPU headroom, reset both layers\' NR resolution scale to 1.0 for maximum image quality.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.',
        "requiredModels": ['CC_SMALL_FP8_OPTIMIZED.bin'],
        "iniSource": (
            '[Network]\n'
            'Model = CC_SMALL_FP8_OPTIMIZED\n'
            'Motion Without Depth = 1\n'
            'Resize History = 0\n'
            'Style Grade = 1\n'
            'History Precision = 16\n'
            '[CC_SMALL_FP8_OPTIMIZED]\n'
            'Layers = 3\n'
            '[CC_SILVER_AARDWOLD_OPTIMIZED]\n'
            'Layers = 3\n'
            '[Preprocess]\n'
            'Enabled = 0\n'
            '[RenoDX]\n'
            'Enabled = 1\n'
            'NeuralUplift = 1\n'
            '[HudFix]\n'
            'Mode = off\n'
            '[NRControl]\n'
            'Layers = 1\n'
            '[Layer1]\n'
            'Enabled = 1\n'
            'Processing = wilsjo2\n'
            'Placement = before\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'SpatialCompression = 1\n'
            'SpatialWorkX = 88.6\n'
            'SpatialWorkY = 88.3\n'
            'WorkingScale = 0.75\n'
            'PassesMode = fast\n'
            'FastMethod = 1\n'
            'LocalTone = 0.50\n'
            'Intensity = 0.83\n'
            'AutoMask = 0\n'
            'SkinStructure = -0.78\n'
            'FastExtrapolationPasses = 3.49\n'
            'SkinProtection = 1\n'
            'SkinDetail = 0.60\n'
            'SkinColour = 0.30\n'
            'LocalStructure = 1.05\n'
            'MaxRatio = 2.00\n'
            'ReplaceDetailStrength = 1.00\n'
            'FastExtrapolationHaloLimit = true\n'
            '[Layer2]\n'
            'Enabled = 1\n'
            'Processing = RenoDX\n'
            'Placement = before\n'
            'Network = CC_SMALL_FP8_OPTIMIZED\n'
            'NRResolutionScale = 0.85\n'
            'NRStyle = 2\n'
            'NRLocalTone = 0.28\n'
            'NRIntensity = 0.91\n'
            'NRLookMode = 1\n'
            'NRPassesMode = fast\n'
            'NRFastMethod = 1\n'
            'NRFastExtrapolationPasses = 3.38\n'
            'NRLookStrength = 1.48\n'
            'NRLookBrighten = 0.70\n'
            'NRLookDarken = 0.31\n'
            'NRLookShadows = 1.00\n'
            'NRLookMidtones = 0.75\n'
            'NRLookTone = 1.19\n'
            'NRLookHighlights = 0.60\n'
            'NRLookDetail = 0.80\n'
            'NRLookHaloBrightSide = 0.10\n'
            'NRLookHalo = 0.05\n'
            'NRFastExtrapolationHaloLimit = 1\n'
        ),
    },
)

def _layer_number(section_name: str) -> Optional[int]:
    if len(section_name) < 6 or not section_name[:5].casefold() == "layer":
        return None
    rest = section_name[5:]
    if not rest.isascii() or not rest.isdigit():
        return None
    num = int(rest)
    return num if num > 0 else None


def _extract_ini_models(ini_source: str) -> tuple[str, list[str]]:
    global_model = ""
    layers_enabled = False
    layer_models: dict[int, str] = {}
    layer_enabled: dict[int, bool] = {}
    sec = None
    lno = None
    for raw in (ini_source or "").splitlines():
        s = raw.strip()
        if not s or s[0] in ";#":
            continue
        hm = _HEADER_RE.match(s)
        if hm:
            sec_raw = hm.group(1).strip()
            sec = sec_raw.casefold()
            lno = _layer_number(sec_raw)
            if lno is not None:
                layer_models.pop(lno, None)
                layer_enabled.pop(lno, None)
            continue
        am = _ASSIGN_RE.match(s)
        if not am:
            continue
        key = am.group(2).strip().casefold()
        val = am.group(4).strip()
        if lno is not None:
            if key == "network":
                layer_models[lno] = "CC_SMALL_FP8_OPTIMIZED" if val.upper() == "CC_SMALL_FP8_EXPERIMENTAL" else val
            elif key == "enabled":
                layer_enabled[lno] = val.lower() not in ("0", "false", "no", "off")
        elif sec == "network" and key == "model":
            global_model = "CC_SMALL_FP8_OPTIMIZED" if val.upper() == "CC_SMALL_FP8_EXPERIMENTAL" else val
        elif sec == "nrcontrol" and key == "layers":
            layers_enabled = val.lower() in ("1", "true", "yes", "on")

    models: list[str] = []
    if global_model:
        fname = global_model + ".bin"
        if fname in _ALLOWED_REQUIRED_MODELS and fname not in models:
            models.append(fname)
    active_primary = ""
    if layer_models:
        active_layers = sorted(
            n for n in layer_models
            if (layers_enabled or n == min(layer_models)) and layer_enabled.get(n, True)
        )
        for n in active_layers:
            m = layer_models[n]
            if not active_primary and m:
                active_primary = m
            fname = m + ".bin"
            if fname in _ALLOWED_REQUIRED_MODELS and fname not in models:
                models.append(fname)
    primary = active_primary or global_model or "CC_SMALL_FP8_OPTIMIZED"
    if not models:
        fallback = primary + ".bin"
        models = [fallback if fallback in _ALLOWED_REQUIRED_MODELS else "CC_SMALL_FP8_OPTIMIZED.bin"]
    return primary, models


def _load_filter_presets() -> tuple[dict, ...]:
    sources = json.loads(Path(__file__).with_name("web").joinpath("filter-presets.json").read_text(encoding="utf-8"))
    entries = []
    for source in sources:
        model, req_models = _extract_ini_models(source.get("iniSource", ""))
        entries.append({
            "author": "Al菲比",
            "badgeZh": "通用",
            "badgeEn": "General",
            "modelTagZh": "Small",
            "modelTagEn": "Small",
            "subtitleZh": "",
            "subtitleEn": "",
            "summaryZh": model,
            "summaryEn": model,
            "gameNoticeZh": "",
            "gameNoticeEn": "",
            "tipsZh": "",
            "tipsEn": "",
            "requiredModels": tuple(req_models),
            **source,
        })
    return tuple(entries)


_ALLOWED_REQUIRED_MODELS = frozenset({
    "CC_SMALL_FP8_OPTIMIZED.bin",
    "CC_SILVER_AARDWOLD_OPTIMIZED.bin",
    "CC_SMALL_FP8.bin",
    "CC_SILVER_AARDWOLD.bin",
})
PRESETS += _load_filter_presets()
_BY_ID = {p["id"]: p for p in PRESETS}
BASE_REVISION = 2026122301

_CF_KEY_RE = re.compile(r"^[A-Za-z0-9_.-]{1,64}$", re.ASCII)
_CF_NUM_RE = re.compile(r"^[+-]?(?:[0-9]+(?:\.[0-9]+)?|\.[0-9]+)$", re.ASCII)
_DOTNET_DECIMAL_MAX = Decimal("79228162514264337593543950335")
_DISALLOWED_CF_PRESET_KEYS = frozenset({
    "language",
    "cjkfontpath",
    "autoapplypreset",
    "lutpath",
    "shaderdump",
    "shaderhotreload",
    "perflog",
    "gputiming",
    "hdrhistogram",
    "debugview",
    "huddebug",
})

_PRESET_ID_RE = re.compile(r"^[a-z0-9][a-z0-9-]{1,63}$")
_CATEGORY_ID_RE = re.compile(r"^[a-z0-9][a-z0-9-]{0,31}$")
_ALLOWED_INI_SECTIONS = frozenset({
    "network", "cc_small_fp8_optimized", "cc_silver_aardwold_optimized",
    "preprocess", "renodx", "wilsjo2", "hudfix", "nrcontrol",
    "layer1", "layer2", "layer3", "layer4", "layer5", "layer6", "layer7", "layer8",
})
_OVERLAY_CACHE: dict = {}


def _validate_ini_source(src: str) -> bool:
    if not isinstance(src, str) or not src.strip() or len(src.encode("utf-8", errors="ignore")) > 32768:
        return False
    if "\x00" in src:
        return False
    seen_section = False
    for raw in src.splitlines():
        if any(ord(ch) < 0x20 and ch not in ("\t",) for ch in raw):
            return False
        s = raw.strip()
        if not s or s[0] in ";#":
            continue
        hm = _HEADER_RE.match(s)
        if hm:
            sec = hm.group(1).strip().casefold()
            if sec not in _ALLOWED_INI_SECTIONS:
                return False
            seen_section = True
            continue
        if not seen_section or not _ASSIGN_RE.match(s):
            return False
    return seen_section


def _is_safe_cf_value(value: str) -> bool:
    if not value or len(value) > 32:
        return False
    if value.lower() in ("true", "false"):
        return True
    if not _CF_NUM_RE.match(value):
        return False
    try:
        num = Decimal(value)
    except InvalidOperation:
        return False
    return num.is_finite() and num.copy_abs() <= _DOTNET_DECIMAL_MAX


def _validate_camera_filters_ini(src: Optional[str]) -> bool:
    if not src:
        return True
    if not isinstance(src, str) or not src.strip() or len(src.encode("utf-8", errors="ignore")) > 16384:
        return False
    if "\x00" in src:
        return False
    in_section = False
    kv_count = 0
    for raw in src.splitlines():
        if any(ord(ch) < 0x20 and ch not in ("\t",) for ch in raw):
            return False
        s = raw.strip()
        if not s or s[0] in ";#":
            continue
        hm = _HEADER_RE.match(s)
        if hm:
            if hm.group(1).strip().casefold() != "camerafilters":
                return False
            in_section = True
            continue
        if not in_section:
            return False
        am = _ASSIGN_RE.match(s)
        if not am:
            return False
        key = am.group(2).strip()
        val = am.group(4).strip()
        if not _CF_KEY_RE.match(key) or key.casefold() in _DISALLOWED_CF_PRESET_KEYS:
            return False
        if not _is_safe_cf_value(val):
            return False
        kv_count += 1
    return kv_count > 0


def _decode_ini_bytes_auto(raw: bytes) -> str:
    if not raw:
        return ""
    try:
        if raw.startswith(b"\xff\xfe"):
            return raw[2:].decode("utf-16-le", errors="strict")
        if raw.startswith(b"\xfe\xff"):
            return raw[2:].decode("utf-16-be", errors="strict")
        if raw.startswith(b"\xef\xbb\xbf"):
            return raw[3:].decode("utf-8", errors="strict")
        return raw.decode("utf-8", errors="strict")
    except UnicodeDecodeError as exc:
        raise ValueError("Invalid or unsupported encoding in CameraFilters.ini") from exc


def apply_camera_filters_bytes(existing: Optional[bytes], preset_cf_ini: str) -> bytes:
    """Merge preset ``[CameraFilters]`` keys while preserving user keys and other sections; output UTF-16 LE BOM CRLF."""
    pairs: list[tuple[str, str]] = []
    lookup: dict[str, str] = {}
    in_sec = False
    for raw in (preset_cf_ini or "").splitlines():
        s = raw.strip()
        if not s or s[0] in ";#":
            continue
        hm = _HEADER_RE.match(s)
        if hm:
            in_sec = hm.group(1).strip().casefold() == "camerafilters"
            continue
        if not in_sec:
            continue
        am = _ASSIGN_RE.match(s)
        if not am:
            continue
        key = am.group(2).strip()
        val = am.group(4).strip()
        kl = key.casefold()
        if kl in _DISALLOWED_CF_PRESET_KEYS or not _is_safe_cf_value(val):
            continue
        if kl not in lookup:
            pairs.append((key, kl))
        lookup[kl] = val

    existing_text = _decode_ini_bytes_auto(existing or b"")
    if not existing_text:
        out = ["[CameraFilters]"] + [f"{k}={lookup[kl]}" for k, kl in pairs]
    else:
        out = []
        written: set[str] = set()
        has_section = False
        in_section = False
        insert_at: Optional[int] = None
        for raw in existing_text.replace("\r\n", "\n").replace("\r", "\n").splitlines():
            trimmed = raw.strip()
            hm = _HEADER_RE.match(trimmed) if trimmed else None
            if hm:
                if in_section and insert_at is None:
                    insert_at = len(out)
                in_section = hm.group(1).strip().casefold() == "camerafilters"
                if in_section:
                    has_section = True
                out.append(raw)
                continue
            if in_section and trimmed and trimmed[0] not in ";#" and "=" in raw:
                key = raw.split("=", 1)[0].strip()
                kl = key.casefold()
                if kl not in _DISALLOWED_CF_PRESET_KEYS and kl in lookup:
                    out.append(f"{key}={lookup[kl]}")
                    written.add(kl)
                    continue
            out.append(raw)
        if not has_section:
            header = ["[CameraFilters]"] + [f"{k}={lookup[kl]}" for k, kl in pairs]
            if out and out[-1]:
                header.append("")
            out = header + out
        else:
            pending = [f"{k}={lookup[kl]}" for k, kl in pairs if kl not in written]
            if pending:
                if insert_at is None:
                    while out and not out[-1].strip():
                        out.pop()
                    out.extend(pending)
                else:
                    back = insert_at
                    while back > 0 and not out[back - 1].strip():
                        back -= 1
                    out[back:back] = pending

    return ("\r\n".join(out) + "\r\n").encode("utf-16")


def validate_overlay(doc: dict) -> Optional[dict]:
    """Strictly validate a downloaded ``presets-overlay.json`` payload. Returns normalized dict or ``None``."""
    if not isinstance(doc, dict) or doc.get("schema") != 1:
        return None
    try:
        rev = int(doc.get("revision") or 0)
    except (TypeError, ValueError):
        return None
    if rev < BASE_REVISION:
        return None

    raw_cats = doc.get("categories") or []
    raw_presets = doc.get("presets") or []
    if not isinstance(raw_cats, list) or not isinstance(raw_presets, list):
        return None
    if len(raw_cats) > 50 or len(raw_presets) > 100:
        return None

    valid_cat_ids = {c["id"] for c in CATEGORIES if c["id"] != "all"}
    cats = []
    for c in raw_cats:
        if not isinstance(c, dict):
            return None
        cid = str(c.get("id") or "").strip().lower()
        if cid == "all" or not _CATEGORY_ID_RE.match(cid):
            return None
        lzh = str(c.get("labelZh") or "").strip()
        len_ = str(c.get("labelEn") or "").strip()
        if not lzh or not len_ or len(lzh) > 64 or len(len_) > 64:
            return None
        cats.append({"id": cid, "labelZh": lzh, "labelEn": len_})
        valid_cat_ids.add(cid)

    app_ids = {}
    raw_appids = doc.get("appIds") or {}
    if not isinstance(raw_appids, dict) or len(raw_appids) > 200:
        return None
    for k, v in raw_appids.items():
        ks = str(k).strip()
        vs = str(v).strip().lower()
        if ks.isdigit() and vs in valid_cat_ids:
            app_ids[ks] = vs

    exes = {}
    raw_exes = doc.get("exes") or {}
    if not isinstance(raw_exes, dict) or len(raw_exes) > 200:
        return None
    for k, v in raw_exes.items():
        ks = str(k).strip().casefold()
        vs = str(v).strip().lower()
        if ks.endswith(".exe") and "/" not in ks and "\\" not in ks and vs in valid_cat_ids:
            exes[ks] = vs

    tokens = []
    raw_tokens = doc.get("tokens") or []
    if not isinstance(raw_tokens, list) or len(raw_tokens) > 200:
        return None
    for item in raw_tokens:
        if isinstance(item, list) and len(item) == 2:
            tok = str(item[0]).strip().casefold()
            cat = str(item[1]).strip().lower()
            if len(tok) >= 2 and len(tok) <= 64 and cat in valid_cat_ids:
                tokens.append((tok, cat))

    merged_presets = []
    for p in raw_presets:
        if not isinstance(p, dict):
            return None
        pid = str(p.get("id") or "").strip().lower()
        cat = str(p.get("category") or "").strip().lower()
        if not _PRESET_ID_RE.match(pid) or cat == "all" or cat not in valid_cat_ids:
            return None
        req_models = p.get("requiredModels")
        if not isinstance(req_models, list) or not req_models or any(m not in _ALLOWED_REQUIRED_MODELS for m in req_models):
            return None
        ini_src = p.get("iniSource")
        if not _validate_ini_source(ini_src):
            return None
        cf_ini = p.get("cameraFiltersIni")
        if cf_ini is not None and not isinstance(cf_ini, str):
            return None
        if cf_ini and not _validate_camera_filters_ini(cf_ini):
            return None
        tzh = str(p.get("titleZh") or "").strip()
        ten = str(p.get("titleEn") or "").strip()
        if not tzh or not ten:
            return None
        merged_entry = {
            "id": pid,
            "category": cat,
            "author": str(p.get("author") or "Al菲比").strip()[:48],
            "badgeZh": str(p.get("badgeZh") or "").strip()[:32],
            "badgeEn": str(p.get("badgeEn") or "").strip()[:32],
            "modelTagZh": str(p.get("modelTagZh") or "").strip()[:32],
            "modelTagEn": str(p.get("modelTagEn") or "").strip()[:32],
            "titleZh": tzh[:96],
            "titleEn": ten[:96],
            "subtitleZh": str(p.get("subtitleZh") or "").strip()[:160],
            "subtitleEn": str(p.get("subtitleEn") or "").strip()[:160],
            "summaryZh": str(p.get("summaryZh") or "").strip()[:160],
            "summaryEn": str(p.get("summaryEn") or "").strip()[:160],
            "gameNoticeZh": str(p.get("gameNoticeZh") or "").strip()[:240],
            "gameNoticeEn": str(p.get("gameNoticeEn") or "").strip()[:240],
            "tipsZh": str(p.get("tipsZh") or "").strip()[:1500],
            "tipsEn": str(p.get("tipsEn") or "").strip()[:1500],
            "requiredModels": tuple(req_models),
            "iniSource": ini_src,
        }
        if cf_ini and cf_ini.strip():
            merged_entry["cameraFiltersIni"] = cf_ini
        merged_presets.append(merged_entry)

    return {
        "revision": rev,
        "categories": cats,
        "appIds": app_ids,
        "exes": exes,
        "tokens": tokens,
        "presets": merged_presets,
    }


def _load_overlay(overlay_path: Optional[Path]) -> Optional[dict]:
    if not overlay_path:
        return None
    p = Path(overlay_path)
    try:
        if p.is_symlink() or not p.is_file():
            return None
        st = p.stat()
        if st.st_size > 512 * 1024:
            return None
        key = str(p)
        cached = _OVERLAY_CACHE.get(key)
        if cached and cached[0] == (st.st_mtime_ns, st.st_size):
            return cached[1]
        doc = json.loads(p.read_text(encoding="utf-8"))
        val = validate_overlay(doc)
        _OVERLAY_CACHE[key] = ((st.st_mtime_ns, st.st_size), val)
        return val
    except (OSError, ValueError):
        return None


def _merged_presets(overlay_path: Optional[Path] = None) -> tuple[list[dict], dict[str, dict]]:
    ov = _load_overlay(overlay_path)
    if not ov or not ov["presets"]:
        return list(PRESETS), _BY_ID
    by_id = dict(_BY_ID)
    order = [p["id"] for p in PRESETS]
    for p in ov["presets"]:
        if p["id"] not in by_id:
            order.append(p["id"])
        original = _BY_ID.get(p["id"], {})
        tier = {k: original[k] for k in ("tierZh", "tierEn") if k in original}
        by_id[p["id"]] = {**p, **tier}
    return [by_id[pid] for pid in order], by_id


def detect_category(game: Optional[dict], overlay_path: Optional[Path] = None) -> str:
    """Fast O(1) AppID/EXE lookup with lightweight literal path/title fallback (returns '' if unmatched)."""
    if not game:
        return ""
    ov = _load_overlay(overlay_path)
    app_map = dict(_APPID_TO_CATEGORY)
    exe_map = dict(_EXE_TO_CATEGORY)
    tok_list = list(_PATH_AND_TITLE_TOKENS)
    if ov:
        app_map.update(ov["appIds"])
        exe_map.update(ov["exes"])
        tok_list.extend(ov["tokens"])
    appid = str(game.get("appid") or "").strip()
    if not appid:
        gid = str(game.get("id") or "").strip()
        if gid.lower().startswith("steam:"):
            appid = gid[6:].strip()
    if appid and appid in app_map:
        return app_map[appid]
    exe = str(game.get("exe") or "").strip()
    if exe:
        exe_name = os.path.basename(exe.replace("\\", "/")).casefold()
        if exe_name in exe_map:
            return exe_map[exe_name]
    hay = "\n".join(
        part.replace("\\", "/").casefold()
        for part in (
            exe,
            str(game.get("exeDir") or ""),
            str(game.get("installDir") or ""),
            str(game.get("gameDir") or ""),
            str(game.get("rootDir") or ""),
            str(game.get("name") or ""),
        )
        if part
    )
    if not hay:
        return ""
    for token, cat in tok_list:
        if token in hay:
            return cat
    return ""


def get_preset(preset_id: str, overlay_path: Optional[Path] = None) -> Optional[dict]:
    _, by_id = _merged_presets(overlay_path)
    return by_id.get((preset_id or "").strip())


def public_preset(preset: dict) -> dict:
    return {
        "id": preset["id"],
        "category": preset["category"],
        "author": preset["author"],
        "badgeZh": preset["badgeZh"],
        "badgeEn": preset["badgeEn"],
        "modelTagZh": preset["modelTagZh"],
        "modelTagEn": preset["modelTagEn"],
        "titleZh": preset["titleZh"],
        "titleEn": preset["titleEn"],
        "subtitleZh": preset["subtitleZh"],
        "subtitleEn": preset["subtitleEn"],
        "summaryZh": preset["summaryZh"],
        "summaryEn": preset["summaryEn"],
        "gameNoticeZh": preset["gameNoticeZh"],
        "gameNoticeEn": preset["gameNoticeEn"],
        "tipsZh": preset["tipsZh"],
        "tipsEn": preset["tipsEn"],
        "requiredModels": list(preset["requiredModels"]),
        "tierZh": preset.get("tierZh"),
        "tierEn": preset.get("tierEn"),
        "hasCameraFilters": bool((preset.get("cameraFiltersIni") or "").strip()),
    }


def public_list(overlay_path: Optional[Path] = None) -> list[dict]:
    items, _ = _merged_presets(overlay_path)
    return [public_preset(p) for p in items]


def public_categories(overlay_path: Optional[Path] = None) -> list[dict]:
    out = [dict(c) for c in CATEGORIES]
    ov = _load_overlay(overlay_path)
    if ov and ov["categories"]:
        seen = {c["id"] for c in out}
        for c in ov["categories"]:
            if c["id"] not in seen:
                out.append(dict(c))
                seen.add(c["id"])
    return out


def _parse_preset_source(ini_source: str):
    """Parse a built-in preset's INI source into ordered global section entries and numbered layer entries."""
    by_section: dict[str, tuple[str, list[tuple[str, str]]]] = {}
    layers: dict[int, list[tuple[str, str]]] = {}
    section = None
    layer_no = None
    for raw in ini_source.splitlines():
        line = raw.strip()
        if not line or line[0] in ";#":
            continue
        hm = _HEADER_RE.match(line)
        if hm:
            section = hm.group(1).strip()
            layer_no = _layer_number(section)
            if layer_no is not None:
                layers[layer_no] = []
            continue
        if section is None:
            continue
        am = _ASSIGN_RE.match(line)
        if not am:
            continue
        key, value = am.group(2).strip(), am.group(4).strip()
        if layer_no is not None:
            if key.casefold() in _LAYER_FIELDS:
                if key.casefold() == "network" and value.upper() == "CC_SMALL_FP8_EXPERIMENTAL":
                    value = "CC_SMALL_FP8_OPTIMIZED"
                layers[layer_no].append((key, value))
        else:
            sec_low = section.casefold()
            if sec_low == "network" and key.casefold() == "model" and value.upper() == "CC_SMALL_FP8_EXPERIMENTAL":
                value = "CC_SMALL_FP8_OPTIMIZED"
            if (sec_low, key.casefold()) in _GLOBAL_FIELDS:
                if sec_low not in by_section:
                    by_section[sec_low] = (section, [])
                by_section[sec_low][1].append((key, value))
    # Migrate legacy [Network] OptimizedLayers -> [CC_SILVER_AARDWOLD_OPTIMIZED] Layers
    if "network" in by_section:
        sec_name, items = by_section["network"]
        opt_val = None
        kept = []
        for k, v in items:
            if k.casefold() == "optimizedlayers":
                opt_val = v
            else:
                kept.append((k, v))
        by_section["network"] = (sec_name, kept)
        if opt_val is not None:
            silver_sec = "cc_silver_aardwold_optimized"
            has_silver_layers = silver_sec in by_section and any(k.casefold() == "layers" for k, _ in by_section[silver_sec][1])
            if not has_silver_layers:
                if silver_sec not in by_section:
                    by_section[silver_sec] = ("CC_SILVER_AARDWOLD_OPTIMIZED", [])
                by_section[silver_sec][1].append(("Layers", opt_val))
    return by_section, layers


def apply_preset_bytes(existing: bytes, preset: dict) -> bytes:
    """Apply ``preset`` onto an existing ``dlssnr-amd.ini`` byte buffer without touching user hotkeys or comments."""
    if existing.startswith(b"\xef\xbb\xbf"):
        existing = existing[3:]
    text = existing.decode("utf-8", errors="surrogateescape")
    nl = "\r\n" if "\r\n" in text else "\n"
    by_section, layers = _parse_preset_source(preset["iniSource"])
    remaining = {k: (v[0], list(v[1])) for k, v in by_section.items()}
    spatial_compression_scopes = {
        layer for layer, entries in layers.items()
        if any(key.casefold() == _SPATIAL_COMPRESSION for key, _ in entries)
    }
    if any(key.casefold() == _SPATIAL_COMPRESSION for key, _ in by_section.get("renodx", ("", []))[1]):
        spatial_compression_scopes.add(0)

    out: list[str] = []
    layer_locals: dict[int, list[str]] = {}
    section: Optional[str] = None
    in_layer = False
    layer_no = 0

    for raw in text.splitlines(True):
        stripped = raw.rstrip("\r\n")
        ending = raw[len(stripped):]
        hm = _HEADER_RE.match(stripped)
        if hm:
            section = hm.group(1).strip()
            lno = _layer_number(section)
            if lno is not None:
                in_layer = True
                layer_no = lno
                layer_locals[layer_no] = []
                continue
            in_layer = False
            out.append(stripped + (ending or nl))
            sec_low = section.casefold()
            if sec_low in remaining:
                _, entries = remaining.pop(sec_low)
                for key, val in entries:
                    out.append("%s=%s%s" % (key, val, nl))
            continue

        if in_layer:
            am = _ASSIGN_RE.match(stripped)
            if am:
                key = am.group(2).strip().casefold()
                if key not in _LAYER_FIELDS or (key == _SPATIAL_COMPRESSION and layer_no not in spatial_compression_scopes):
                    layer_locals[layer_no].append(raw)
            else:
                layer_locals[layer_no].append(raw)
            continue

        if section is not None:
            am = _ASSIGN_RE.match(stripped)
            if am:
                key = am.group(2).strip().casefold()
                if (section.casefold(), key) in _GLOBAL_FIELDS and (key != _SPATIAL_COMPRESSION or 0 in spatial_compression_scopes):
                    out.append(";" + stripped + (ending or nl))
                    continue

        out.append(raw)

    if out and not out[-1].endswith(("\n", "\r")):
        out.append(nl)

    for _, (sec_name, entries) in remaining.items():
        out.append("[%s]%s" % (sec_name, nl))
        for key, val in entries:
            out.append("%s=%s%s" % (key, val, nl))

    for num in sorted(set(layer_locals.keys()) | set(layers.keys())):
        locals_list = layer_locals.get(num, [])
        if num not in layers:
            if not locals_list:
                continue
            out.append("; [Layer%d] retired; local settings kept (inactive)%s" % (num, nl))
            for raw in locals_list:
                line = "; " + raw
                if not line.endswith(("\n", "\r")):
                    line += nl
                out.append(line)
            continue
        out.append("[Layer%d]%s" % (num, nl))
        for raw in locals_list:
            line = raw
            if not line.endswith(("\n", "\r")):
                line += nl
            out.append(line)
        for key, val in layers[num]:
            out.append("%s=%s%s" % (key, val, nl))

    return "".join(out).encode("utf-8", errors="surrogateescape")


def missing_models(game_dir: Path, preset: dict) -> list[str]:
    model_dir = Path(game_dir) / "dlssnr-amd"
    return [name for name in preset["requiredModels"] if not (model_dir / name).is_file()]


def apply_preset_to_game(game_dir: Path, preset_id: str, overlay_path: Optional[Path] = None) -> dict:
    """Atomically back up and update ``<game_dir>/dlssnr-amd.ini`` (and optional ``CameraFilters.ini``) with rollback."""
    preset = get_preset(preset_id, overlay_path=overlay_path)
    if preset is None:
        raise ValueError("unknown preset: %s" % preset_id)
    game = Path(game_dir)
    target = game / "dlssnr-amd.ini"
    if not target.is_file() or target.is_symlink():
        raise FileNotFoundError("dlssnr-amd.ini not found in %s" % game)

    # Phase 1: preflight and prepare ALL target bytes before writing anything.
    original = target.read_bytes()
    updated = apply_preset_bytes(original, preset)

    cf_ini = (preset.get("cameraFiltersIni") or "").strip()
    cf_target: Optional[Path] = None
    cf_existing: Optional[bytes] = None
    cf_updated: Optional[bytes] = None
    if cf_ini:
        cf_target = game / "CameraFilters.ini"
        if cf_target.is_symlink() or cf_target.is_dir():
            raise ValueError("Refusing to write symlink or directory CameraFilters.ini")
        if cf_target.is_file():
            cf_existing = cf_target.read_bytes()
        cf_updated = apply_camera_filters_bytes(cf_existing, cf_ini)

    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S-%f")[:-3]
    backup_name = "dlssnr-amd.ini.bak-%s-%s" % (stamp, secrets.token_hex(4))
    backup_path = game / backup_name
    cf_backup_name: Optional[str] = None
    cf_backup_path: Optional[Path] = None

    def _write_temp(prefix: str, data: bytes) -> str:
        fd, path = tempfile.mkstemp(dir=str(game), prefix=prefix)
        try:
            with os.fdopen(fd, "wb") as f:
                f.write(data)
                f.flush()
                os.fsync(f.fileno())
            return path
        except Exception:
            try:
                os.unlink(path)
            except OSError:
                pass
            raise

    tmp_bak: Optional[str] = None
    tmp_cb: Optional[str] = None
    tmp_nr: Optional[str] = None
    tmp_cf: Optional[str] = None
    rb_tmp: Optional[str] = None
    nr_committed = False
    try:
        # Phase 2: write backups and stage BOTH target temp files before replacing either target.
        tmp_bak = _write_temp(".dlssnr-bak-", original)
        tmp_nr = _write_temp(".dlssnr-stage-", updated)
        if cf_existing is not None:
            cf_backup_name = "CameraFilters.ini.bak-%s-%s" % (stamp, secrets.token_hex(4))
            cf_backup_path = game / cf_backup_name
            tmp_cb = _write_temp(".cf-bak-", cf_existing)
        if cf_updated is not None:
            tmp_cf = _write_temp(".cf-stage-", cf_updated)

        os.replace(tmp_bak, backup_path)
        tmp_bak = None
        if tmp_cb is not None and cf_backup_path is not None:
            os.replace(tmp_cb, cf_backup_path)
            tmp_cb = None

        # Phase 3: commit NR, then CF; roll back NR if CF replacement fails.
        os.replace(tmp_nr, target)
        tmp_nr = None
        nr_committed = True
        if tmp_cf is not None and cf_target is not None:
            try:
                os.replace(tmp_cf, cf_target)
                tmp_cf = None
            except Exception as cf_exc:
                if nr_committed:
                    try:
                        rb_tmp = _write_temp(".dlssnr-rollback-", original)
                        os.replace(rb_tmp, target)
                        rb_tmp = None
                    except Exception as rb_exc:
                        raise IOError(
                            f"CameraFilters.ini update failed and dlssnr-amd.ini rollback failed (backup: {backup_name})"
                        ) from rb_exc
                raise cf_exc
    finally:
        for leftover in (tmp_bak, tmp_cb, tmp_nr, tmp_cf, rb_tmp):
            if leftover:
                try:
                    os.unlink(leftover)
                except OSError:
                    pass

    cf_applied = cf_updated is not None
    cf_missing_plugin = cf_applied and not (game / "OptiScaler" / "plugins" / "CameraFilters.asi").is_file()
    return {
        "backup": backup_name,
        "cameraFiltersBackup": cf_backup_name,
        "preset": public_preset(preset),
        "missingModels": missing_models(game, preset),
        "cameraFiltersApplied": cf_applied,
        "cameraFiltersMissingPlugin": cf_missing_plugin,
    }
