using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;

namespace OptScalerNR.Launcher
{
    public sealed class PresetCategory
    {
        public readonly string Id;
        public readonly string LabelZh;
        public readonly string LabelEn;

        public PresetCategory(string id, string labelZh, string labelEn)
        {
            Id = id;
            LabelZh = labelZh;
            LabelEn = labelEn;
        }
    }

    public sealed class BuiltInAsiPreset
    {
        public readonly string Id;
        public readonly string Category;
        public readonly string Author;
        public readonly string BadgeZh;
        public readonly string BadgeEn;
        public readonly string ModelTagZh;
        public readonly string ModelTagEn;
        public readonly string TitleZh;
        public readonly string TitleEn;
        public readonly string SubtitleZh;
        public readonly string SubtitleEn;
        public readonly string GameNoticeZh;
        public readonly string GameNoticeEn;
        public readonly string TipsZh;
        public readonly string TipsEn;
        public readonly string IniSource;
        public readonly string TierZh;
        public readonly string TierEn;
        public readonly string CameraFiltersIni;
        string _shareCode;

        public string Tag { get { return BuiltInAsiPresets.TagPrefix + Id; } }
        public bool HasCameraFilters { get { return !string.IsNullOrWhiteSpace(CameraFiltersIni); } }

        public BuiltInAsiPreset(
            string id, string category, string author,
            string badgeZh, string badgeEn,
            string modelTagZh, string modelTagEn,
            string titleZh, string titleEn,
            string subtitleZh, string subtitleEn,
            string gameNoticeZh, string gameNoticeEn,
            string tipsZh, string tipsEn,
            string iniSource, string tierZh = null, string tierEn = null,
            string cameraFiltersIni = null)
        {
            Id = id;
            Category = category ?? "universal";
            Author = author;
            BadgeZh = badgeZh ?? "";
            BadgeEn = badgeEn ?? "";
            ModelTagZh = modelTagZh ?? "";
            ModelTagEn = modelTagEn ?? "";
            TitleZh = titleZh;
            TitleEn = titleEn;
            SubtitleZh = subtitleZh;
            SubtitleEn = subtitleEn;
            GameNoticeZh = gameNoticeZh ?? "";
            GameNoticeEn = gameNoticeEn ?? "";
            TipsZh = tipsZh ?? "";
            TipsEn = tipsEn ?? "";
            IniSource = iniSource;
            TierZh = tierZh;
            TierEn = tierEn;
            CameraFiltersIni = string.IsNullOrWhiteSpace(cameraFiltersIni) ? null : cameraFiltersIni;
        }

        public string DropdownLabel(bool chinese)
        {
            return (chinese ? "[预设] " + TitleZh : "[Preset] " + TitleEn) + " (" + Author + ")";
        }

        public string GetShareCode()
        {
            if (_shareCode == null)
                _shareCode = MochizukiShareCode.Encode(Encoding.UTF8.GetBytes(IniSource), null, Author + " - " + TitleZh);
            return _shareCode;
        }
    }

    public static class BuiltInAsiPresets
    {
        public const string TagPrefix = "builtin:";

        public static readonly PresetCategory[] Categories = new PresetCategory[]
        {
            new PresetCategory("all", "全部", "All"),
            new PresetCategory("universal", "通用", "General"),
            new PresetCategory("wuwa", "鸣潮", "Wuthering Waves"),
            new PresetCategory("nte", "异环", "NTE"),
            new PresetCategory("cp2077", "赛博朋克 2077", "Cyberpunk 2077"),
            new PresetCategory("fh6", "地平线 6", "Forza Horizon 6"),
            new PresetCategory("wwm", "燕云十六声", "Where Winds Meet"),
            new PresetCategory("fallendoll", "堕落玩偶", "Fallen Doll"),
            new PresetCategory("witcher3", "巫师 3", "The Witcher 3"),
            new PresetCategory("pbz", "影之刃零", "Phantom Blade Zero"),
            new PresetCategory("silver-palace", "白银之城", "Silver Palace"),
            new PresetCategory("stellar-blade", "剑星", "Stellar Blade"),
            new PresetCategory("crimson-desert", "红色沙漠", "Crimson Desert")
        };

        // O(1) lookup tables for exact Steam AppIDs and game-exclusive EXE names (CN + Global).
        // Generic UE names like Client-Win64-Shipping.exe are deliberately excluded from ExeToCategory
        // so unrelated UE games never false-match.
        static readonly Dictionary<string, string> AppIdToCategory = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "3513350", "wuwa" },
            { "4508340", "nte" },
            { "1091500", "cp2077" },
            { "2483190", "fh6" },
            { "3564740", "wwm" },
            { "3804320", "wwm" },
            { "1685960", "fallendoll" },
            { "1810920", "fallendoll" },
            { "292030", "witcher3" },
            { "4115450", "pbz" },
            { "3489700", "stellar-blade" },
            { "3321460", "crimson-desert" }
        };

        static readonly Dictionary<string, string> ExeToCategory = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ht-win64-shipping.exe", "nte" },
            { "cyberpunk2077.exe", "cp2077" },
            { "forzahorizon6.exe", "fh6" },
            { "forzahorizon6_loader.exe", "fh6" },
            { "wwm.exe", "wwm" },
            { "yysls.exe", "wwm" },
            { "fallendoll-win64-shipping.exe", "fallendoll" },
            { "fallendoll.exe", "fallendoll" },
            { "fallendolllauncher.exe", "fallendoll" },
            { "witcher3.exe", "witcher3" },
            { "pbz.exe", "pbz" },
            { "pbz-win64-shipping.exe", "pbz" },
            { "silverpalaceclient-win64-shipping.exe", "silver-palace" },
            { "sb-win64-shipping.exe", "stellar-blade" },
            { "crimsondesert.exe", "crimson-desert" }
        };

        // Compact literal fallback tokens scanned only when AppID and unique EXE both miss.
        static readonly KeyValuePair<string, string>[] PathAndTitleTokens = new KeyValuePair<string, string>[]
        {
            new KeyValuePair<string, string>("wuthering waves", "wuwa"),
            new KeyValuePair<string, string>("wutheringwaves", "wuwa"),
            new KeyValuePair<string, string>("鸣潮", "wuwa"),
            new KeyValuePair<string, string>("鳴潮", "wuwa"),
            new KeyValuePair<string, string>("silver palace", "silver-palace"),
            new KeyValuePair<string, string>("silverpalace", "silver-palace"),
            new KeyValuePair<string, string>("白银之城", "silver-palace"),
            new KeyValuePair<string, string>("白銀之城", "silver-palace"),
            new KeyValuePair<string, string>("neverness to everness", "nte"),
            new KeyValuePair<string, string>("nevernesstoeverness", "nte"),
            new KeyValuePair<string, string>("neverness-to-everness", "nte"),
            new KeyValuePair<string, string>("异环", "nte"),
            new KeyValuePair<string, string>("異環", "nte"),
            new KeyValuePair<string, string>("\\ht\\binaries\\win64", "nte"),
            new KeyValuePair<string, string>("cyberpunk 2077", "cp2077"),
            new KeyValuePair<string, string>("cyberpunk2077", "cp2077"),
            new KeyValuePair<string, string>("赛博朋克", "cp2077"),
            new KeyValuePair<string, string>("電馭叛客", "cp2077"),
            new KeyValuePair<string, string>("forza horizon 6", "fh6"),
            new KeyValuePair<string, string>("forzahorizon6", "fh6"),
            new KeyValuePair<string, string>("地平线6", "fh6"),
            new KeyValuePair<string, string>("地平线 6", "fh6"),
            new KeyValuePair<string, string>("where winds meet", "wwm"),
            new KeyValuePair<string, string>("wherewindsmeet", "wwm"),
            new KeyValuePair<string, string>("燕云十六声", "wwm"),
            new KeyValuePair<string, string>("燕雲十六聲", "wwm"),
            new KeyValuePair<string, string>("yysls", "wwm"),
            new KeyValuePair<string, string>("fallen doll", "fallendoll"),
            new KeyValuePair<string, string>("fallendoll", "fallendoll"),
            new KeyValuePair<string, string>("operation lovecraft", "fallendoll"),
            new KeyValuePair<string, string>("堕落玩偶", "fallendoll"),
            new KeyValuePair<string, string>("墮落玩偶", "fallendoll"),
            new KeyValuePair<string, string>("the witcher 3", "witcher3"),
            new KeyValuePair<string, string>("witcher 3", "witcher3"),
            new KeyValuePair<string, string>("witcher3", "witcher3"),
            new KeyValuePair<string, string>("巫师3", "witcher3"),
            new KeyValuePair<string, string>("巫师 3", "witcher3"),
            new KeyValuePair<string, string>("巫師3", "witcher3"),
            new KeyValuePair<string, string>("巫師 3", "witcher3"),
            new KeyValuePair<string, string>("phantom blade zero", "pbz"),
            new KeyValuePair<string, string>("phantombladezero", "pbz"),
            new KeyValuePair<string, string>("影之刃零", "pbz"),
            new KeyValuePair<string, string>("stellar blade", "stellar-blade"),
            new KeyValuePair<string, string>("stellarblade", "stellar-blade"),
            new KeyValuePair<string, string>("剑星", "stellar-blade"),
            new KeyValuePair<string, string>("劍星", "stellar-blade"),
            new KeyValuePair<string, string>("crimson desert", "crimson-desert"),
            new KeyValuePair<string, string>("crimsondesert", "crimson-desert"),
            new KeyValuePair<string, string>("红色沙漠", "crimson-desert"),
            new KeyValuePair<string, string>("紅色沙漠", "crimson-desert")
        };

        static readonly BuiltInAsiPreset[] OriginalPresets = new BuiltInAsiPreset[]
        {
            new BuiltInAsiPreset(
                "al-feibi-general-new",
                "universal",
                "Al菲比",
                "通用", "General",
                "Small", "Small",
                "通用 · 单双层参数（新模型）",
                "General · Dual-Layer (New Model)",
                "多游戏通用双层预设（双层 wilsjo2，新模型 Optimized-Ultra）",
                "General-purpose dual-layer preset (dual wilsjo2, Small Optimized-Ultra)",
                "",
                "",
                "调参建议（画面表现不理想时按需微调）：\n1. 人物阴影过黑：优先调低第 2 层（电影风格）的皮肤细节，仍偏黑再调第 1 层皮肤细节；若无效（部分游戏人物阴影归在环境细节中），改调低环境细节。\n2. 人物肤色过红：优先调低第 1 层（标准风格）的皮肤颜色，仍偏红再调第 2 层皮肤颜色；若无效则改调低环境颜色。\n3. 画面强度不够 / 过强：优先调整第 1 层 Pass 次数，再调整第 2 层 Pass 次数。\n4. 人物边缘白边（电影风格 + Fast 叠层特性）：适当降低第 2 层细节强度（会略微降低整体 NR 强度），仍明显再降低第 1 层细节强度。\n5. 分辨率与帧数：为兼顾 4K 与中端配置，第 2 层默认 75% 分辨率（帧数接近单层 100%，效果优于单层）；配置充足可将两层分辨率均调至 100%。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。",
                "Tuning guide (adjust if the image looks off in a specific game):\n1. Shadows on characters too dark: Lower Layer 2 (Cinematic) SkinDetail first, then Layer 1 SkinDetail; if ineffective, lower EnvironmentDetail (some games classify character shadows under environment).\n2. Skin tone too red: Lower Layer 1 (Standard) SkinColour first, then Layer 2 SkinColour; if ineffective, lower EnvironmentColour.\n3. Effect too weak or too strong: Adjust Layer 1 Passes first, then Layer 2 Passes.\n4. White edges around characters (Cinematic + Fast stacking): Lower Layer 2 detail strength slightly (reduces overall NR strength a little), then Layer 1 if still visible.\n5. Resolution & FPS: Layer 2 defaults to 75% scale for balanced 4K / mid-range performance (FPS near single-layer 100%, better visuals); raise both layers to 100% if you have GPU headroom.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.",
                "[Network]\n" +
                "Model = CC_SMALL_FP8_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 1\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = wilsjo2\n" +
                "Placement = present\n" +
                "WorkingScale = 0.85\n" +
                "LocalTone = 0.30\n" +
                "PassesMode = fast\n" +
                "FastMethod = 1\n" +
                "FastExtrapolationHaloLimit = true\n" +
                "FastExtrapolationPasses = 2.55\n" +
                "AutoMask = 0\n" +
                "SkinProtection = 1\n" +
                "SkinDetail = 0.69\n" +
                "SkinColour = 0.50\n" +
                "LocalStructure = 1.05\n" +
                "Intensity = 0.78\n" +
                "ReplaceDetailStrength = 1.50\n" +
                "AutoExposureTrim = 5.00\n" +
                "AutoExposureHighlightProtection = 0\n" +
                "EnvironmentDetail = 0.80\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "Style = 0\n" +
                "SpatialCompression = 1\n" +
                "SpatialWorkX = 85.1\n" +
                "SpatialWorkY = 85.1\n" +
                "Transfer = 1\n" +
                "FastExtrapolationFine = 0\n" +
                "ColourStrength = 0.95\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = wilsjo2\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "Placement = before\n" +
                "WorkingScale = 0.75\n" +
                "Style = 2\n" +
                "Intensity = 0.91\n" +
                "LocalStructure = 1.00\n" +
                "LocalTone = 0.30\n" +
                "AutoMask = 0\n" +
                "SkinProtection = 1\n" +
                "PassesMode = fast\n" +
                "FastMethod = 1\n" +
                "FastExtrapolationPasses = 3.26\n" +
                "SkinDetail = 0.80\n" +
                "SkinColour = 0.60\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-general-old",
                "universal",
                "Al菲比",
                "通用", "General",
                "Silver", "Silver",
                "通用 · 单双层参数（旧模型）",
                "General · Dual-Layer (Legacy Model)",
                "多游戏通用双层预设（双层 wilsjo2，旧模型 Optimized-Ultra）",
                "General-purpose dual-layer preset (dual wilsjo2, Silver Optimized-Ultra)",
                "",
                "",
                "调参建议（画面表现不理想时按需微调）：\n1. 人物阴影过黑：优先调低第 2 层（电影风格）的皮肤细节，仍偏黑再调第 1 层皮肤细节；若无效（部分游戏人物阴影归在环境细节中），改调低环境细节。\n2. 人物肤色过红：优先调低第 1 层（标准风格）的皮肤颜色，仍偏红再调第 2 层皮肤颜色；若无效则改调低环境颜色。\n3. 画面强度不够 / 过强：优先调整第 1 层 Pass 次数，再调整第 2 层 Pass 次数。\n4. 人物边缘白边（电影风格 + Fast 叠层特性）：适当降低第 2 层细节强度（会略微降低整体 NR 强度），仍明显再降低第 1 层细节强度。\n5. 分辨率与帧数：为兼顾 4K 与中端配置，第 2 层默认 75% 分辨率（帧数接近单层 100%，效果优于单层）；配置充足可将两层分辨率均调至 100%。\n\n模型与显卡说明：预设使用 CC_SILVER_AARDWOLD_OPTIMIZED（Ultra Performance）；RX 9000 与 RX 7000 均原生支持 Ultra Performance（INT4）。",
                "Tuning guide (adjust if the image looks off in a specific game):\n1. Shadows on characters too dark: Lower Layer 2 (Cinematic) SkinDetail first, then Layer 1 SkinDetail; if ineffective, lower EnvironmentDetail (some games classify character shadows under environment).\n2. Skin tone too red: Lower Layer 1 (Standard) SkinColour first, then Layer 2 SkinColour; if ineffective, lower EnvironmentColour.\n3. Effect too weak or too strong: Adjust Layer 1 Passes first, then Layer 2 Passes.\n4. White edges around characters (Cinematic + Fast stacking): Lower Layer 2 detail strength slightly (reduces overall NR strength a little), then Layer 1 if still visible.\n5. Resolution & FPS: Layer 2 defaults to 75% scale for balanced 4K / mid-range performance (FPS near single-layer 100%, better visuals); raise both layers to 100% if you have GPU headroom.\n\nModel & GPU note: Uses CC_SILVER_AARDWOLD_OPTIMIZED (Ultra Performance). Both RX 9000 and RX 7000 natively support Ultra Performance (INT4).",
                "[Network]\n" +
                "Model = CC_SILVER_AARDWOLD_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 1\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = wilsjo2\n" +
                "Placement = present\n" +
                "WorkingScale = 1.00\n" +
                "LocalTone = 0.25\n" +
                "PassesMode = fast\n" +
                "FastMethod = 1\n" +
                "FastExtrapolationHaloLimit = true\n" +
                "FastExtrapolationPasses = 3.23\n" +
                "AutoMask = 0\n" +
                "SkinProtection = 1\n" +
                "SkinDetail = 0.55\n" +
                "SkinColour = 0.30\n" +
                "LocalStructure = 1.10\n" +
                "Intensity = 0.88\n" +
                "ReplaceDetailStrength = 1.50\n" +
                "AutoExposureTrim = 5.00\n" +
                "AutoExposureHighlightProtection = 0\n" +
                "EnvironmentDetail = 0.80\n" +
                "Network = CC_SILVER_AARDWOLD_OPTIMIZED\n" +
                "Style = 0\n" +
                "SpatialCompression = 1\n" +
                "SpatialWorkX = 85.1\n" +
                "SpatialWorkY = 85.1\n" +
                "Transfer = 1\n" +
                "FastExtrapolationFine = 0\n" +
                "ColourStrength = 0.95\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = wilsjo2\n" +
                "Network = CC_SILVER_AARDWOLD_OPTIMIZED\n" +
                "Placement = before\n" +
                "WorkingScale = 0.75\n" +
                "Style = 2\n" +
                "Intensity = 0.91\n" +
                "LocalStructure = 1.00\n" +
                "LocalTone = 0.14\n" +
                "AutoMask = 0\n" +
                "SkinProtection = 1\n" +
                "PassesMode = fast\n" +
                "FastMethod = 1\n" +
                "FastExtrapolationPasses = 3.26\n" +
                "SkinDetail = 0.69\n" +
                "SkinColour = 0.60\n" +
                "EnvironmentDetail = 0.95\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-wuwa-hyperreal",
                "wuwa",
                "Al菲比",
                "日常", "Daily",
                "Small", "Small",
                "鸣潮 · 单双层超写实质感增强",
                "Wuthering Waves · Dual-Layer Hyper-Real",
                "《鸣潮》日常双层超写实质感预设（wilsjo2 Present + RenoDX Before，新模型 Optimized-Ultra）",
                "Daily dual-layer hyper-real preset for Wuthering Waves (wilsjo2 Present + RenoDX Before, Small Optimized-Ultra)",
                "本预设为《鸣潮》特调，如果不是《鸣潮》，推荐尝试通用预设或其他预设。",
                "This preset is tuned specifically for Wuthering Waves. If this is not Wuthering Waves, try a general preset or another preset instead.",
                "游戏内滤镜推荐（全局滤镜 → 默认，调色盘 (0, 0)）：\n色温 -643K｜锐化 18｜亮度 -16｜对比度 20｜饱和度 -15｜灰阶 -20｜阴影 20｜泛光 0｜晕影 0｜颗粒 0。\n\n帧数优化建议：如果帧数不够，可适当降低第 1 层 NR 分辨率（0.69–1.0 内对画面影响较小）。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。",
                "Recommended in-game filter (Global Filter -> Default, Palette (0, 0)):\nColor Temp -643K | Sharpening 18 | Brightness -16 | Contrast 20 | Saturation -15 | Grayscale -20 | Shadows 20 | Bloom 0 | Vignette 0 | Grain 0.\n\nFPS tip: If FPS is too low, reduce Layer 1 NR resolution scale (0.69-1.0 has minimal visual impact).\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.",
                "[Network]\n" +
                "Model = CC_SMALL_FP8_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 1\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = wilsjo2\n" +
                "Placement = present\n" +
                "WorkingScale = 1.00\n" +
                "LocalTone = 0.45\n" +
                "PassesMode = fast\n" +
                "FastMethod = 1\n" +
                "FastExtrapolationHaloLimit = true\n" +
                "FastExtrapolationPasses = 2.55\n" +
                "AutoMask = 0\n" +
                "SkinProtection = 1\n" +
                "SkinDetail = 0.69\n" +
                "SkinColour = 0.30\n" +
                "LocalStructure = 1.05\n" +
                "Intensity = 0.78\n" +
                "ReplaceDetailStrength = 1.50\n" +
                "AutoExposureTrim = 5.00\n" +
                "AutoExposureHighlightProtection = 0\n" +
                "EnvironmentDetail = 0.78\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "Style = 0\n" +
                "ColourLimit = false\n" +
                "Passes = 2\n" +
                "SpatialCompression = 1\n" +
                "SpatialCenterX = 80.0\n" +
                "SpatialCenterY = 80.0\n" +
                "SpatialWorkX = 85.0\n" +
                "SpatialWorkY = 85.0\n" +
                "PreHistory = 1\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = before\n" +
                "NRStyle = 2\n" +
                "NRResolutionScale = 0.75\n" +
                "NRLocalTone = 0.25\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationHaloLimit = 1\n" +
                "NRIntensity = 0.88\n" +
                "NRLocalStructure = 0.91\n" +
                "NRLookMode = 1\n" +
                "NRLookStrength = 1.30\n" +
                "NRFastExtrapolationPasses = 2.60\n" +
                "NRLookBrighten = 1.35\n" +
                "NRLookDarken = 0.55\n" +
                "NRLookColour = 0.91\n" +
                "NRLookShadows = 0.88\n" +
                "NRLookMidtones = 1.25\n" +
                "NRLookTone = 0.75\n" +
                "NRLookDetail = 0.88\n" +
                "NRLookHaloBrightSide = 0.30\n" +
                "NRLookHalo = 0.10\n" +
                "NRLookHighlights = 0.88\n" +
                "NRAutoMask = 0\n" +
                "NRFastExtrapolationFine = 0.00\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRFastInterleavedPasses = 2\n" +
                "NRDetailStability = 1\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-wuwa-photo",
                "wuwa",
                "Al菲比",
                "拍照专用", "Photo",
                "Small", "Small",
                "鸣潮 · 单双层超写实（拍照用）",
                "Wuthering Waves · Hyper-Real (Photo Mode)",
                "《鸣潮》极致静态拍照特调（双层 RenoDX，Style Grade=0，不建议日常游玩）",
                "Extreme static photo-mode preset for Wuthering Waves (dual RenoDX, Style Grade=0; not for daily play)",
                "本预设为《鸣潮》静态拍照特调：仅建议搭配阴天/雨天拍照使用，不建议日常游玩（画面很闪眼睛）；非《鸣潮》请尝试其他预设。",
                "Photo-mode preset for Wuthering Waves: meant for static cloudy/rainy screenshots only—not recommended for daily gameplay (heavy flicker). For other games, choose another preset.",
                "适用场景：为特定场景下的极致静态画面调制，建议搭配阴天/雨天拍照使用；日常跑图请切换回「鸣潮 · 单双层超写实质感增强」。\n\n游戏内滤镜推荐（全局滤镜 → 默认，调色盘 (0, 0)）：\n色温 -643K｜锐化 18｜亮度 -16｜对比度 20｜饱和度 -15｜灰阶 -20｜阴影 20｜泛光 0｜晕影 0｜颗粒 0。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。",
                "Usage: Tuned for extreme static screenshots in cloudy/rainy scenes; switch back to the Daily Wuthering Waves preset for normal gameplay.\n\nRecommended in-game filter (Global Filter -> Default, Palette (0, 0)):\nColor Temp -643K | Sharpening 18 | Brightness -16 | Contrast 20 | Saturation -15 | Grayscale -20 | Shadows 20 | Bloom 0 | Vignette 0 | Grain 0.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.",
                "[Network]\n" +
                "Model = CC_SMALL_FP8_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 0\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = present\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRResolutionScale = 0.75\n" +
                "NRFastExtrapolationHaloLimit = 1\n" +
                "NRLocalTone = 0.50\n" +
                "NRLookMode = 1\n" +
                "NRLookColour = 0.00\n" +
                "NRIntensity = 0.78\n" +
                "NRLookDarken = 0.45\n" +
                "NRLookStrength = 1.50\n" +
                "NRFastExtrapolationPasses = 5.22\n" +
                "NRFastExtrapolationFine = 0.00\n" +
                "NRLookBrighten = 0.90\n" +
                "NRLookShadows = 0.89\n" +
                "NRLookMidtones = 1.30\n" +
                "NRLookTone = 0.70\n" +
                "NRLookHighlights = 0.30\n" +
                "NRLookHaloBrightSide = 0.20\n" +
                "NRLookHue = 0.00\n" +
                "NRStyle = 0\n" +
                "NRLookDetail = 1.00\n" +
                "NRLookHalo = 0.10\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = before\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRLookMode = 1\n" +
                "NRResolutionScale = 0.75\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRStyle = 2\n" +
                "NRLocalTone = 0.35\n" +
                "NRIntensity = 0.91\n" +
                "NRLookHighlights = 0.31\n" +
                "NRFastExtrapolationPasses = 4.04\n" +
                "NRFastExtrapolationFine = 0.00\n" +
                "NRLocalStructure = 1.00\n" +
                "NRLookStrength = 1.35\n" +
                "NRLookBrighten = 0.79\n" +
                "NRLookDarken = 0.40\n" +
                "NRLookColour = 0.00\n" +
                "NRLookShadows = 1.30\n" +
                "NRLookMidtones = 1.50\n" +
                "NRLookTone = 1.19\n" +
                "NRLookDetail = 0.90\n" +
                "NRLookHaloBrightSide = 0.50\n" +
                "NRLookHalo = 0.05\n" +
                "NRLookHue = 1.00\n" +
                "NRFastExtrapolationHaloLimit = 0\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-nte-hyperreal",
                "nte",
                "Al菲比",
                "日常 1", "Daily 1",
                "Small", "Small",
                "异环 · 单双层超写实质感增强",
                "NTE · Dual-Layer Hyper-Real",
                "《异环》特调双层超写实质感预设（wilsjo2 Present + RenoDX Before，新模型 Optimized-Ultra）",
                "Tuned dual-layer hyper-real preset for Neverness to Everness (wilsjo2 Present + RenoDX Before, Small Optimized-Ultra)",
                "本预设为《异环》特调，如果不是《异环》，推荐尝试通用预设或其他预设。",
                "This preset is tuned specifically for Neverness to Everness (NTE). If this is not NTE, try a general preset or another preset instead.",
                "帧数优化建议：如果帧数不够，可适当降低第 1、2 层 NR 分辨率（0.69–1.0 内对画面影响较小）。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。",
                "FPS tip: If FPS is too low, reduce Layer 1 and Layer 2 NR resolution scale (0.69-1.0 has minimal visual impact).\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.",
                "[Network]\n" +
                "Model = CC_SMALL_FP8_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 1\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = wilsjo2\n" +
                "Placement = present\n" +
                "WorkingScale = 0.85\n" +
                "LocalTone = 0.30\n" +
                "PassesMode = fast\n" +
                "FastMethod = 1\n" +
                "FastExtrapolationHaloLimit = true\n" +
                "FastExtrapolationPasses = 2.55\n" +
                "AutoMask = 0\n" +
                "SkinProtection = 1\n" +
                "SkinDetail = 0.69\n" +
                "SkinColour = 0.25\n" +
                "LocalStructure = 1.05\n" +
                "Intensity = 0.78\n" +
                "ReplaceDetailStrength = 1.50\n" +
                "AutoExposureTrim = 5.00\n" +
                "AutoExposureHighlightProtection = 0\n" +
                "EnvironmentDetail = 0.80\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "Style = 0\n" +
                "SpatialCompression = 1\n" +
                "SpatialWorkX = 85.1\n" +
                "SpatialWorkY = 85.1\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = before\n" +
                "NRStyle = 2\n" +
                "NRResolutionScale = 1.00\n" +
                "NRLocalTone = 0.20\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationHaloLimit = 1\n" +
                "NRIntensity = 0.88\n" +
                "NRLocalStructure = 0.91\n" +
                "NRLookMode = 1\n" +
                "NRLookStrength = 1.45\n" +
                "NRFastExtrapolationPasses = 2.53\n" +
                "NRLookBrighten = 1.35\n" +
                "NRLookDarken = 0.65\n" +
                "NRLookColour = 0.91\n" +
                "NRLookShadows = 0.88\n" +
                "NRLookMidtones = 1.25\n" +
                "NRLookTone = 0.75\n" +
                "NRLookDetail = 0.88\n" +
                "NRLookHaloBrightSide = 0.30\n" +
                "NRLookHalo = 0.10\n" +
                "NRLookHighlights = 0.88\n" +
                "NRAutoMask = 0\n" +
                "NRFastExtrapolationFine = 0.00\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRFastInterleavedPasses = 2\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-nte-hyperreal-2",
                "nte",
                "Al菲比",
                "日常 2", "Daily 2",
                "Small", "Small",
                "异环 · 单双层超写实质感增强 2",
                "NTE · Dual-Layer Hyper-Real 2",
                "《异环》第二版双层超写实预设（双层 RenoDX，新模型 Optimized-Ultra）",
                "Alternative dual-layer hyper-real preset for Neverness to Everness (dual RenoDX, Small Optimized-Ultra)",
                "本预设为《异环》特调，如果不是《异环》，推荐尝试通用预设或其他预设。",
                "This preset is tuned specifically for Neverness to Everness (NTE). If this is not NTE, try a general preset or another preset instead.",
                "说明：《异环》双层超写实第 2 套方案（双层 RenoDX 管线），可与第 1 套对比实机观感按喜好选用。\n帧数不足时可适当下调第 1 层 NR 分辨率（0.69–1.0）。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。",
                "Notes: Second hyper-real variant for NTE using a dual RenoDX pipeline; compare in-game against Variant 1.\nReduce Layer 1 NR resolution scale (0.69-1.0) if you need more FPS.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.",
                "[Network]\n" +
                "Model = CC_SMALL_FP8_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 1\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = present\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRIntensity = 0.91\n" +
                "NRStyle = 0\n" +
                "NRLocalTone = 0.78\n" +
                "NRLocalStructure = 0.95\n" +
                "NRSkinStructure = -1.00\n" +
                "NRAutoMask = 0\n" +
                "NRSkinIndependent = 1\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationPasses = 2.53\n" +
                "NRFastExtrapolationHaloLimit = 1\n" +
                "NRFastExtrapolationFine = 0.00\n" +
                "NRFastFeedbackPasses = 3.00\n" +
                "NRFastFeedbackHaloLimit = 0\n" +
                "NRFastFeedbackFine = 1.00\n" +
                "NRFastHybridPasses = 3.00\n" +
                "NRFastHybridHaloLimit = 0\n" +
                "NRFastHybridFine = 1.00\n" +
                "NRFastEditStrength = 2.00\n" +
                "NRFastInterleavedPasses = 3\n" +
                "NRFastInterleavedPreset = 1\n" +
                "NRPasses = 1\n" +
                "NRUnlockPasses = 0\n" +
                "NRChainedHistory = 1\n" +
                "NRNoiseEveryFrame = 1\n" +
                "NRPass2Transfer = 1.00\n" +
                "NRPass2Color = 1.00\n" +
                "NRPass2Intensity = 1.00\n" +
                "NRPass2FollowPass1 = 1\n" +
                "NRPass2Style = 0\n" +
                "NRPass2LocalTone = 1.00\n" +
                "NRPass2Structure = 1.00\n" +
                "NRPass2Skin = -1.00\n" +
                "NRPass2AutoMask = 0\n" +
                "NRPass3Transfer = 1.00\n" +
                "NRPass3Color = 1.00\n" +
                "NRPass3Intensity = 1.00\n" +
                "NRPass3FollowPass1 = 1\n" +
                "NRPass3Style = 0\n" +
                "NRPass3LocalTone = 1.00\n" +
                "NRPass3Structure = 1.00\n" +
                "NRPass3Skin = -1.00\n" +
                "NRPass3AutoMask = 0\n" +
                "NRPass4Transfer = 1.00\n" +
                "NRPass4Color = 1.00\n" +
                "NRPass4Intensity = 1.00\n" +
                "NRPass4FollowPass1 = 1\n" +
                "NRPass4Style = 0\n" +
                "NRPass4LocalTone = 1.00\n" +
                "NRPass4Structure = 1.00\n" +
                "NRPass4Skin = -1.00\n" +
                "NRPass4AutoMask = 0\n" +
                "NRColorStrength = 1.00\n" +
                "NRTransferStrength = 1.00\n" +
                "NRChromaClamp = 1.00\n" +
                "NRTransferMode = 0\n" +
                "NRStyleHighlightGuard = 0.00\n" +
                "NRDetailStability = 1\n" +
                "NRResolutionScale = 0.75\n" +
                "NRFollowInputRes = 0\n" +
                "NRLookUpsample = 0\n" +
                "NRLookMode = 1\n" +
                "NRLookStrength = 1.25\n" +
                "NRLookBrighten = 1.00\n" +
                "NRLookDarken = 0.50\n" +
                "NRLookColour = 0.15\n" +
                "NRLookHue = 1.00\n" +
                "NRLookShadows = 0.85\n" +
                "NRLookMidtones = 1.18\n" +
                "NRLookHighlights = 1.00\n" +
                "NRLookMaxBrighten = 0.00\n" +
                "NRLookMaxDarken = 0.00\n" +
                "NRLookMaxColour = 0.00\n" +
                "NRLookTone = 0.82\n" +
                "NRLookDetail = 1.00\n" +
                "NRLookDetailRadius = 1.00\n" +
                "NRLookHalo = 0.10\n" +
                "NRLookHaloBrightSide = 0.35\n" +
                "NRLookStabilize = 0\n" +
                "NRLookStabilizeMs = 60\n" +
                "NRLookStabilizeDetail = 0\n" +
                "NRSdrBlackRestore = 0\n" +
                "NRDisplayPedestal = 0\n" +
                "NRCodecMode = 2\n" +
                "NRNeuralFloorGuard = 1\n" +
                "NRSourceEncoding = 0\n" +
                "NRLinearUnitNits = 0.0\n" +
                "NRProxyAnchor = 4.00\n" +
                "NRPaperWhiteScale = 2.5375\n" +
                "NRDiffuseWhiteNits = 203.0\n" +
                "NRPQCalibration = 1.000\n" +
                "NRFeedMode = 0\n" +
                "NRPresentEncoding = 0\n" +
                "NRPresentWhiteNits = 0.0\n" +
                "NRPresentWhiteSource = 0\n" +
                "NRNormGovernor = 2\n" +
                "NRNormCutAware = 1\n" +
                "NRNormAttackStops = 4.00\n" +
                "NRNormReleaseStops = 0.50\n" +
                "NRNormSlewStops = 0.020\n" +
                "NRPresentGuides = 0\n" +
                "NRDepthMode = 0\n" +
                "NRMVecScaleX = 1.000\n" +
                "NRMVecScaleY = 1.000\n" +
                "NRPresentFrames = 0\n" +
                "NRPresentFgSource = 0\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = before\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRResolutionScale = 0.90\n" +
                "NRStyle = 2\n" +
                "NRLocalTone = 0.15\n" +
                "NRLocalStructure = 1.00\n" +
                "NRIntensity = 0.91\n" +
                "NRLookMode = 1\n" +
                "NRLookStrength = 1.50\n" +
                "NRPassesMode = fast\n" +
                "NRFastInterleavedPasses = 2\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationPasses = 3.50\n" +
                "NRFastExtrapolationHaloLimit = 0\n" +
                "NRFastExtrapolationFine = 0.00\n" +
                "NRLookBrighten = 0.69\n" +
                "NRLookDarken = 0.40\n" +
                "NRLookHaloBrightSide = 0.35\n" +
                "NRLookColour = 0.65\n" +
                "NRLookHue = 1.00\n" +
                "NRLookShadows = 1.00\n" +
                "NRLookHighlights = 0.80\n" +
                "NRLookMidtones = 1.20\n" +
                "NRLookTone = 0.70\n" +
                "NRLookDetail = 0.50\n" +
                "NRLookHalo = 0.10\n" +
                "NRLookDetailRadius = 1.00\n" +
                "NRFollowInputRes = 1\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-nte-strong",
                "nte",
                "Al菲比",
                "强烈 / 拍照", "Strong",
                "Small", "Small",
                "异环 · 单双层超写实强烈效果",
                "NTE · Dual-Layer Hyper-Real (Strong)",
                "《异环》强烈写实光影预设（双层 RenoDX，适合重口味与拍照）",
                "High-impact dual-layer hyper-real preset for NTE (dual RenoDX, suited for strong looks & screenshots)",
                "本预设为《异环》强烈风格特调，适合重口味画面偏好与拍照使用；如果不是《异环》，推荐尝试其他预设。",
                "High-impact preset tuned for Neverness to Everness (NTE), suited for dramatic looks and screenshots. For other games, try another preset.",
                "适用场景：适合重口味画面偏好与截图拍照使用；日常长玩如觉得反差偏强，可切回「异环 · 单双层超写实质感增强 1 / 2」。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。",
                "Usage: Best for dramatic tastes and screenshots; switch to NTE Hyper-Real 1 or 2 if you prefer a lighter look for daily play.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.",
                "[Network]\n" +
                "Model = CC_SMALL_FP8_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 1\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = present\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationHaloLimit = 1\n" +
                "NRFastExtrapolationPasses = 2.49\n" +
                "NRLookMode = 1\n" +
                "NRIntensity = 0.78\n" +
                "NRLocalTone = 0.88\n" +
                "NRLocalStructure = 1.10\n" +
                "NRLookStrength = 1.50\n" +
                "NRLookBrighten = 0.85\n" +
                "NRLookDarken = 0.78\n" +
                "NRLookColour = 1.00\n" +
                "NRLookHue = 1.00\n" +
                "NRLookShadows = 0.85\n" +
                "NRLookMidtones = 1.00\n" +
                "NRLookHighlights = 0.49\n" +
                "NRLookTone = 1.00\n" +
                "NRLookDetail = 0.88\n" +
                "NRResolutionScale = 0.75\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = before\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRStyle = 2\n" +
                "NRLookMode = 1\n" +
                "NRLocalTone = 0.00\n" +
                "NRLocalStructure = 0.85\n" +
                "NRLookStrength = 1.45\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationHaloLimit = 0\n" +
                "NRFastExtrapolationPasses = 2.11\n" +
                "NRLookColour = 1.00\n" +
                "NRLookHighlights = 0.20\n" +
                "NRLookBrighten = 1.10\n" +
                "NRLookShadows = 1.10\n" +
                "NRLookHue = 1.00\n" +
                "NRLookDarken = 0.25\n" +
                "NRLookMidtones = 1.00\n" +
                "NRLookTone = 1.00\n" +
                "NRLookDetail = 0.88\n" +
                "NRLookHaloBrightSide = 0.15\n" +
                "NRResolutionScale = 0.75\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-cp2077-realistic",
                "cp2077",
                "Al菲比",
                "写实", "Realistic",
                "Small", "Small",
                "赛博朋克 2077 · 单双层写实",
                "Cyberpunk 2077 · Dual-Layer Realistic",
                "《赛博朋克 2077》写实质感预设（双层 RenoDX，Style Grade=1，新模型 Optimized-Ultra）",
                "Realistic dual-layer preset for Cyberpunk 2077 (dual RenoDX, Style Grade=1, Small Optimized-Ultra)",
                "本预设为《赛博朋克 2077》特调，如果不是《赛博朋克 2077》，推荐尝试通用预设或其他预设。",
                "This preset is tuned specifically for Cyberpunk 2077. If this is not Cyberpunk 2077, try a general preset or another preset instead.",
                "风格说明：偏自然写实的夜之城光影与质感增强（开启 Style Grade=1）；偏好更浓艳霓虹色彩可尝试同游戏的「鲜艳」版。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。",
                "Style note: Natural realistic lighting and texture enhancement for Night City (Style Grade=1); try the Vivid variant for stronger neon colors.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.",
                "[Network]\n" +
                "Model = CC_SMALL_FP8_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 1\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = present\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRIntensity = 0.74\n" +
                "NRStyle = 0\n" +
                "NRLocalTone = 0.43\n" +
                "NRLocalStructure = 1.00\n" +
                "NRSkinStructure = -1.00\n" +
                "NRAutoMask = 0\n" +
                "NRSkinIndependent = 1\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationPasses = 3.26\n" +
                "NRFastExtrapolationHaloLimit = 1\n" +
                "NRFastExtrapolationFine = 0.00\n" +
                "NRFastFeedbackPasses = 3.00\n" +
                "NRFastFeedbackHaloLimit = 0\n" +
                "NRFastFeedbackFine = 1.00\n" +
                "NRFastHybridPasses = 3.00\n" +
                "NRFastHybridHaloLimit = 0\n" +
                "NRFastHybridFine = 1.00\n" +
                "NRFastEditStrength = 2.00\n" +
                "NRFastInterleavedPasses = 3\n" +
                "NRFastInterleavedPreset = 1\n" +
                "NRPasses = 1\n" +
                "NRUnlockPasses = 0\n" +
                "NRChainedHistory = 1\n" +
                "NRNoiseEveryFrame = 1\n" +
                "NRPass2Transfer = 1.00\n" +
                "NRPass2Color = 1.00\n" +
                "NRPass2Intensity = 1.00\n" +
                "NRPass2FollowPass1 = 1\n" +
                "NRPass2Style = 0\n" +
                "NRPass2LocalTone = 1.00\n" +
                "NRPass2Structure = 1.00\n" +
                "NRPass2Skin = -1.00\n" +
                "NRPass2AutoMask = 0\n" +
                "NRPass3Transfer = 1.00\n" +
                "NRPass3Color = 1.00\n" +
                "NRPass3Intensity = 1.00\n" +
                "NRPass3FollowPass1 = 1\n" +
                "NRPass3Style = 0\n" +
                "NRPass3LocalTone = 1.00\n" +
                "NRPass3Structure = 1.00\n" +
                "NRPass3Skin = -1.00\n" +
                "NRPass3AutoMask = 0\n" +
                "NRPass4Transfer = 1.00\n" +
                "NRPass4Color = 1.00\n" +
                "NRPass4Intensity = 1.00\n" +
                "NRPass4FollowPass1 = 1\n" +
                "NRPass4Style = 0\n" +
                "NRPass4LocalTone = 1.00\n" +
                "NRPass4Structure = 1.00\n" +
                "NRPass4Skin = -1.00\n" +
                "NRPass4AutoMask = 0\n" +
                "NRColorStrength = 1.00\n" +
                "NRTransferStrength = 1.00\n" +
                "NRChromaClamp = 1.00\n" +
                "NRTransferMode = 0\n" +
                "NRStyleHighlightGuard = 0.00\n" +
                "NRDetailStability = 1\n" +
                "NRResolutionScale = 0.75\n" +
                "NRFollowInputRes = 0\n" +
                "NRLookUpsample = 0\n" +
                "NRLookMode = 1\n" +
                "NRLookStrength = 1.45\n" +
                "NRLookBrighten = 0.78\n" +
                "NRLookDarken = 1.10\n" +
                "NRLookColour = 0.30\n" +
                "NRLookHue = 1.00\n" +
                "NRLookShadows = 0.75\n" +
                "NRLookMidtones = 1.00\n" +
                "NRLookHighlights = 0.60\n" +
                "NRLookMaxBrighten = 0.00\n" +
                "NRLookMaxDarken = 0.00\n" +
                "NRLookMaxColour = 0.00\n" +
                "NRLookTone = 1.00\n" +
                "NRLookDetail = 0.90\n" +
                "NRLookDetailRadius = 1.00\n" +
                "NRLookHalo = 0.10\n" +
                "NRLookHaloBrightSide = 0.30\n" +
                "NRLookStabilize = 0\n" +
                "NRLookStabilizeMs = 60\n" +
                "NRLookStabilizeDetail = 0\n" +
                "NRSdrBlackRestore = 0\n" +
                "NRDisplayPedestal = 0\n" +
                "NRCodecMode = 2\n" +
                "NRNeuralFloorGuard = 1\n" +
                "NRSourceEncoding = 0\n" +
                "NRLinearUnitNits = 0.0\n" +
                "NRProxyAnchor = 4.00\n" +
                "NRPaperWhiteScale = 2.5375\n" +
                "NRDiffuseWhiteNits = 203.0\n" +
                "NRPQCalibration = 1.000\n" +
                "NRFeedMode = 0\n" +
                "NRPresentEncoding = 0\n" +
                "NRPresentWhiteNits = 0.0\n" +
                "NRPresentWhiteSource = 0\n" +
                "NRNormGovernor = 2\n" +
                "NRNormCutAware = 1\n" +
                "NRNormAttackStops = 4.00\n" +
                "NRNormReleaseStops = 0.50\n" +
                "NRNormSlewStops = 0.020\n" +
                "NRPresentGuides = 0\n" +
                "NRDepthMode = 0\n" +
                "NRMVecScaleX = 1.000\n" +
                "NRMVecScaleY = 1.000\n" +
                "NRPresentFrames = 0\n" +
                "NRPresentFgSource = 0\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = before\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRStyle = 2\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationPasses = 3.28\n" +
                "NRLocalTone = 0.20\n" +
                "NRIntensity = 0.90\n" +
                "NRLocalStructure = 0.85\n" +
                "NRLookMode = 1\n" +
                "NRLookDarken = 0.15\n" +
                "NRLookBrighten = 0.80\n" +
                "NRLookStrength = 1.45\n" +
                "NRLookShadows = 1.10\n" +
                "NRLookDetail = 0.80\n" +
                "NRLookTone = 0.70\n" +
                "NRLookMidtones = 1.30\n" +
                "NRLookColour = 0.85\n" +
                "NRLookHue = 1.00\n" +
                "NRLookHighlights = 0.45\n" +
                "NRLookHaloBrightSide = 0.15\n" +
                "NRLookHalo = 0.05\n" +
                "NRFastExtrapolationHaloLimit = 1\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-cp2077-vivid",
                "cp2077",
                "Al菲比",
                "鲜艳", "Vivid",
                "Small", "Small",
                "赛博朋克 2077 · 单双层鲜艳",
                "Cyberpunk 2077 · Dual-Layer Vivid",
                "《赛博朋克 2077》鲜艳霓虹预设（双层 RenoDX，Style Grade=0，新模型 Optimized-Ultra）",
                "Vivid neon dual-layer preset for Cyberpunk 2077 (dual RenoDX, Style Grade=0, Small Optimized-Ultra)",
                "本预设为《赛博朋克 2077》特调，如果不是《赛博朋克 2077》，推荐尝试通用预设或其他预设。",
                "This preset is tuned specifically for Cyberpunk 2077. If this is not Cyberpunk 2077, try a general preset or another preset instead.",
                "风格说明：关闭 Style Grade（0），突出更鲜艳饱和的霓虹色彩；偏爱写实自然色调可切换同游戏的「写实」版。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。",
                "Style note: Style Grade=0 preserves richer, more vibrant neon colors; switch to the Realistic variant for a more natural tone.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.",
                "[Network]\n" +
                "Model = CC_SMALL_FP8_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 0\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = present\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRIntensity = 0.74\n" +
                "NRStyle = 0\n" +
                "NRLocalTone = 0.43\n" +
                "NRLocalStructure = 1.00\n" +
                "NRSkinStructure = -1.00\n" +
                "NRAutoMask = 0\n" +
                "NRSkinIndependent = 1\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationPasses = 3.26\n" +
                "NRFastExtrapolationHaloLimit = 1\n" +
                "NRFastExtrapolationFine = 0.00\n" +
                "NRFastFeedbackPasses = 3.00\n" +
                "NRFastFeedbackHaloLimit = 0\n" +
                "NRFastFeedbackFine = 1.00\n" +
                "NRFastHybridPasses = 3.00\n" +
                "NRFastHybridHaloLimit = 0\n" +
                "NRFastHybridFine = 1.00\n" +
                "NRFastEditStrength = 2.00\n" +
                "NRFastInterleavedPasses = 3\n" +
                "NRFastInterleavedPreset = 1\n" +
                "NRPasses = 1\n" +
                "NRUnlockPasses = 0\n" +
                "NRChainedHistory = 1\n" +
                "NRNoiseEveryFrame = 1\n" +
                "NRPass2Transfer = 1.00\n" +
                "NRPass2Color = 1.00\n" +
                "NRPass2Intensity = 1.00\n" +
                "NRPass2FollowPass1 = 1\n" +
                "NRPass2Style = 0\n" +
                "NRPass2LocalTone = 1.00\n" +
                "NRPass2Structure = 1.00\n" +
                "NRPass2Skin = -1.00\n" +
                "NRPass2AutoMask = 0\n" +
                "NRPass3Transfer = 1.00\n" +
                "NRPass3Color = 1.00\n" +
                "NRPass3Intensity = 1.00\n" +
                "NRPass3FollowPass1 = 1\n" +
                "NRPass3Style = 0\n" +
                "NRPass3LocalTone = 1.00\n" +
                "NRPass3Structure = 1.00\n" +
                "NRPass3Skin = -1.00\n" +
                "NRPass3AutoMask = 0\n" +
                "NRPass4Transfer = 1.00\n" +
                "NRPass4Color = 1.00\n" +
                "NRPass4Intensity = 1.00\n" +
                "NRPass4FollowPass1 = 1\n" +
                "NRPass4Style = 0\n" +
                "NRPass4LocalTone = 1.00\n" +
                "NRPass4Structure = 1.00\n" +
                "NRPass4Skin = -1.00\n" +
                "NRPass4AutoMask = 0\n" +
                "NRColorStrength = 1.00\n" +
                "NRTransferStrength = 1.00\n" +
                "NRChromaClamp = 1.00\n" +
                "NRTransferMode = 0\n" +
                "NRStyleHighlightGuard = 0.00\n" +
                "NRDetailStability = 1\n" +
                "NRResolutionScale = 0.75\n" +
                "NRFollowInputRes = 0\n" +
                "NRLookUpsample = 0\n" +
                "NRLookMode = 1\n" +
                "NRLookStrength = 1.45\n" +
                "NRLookBrighten = 0.78\n" +
                "NRLookDarken = 1.10\n" +
                "NRLookColour = 0.30\n" +
                "NRLookHue = 1.00\n" +
                "NRLookShadows = 0.75\n" +
                "NRLookMidtones = 1.00\n" +
                "NRLookHighlights = 0.60\n" +
                "NRLookMaxBrighten = 0.00\n" +
                "NRLookMaxDarken = 0.00\n" +
                "NRLookMaxColour = 0.00\n" +
                "NRLookTone = 1.00\n" +
                "NRLookDetail = 0.90\n" +
                "NRLookDetailRadius = 1.00\n" +
                "NRLookHalo = 0.10\n" +
                "NRLookHaloBrightSide = 0.30\n" +
                "NRLookStabilize = 0\n" +
                "NRLookStabilizeMs = 60\n" +
                "NRLookStabilizeDetail = 0\n" +
                "NRSdrBlackRestore = 0\n" +
                "NRDisplayPedestal = 0\n" +
                "NRCodecMode = 2\n" +
                "NRNeuralFloorGuard = 1\n" +
                "NRSourceEncoding = 0\n" +
                "NRLinearUnitNits = 0.0\n" +
                "NRProxyAnchor = 4.00\n" +
                "NRPaperWhiteScale = 2.5375\n" +
                "NRDiffuseWhiteNits = 203.0\n" +
                "NRPQCalibration = 1.000\n" +
                "NRFeedMode = 0\n" +
                "NRPresentEncoding = 0\n" +
                "NRPresentWhiteNits = 0.0\n" +
                "NRPresentWhiteSource = 0\n" +
                "NRNormGovernor = 2\n" +
                "NRNormCutAware = 1\n" +
                "NRNormAttackStops = 4.00\n" +
                "NRNormReleaseStops = 0.50\n" +
                "NRNormSlewStops = 0.020\n" +
                "NRPresentGuides = 0\n" +
                "NRDepthMode = 0\n" +
                "NRMVecScaleX = 1.000\n" +
                "NRMVecScaleY = 1.000\n" +
                "NRPresentFrames = 0\n" +
                "NRPresentFgSource = 0\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = before\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRStyle = 2\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationPasses = 3.28\n" +
                "NRLocalTone = 0.20\n" +
                "NRIntensity = 0.90\n" +
                "NRLocalStructure = 0.85\n" +
                "NRLookMode = 1\n" +
                "NRLookDarken = 0.15\n" +
                "NRLookBrighten = 0.80\n" +
                "NRLookStrength = 1.45\n" +
                "NRLookShadows = 1.10\n" +
                "NRLookDetail = 0.80\n" +
                "NRLookTone = 0.70\n" +
                "NRLookMidtones = 1.30\n" +
                "NRLookColour = 0.85\n" +
                "NRLookHue = 1.00\n" +
                "NRLookHighlights = 0.45\n" +
                "NRLookHaloBrightSide = 0.15\n" +
                "NRLookHalo = 0.05\n" +
                "NRFastExtrapolationHaloLimit = 1\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-fh6-realistic",
                "fh6",
                "Al菲比",
                "写实", "Realistic",
                "Silver", "Silver",
                "地平线 6 · 单双层写实",
                "Forza Horizon 6 · Dual-Layer Realistic",
                "《极限竞速：地平线 6》写实预设（双层 RenoDX，Style Grade=1，旧模型 Optimized-Ultra）",
                "Realistic dual-layer preset for Forza Horizon 6 (dual RenoDX, Style Grade=1, Silver Optimized-Ultra)",
                "本预设为《极限竞速：地平线 6》特调，如果不是《地平线 6》，推荐尝试通用预设或其他预设。",
                "This preset is tuned specifically for Forza Horizon 6. If this is not Forza Horizon 6, try a general preset or another preset instead.",
                "帧数优化建议：配置不够可将第 1 层 NR 分辨率调到 0.75，画面变化不大但帧数更高一些。\n风格说明：偏写实自然车漆与光照（Style Grade=1）；偏好明快色彩可选同游戏的「鲜艳」版。\n\n模型与显卡说明：预设使用 CC_SILVER_AARDWOLD_OPTIMIZED（Ultra Performance）；RX 9000 与 RX 7000 均原生支持 Ultra Performance（INT4）。",
                "FPS tip: If performance is tight, lower Layer 1 NR resolution scale to 0.75 for higher FPS with minimal visual difference.\nStyle note: Natural realistic car paint and lighting (Style Grade=1); try the Vivid variant for punchier colors.\n\nModel & GPU note: Uses CC_SILVER_AARDWOLD_OPTIMIZED (Ultra Performance). Both RX 9000 and RX 7000 natively support Ultra Performance (INT4).",
                "[Network]\n" +
                "Model = CC_SILVER_AARDWOLD_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 1\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = present\n" +
                "Network = CC_SILVER_AARDWOLD_OPTIMIZED\n" +
                "NRIntensity = 0.80\n" +
                "NRStyle = 0\n" +
                "NRLocalTone = 0.10\n" +
                "NRLocalStructure = 1.05\n" +
                "NRSkinStructure = -1.00\n" +
                "NRAutoMask = 0\n" +
                "NRSkinIndependent = 1\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationPasses = 4.00\n" +
                "NRFastExtrapolationHaloLimit = 1\n" +
                "NRFastExtrapolationFine = 0.00\n" +
                "NRFastFeedbackPasses = 3.00\n" +
                "NRFastFeedbackHaloLimit = 0\n" +
                "NRFastFeedbackFine = 1.00\n" +
                "NRFastHybridPasses = 3.00\n" +
                "NRFastHybridHaloLimit = 0\n" +
                "NRFastHybridFine = 1.00\n" +
                "NRFastEditStrength = 2.00\n" +
                "NRFastInterleavedPasses = 3\n" +
                "NRFastInterleavedPreset = 1\n" +
                "NRPasses = 1\n" +
                "NRUnlockPasses = 0\n" +
                "NRChainedHistory = 1\n" +
                "NRNoiseEveryFrame = 1\n" +
                "NRPass2Transfer = 1.00\n" +
                "NRPass2Color = 1.00\n" +
                "NRPass2Intensity = 1.00\n" +
                "NRPass2FollowPass1 = 1\n" +
                "NRPass2Style = 0\n" +
                "NRPass2LocalTone = 1.00\n" +
                "NRPass2Structure = 1.00\n" +
                "NRPass2Skin = -1.00\n" +
                "NRPass2AutoMask = 0\n" +
                "NRPass3Transfer = 1.00\n" +
                "NRPass3Color = 1.00\n" +
                "NRPass3Intensity = 1.00\n" +
                "NRPass3FollowPass1 = 1\n" +
                "NRPass3Style = 0\n" +
                "NRPass3LocalTone = 1.00\n" +
                "NRPass3Structure = 1.00\n" +
                "NRPass3Skin = -1.00\n" +
                "NRPass3AutoMask = 0\n" +
                "NRPass4Transfer = 1.00\n" +
                "NRPass4Color = 1.00\n" +
                "NRPass4Intensity = 1.00\n" +
                "NRPass4FollowPass1 = 1\n" +
                "NRPass4Style = 0\n" +
                "NRPass4LocalTone = 1.00\n" +
                "NRPass4Structure = 1.00\n" +
                "NRPass4Skin = -1.00\n" +
                "NRPass4AutoMask = 0\n" +
                "NRColorStrength = 1.00\n" +
                "NRTransferStrength = 1.00\n" +
                "NRChromaClamp = 1.00\n" +
                "NRTransferMode = 0\n" +
                "NRStyleHighlightGuard = 0.00\n" +
                "NRDetailStability = 1\n" +
                "NRResolutionScale = 1.00\n" +
                "NRFollowInputRes = 0\n" +
                "NRLookUpsample = 0\n" +
                "NRLookMode = 1\n" +
                "NRLookStrength = 1.50\n" +
                "NRLookBrighten = 0.65\n" +
                "NRLookDarken = 0.80\n" +
                "NRLookColour = 1.00\n" +
                "NRLookHue = 1.00\n" +
                "NRLookShadows = 1.30\n" +
                "NRLookMidtones = 1.25\n" +
                "NRLookHighlights = 0.50\n" +
                "NRLookMaxBrighten = 0.00\n" +
                "NRLookMaxDarken = 0.00\n" +
                "NRLookMaxColour = 0.00\n" +
                "NRLookTone = 0.75\n" +
                "NRLookDetail = 1.00\n" +
                "NRLookDetailRadius = 1.00\n" +
                "NRLookHalo = 0.00\n" +
                "NRLookHaloBrightSide = 0.00\n" +
                "NRLookStabilize = 0\n" +
                "NRLookStabilizeMs = 60\n" +
                "NRLookStabilizeDetail = 0\n" +
                "NRSdrBlackRestore = 0\n" +
                "NRDisplayPedestal = 0\n" +
                "NRCodecMode = 2\n" +
                "NRNeuralFloorGuard = 1\n" +
                "NRSourceEncoding = 0\n" +
                "NRLinearUnitNits = 0.0\n" +
                "NRProxyAnchor = 4.00\n" +
                "NRPaperWhiteScale = 2.5375\n" +
                "NRDiffuseWhiteNits = 203.0\n" +
                "NRPQCalibration = 1.000\n" +
                "NRFeedMode = 0\n" +
                "NRPresentEncoding = 0\n" +
                "NRPresentWhiteNits = 0.0\n" +
                "NRPresentWhiteSource = 0\n" +
                "NRNormGovernor = 2\n" +
                "NRNormCutAware = 1\n" +
                "NRNormAttackStops = 4.00\n" +
                "NRNormReleaseStops = 0.50\n" +
                "NRNormSlewStops = 0.020\n" +
                "NRPresentGuides = 0\n" +
                "NRDepthMode = 0\n" +
                "NRMVecScaleX = 1.000\n" +
                "NRMVecScaleY = 1.000\n" +
                "NRPresentFrames = 0\n" +
                "NRPresentFgSource = 0\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = before\n" +
                "Network = CC_SILVER_AARDWOLD_OPTIMIZED\n" +
                "NRPassesMode = fast\n" +
                "NRStyle = 2\n" +
                "NRLocalTone = 0.00\n" +
                "NRLookMode = 1\n" +
                "NRFastMethod = 1\n" +
                "NRLocalStructure = 0.90\n" +
                "NRResolutionScale = 1.00\n" +
                "NRFastExtrapolationPasses = 2.55\n" +
                "NRLookStrength = 1.60\n" +
                "NRLookBrighten = 0.78\n" +
                "NRLookDarken = 0.78\n" +
                "NRLookColour = 1.25\n" +
                "NRLookHue = 1.00\n" +
                "NRLookShadows = 0.78\n" +
                "NRLookMidtones = 1.30\n" +
                "NRLookTone = 0.70\n" +
                "NRLookDetail = 1.00\n" +
                "NRLookHaloBrightSide = 0.00\n" +
                "NRLookHalo = 0.10\n" +
                "NRFastExtrapolationHaloLimit = 1\n" +
                "NRLookHighlights = 0.50\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-fh6-vivid",
                "fh6",
                "Al菲比",
                "鲜艳", "Vivid",
                "Silver", "Silver",
                "地平线 6 · 单双层鲜艳",
                "Forza Horizon 6 · Dual-Layer Vivid",
                "《极限竞速：地平线 6》鲜艳预设（双层 RenoDX，Style Grade=0，旧模型 Optimized-Ultra）",
                "Vivid dual-layer preset for Forza Horizon 6 (dual RenoDX, Style Grade=0, Silver Optimized-Ultra)",
                "本预设为《极限竞速：地平线 6》特调，如果不是《地平线 6》，推荐尝试通用预设或其他预设。",
                "This preset is tuned specifically for Forza Horizon 6. If this is not Forza Horizon 6, try a general preset or another preset instead.",
                "帧数优化建议：配置不够可将第 1 层 NR 分辨率调到 0.75，画面变化不大但帧数更高一些。\n风格说明：色彩更鲜艳明快（Style Grade=0）；偏好自然写实可选同游戏的「写实」版。\n\n模型与显卡说明：预设使用 CC_SILVER_AARDWOLD_OPTIMIZED（Ultra Performance）；RX 9000 与 RX 7000 均原生支持 Ultra Performance（INT4）。",
                "FPS tip: If performance is tight, lower Layer 1 NR resolution scale to 0.75 for higher FPS with minimal visual difference.\nStyle note: Brighter, more vibrant colors (Style Grade=0); try the Realistic variant for a more natural look.\n\nModel & GPU note: Uses CC_SILVER_AARDWOLD_OPTIMIZED (Ultra Performance). Both RX 9000 and RX 7000 natively support Ultra Performance (INT4).",
                "[Network]\n" +
                "Model = CC_SILVER_AARDWOLD_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 0\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = present\n" +
                "Network = CC_SILVER_AARDWOLD_OPTIMIZED\n" +
                "NRIntensity = 0.80\n" +
                "NRStyle = 0\n" +
                "NRLocalTone = 0.10\n" +
                "NRLocalStructure = 1.05\n" +
                "NRSkinStructure = -1.00\n" +
                "NRAutoMask = 0\n" +
                "NRSkinIndependent = 1\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationPasses = 4.00\n" +
                "NRFastExtrapolationHaloLimit = 1\n" +
                "NRFastExtrapolationFine = 0.00\n" +
                "NRFastFeedbackPasses = 3.00\n" +
                "NRFastFeedbackHaloLimit = 0\n" +
                "NRFastFeedbackFine = 1.00\n" +
                "NRFastHybridPasses = 3.00\n" +
                "NRFastHybridHaloLimit = 0\n" +
                "NRFastHybridFine = 1.00\n" +
                "NRFastEditStrength = 2.00\n" +
                "NRFastInterleavedPasses = 3\n" +
                "NRFastInterleavedPreset = 1\n" +
                "NRPasses = 1\n" +
                "NRUnlockPasses = 0\n" +
                "NRChainedHistory = 1\n" +
                "NRNoiseEveryFrame = 1\n" +
                "NRPass2Transfer = 1.00\n" +
                "NRPass2Color = 1.00\n" +
                "NRPass2Intensity = 1.00\n" +
                "NRPass2FollowPass1 = 1\n" +
                "NRPass2Style = 0\n" +
                "NRPass2LocalTone = 1.00\n" +
                "NRPass2Structure = 1.00\n" +
                "NRPass2Skin = -1.00\n" +
                "NRPass2AutoMask = 0\n" +
                "NRPass3Transfer = 1.00\n" +
                "NRPass3Color = 1.00\n" +
                "NRPass3Intensity = 1.00\n" +
                "NRPass3FollowPass1 = 1\n" +
                "NRPass3Style = 0\n" +
                "NRPass3LocalTone = 1.00\n" +
                "NRPass3Structure = 1.00\n" +
                "NRPass3Skin = -1.00\n" +
                "NRPass3AutoMask = 0\n" +
                "NRPass4Transfer = 1.00\n" +
                "NRPass4Color = 1.00\n" +
                "NRPass4Intensity = 1.00\n" +
                "NRPass4FollowPass1 = 1\n" +
                "NRPass4Style = 0\n" +
                "NRPass4LocalTone = 1.00\n" +
                "NRPass4Structure = 1.00\n" +
                "NRPass4Skin = -1.00\n" +
                "NRPass4AutoMask = 0\n" +
                "NRColorStrength = 1.00\n" +
                "NRTransferStrength = 1.00\n" +
                "NRChromaClamp = 1.00\n" +
                "NRTransferMode = 0\n" +
                "NRStyleHighlightGuard = 0.00\n" +
                "NRDetailStability = 1\n" +
                "NRResolutionScale = 1.00\n" +
                "NRFollowInputRes = 0\n" +
                "NRLookUpsample = 0\n" +
                "NRLookMode = 1\n" +
                "NRLookStrength = 1.50\n" +
                "NRLookBrighten = 0.65\n" +
                "NRLookDarken = 0.60\n" +
                "NRLookColour = 1.00\n" +
                "NRLookHue = 1.00\n" +
                "NRLookShadows = 1.30\n" +
                "NRLookMidtones = 1.25\n" +
                "NRLookHighlights = 0.50\n" +
                "NRLookMaxBrighten = 0.00\n" +
                "NRLookMaxDarken = 0.00\n" +
                "NRLookMaxColour = 0.00\n" +
                "NRLookTone = 0.75\n" +
                "NRLookDetail = 1.00\n" +
                "NRLookDetailRadius = 1.00\n" +
                "NRLookHalo = 0.00\n" +
                "NRLookHaloBrightSide = 0.00\n" +
                "NRLookStabilize = 0\n" +
                "NRLookStabilizeMs = 60\n" +
                "NRLookStabilizeDetail = 0\n" +
                "NRSdrBlackRestore = 0\n" +
                "NRDisplayPedestal = 0\n" +
                "NRCodecMode = 2\n" +
                "NRNeuralFloorGuard = 1\n" +
                "NRSourceEncoding = 0\n" +
                "NRLinearUnitNits = 0.0\n" +
                "NRProxyAnchor = 4.00\n" +
                "NRPaperWhiteScale = 2.5375\n" +
                "NRDiffuseWhiteNits = 203.0\n" +
                "NRPQCalibration = 1.000\n" +
                "NRFeedMode = 0\n" +
                "NRPresentEncoding = 0\n" +
                "NRPresentWhiteNits = 0.0\n" +
                "NRPresentWhiteSource = 0\n" +
                "NRNormGovernor = 2\n" +
                "NRNormCutAware = 1\n" +
                "NRNormAttackStops = 4.00\n" +
                "NRNormReleaseStops = 0.50\n" +
                "NRNormSlewStops = 0.020\n" +
                "NRPresentGuides = 0\n" +
                "NRDepthMode = 0\n" +
                "NRMVecScaleX = 1.000\n" +
                "NRMVecScaleY = 1.000\n" +
                "NRPresentFrames = 0\n" +
                "NRPresentFgSource = 0\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = before\n" +
                "Network = CC_SILVER_AARDWOLD_OPTIMIZED\n" +
                "NRPassesMode = fast\n" +
                "NRStyle = 2\n" +
                "NRLocalTone = 0.00\n" +
                "NRLookMode = 1\n" +
                "NRFastMethod = 1\n" +
                "NRLocalStructure = 0.90\n" +
                "NRResolutionScale = 1.00\n" +
                "NRFastExtrapolationPasses = 2.55\n" +
                "NRLookStrength = 1.60\n" +
                "NRLookBrighten = 0.78\n" +
                "NRLookDarken = 0.78\n" +
                "NRLookColour = 1.20\n" +
                "NRLookHue = 1.00\n" +
                "NRLookShadows = 0.78\n" +
                "NRLookMidtones = 1.30\n" +
                "NRLookTone = 0.70\n" +
                "NRLookDetail = 1.00\n" +
                "NRLookHaloBrightSide = 0.00\n" +
                "NRLookHalo = 0.10\n" +
                "NRFastExtrapolationHaloLimit = 1\n" +
                "NRLookHighlights = 0.50\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-wwm-realistic",
                "wwm",
                "Al菲比",
                "写实", "Realistic",
                "Silver", "Silver",
                "燕云十六声 · 单双层写实质感增强",
                "Where Winds Meet · Dual-Layer Realistic",
                "《燕云十六声》国风写实质感预设（双层 RenoDX，旧模型 Optimized-Ultra）",
                "Realistic dual-layer preset for Where Winds Meet (dual RenoDX, Silver Optimized-Ultra)",
                "本预设为《燕云十六声》特调，如果不是《燕云十六声》，推荐尝试通用预设或其他预设。",
                "This preset is tuned specifically for Where Winds Meet. If this is not Where Winds Meet, try a general preset or another preset instead.",
                "游戏内画面风格推荐：进入游戏内「推荐 → 作品 → 画面风格」，选用热门作品「DLSS5专用风格」搭配本预设效果最佳。\n\n模型与显卡说明：预设使用 CC_SILVER_AARDWOLD_OPTIMIZED（Ultra Performance）；RX 9000 与 RX 7000 均原生支持 Ultra Performance（INT4）。",
                "Recommended in-game visual style: Open the in-game Gallery (Recommend -> Works -> Visual Style) and apply the popular \"DLSS5专用风格\" preset alongside this profile.\n\nModel & GPU note: Uses CC_SILVER_AARDWOLD_OPTIMIZED (Ultra Performance). Both RX 9000 and RX 7000 natively support Ultra Performance (INT4).",
                "[Network]\n" +
                "Model = CC_SILVER_AARDWOLD_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 1\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = present\n" +
                "Network = CC_SILVER_AARDWOLD_OPTIMIZED\n" +
                "NRLookMode = 1\n" +
                "NRIntensity = 0.53\n" +
                "NRLocalTone = 0.48\n" +
                "NRLocalStructure = 0.75\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationHaloLimit = 1\n" +
                "NRFastExtrapolationPasses = 4.09\n" +
                "NRLookStrength = 1.40\n" +
                "NRLookDarken = 0.42\n" +
                "NRLookBrighten = 1.20\n" +
                "NRLookColour = 0.00\n" +
                "NRLookHaloBrightSide = 0.50\n" +
                "NRLookHalo = 0.10\n" +
                "NRLookHighlights = 0.85\n" +
                "NRLookMidtones = 1.28\n" +
                "NRLookTone = 0.74\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = before\n" +
                "Network = CC_SILVER_AARDWOLD_OPTIMIZED\n" +
                "NRStyle = 2\n" +
                "NRLookMode = 1\n" +
                "NRLocalTone = 0.24\n" +
                "NRLocalStructure = 0.76\n" +
                "NRIntensity = 0.55\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationHaloLimit = 0\n" +
                "NRFastExtrapolationPasses = 2.55\n" +
                "NRLookDarken = 0.20\n" +
                "NRLookShadows = 0.85\n" +
                "NRLookHighlights = 0.55\n" +
                "NRLookHaloBrightSide = 0.00\n" +
                "NRLookStrength = 1.20\n" +
                "NRLookBrighten = 0.91\n" +
                "NRLookTone = 1.20\n" +
                "NRLookMidtones = 0.80\n" +
                "NRLookColour = 1.00\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-fallendoll-realistic",
                "fallendoll",
                "Al菲比",
                "写实", "Realistic",
                "Small", "Small",
                "堕落玩偶 · 单双层写实质感增强",
                "Fallen Doll · Dual-Layer Realistic",
                "《堕落玩偶》写实质感增强预设（wilsjo2 Present + RenoDX Before，新模型 Optimized-Ultra）",
                "Realistic dual-layer preset for Operation Lovecraft: Fallen Doll (wilsjo2 Present + RenoDX Before, Small Optimized-Ultra)",
                "本预设为《堕落玩偶》特调，如果不是《堕落玩偶》，推荐尝试通用预设或其他预设。",
                "This preset is tuned specifically for Operation Lovecraft: Fallen Doll. If this is not Fallen Doll, try a general preset or another preset instead.",
                "分辨率与性能提示：第 1 层与第 2 层默认分别运行在 0.75 / 0.85 NR 缩放倍率下；若显卡性能富裕，可在 NR Control 中适当调高分辨率倍率。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。",
                "Resolution & FPS note: Layer 1 and Layer 2 default to 0.75 / 0.85 NR scale respectively; raise the scale in NR Control if you have GPU headroom.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.",
                "[Network]\n" +
                "Model = CC_SMALL_FP8_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 1\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = wilsjo2\n" +
                "Placement = present\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "SkinProtection = 1\n" +
                "SkinDetail = 0.50\n" +
                "EnvironmentDetail = 1.00\n" +
                "WorkingScale = 0.75\n" +
                "SpatialCompression = 1\n" +
                "SpatialWorkX = 85.6\n" +
                "SpatialWorkY = 85.1\n" +
                "SkinColour = 0.35\n" +
                "LocalTone = 0.60\n" +
                "LocalStructure = 0.95\n" +
                "Intensity = 0.72\n" +
                "PassesMode = fast\n" +
                "FastMethod = 1\n" +
                "FastExtrapolationHaloLimit = true\n" +
                "FastExtrapolationPasses = 2.59\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = before\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRResolutionScale = 0.85\n" +
                "NRStyle = 2\n" +
                "NRLocalTone = 0.30\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationPasses = 2.52\n" +
                "NRLookMode = 1\n" +
                "NRLookDarken = 0.10\n" +
                "NRLookStrength = 1.50\n" +
                "NRLookBrighten = 0.70\n" +
                "NRLookShadows = 0.75\n" +
                "NRLookMidtones = 1.20\n" +
                "NRLookTone = 0.80\n" +
                "NRLookDetail = 0.65\n" +
                "NRLookHaloBrightSide = 0.30\n" +
                "NRLookHalo = 0.10\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-witcher3-realistic",
                "witcher3",
                "Al菲比",
                "写实", "Realistic",
                "Small", "Small",
                "巫师 3 · 单双层写实质感增强",
                "The Witcher 3 · Dual-Layer Realistic",
                "《巫师 3：狂猎》写实质感增强预设（wilsjo2 Before + RenoDX Present，新模型 Optimized-Ultra）",
                "Realistic dual-layer preset for The Witcher 3: Wild Hunt (wilsjo2 Before + RenoDX Present, Small Optimized-Ultra)",
                "本预设为《巫师 3：狂猎》特调，如果不是《巫师 3》，推荐尝试通用预设或其他预设。",
                "This preset is tuned specifically for The Witcher 3: Wild Hunt. If this is not The Witcher 3, try a general preset or another preset instead.",
                "运行提示：请使用 DX12 模式（bin\\x64_dx12）运行《巫师 3：狂猎》以获得最佳兼容性。第 1 层与第 2 层默认运行在 0.85 / 0.75 NR 缩放倍率下，配置富裕可适当调高。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。",
                "Usage note: Run The Witcher 3: Wild Hunt in DX12 mode (bin\\x64_dx12) for best compatibility. Layer 1 and Layer 2 default to 0.85 / 0.75 NR scale respectively; raise them if you have GPU headroom.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.",
                "[Network]\n" +
                "Model = CC_SMALL_FP8_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 1\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = wilsjo2\n" +
                "Placement = before\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "SpatialCompression = 1\n" +
                "SpatialWorkX = 85.6\n" +
                "SpatialWorkY = 85.4\n" +
                "WorkingScale = 0.85\n" +
                "SkinProtection = 1\n" +
                "SkinDetail = 0.75\n" +
                "SkinColour = 0.50\n" +
                "PassesMode = fast\n" +
                "FastMethod = 1\n" +
                "FastExtrapolationPasses = 3.52\n" +
                "FastExtrapolationHaloLimit = true\n" +
                "AutoMask = 0\n" +
                "LocalTone = 0.50\n" +
                "LocalStructure = 1.00\n" +
                "Intensity = 0.80\n" +
                "EnvironmentColour = 1.00\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = present\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRResolutionScale = 0.75\n" +
                "NRStyle = 2\n" +
                "NRLookMode = 1\n" +
                "NRPassesMode = fast\n" +
                "NRLocalTone = 0.10\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationPasses = 2.48\n" +
                "NRLookStrength = 1.46\n" +
                "NRLookColour = 0.80\n" +
                "NRLookDarken = 0.45\n" +
                "NRLookBrighten = 0.90\n" +
                "NRLookMidtones = 1.20\n" +
                "NRLookTone = 0.80\n" +
                "NRIntensity = 0.90\n" +
                "NRLocalStructure = 1.10\n" +
                "NRLookShadows = 1.15\n" +
                "NRLookDetail = 0.85\n" +
                "NRLookHaloBrightSide = 0.30\n" +
                "NRLookHalo = 0.10\n" +
                "NRLookHighlights = 0.79\n"
            ),
            new BuiltInAsiPreset(
                "al-feibi-pbz-realistic",
                "pbz",
                "Al菲比",
                "写实", "Realistic",
                "Small", "Small",
                "影之刃零 · 单双层写实质感增强",
                "Phantom Blade Zero · Dual-Layer Realistic",
                "《影之刃零》双层 Before 写实质感增强预设（wilsjo2 Before + RenoDX Before，新模型 Optimized-Ultra）",
                "Realistic dual-Before preset for Phantom Blade Zero (wilsjo2 Before + RenoDX Before, Small Optimized-Ultra)",
                "本预设为《影之刃零》特调，如果不是《影之刃零》，推荐尝试通用预设或其他预设。",
                "This preset is tuned specifically for Phantom Blade Zero. If this is not Phantom Blade Zero, try a general preset or another preset instead.",
                "分辨率与性能提示（原作者建议）：为兼顾中低配置流畅度，双层均运行在超分前（Before）且 NR 分辨率默认设为 0.75 / 0.85（帧数与画质均优于单层 Present 方案）；若显卡性能有富裕，可将两层 NR 分辨率重置回 1.0 获得更佳画面。\n\n模型与显卡说明：预设使用 CC_SMALL_FP8_OPTIMIZED（Ultra Performance）；RX 9000 自动运行 Ultra Performance（INT4），RX 7000 运行时会自动回退至 Quality（无需手动更改）。",
                "Resolution & FPS tip (author note): Both layers run Before upscaling at 0.75 / 0.85 NR scale for higher FPS and better visuals than a single Present layer on mid/low-spec GPUs. If you have GPU headroom, reset both layers' NR resolution scale to 1.0 for maximum image quality.\n\nModel & GPU note: Uses CC_SMALL_FP8_OPTIMIZED (Ultra Performance). RX 9000 runs Ultra Performance (INT4) directly; RX 7000 automatically falls back to Quality at runtime with no manual change required.",
                "[Network]\n" +
                "Model = CC_SMALL_FP8_OPTIMIZED\n" +
                "Motion Without Depth = 1\n" +
                "Resize History = 0\n" +
                "Style Grade = 1\n" +
                "History Precision = 16\n" +
                "[CC_SMALL_FP8_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[CC_SILVER_AARDWOLD_OPTIMIZED]\n" +
                "Layers = 3\n" +
                "[Preprocess]\n" +
                "Enabled = 0\n" +
                "[RenoDX]\n" +
                "Enabled = 1\n" +
                "NeuralUplift = 1\n" +
                "[HudFix]\n" +
                "Mode = off\n" +
                "[NRControl]\n" +
                "Layers = 1\n" +
                "[Layer1]\n" +
                "Enabled = 1\n" +
                "Processing = wilsjo2\n" +
                "Placement = before\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "SpatialCompression = 1\n" +
                "SpatialWorkX = 88.6\n" +
                "SpatialWorkY = 88.3\n" +
                "WorkingScale = 0.75\n" +
                "PassesMode = fast\n" +
                "FastMethod = 1\n" +
                "LocalTone = 0.50\n" +
                "Intensity = 0.83\n" +
                "AutoMask = 0\n" +
                "SkinStructure = -0.78\n" +
                "FastExtrapolationPasses = 3.49\n" +
                "SkinProtection = 1\n" +
                "SkinDetail = 0.60\n" +
                "SkinColour = 0.30\n" +
                "LocalStructure = 1.05\n" +
                "MaxRatio = 2.00\n" +
                "ReplaceDetailStrength = 1.00\n" +
                "FastExtrapolationHaloLimit = true\n" +
                "[Layer2]\n" +
                "Enabled = 1\n" +
                "Processing = RenoDX\n" +
                "Placement = before\n" +
                "Network = CC_SMALL_FP8_OPTIMIZED\n" +
                "NRResolutionScale = 0.85\n" +
                "NRStyle = 2\n" +
                "NRLocalTone = 0.28\n" +
                "NRIntensity = 0.91\n" +
                "NRLookMode = 1\n" +
                "NRPassesMode = fast\n" +
                "NRFastMethod = 1\n" +
                "NRFastExtrapolationPasses = 3.38\n" +
                "NRLookStrength = 1.48\n" +
                "NRLookBrighten = 0.70\n" +
                "NRLookDarken = 0.31\n" +
                "NRLookShadows = 1.00\n" +
                "NRLookMidtones = 0.75\n" +
                "NRLookTone = 1.19\n" +
                "NRLookHighlights = 0.60\n" +
                "NRLookDetail = 0.80\n" +
                "NRLookHaloBrightSide = 0.10\n" +
                "NRLookHalo = 0.05\n" +
                "NRFastExtrapolationHaloLimit = 1\n"
            )
        };

        public static readonly BuiltInAsiPreset[] All = LoadBuiltIns();

        [DataContract]
        public sealed class FilterPresetSource
        {
            [DataMember(Name = "id")] public string Id;
            [DataMember(Name = "category")] public string Category;
            [DataMember(Name = "titleZh")] public string TitleZh;
            [DataMember(Name = "titleEn")] public string TitleEn;
            [DataMember(Name = "tierZh")] public string TierZh;
            [DataMember(Name = "tierEn")] public string TierEn;
            [DataMember(Name = "badgeZh")] public string BadgeZh;
            [DataMember(Name = "badgeEn")] public string BadgeEn;
            [DataMember(Name = "gameNoticeZh")] public string GameNoticeZh;
            [DataMember(Name = "gameNoticeEn")] public string GameNoticeEn;
            [DataMember(Name = "tipsZh", EmitDefaultValue = false)] public string TipsZh;
            [DataMember(Name = "tipsEn", EmitDefaultValue = false)] public string TipsEn;
            [DataMember(Name = "modelTagZh", EmitDefaultValue = false)] public string ModelTagZh;
            [DataMember(Name = "modelTagEn", EmitDefaultValue = false)] public string ModelTagEn;
            [DataMember(Name = "iniSource")] public string IniSource;
            [DataMember(Name = "cameraFiltersIni", EmitDefaultValue = false)] public string CameraFiltersIni;
        }

        static BuiltInAsiPreset[] LoadBuiltIns()
        {
            var presets = new List<BuiltInAsiPreset>(OriginalPresets);
            var asm = typeof(BuiltInAsiPresets).Assembly;
            FilterPresetSource[] sources;
            var serializer = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(FilterPresetSource[]));
            using (var raw = asm.GetManifestResourceStream("OptScalerNR.Launcher.filter-presets.json"))
            {
                if (raw != null)
                {
                    sources = (FilterPresetSource[])serializer.ReadObject(raw);
                }
                else
                {
                    using (var gzStream = asm.GetManifestResourceStream("OptScalerNR.Launcher.filter-presets.json.gz"))
                    {
                        if (gzStream == null)
                            throw new FileNotFoundException("Missing embedded filter-presets.json");
                        using (var decompressed = new System.IO.Compression.GZipStream(gzStream, System.IO.Compression.CompressionMode.Decompress))
                        {
                            sources = (FilterPresetSource[])serializer.ReadObject(decompressed);
                        }
                    }
                }
            }
            foreach (var source in sources)
            {
                var modelTagZh = string.IsNullOrWhiteSpace(source.ModelTagZh) ? "Small" : source.ModelTagZh;
                var modelTagEn = string.IsNullOrWhiteSpace(source.ModelTagEn) ? "Small" : source.ModelTagEn;
                presets.Add(new BuiltInAsiPreset(source.Id, source.Category, "Al菲比",
                    source.BadgeZh ?? "通用", source.BadgeEn ?? "General",
                    modelTagZh, modelTagEn, source.TitleZh, source.TitleEn, "", "",
                    source.GameNoticeZh, source.GameNoticeEn,
                    source.TipsZh ?? "", source.TipsEn ?? "", source.IniSource, source.TierZh, source.TierEn,
                    source.CameraFiltersIni));
            }
            return presets.ToArray();
        }

        public const int BaseRevision = 2026122301;
        const int MaxOverlayBytes = 512 * 1024;
        static readonly Regex OverlayIdRegex = new Regex("^[a-z0-9_-]{1,48}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex IniKeyRegex = new Regex("^[A-Za-z0-9_ .-]{1,64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex CameraFiltersKeyRegex = new Regex("^[A-Za-z0-9_.-]{1,64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        public static readonly HashSet<string> DisallowedCameraFiltersPresetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Language", "CjkFontPath", "AutoApplyPreset", "LutPath",
            "ShaderDump", "ShaderHotReload", "PerfLog",
            "GpuTiming", "HdrHistogram", "DebugView", "HudDebug"
        };
        static readonly Regex IniSectionHeaderRegex = new Regex(@"^\s*\[([^\]]+)\]\s*(?:[;#].*)?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex CameraFiltersValueNumericRegex = new Regex(@"^[+-]?(?:[0-9]+(?:\.[0-9]+)?|\.[0-9]+)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static bool IsSafeCameraFiltersValue(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 32) return false;
            if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)) return true;
            if (!CameraFiltersValueNumericRegex.IsMatch(value)) return false;
            decimal parsed;
            return decimal.TryParse(value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out parsed);
        }
        static readonly HashSet<string> AllowedIniSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Network", "CC_SMALL_FP8_OPTIMIZED", "CC_SILVER_AARDWOLD_OPTIMIZED",
            "Preprocess", "RenoDX", "wilsjo2", "HudFix", "NRControl",
            "Layer1", "Layer2", "Layer3", "Layer4", "Layer5", "Layer6", "Layer7", "Layer8"
        };

        [DataContract]
        public sealed class PresetsOverlayDocument
        {
            [DataMember(Name = "schema")] public int Schema;
            [DataMember(Name = "revision")] public int Revision;
            [DataMember(Name = "updated")] public string Updated;
            [DataMember(Name = "categories")] public PresetsOverlayCategory[] Categories;
            [DataMember(Name = "appIds")] public Dictionary<string, string> AppIds;
            [DataMember(Name = "exes")] public Dictionary<string, string> Exes;
            [DataMember(Name = "tokens")] public string[][] Tokens;
            [DataMember(Name = "presets")] public PresetsOverlayItem[] Presets;
        }

        [DataContract]
        public sealed class PresetsOverlayCategory
        {
            [DataMember(Name = "id")] public string Id;
            [DataMember(Name = "labelZh")] public string LabelZh;
            [DataMember(Name = "labelEn")] public string LabelEn;
            [DataMember(Name = "appIds")] public string[] AppIds;
            [DataMember(Name = "exes")] public string[] Exes;
            [DataMember(Name = "tokens")] public string[] Tokens;
        }

        [DataContract]
        public sealed class PresetsOverlayItem
        {
            [DataMember(Name = "id")] public string Id;
            [DataMember(Name = "category")] public string Category;
            [DataMember(Name = "author")] public string Author;
            [DataMember(Name = "badgeZh")] public string BadgeZh;
            [DataMember(Name = "badgeEn")] public string BadgeEn;
            [DataMember(Name = "modelTagZh")] public string ModelTagZh;
            [DataMember(Name = "modelTagEn")] public string ModelTagEn;
            [DataMember(Name = "titleZh")] public string TitleZh;
            [DataMember(Name = "titleEn")] public string TitleEn;
            [DataMember(Name = "subtitleZh")] public string SubtitleZh;
            [DataMember(Name = "subtitleEn")] public string SubtitleEn;
            [DataMember(Name = "gameNoticeZh")] public string GameNoticeZh;
            [DataMember(Name = "gameNoticeEn")] public string GameNoticeEn;
            [DataMember(Name = "tipsZh")] public string TipsZh;
            [DataMember(Name = "tipsEn")] public string TipsEn;
            [DataMember(Name = "iniSource")] public string IniSource;
            [DataMember(Name = "cameraFiltersIni", EmitDefaultValue = false)] public string CameraFiltersIni;
            [DataMember(Name = "requiredModels")] public string[] RequiredModels;
        }

        sealed class OverlaySnapshot
        {
            public readonly BuiltInAsiPreset[] AllPresets;
            public readonly PresetCategory[] AllCategories;
            public readonly Dictionary<string, BuiltInAsiPreset> PresetById;
            public readonly Dictionary<string, PresetCategory> CatById;
            public readonly Dictionary<string, string> ExtraAppIds;
            public readonly Dictionary<string, string> ExtraExes;
            public readonly KeyValuePair<string, string>[] ExtraTokens;
            public readonly int Revision;
            public readonly bool HasOverlay;
            public readonly string Updated;
            public readonly int ExtraPresetCount;

            public OverlaySnapshot(
                BuiltInAsiPreset[] allPresets,
                PresetCategory[] allCategories,
                Dictionary<string, BuiltInAsiPreset> presetById,
                Dictionary<string, PresetCategory> catById,
                Dictionary<string, string> extraAppIds,
                Dictionary<string, string> extraExes,
                KeyValuePair<string, string>[] extraTokens,
                int revision,
                bool hasOverlay,
                string updated,
                int extraPresetCount)
            {
                AllPresets = allPresets;
                AllCategories = allCategories;
                PresetById = presetById;
                CatById = catById;
                ExtraAppIds = extraAppIds;
                ExtraExes = extraExes;
                ExtraTokens = extraTokens;
                Revision = revision;
                HasOverlay = hasOverlay;
                Updated = updated ?? "";
                ExtraPresetCount = extraPresetCount;
            }
        }

        static readonly Dictionary<string, BuiltInAsiPreset> ById = BuildById();
        static readonly Dictionary<string, PresetCategory> CategoryById = BuildCategoryById();
        static readonly OverlaySnapshot BaseSnapshot = new OverlaySnapshot(
            All,
            Categories,
            ById,
            CategoryById,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            new KeyValuePair<string, string>[0],
            BaseRevision,
            false,
            "",
            0
        );
        static volatile OverlaySnapshot _active = BaseSnapshot;

        static Dictionary<string, BuiltInAsiPreset> BuildById()
        {
            var map = new Dictionary<string, BuiltInAsiPreset>(All.Length, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < All.Length; i++) map[All[i].Id] = All[i];
            return map;
        }

        static Dictionary<string, PresetCategory> BuildCategoryById()
        {
            var map = new Dictionary<string, PresetCategory>(Categories.Length, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < Categories.Length; i++) map[Categories[i].Id] = Categories[i];
            return map;
        }

        static readonly HashSet<string> AllowedRequiredModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CC_SMALL_FP8.bin",
            "CC_SMALL_FP8_OPTIMIZED.bin",
            "CC_SILVER_AARDWOLD.bin",
            "CC_SILVER_AARDWOLD_OPTIMIZED.bin"
        };

        static bool IsSafeIniSource(string ini)
        {
            if (string.IsNullOrWhiteSpace(ini) || ini.Length > 32768) return false;
            for (var i = 0; i < ini.Length; i++)
            {
                var ch = ini[i];
                if (ch < 0x20 && ch != '\r' && ch != '\n' && ch != '\t') return false;
            }
            var lines = ini.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var currentSection = "";
            var kvCount = 0;
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                if (line[0] == '[' && line[line.Length - 1] == ']')
                {
                    var sec = line.Substring(1, line.Length - 2).Trim();
                    if (!AllowedIniSections.Contains(sec)) return false;
                    currentSection = sec;
                    continue;
                }
                if (string.IsNullOrEmpty(currentSection)) return false;
                var eq = line.IndexOf('=');
                if (eq <= 0) return false;
                var key = line.Substring(0, eq).Trim();
                if (!IniKeyRegex.IsMatch(key)) return false;
                kvCount++;
            }
            if (kvCount == 0) return false;
            try
            {
                var encoded = MochizukiShareCode.Encode(Encoding.UTF8.GetBytes(ini), null, "overlay-check");
                if (string.IsNullOrEmpty(encoded)) return false;
                return MochizukiShareCode.Decode(encoded) != null;
            }
            catch
            {
                return false;
            }
        }

        static bool IsSafeCameraFiltersIni(string ini)
        {
            if (string.IsNullOrEmpty(ini)) return true;
            if (string.IsNullOrWhiteSpace(ini) || ini.Length > 16384) return false;
            for (var i = 0; i < ini.Length; i++)
            {
                var ch = ini[i];
                if (ch < 0x20 && ch != '\r' && ch != '\n' && ch != '\t') return false;
            }
            var lines = ini.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var inSection = false;
            var kvCount = 0;
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                var secMatch = IniSectionHeaderRegex.Match(line);
                if (secMatch.Success)
                {
                    var sec = secMatch.Groups[1].Value.Trim();
                    if (!string.Equals(sec, "CameraFilters", StringComparison.OrdinalIgnoreCase)) return false;
                    inSection = true;
                    continue;
                }
                if (!inSection) return false;
                var eq = line.IndexOf('=');
                if (eq <= 0) return false;
                var key = line.Substring(0, eq).Trim();
                var val = line.Substring(eq + 1).Trim();
                if (!CameraFiltersKeyRegex.IsMatch(key)) return false;
                if (DisallowedCameraFiltersPresetKeys.Contains(key)) return false;
                if (!IsSafeCameraFiltersValue(val)) return false;
                kvCount++;
            }
            return kvCount > 0;
        }

        static string DecodeIniBytesAuto(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return "";
            try
            {
                if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                    return new UnicodeEncoding(false, false, true).GetString(bytes, 2, bytes.Length - 2);
                if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                    return new UnicodeEncoding(true, false, true).GetString(bytes, 2, bytes.Length - 2);
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                    return new UTF8Encoding(false, true).GetString(bytes, 3, bytes.Length - 3);
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                throw new IniProfileException("invalid");
            }
        }

        public static byte[] MergeCameraFiltersIniBytes(byte[] existingBytes, string presetCameraFiltersIni)
        {
            var presetPairs = new List<KeyValuePair<string, string>>();
            var presetLookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var inPresetSec = false;
            var presetLines = (presetCameraFiltersIni ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (var i = 0; i < presetLines.Length; i++)
            {
                var line = presetLines[i].Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                var secMatch = IniSectionHeaderRegex.Match(line);
                if (secMatch.Success)
                {
                    inPresetSec = string.Equals(secMatch.Groups[1].Value.Trim(), "CameraFilters", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inPresetSec) continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line.Substring(0, eq).Trim();
                var val = line.Substring(eq + 1).Trim();
                if (DisallowedCameraFiltersPresetKeys.Contains(key)) continue;
                if (!IsSafeCameraFiltersValue(val)) continue;
                if (!presetLookup.ContainsKey(key)) presetPairs.Add(new KeyValuePair<string, string>(key, val));
                presetLookup[key] = val;
            }

            var outLines = new List<string>();
            var existing = DecodeIniBytesAuto(existingBytes);
            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(existing))
            {
                outLines.Add("[CameraFilters]");
                for (var i = 0; i < presetPairs.Count; i++)
                    outLines.Add(presetPairs[i].Key + "=" + presetLookup[presetPairs[i].Key]);
            }
            else
            {
                var normalizedExisting = existing.Replace("\r\n", "\n").Replace('\r', '\n');
                if (normalizedExisting.EndsWith("\n", StringComparison.Ordinal))
                    normalizedExisting = normalizedExisting.Substring(0, normalizedExisting.Length - 1);
                var srcLines = normalizedExisting.Split('\n');
                var hasSection = false;
                var inSection = false;
                var insertAt = -1;
                for (var i = 0; i < srcLines.Length; i++)
                {
                    var raw = srcLines[i];
                    var trimmed = raw.Trim();
                    var secMatch = trimmed.Length > 0 ? IniSectionHeaderRegex.Match(trimmed) : Match.Empty;
                    if (secMatch.Success)
                    {
                        var sec = secMatch.Groups[1].Value.Trim();
                        if (inSection && insertAt < 0) insertAt = outLines.Count;
                        inSection = string.Equals(sec, "CameraFilters", StringComparison.OrdinalIgnoreCase);
                        if (inSection) hasSection = true;
                        outLines.Add(raw);
                        continue;
                    }
                    if (inSection && trimmed.Length > 0 && trimmed[0] != ';' && trimmed[0] != '#')
                    {
                        var eq = raw.IndexOf('=');
                        if (eq > 0)
                        {
                            var key = raw.Substring(0, eq).Trim();
                            string newVal;
                            if (!DisallowedCameraFiltersPresetKeys.Contains(key) && presetLookup.TryGetValue(key, out newVal))
                            {
                                outLines.Add(key + "=" + newVal);
                                written.Add(key);
                                continue;
                            }
                        }
                    }
                    outLines.Add(raw);
                }
                if (!hasSection)
                {
                    var header = new List<string> { "[CameraFilters]" };
                    for (var i = 0; i < presetPairs.Count; i++)
                        header.Add(presetPairs[i].Key + "=" + presetLookup[presetPairs[i].Key]);
                    if (outLines.Count > 0 && outLines[outLines.Count - 1].Length != 0) header.Add("");
                    header.AddRange(outLines);
                    outLines = header;
                }
                else
                {
                    var pending = new List<string>();
                    for (var i = 0; i < presetPairs.Count; i++)
                    {
                        if (!written.Contains(presetPairs[i].Key))
                            pending.Add(presetPairs[i].Key + "=" + presetLookup[presetPairs[i].Key]);
                    }
                    if (pending.Count > 0)
                    {
                        if (insertAt < 0)
                        {
                            while (outLines.Count > 0 && outLines[outLines.Count - 1].Trim().Length == 0)
                                outLines.RemoveAt(outLines.Count - 1);
                            outLines.AddRange(pending);
                        }
                        else
                        {
                            var back = insertAt;
                            while (back > 0 && outLines[back - 1].Trim().Length == 0) back--;
                            outLines.InsertRange(back, pending);
                        }
                    }
                }
            }
            var joined = string.Join("\r\n", outLines.ToArray()) + "\r\n";
            var enc = new UnicodeEncoding(false, true);
            var preamble = enc.GetPreamble();
            var body = enc.GetBytes(joined);
            var result = new byte[preamble.Length + body.Length];
            Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
            Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
            return result;
        }

        public static PresetsOverlayDocument ValidateOverlayBytes(byte[] rawBytes)
        {
            if (rawBytes == null || rawBytes.Length == 0 || rawBytes.Length > MaxOverlayBytes)
                return null;
            PresetsOverlayDocument doc;
            try
            {
                var text = new UTF8Encoding(false, true).GetString(rawBytes);
                doc = JsonUtil.Read<PresetsOverlayDocument>(text);
            }
            catch
            {
                return null;
            }
            if (doc == null || doc.Schema != 1 || doc.Revision < BaseRevision)
                return null;
            var validCats = new HashSet<string>(CategoryById.Keys, StringComparer.OrdinalIgnoreCase);
            if (doc.Categories != null)
            {
                if (doc.Categories.Length > 64) return null;
                for (var i = 0; i < doc.Categories.Length; i++)
                {
                    var c = doc.Categories[i];
                    if (c == null || string.IsNullOrEmpty(c.Id) || !OverlayIdRegex.IsMatch(c.Id) || string.Equals(c.Id, "all", StringComparison.OrdinalIgnoreCase))
                        return null;
                    if (string.IsNullOrWhiteSpace(c.LabelZh) || string.IsNullOrWhiteSpace(c.LabelEn) || c.LabelZh.Length > 80 || c.LabelEn.Length > 80)
                        return null;
                    validCats.Add(c.Id);
                }
            }
            if (doc.Presets != null)
            {
                if (doc.Presets.Length > 200) return null;
                for (var i = 0; i < doc.Presets.Length; i++)
                {
                    var p = doc.Presets[i];
                    if (p == null || string.IsNullOrEmpty(p.Id) || !OverlayIdRegex.IsMatch(p.Id))
                        return null;
                    var cat = string.IsNullOrEmpty(p.Category) ? "universal" : p.Category;
                    if (!validCats.Contains(cat) || string.Equals(cat, "all", StringComparison.OrdinalIgnoreCase))
                        return null;
                    if (string.IsNullOrWhiteSpace(p.TitleZh) || string.IsNullOrWhiteSpace(p.TitleEn) || p.TitleZh.Length > 120 || p.TitleEn.Length > 120)
                        return null;
                    if (p.RequiredModels != null)
                    {
                        if (p.RequiredModels.Length > 8) return null;
                        for (var j = 0; j < p.RequiredModels.Length; j++)
                        {
                            var m = p.RequiredModels[j];
                            if (string.IsNullOrWhiteSpace(m) || !AllowedRequiredModels.Contains(m.Trim()))
                                return null;
                        }
                    }
                    if (!IsSafeIniSource(p.IniSource))
                        return null;
                    if (!IsSafeCameraFiltersIni(p.CameraFiltersIni))
                        return null;
                }
            }
            return doc;
        }

        public static bool LoadOverlay(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            try
            {
                var info = new FileInfo(path);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length <= 0 || info.Length > MaxOverlayBytes)
                    return false;
                var bytes = File.ReadAllBytes(path);
                var doc = ValidateOverlayBytes(bytes);
                if (doc == null) return false;

                var mergedCats = new List<PresetCategory>(Categories);
                var catMap = new Dictionary<string, PresetCategory>(CategoryById, StringComparer.OrdinalIgnoreCase);
                var extraAppIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var extraExes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var extraTokens = new List<KeyValuePair<string, string>>();

                if (doc.Categories != null)
                {
                    for (var i = 0; i < doc.Categories.Length; i++)
                    {
                        var c = doc.Categories[i];
                        var item = new PresetCategory(c.Id, c.LabelZh.Trim(), c.LabelEn.Trim());
                        if (!catMap.ContainsKey(c.Id))
                            mergedCats.Add(item);
                        else
                        {
                            for (var k = 0; k < mergedCats.Count; k++)
                                if (string.Equals(mergedCats[k].Id, c.Id, StringComparison.OrdinalIgnoreCase)) { mergedCats[k] = item; break; }
                        }
                        catMap[c.Id] = item;
                        if (c.AppIds != null)
                            for (var j = 0; j < c.AppIds.Length; j++)
                                if (!string.IsNullOrWhiteSpace(c.AppIds[j])) extraAppIds[c.AppIds[j].Trim()] = c.Id;
                        if (c.Exes != null)
                            for (var j = 0; j < c.Exes.Length; j++)
                                if (!string.IsNullOrWhiteSpace(c.Exes[j])) extraExes[c.Exes[j].Trim()] = c.Id;
                        if (c.Tokens != null)
                            for (var j = 0; j < c.Tokens.Length; j++)
                                if (!string.IsNullOrWhiteSpace(c.Tokens[j])) extraTokens.Add(new KeyValuePair<string, string>(c.Tokens[j].Trim(), c.Id));
                    }
                }
                if (doc.AppIds != null)
                    foreach (var kv in doc.AppIds)
                        if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value) && catMap.ContainsKey(kv.Value.Trim()))
                            extraAppIds[kv.Key.Trim()] = kv.Value.Trim();
                if (doc.Exes != null)
                    foreach (var kv in doc.Exes)
                        if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value) && catMap.ContainsKey(kv.Value.Trim()))
                            extraExes[kv.Key.Trim()] = kv.Value.Trim();
                if (doc.Tokens != null)
                    for (var i = 0; i < doc.Tokens.Length; i++)
                    {
                        var pair = doc.Tokens[i];
                        if (pair != null && pair.Length == 2 && !string.IsNullOrWhiteSpace(pair[0]) && !string.IsNullOrWhiteSpace(pair[1]) && catMap.ContainsKey(pair[1].Trim()))
                            extraTokens.Add(new KeyValuePair<string, string>(pair[0].Trim(), pair[1].Trim()));
                    }

                var mergedPresets = new List<BuiltInAsiPreset>(All);
                var presetMap = new Dictionary<string, BuiltInAsiPreset>(ById, StringComparer.OrdinalIgnoreCase);
                var extraCount = 0;
                if (doc.Presets != null)
                {
                    for (var i = 0; i < doc.Presets.Length; i++)
                    {
                        var p = doc.Presets[i];
                        BuiltInAsiPreset original;
                        ById.TryGetValue(p.Id, out original);
                        var built = new BuiltInAsiPreset(
                            p.Id,
                            string.IsNullOrEmpty(p.Category) ? "universal" : p.Category,
                            string.IsNullOrWhiteSpace(p.Author) ? "Al菲比" : p.Author.Trim(),
                            p.BadgeZh ?? "",
                            p.BadgeEn ?? "",
                            p.ModelTagZh ?? "",
                            p.ModelTagEn ?? "",
                            p.TitleZh.Trim(),
                            p.TitleEn.Trim(),
                            p.SubtitleZh ?? "",
                            p.SubtitleEn ?? "",
                            p.GameNoticeZh ?? "",
                            p.GameNoticeEn ?? "",
                            p.TipsZh ?? "",
                            p.TipsEn ?? "",
                            p.IniSource,
                            original == null ? null : original.TierZh,
                            original == null ? null : original.TierEn,
                            p.CameraFiltersIni
                        );
                        if (!presetMap.ContainsKey(built.Id))
                        {
                            mergedPresets.Add(built);
                            extraCount++;
                        }
                        else
                        {
                            for (var k = 0; k < mergedPresets.Count; k++)
                                if (string.Equals(mergedPresets[k].Id, built.Id, StringComparison.OrdinalIgnoreCase)) { mergedPresets[k] = built; break; }
                        }
                        presetMap[built.Id] = built;
                    }
                }

                _active = new OverlaySnapshot(
                    mergedPresets.ToArray(),
                    mergedCats.ToArray(),
                    presetMap,
                    catMap,
                    extraAppIds,
                    extraExes,
                    extraTokens.ToArray(),
                    doc.Revision,
                    true,
                    doc.Updated ?? "",
                    extraCount
                );
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void ResetOverlay()
        {
            _active = BaseSnapshot;
        }

        public static BuiltInAsiPreset[] GetAll() { return _active.AllPresets; }
        public static PresetCategory[] GetCategories() { return _active.AllCategories; }
        public static int ActiveRevision { get { return _active.Revision; } }
        public static bool HasOverlay { get { return _active.HasOverlay; } }
        public static string OverlayUpdated { get { return _active.Updated; } }
        public static int OverlayExtraCount { get { return _active.ExtraPresetCount; } }

        public static bool IsBuiltInTag(string tag)
        {
            return !string.IsNullOrEmpty(tag) && tag.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase);
        }

        public static BuiltInAsiPreset FindById(string id)
        {
            BuiltInAsiPreset preset;
            return !string.IsNullOrEmpty(id) && _active.PresetById.TryGetValue(id, out preset) ? preset : null;
        }

        public static BuiltInAsiPreset FindByTag(string tag)
        {
            if (!IsBuiltInTag(tag)) return null;
            return FindById(tag.Substring(TagPrefix.Length));
        }

        public static PresetCategory FindCategory(string categoryId)
        {
            PresetCategory cat;
            return !string.IsNullOrEmpty(categoryId) && _active.CatById.TryGetValue(categoryId, out cat) ? cat : null;
        }

        public static string DetectCategory(GameInfo game)
        {
            if (game == null) return "";
            var appId = "";
            if (!string.IsNullOrEmpty(game.Id) && game.Id.StartsWith("steam:", StringComparison.OrdinalIgnoreCase))
                appId = game.Id.Substring(6);
            return DetectCategory(appId, game.Exe, game.RootDirectory, game.DisplayName);
        }

        public static string DetectCategory(string appId, string exePath, string rootDir, string displayName)
        {
            var snap = _active;
            string cat;
            if (!string.IsNullOrEmpty(appId))
            {
                var trimmed = appId.Trim();
                if (snap.ExtraAppIds.TryGetValue(trimmed, out cat) || AppIdToCategory.TryGetValue(trimmed, out cat))
                    return cat;
            }
            if (!string.IsNullOrEmpty(exePath))
            {
                var exeName = Path.GetFileName(exePath);
                if (!string.IsNullOrEmpty(exeName) && (snap.ExtraExes.TryGetValue(exeName, out cat) || ExeToCategory.TryGetValue(exeName, out cat)))
                    return cat;
            }
            var normExe = string.IsNullOrEmpty(exePath) ? "" : exePath.Replace('/', '\\');
            var normRoot = string.IsNullOrEmpty(rootDir) ? "" : rootDir.Replace('/', '\\');
            var title = displayName ?? "";
            for (var i = 0; i < snap.ExtraTokens.Length; i++)
            {
                var token = snap.ExtraTokens[i].Key;
                if ((normExe.Length > 0 && normExe.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (normRoot.Length > 0 && normRoot.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (title.Length > 0 && title.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0))
                    return snap.ExtraTokens[i].Value;
            }
            for (var i = 0; i < PathAndTitleTokens.Length; i++)
            {
                var token = PathAndTitleTokens[i].Key;
                if ((normExe.Length > 0 && normExe.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (normRoot.Length > 0 && normRoot.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (title.Length > 0 && title.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0))
                    return PathAndTitleTokens[i].Value;
            }
            return "";
        }
    }
}
