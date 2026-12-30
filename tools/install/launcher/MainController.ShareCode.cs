using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace OptScalerNR.Launcher
{
    public sealed partial class MainController
    {
        Button _mochiShareCodeButton;
        Button _styleInButton;

        void InitShareCode()
        {
            var communityButton = _window.FindName("CommunityPresetsButton") as Button;
            if (communityButton != null) communityButton.Click += delegate { ShowCommunityPresets(); };
            var communityCardButton = _window.FindName("CommunityPresetsCardButton") as Button;
            if (communityCardButton != null) communityCardButton.Click += delegate { ShowCommunityPresets(); };
            _mochiShareCodeButton = _window.FindName("MochiShareCodeButton") as Button;
            if (_mochiShareCodeButton != null) _mochiShareCodeButton.Click += delegate { OpenPresetLibraryDialog(); };
            _styleInButton = _window.FindName("StyleInButton") as Button;
            if (_styleInButton != null) _styleInButton.Click += delegate { ShowShareCode(true); };

        }

        void RefreshShareCode(bool enabled)
        {
            var title = _window.FindName("StyleShareTitle") as TextBlock;
            var sub = _window.FindName("StyleShareSub") as TextBlock;
            if (title != null) title.Text = L("画面风格分享", "Visual style sharing");
            if (sub != null)
                sub.Text = L("一键套用推荐预设或社区调色作品，也可通过分享码与朋友互传 NR 与滤镜画面参数",
                             "Apply curated or community visual presets, or exchange NR & filter share codes with friends");
            if (_styleInButton != null)
            {
                _styleInButton.Content = L("分享码", "Share Code");
                _styleInButton.ToolTip = L("导出当前画风分享码，或导入别人的分享码",
                                           "Export your current look as a share code or import someone else's");
                _styleInButton.IsEnabled = enabled;
            }
        }

        // WPF renders emoji as monochrome glyphs (no color-font support), so the sparkle is a
        // vector path in emoji gold instead of the ✨ character
        object SparkleLabel(string text, bool onAccent = false)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var mainFill = onAccent
                ? System.Windows.Media.Color.FromRgb(0xFF, 0xE0, 0x66)
                : System.Windows.Media.Color.FromRgb(0xF5, 0xC5, 0x18);
            var mainStroke = onAccent
                ? System.Windows.Media.Color.FromRgb(0xF5, 0xC5, 0x18)
                : System.Windows.Media.Color.FromRgb(0xD4, 0x9A, 0x0A);
            var miniFill = onAccent
                ? System.Windows.Media.Color.FromRgb(0xFF, 0xF3, 0xB0)
                : System.Windows.Media.Color.FromRgb(0xFF, 0xE0, 0x66);
            var star = new System.Windows.Shapes.Path
            {
                Data = System.Windows.Media.Geometry.Parse("M 6 0 L 7.2 4.2 L 11.5 5.5 L 7.2 6.8 L 6 11 L 4.8 6.8 L 0.5 5.5 L 4.8 4.2 Z"),
                Fill = new System.Windows.Media.SolidColorBrush(mainFill),
                Stroke = new System.Windows.Media.SolidColorBrush(mainStroke),
                StrokeThickness = 0.4,
                Width = 11, Height = 11, Stretch = System.Windows.Media.Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };
            var mini = new System.Windows.Shapes.Path
            {
                Data = System.Windows.Media.Geometry.Parse("M 2.6 0 L 3.1 1.5 L 4.6 2 L 3.1 2.5 L 2.6 4 L 2.1 2.5 L 0.6 2 L 2.1 1.5 Z"),
                Fill = new System.Windows.Media.SolidColorBrush(miniFill),
                Width = 4.5, Height = 4.5, Stretch = System.Windows.Media.Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-9, 0, 0, 0)
            };
            var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(star); panel.Children.Add(mini); panel.Children.Add(label);
            return panel;
        }

        static string ExtractCode(string text) { return MochizukiShareCode.ExtractCode(text); }

        string ShareError(Exception error)
        {
            var code = error as MochizukiShareCode.CodeException;
            if (code == null) return L("操作没成功，再试一次或检查文件权限。", "The operation failed. Try again or check file permissions.");
            switch (code.Reason) {
                case "old": return L("旧版风格码不适用于 ASI 版本，请在当前版本重新导出。",
                                      "Old style codes do not apply to the ASI version. Export again with this version.");
                case "prefix": return L("没认出画面分享码。确认复制了完整的分享内容（里面会有一段 MZ5 或 MZ6 开头的字符）。",
                                        "No share code found. Make sure you copied the full share text (including the MZ5 or MZ6 part).");
                case "empty": return L("当前选中的范围内没有可导出的有效参数。",
                                       "No exportable visual parameters were found in the selected scope.");
                case "crc": return L("内容好像没复制全，少了一截。把整段分享内容重新复制一遍试试？",
                                     "Looks like part of the text was cut off. Try copying the whole thing again.");
                case "index": return L("这段分享码来自更新的版本，更新启动器后再试。", "This share code needs a newer launcher. Update first.");
                case "range": return L("这段分享码的内容有问题，可能没复制全。", "The share code looks incomplete.");
                case "duplicate": return L("这段分享码的内容有问题，可能没复制全。", "The share code looks incomplete.");
                case "encoding": return L("游戏设置文件不是常见的编码，无法读取。", "The game INI uses an unsupported encoding.");
                case "value": return L("这段分享码的内容有问题，可能没复制全。", "The share code looks incomplete.");
                case "unknown": return L("这段分享码包含当前安装包不支持的字段，请更新启动器。",
                                         "This share code uses settings this launcher does not support. Update the launcher.");
                case "layer": return L("分享码里的图层编号无效。", "The share code has an invalid layer number.");
                case "version": return L("分享码版本不受支持，请更新启动器。", "The share code version is not supported. Update the launcher.");
                default: return L("没认出画面分享码。确认复制了完整的分享内容。", "No share code recognized. Copy the full share text.");
            }
        }

        string ShareDisplayValue(string key, string value, bool chinese)
        {
            if (string.Equals(key, "Placement", StringComparison.OrdinalIgnoreCase)) {
                string v = (value ?? "").Trim().ToLowerInvariant();
                if (v == "before") return chinese ? "超分前 (before)" : "Before upscaler (before)";
                if (v == "after") return chinese ? "超分后 (after)" : "After upscaler (after)";
                if (v == "present") return chinese ? "最佳效果 (present)" : "Best result (present)";
            }
            return value;
        }

        string ShareGroup(string section, int layer, string key, bool chinese)
        {
            if (layer > 0) {
                string cat = ShareCategory(key, chinese);
                return (chinese ? "图层 " : "Layer ") + layer + (cat.Length > 0 ? " · " + cat : "");
            }
            if (string.Equals(section, "CameraFilters", StringComparison.OrdinalIgnoreCase))
                return chinese ? "CameraFilters 滤镜" : "CameraFilters";
            if (string.Equals(section, "Network", StringComparison.OrdinalIgnoreCase))
                return chinese ? "网络" : "Network";
            if (string.Equals(section, "Preprocess", StringComparison.OrdinalIgnoreCase))
                return chinese ? "前处理" : "Preprocess";
            if (string.Equals(section, "RenoDX", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(section, "wilsjo2", StringComparison.OrdinalIgnoreCase))
                return (chinese ? "全局 · " : "Global · ") + ShareCategory(key, chinese);
            return "[" + section + "]";
        }

        string ShareCategory(string key, bool chinese)
        {
            if (key == "Processing" || key == "Placement" || key == "Network" || key == "Enabled")
                return chinese ? "处理" : "Processing";
            if (key.StartsWith("NRLook", StringComparison.OrdinalIgnoreCase)) return "Look";
            if (key.StartsWith("NRPass", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRFast", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("Fast", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("Pass", StringComparison.OrdinalIgnoreCase) ||
                key == "NRUnlockPasses" || key == "NRChainedHistory" || key == "NRNoiseEveryFrame" ||
                key == "Passes" || key == "UnlockPasses" || key == "NoiseEveryFrame" || key == "PRESET" ||
                key == "Preset" || key == "Style" || key == "Intensity")
                return "Pass";
            if (key.StartsWith("NRSdr", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRDisplay", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRCodec", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRSource", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRLinear", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRProxy", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRPaper", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRDiffuse", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRPQ", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRFeed", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRPresent", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRNorm", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRMVec", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRDepth", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NROutput", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("NRHook", StringComparison.OrdinalIgnoreCase))
                return chinese ? "HDR / 编码" : "HDR / Encoding";
            return chinese ? "风格" : "Style";
        }

        void RenderShareEntries(StackPanel host, IList<MochizukiShareCode.Entry> entries, bool chinese)
        {
            host.Children.Clear();
            string group = null;
            foreach (var entry in entries) {
                string next = ShareGroup(entry.Section, entry.Layer, entry.Key, chinese);
                if (group != next) {
                    group = next;
                    host.Children.Add(new TextBlock {
                        Text = next, FontWeight = FontWeights.SemiBold, FontSize = 11.5,
                        Foreground = TryFindResourceString("ThemeMuted"), Margin = new Thickness(0, 7, 0, 2)
                    });
                }
                string shown = ShareDisplayValue(entry.Key, entry.Value, chinese);
                if (entry.Reset) shown = ShareDisplayValue(entry.Key, entry.OldValue ?? entry.Value, chinese) + (chinese ? " → 默认" : " → default");
                else if (!string.IsNullOrEmpty(entry.OldValue)) shown = ShareDisplayValue(entry.Key, entry.OldValue, chinese) + " → " + shown;
                host.Children.Add(new TextBlock {
                    Text = entry.Key + " = " + shown,
                    TextWrapping = TextWrapping.Wrap, FontSize = 11.5,
                    Margin = new Thickness(10, 1, 0, 1), ToolTip = entry.Key + " = " + entry.Value,
                    Foreground = TryFindResourceString("ThemeInk")
                });
            }
        }

        void RenderShareDetails(StackPanel allHost, Button allToggle, ScrollViewer allScroll,
                                StackPanel diffHost, TextBlock diffHeader, Border diffBorder,
                                MochizukiShareCode.DecodedCode code, bool import, string path, string cfPath,
                                bool includeNr, bool includeCf, bool chinese)
        {
            allScroll.Visibility = Visibility.Collapsed;
            diffBorder.Visibility = Visibility.Collapsed;
            if (code == null) {
                allHost.Children.Clear();
                diffHost.Children.Clear();
                allToggle.Tag = 0;
                allToggle.Content = L("全部参数 ▸", "All settings ▸");
                allToggle.IsEnabled = false;
                return;
            }
            bool doNr = includeNr && code.HasDlssnr;
            bool doCf = includeCf && code.HasCameraFilters;
            bool hasNrTarget = doNr && !string.IsNullOrEmpty(path) && File.Exists(path);
            bool hasCfTarget = doCf && !string.IsNullOrEmpty(cfPath);
            var changed = new List<MochizukiShareCode.Entry>();
            if (import && hasNrTarget) {
                try { changed = MochizukiShareCode.ChangedEntries(File.ReadAllBytes(path), code); } catch { }
            }
            var resets = new List<MochizukiShareCode.Entry>();
            var direct = new List<MochizukiShareCode.Entry>();
            foreach (var entry in changed) {
                if (entry.Reset) resets.Add(entry); else direct.Add(entry);
            }
            if (import && hasCfTarget) {
                byte[] existingCf = null;
                try { if (File.Exists(cfPath)) existingCf = File.ReadAllBytes(cfPath); } catch { }
                try { direct.AddRange(MochizukiShareCode.ChangedCameraFiltersEntries(existingCf, code)); } catch { }
            }
            var allEntries = new List<MochizukiShareCode.Entry>();
            if (doNr) allEntries.AddRange(code.Entries);
            if (doCf) allEntries.AddRange(code.CameraFiltersEntries);
            allEntries.AddRange(resets);
            allToggle.Tag = allEntries.Count;
            allToggle.IsEnabled = allEntries.Count > 0;
            allToggle.Content = (chinese ? "全部参数（" : "All settings (") + allEntries.Count + (chinese ? "） ▸" : ") ▸");
            RenderShareEntries(allHost, allEntries, chinese);
            if (!import || (!hasNrTarget && !hasCfTarget)) return;
            if (direct.Count == 0 && resets.Count == 0) {
                diffHost.Children.Clear();
                diffHeader.Text = L("与当前配置一致", "No changes from the current config");
                diffBorder.Visibility = Visibility.Visible;
                return;
            }
            string header = direct.Count > 0
                ? (chinese ? "与当前配置不同（" : "Changes from current config (") + direct.Count + (chinese ? " 项）" : ")")
                : (chinese ? "本次不改风格值" : "No style values overwritten");
            if (resets.Count > 0)
                header += (chinese ? " · 另有 " : " · plus ") + resets.Count + (chinese ? " 项恢复默认" : " restoring defaults");
            diffHeader.Text = header;
            var shownDirect = MochizukiShareCode.LimitEntries(direct, 30);
            if (direct.Count == 0 && resets.Count > 0) shownDirect = MochizukiShareCode.LimitEntries(resets, 30);
            RenderShareEntries(diffHost, shownDirect, chinese);
            int hidden = direct.Count + resets.Count - shownDirect.Count;
            if (hidden > 0) {
                diffHost.Children.Add(new TextBlock {
                    Text = (chinese ? "还有 " : "") + hidden + (chinese ? " 项，展开全部参数查看" : " more; open All settings"),
                    FontSize = 11, Foreground = TryFindResourceString("ThemeMuted"), Margin = new Thickness(10, 3, 0, 0)
                });
            }
            diffBorder.Visibility = Visibility.Visible;
        }

        static string[] RequiredModelFiles(MochizukiShareCode.DecodedCode code)
        {
            var files = new List<string>();
            foreach (var entry in code.Entries)
            {
                if (!string.Equals(entry.Key, "Network", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(entry.Key, "Model", StringComparison.OrdinalIgnoreCase)) continue;
                var network = (entry.Value ?? "").Trim().ToUpperInvariant();
                string file = null;
                if (network == "CC_SMALL_FP8" || network == "SMALL") file = "CC_SMALL_FP8.bin";
                else if (network == "CC_SMALL_FP8_OPTIMIZED" || network == "CC_SMALL_FP8_EXPERIMENTAL") file = "CC_SMALL_FP8_OPTIMIZED.bin";
                else if (network == "CC_SILVER_AARDWOLD" || network == "ORIGINAL") file = "CC_SILVER_AARDWOLD.bin";
                else if (network == "CC_SILVER_AARDWOLD_OPTIMIZED" || network == "CC_SILVER_AARDWOLD_INT4_MIXED") file = "CC_SILVER_AARDWOLD_OPTIMIZED.bin";
                if (file != null && !files.Contains(file)) files.Add(file);
            }
            return files.ToArray();
        }

        string MissingModelWarning(string gameDir, MochizukiShareCode.DecodedCode code)
        {
            var missing = new List<string>();
            foreach (var file in RequiredModelFiles(code))
            {
                bool found = File.Exists(Path.Combine(gameDir, "dlssnr-amd", file));
                if (!found && string.Equals(file, "CC_SMALL_FP8_OPTIMIZED.bin", StringComparison.OrdinalIgnoreCase))
                    found = File.Exists(Path.Combine(gameDir, "dlssnr-amd", "CC_SMALL_FP8_OPTIMIZED_RDNA4.bin"));
                else if (!found && string.Equals(file, "CC_SILVER_AARDWOLD_OPTIMIZED.bin", StringComparison.OrdinalIgnoreCase))
                    found = File.Exists(Path.Combine(gameDir, "dlssnr-amd", "CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin"));
                if (!found) missing.Add(file);
            }
            if (missing.Count == 0) return "";
            return L("\n缺少模型文件：", "\nMissing model files: ") + string.Join(", ", missing.ToArray()) +
                L("（不会自动替换网络；安装或生成后再套用）", " (the network is not changed here; install or generate it first)");
        }

        bool ShowShareCode(bool import, string presetCode = null, Window owner = null)
        {
            var game = CaptureIniGame();
            if (!CanUseIniGame(game)) return false;
            string executable = _selectedGame.Exe;
            string path = DlssnrLocalData.ResolveActiveDlssnrIni(game.Directory, executable);
            string cfPath = Path.Combine(game.Directory, "CameraFilters.ini");
            bool hasDlssnrIni = !string.IsNullOrEmpty(path) && File.Exists(path);
            bool hasCfIni = File.Exists(cfPath);
            bool hasCfPlugin = File.Exists(Path.Combine(game.Directory, "OptiScaler", "plugins", "CameraFilters.asi"));
            if (!hasDlssnrIni && !hasCfIni && !hasCfPlugin) { SetIniStatus("noini", ""); return false; }
            bool applied = false;
            try {
                var dialog = DialogTheme.Create(owner ?? _window, L("画面风格分享", "Visual style sharing"), 620);
                var panel = new StackPanel { Margin = new Thickness(22) };
                var modeRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
                var exportRadio = new RadioButton { Content = L("导出（发出我的画面）", "Export (share my look)"), GroupName = "ShareCodeMode", Margin = new Thickness(0, 0, 14, 0) };
                var importRadio = new RadioButton { Content = L("导入（换上别人的画面）", "Import (wear someone's look)"), GroupName = "ShareCodeMode" };
                modeRow.Children.Add(exportRadio); modeRow.Children.Add(importRadio);
                panel.Children.Add(modeRow);
                if (presetCode != null) modeRow.Visibility = Visibility.Collapsed;
                var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
                panel.Children.Add(hint);
                var scopeRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
                scopeRow.Children.Add(new TextBlock {
                    Text = L("分享范围：", "Scope: "),
                    Foreground = TryFindResourceString("ThemeMuted"),
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                });
                var scopeAll = new RadioButton { Content = L("全部 (NR + 滤镜)", "All (NR + CF)"), GroupName = "ShareExportScope", Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                var scopeNr = new RadioButton { Content = L("仅 DLSSNR", "DLSSNR only"), GroupName = "ShareExportScope", Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                var scopeCf = new RadioButton { Content = L("仅 CameraFilters", "CameraFilters only"), GroupName = "ShareExportScope", VerticalAlignment = VerticalAlignment.Center };
                scopeRow.Children.Add(scopeAll); scopeRow.Children.Add(scopeNr); scopeRow.Children.Add(scopeCf);
                panel.Children.Add(scopeRow);
                var input = new TextBox
                {
                    TextWrapping = TextWrapping.Wrap, Height = 78, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Background = TryFindResourceString("ThemeSurface"),
                    Foreground = TryFindResourceString("ThemeInk"),
                    BorderBrush = TryFindResourceString("ThemeBorder"),
                    Padding = new Thickness(6, 4, 6, 4)
                };
                panel.Children.Add(input);
                var applyScopeRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
                var applyNrCheck = new CheckBox { Content = L("应用 DLSSNR-AMD 参数", "Apply DLSSNR-AMD"), IsChecked = true, Margin = new Thickness(0, 0, 14, 0) };
                var applyCfCheck = new CheckBox { Content = L("应用 CameraFilters 滤镜", "Apply CameraFilters"), IsChecked = true };
                applyScopeRow.Children.Add(applyNrCheck); applyScopeRow.Children.Add(applyCfCheck);
                panel.Children.Add(applyScopeRow);
                var includeGame = new CheckBox { Content = L("附带游戏名（朋友导入时会显示这段画面来自哪个游戏）", "Include game title (shown to whoever imports it)"), IsChecked = true, Margin = new Thickness(0, 10, 0, 0) };
                panel.Children.Add(includeGame);
                var sourceRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
                var pickIni = new Button { Content = L("从 ASI INI 读取…", "Read ASI INI…"), MinWidth = 110, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 3, 10, 3) };
                var sourceHint = new TextBlock { Foreground = TryFindResourceString("ThemeMuted"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 330 };
                sourceHint.Text = hasDlssnrIni
                    ? L("默认：当前游戏的 dlssnr-amd.ini（ASI 配置）", "Default: the current game's dlssnr-amd.ini (ASI config)")
                    : L("当前游戏暂无 dlssnr-amd.ini，可手动选择", "No dlssnr-amd.ini found; pick one manually");
                sourceRow.Children.Add(pickIni); sourceRow.Children.Add(sourceHint);
                panel.Children.Add(sourceRow);
                var noteHint = new TextBlock { Text = L("备注（可选，随分享码一起发过去）：", "Note (optional, travels with the code):"), Foreground = TryFindResourceString("ThemeMuted"), FontSize = 11, Margin = new Thickness(0, 8, 0, 2) };
                var noteBox = new TextBox { Height = 26, Padding = new Thickness(6, 3, 6, 3), Background = TryFindResourceString("ThemeSurface"), Foreground = TryFindResourceString("ThemeInk"), BorderBrush = TryFindResourceString("ThemeBorder") };
                var notePlaceholder = L("给这段画面起个名字，比如：夜之城 冷蓝电影感", "Name this look, e.g. cold cinematic night");
                noteBox.Text = notePlaceholder; noteBox.Foreground = TryFindResourceString("ThemeMuted");
                bool noteDirty = false;
                noteBox.GotFocus += delegate { if (!noteDirty) { noteBox.Text = ""; noteBox.Foreground = TryFindResourceString("ThemeInk"); } };
                noteBox.LostFocus += delegate { if (!noteDirty && noteBox.Text.Length == 0) { noteBox.Text = notePlaceholder; noteBox.Foreground = TryFindResourceString("ThemeMuted"); } };
                panel.Children.Add(noteHint); panel.Children.Add(noteBox);
                var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) };
                panel.Children.Add(summary);
                var diffHeader = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold };
                var diffHost = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
                var diffScroll = new ScrollViewer {
                    Content = diffHost, MaxHeight = 150,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                };
                var diffBorder = new Border {
                    Background = TryFindResourceString("ThemeSurface"), BorderBrush = TryFindResourceString("ThemeBorder"),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 7),
                    Visibility = Visibility.Collapsed
                };
                var diffContent = new StackPanel();
                diffContent.Children.Add(diffHeader); diffContent.Children.Add(diffScroll);
                diffBorder.Child = diffContent;
                var allHost = new StackPanel();
                var allScroll = new ScrollViewer {
                    Content = allHost, MaxHeight = 180, Visibility = Visibility.Collapsed,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Margin = new Thickness(0, 2, 0, 7)
                };
                var allToggle = new Button {
                    Content = L("全部参数 ▸", "All settings ▸"), Style = dialog.FindResource("GhostButton") as Style,
                    HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(9, 3, 9, 3),
                    Margin = new Thickness(0, 2, 0, 0)
                };
                allToggle.Click += delegate {
                    bool open = allScroll.Visibility != Visibility.Visible;
                    allScroll.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                    bool zh = L("zh", "en") == "zh";
                    int count = allToggle.Tag is int ? (int)allToggle.Tag : 0;
                    allToggle.Content = count > 0
                        ? (zh ? "全部参数（" : "All settings (") + count + (zh ? "）" : ")") + (open ? " ▾" : " ▸")
                        : (zh ? "全部参数" : "All settings") + (open ? " ▾" : " ▸");
                };
                panel.Children.Add(diffBorder);
                panel.Children.Add(allToggle);
                panel.Children.Add(allScroll);
                byte[] exportedIni = null;
                byte[] cfIniBytes = null;
                bool nrReadFailed = false, cfReadFailed = false;
                if (hasDlssnrIni) {
                    try { exportedIni = File.ReadAllBytes(path); } catch (IOException) { nrReadFailed = true; }
                }
                if (hasCfIni) {
                    try { cfIniBytes = File.ReadAllBytes(cfPath); } catch (IOException) { cfReadFailed = true; }
                }
                bool scopeInitialized = false;
                bool updatingScope = false;
                bool updatingApplyChecks = false;
                string lastParsedCode = null;
                bool lastShowDiffLine = false;
                bool isExport = !import;
                MochizukiShareCode.DecodedCode validatedDecoded = null;
                Action renderMode = null;
                RoutedEventHandler switchMode = delegate {
                    var nowExport = exportRadio.IsChecked == true;
                    if (nowExport == isExport) return;
                    isExport = nowExport;
                    if (renderMode != null) renderMode();
                };
                exportRadio.Checked += switchMode; importRadio.Checked += switchMode;
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                var close = new Button { Content = L("关闭", "Close"), MinWidth = 75, Margin = new Thickness(6) };
                close.Click += delegate { dialog.Close(); };
                var action = new Button { MinWidth = 100, Margin = new Thickness(6) };
                var apply = new Button { MinWidth = 110, Margin = new Thickness(6), IsEnabled = false, Visibility = Visibility.Collapsed };
                string validated = null, validatedGame = "";

                Action updateApplyEnabled = delegate {
                    if (isExport || validatedDecoded == null) { apply.IsEnabled = false; return; }
                    bool canNr = validatedDecoded.HasDlssnr && hasDlssnrIni;
                    bool canCf = validatedDecoded.HasCameraFilters;
                    if (validatedDecoded.HasDlssnr && validatedDecoded.HasCameraFilters)
                        apply.IsEnabled = (canNr && applyNrCheck.IsChecked == true) || (canCf && applyCfCheck.IsChecked == true);
                    else if (validatedDecoded.HasDlssnr)
                        apply.IsEnabled = canNr;
                    else
                        apply.IsEnabled = canCf;
                };
                Action<MochizukiShareCode.DecodedCode, string, bool> previewImport = delegate (MochizukiShareCode.DecodedCode values, string code, bool showDiffLine) {
                    bool zh = L("zh", "en") == "zh";
                    bool isNewCode = !string.Equals(lastParsedCode, code, StringComparison.Ordinal);
                    lastParsedCode = code;
                    lastShowDiffLine = showDiffLine;
                    if (values.HasDlssnr && values.HasCameraFilters) {
                        applyScopeRow.Visibility = Visibility.Visible;
                        if (isNewCode) {
                            updatingApplyChecks = true;
                            applyNrCheck.IsEnabled = hasDlssnrIni;
                            applyNrCheck.IsChecked = hasDlssnrIni;
                            applyCfCheck.IsEnabled = true;
                            applyCfCheck.IsChecked = true;
                            updatingApplyChecks = false;
                        } else {
                            applyNrCheck.IsEnabled = hasDlssnrIni;
                            if (!hasDlssnrIni && applyNrCheck.IsChecked == true) {
                                updatingApplyChecks = true;
                                applyNrCheck.IsChecked = false;
                                updatingApplyChecks = false;
                            }
                        }
                    } else {
                        applyScopeRow.Visibility = Visibility.Collapsed;
                    }
                    bool inclNr = values.HasDlssnr && (!values.HasCameraFilters || applyNrCheck.IsChecked == true) && hasDlssnrIni;
                    bool inclCf = values.HasCameraFilters && (!values.HasDlssnr || applyCfCheck.IsChecked == true);
                    string noteLine = values.Note.Length > 0
                        ? (showDiffLine ? L("备注：", "Note: ") + values.Note + "\n" : L("（备注：" + values.Note + "）\n", " (note: " + values.Note + ")\n"))
                        : "";
                    string bodyText = noteLine + MochizukiShareCode.Summary(values, zh);
                    if (showDiffLine) {
                        int difference = 0;
                        if (inclNr) {
                            try { difference += MochizukiShareCode.ChangedEntries(File.ReadAllBytes(path), values).Count; } catch { }
                        }
                        if (inclCf) {
                            byte[] curCf = null;
                            try { if (File.Exists(cfPath)) curCf = File.ReadAllBytes(cfPath); } catch { }
                            difference += MochizukiShareCode.ChangedCameraFiltersEntries(curCf, values).Count;
                        }
                        bodyText += L("\n将更改 ", "\nWill change ") + difference + L(" 项画面设置", " visual settings");
                        if (inclNr)
                            bodyText += L("（DLSSNR 其余风格参数恢复默认；CameraFilters 保留未包含键）。", " (other DLSSNR visual keys reset to default; CameraFilters keeps untouched keys).");
                        else if (inclCf)
                            bodyText += L("（保留未包含的本机键与 [Games]）。", " (untouched local keys and [Games] are preserved).");
                        else
                            bodyText += L("。", ".");
                    }
                    if (inclNr)
                        bodyText += MissingModelWarning(game.Directory, values);
                    else if (values.HasDlssnr && !hasDlssnrIni)
                        bodyText += values.HasCameraFilters
                            ? L("\n提示：当前游戏尚未生成 dlssnr-amd.ini，本次仅应用 CameraFilters 滤镜。", "\nNote: dlssnr-amd.ini is not present; only CameraFilters will be applied.")
                            : L("\n提示：当前游戏尚未生成 dlssnr-amd.ini，无法应用 DLSSNR 参数。", "\nNote: dlssnr-amd.ini is not present, so DLSSNR parameters cannot be applied.");
                    if (inclCf && !hasCfPlugin)
                        bodyText += L("\n提示：当前游戏尚未安装 CameraFilters.asi，写入的 CameraFilters.ini 将在安装后生效。", "\nNote: CameraFilters.asi is not installed yet; CameraFilters.ini will take effect once installed.");
                    summary.Text = bodyText;
                    RenderShareDetails(allHost, allToggle, allScroll, diffHost, diffHeader, diffBorder, values, true, path, cfPath, inclNr || (values.HasDlssnr && !values.HasCameraFilters), inclCf || (values.HasCameraFilters && !values.HasDlssnr), zh);
                    validated = code; validatedGame = values.GameTag; validatedDecoded = values;
                    updateApplyEnabled();
                };

                renderMode = delegate {
                    bool zh = L("zh", "en") == "zh";
                    action.Content = isExport ? L("复制分享码", "Copy code") : L("解析", "Parse");
                    action.Style = (isExport ? dialog.FindResource("DialogPrimary") : dialog.FindResource("GhostButton")) as Style;
                    action.IsEnabled = true;
                    apply.Content = L("立即换上这套画面", "Apply this look");
                    apply.Style = dialog.FindResource("DialogPrimary") as Style;
                    apply.Visibility = isExport ? Visibility.Collapsed : Visibility.Visible;
                    apply.IsEnabled = false; validated = null; validatedGame = ""; validatedDecoded = null;
                    lastParsedCode = null; lastShowDiffLine = false;
                    applyScopeRow.Visibility = Visibility.Collapsed;
                    includeGame.Visibility = isExport ? Visibility.Visible : Visibility.Collapsed;
                    noteHint.Visibility = noteBox.Visibility = isExport ? Visibility.Visible : Visibility.Collapsed;
                    scopeRow.Visibility = isExport ? Visibility.Visible : Visibility.Collapsed;
                    hint.Text = isExport
                        ? L("你调好的画面风格会变成下面这段分享码（只含画面参数，不动其他设置）。复制后发给朋友或发到群里，TA 粘贴解析后就能用上一模一样的画面。",
                           "Your tuned look becomes the share code below (visual parameters only, nothing else changes). Send it to friends or chat; they paste, parse and wear your exact look.")
                        : L("粘贴别人分享的码（直接粘贴整段分享文本也行，会自动找出里面的码），解析预览后套用。",
                           "Paste a shared code (pasting the whole share text works too, the code inside is found automatically), parse, then apply.");
                    if (presetCode != null)
                        hint.Text = L("预览社区预设的参数差异，确认后应用到当前游戏。", "Review this preset's changes before applying it to the selected game.");
                    input.IsReadOnly = isExport || presetCode != null;
                    summary.Text = "";
                    RenderShareDetails(allHost, allToggle, allScroll, diffHost, diffHeader, diffBorder, null, !isExport, path, cfPath, true, true, false);
                    if (isExport) {
                        bool hasNrSrc = exportedIni != null;
                        bool hasCfSrc = cfIniBytes != null;
                        updatingScope = true;
                        scopeAll.IsEnabled = hasNrSrc && hasCfSrc;
                        scopeNr.IsEnabled = hasNrSrc;
                        scopeCf.IsEnabled = hasCfSrc;
                        if (!scopeInitialized) {
                            scopeInitialized = true;
                            if (hasNrSrc && hasCfSrc && MochizukiShareCode.IsCameraFiltersEnabled(cfIniBytes))
                                scopeAll.IsChecked = true;
                            else if (hasNrSrc)
                                scopeNr.IsChecked = true;
                            else if (hasCfSrc)
                                scopeCf.IsChecked = true;
                            else
                                scopeNr.IsChecked = true;
                        } else if ((scopeAll.IsChecked == true && !scopeAll.IsEnabled) ||
                                   (scopeNr.IsChecked == true && !scopeNr.IsEnabled) ||
                                   (scopeCf.IsChecked == true && !scopeCf.IsEnabled)) {
                            if (scopeAll.IsEnabled) scopeAll.IsChecked = true;
                            else if (scopeNr.IsEnabled) scopeNr.IsChecked = true;
                            else if (scopeCf.IsEnabled) scopeCf.IsChecked = true;
                        }
                        updatingScope = false;
                        bool useNr = (scopeAll.IsChecked == true || scopeNr.IsChecked == true) && hasNrSrc;
                        bool useCf = (scopeAll.IsChecked == true || scopeCf.IsChecked == true) && hasCfSrc;
                        sourceRow.Visibility = scopeCf.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
                        if (!useNr && !useCf) {
                            input.Text = "";
                            action.IsEnabled = false;
                            if (nrReadFailed || cfReadFailed)
                                summary.Text = L("配置文件正被占用或无法读取，请关闭占用程序后重试。", "Config file is locked or unreadable. Close the process using it and retry.");
                            else
                                summary.Text = L("当前游戏尚未生成可导出的 dlssnr-amd.ini 或 CameraFilters.ini。", "No exportable dlssnr-amd.ini or CameraFilters.ini found for this game.");
                            return;
                        }
                        try {
                            string encoded = MochizukiShareCode.Encode(
                                useNr ? exportedIni : null,
                                useCf ? cfIniBytes : null,
                                includeGame.IsChecked == true ? executable : null,
                                noteDirty ? MochizukiShareCode.SanitizeNote(noteBox.Text) : null);
                            var decoded = MochizukiShareCode.Decode(encoded);
                            if (useNr && useCf && (!decoded.HasDlssnr || !decoded.HasCameraFilters || decoded.Entries.Count == 0)) {
                                input.Text = "";
                                action.IsEnabled = false;
                                summary.Text = !decoded.HasCameraFilters
                                    ? L("CameraFilters.ini 中没有可导出的视觉参数，请改选「仅 DLSSNR」。", "CameraFilters.ini has no exportable visual parameters. Switch to \"DLSSNR only\".")
                                    : L("dlssnr-amd.ini 中没有可导出的视觉参数，请改选「仅 CameraFilters」。", "dlssnr-amd.ini has no exportable visual parameters. Switch to \"CameraFilters only\".");
                                return;
                            }
                            input.Text = encoded;
                            summary.Text = MochizukiShareCode.Summary(decoded, zh);
                            RenderShareDetails(allHost, allToggle, allScroll, diffHost, diffHeader, diffBorder, decoded, false, path, cfPath, useNr, useCf, zh);
                            if (MochizukiShareCode.TotalEntryCount(decoded) == 0)
                                summary.Text += L("\n当前全部为默认值：分享码有效，导入方应用后将恢复同样的默认画面。",
                                                   "\nEverything is at defaults: the code is valid; importing it restores the same defaults.");
                        } catch (Exception ex) {
                            input.Text = "";
                            action.IsEnabled = false;
                            summary.Text = ShareError(ex);
                        }
                    } else {
                        sourceRow.Visibility = Visibility.Collapsed;
                        input.Text = "";
                    }
                };
                RoutedEventHandler scopeChanged = delegate {
                    if (updatingScope || !isExport || renderMode == null) return;
                    renderMode();
                };
                scopeAll.Checked += scopeChanged; scopeNr.Checked += scopeChanged; scopeCf.Checked += scopeChanged;
                RoutedEventHandler applyCheckChanged = delegate {
                    if (updatingApplyChecks || isExport || validatedDecoded == null || validated == null) { updateApplyEnabled(); return; }
                    previewImport(validatedDecoded, validated, lastShowDiffLine);
                };
                applyNrCheck.Checked += applyCheckChanged;
                applyNrCheck.Unchecked += applyCheckChanged;
                applyCfCheck.Checked += applyCheckChanged;
                applyCfCheck.Unchecked += applyCheckChanged;
                input.TextChanged += delegate {
                    if (!isExport) {
                        validated = null; validatedGame = ""; validatedDecoded = null; apply.IsEnabled = false; summary.Text = "";
                        applyScopeRow.Visibility = Visibility.Collapsed;
                        var code = ExtractCode(input.Text);
                        if (code == null) return;
                        try {
                            var values = MochizukiShareCode.Decode(code);
                            previewImport(values, code, false);
                        } catch (Exception ex) { lastParsedCode = null; summary.Text = ShareError(ex); RenderShareDetails(allHost, allToggle, allScroll, diffHost, diffHeader, diffBorder, null, !isExport, path, cfPath, true, true, false); }
                    }
                };
                includeGame.Checked += delegate { if (isExport && renderMode != null) renderMode(); };
                includeGame.Unchecked += delegate { if (isExport && renderMode != null) renderMode(); };
                noteBox.TextChanged += delegate {
                    if (!noteDirty && noteBox.Text == notePlaceholder) return;
                    noteDirty = true;
                    if (isExport && renderMode != null) renderMode();
                };
                pickIni.Click += delegate {
                    var dlg = new Microsoft.Win32.OpenFileDialog { Filter = L("INI 文件|*.ini|所有文件|*.*", "INI files|*.ini|All files|*.*"), Title = L("选择要导出的 dlssnr-amd.ini", "Choose the dlssnr-amd.ini to export") };
                    if (dlg.ShowDialog(dialog) == true)
                    {
                        try {
                            exportedIni = File.ReadAllBytes(dlg.FileName);
                            sourceHint.Text = System.IO.Path.GetFileName(dlg.FileName);
                            if (isExport && renderMode != null) renderMode();
                        } catch (Exception ex) { SetIniStatus("share-error", ShareError(ex)); }
                    }
                };
                action.Click += delegate {
                    try {
                        if (isExport) { if (!string.IsNullOrEmpty(input.Text)) Clipboard.SetText(input.Text); return; }
                        if (!CanUseIniGame(game)) return;
                        var code = ExtractCode(input.Text);
                        var values = MochizukiShareCode.Decode(code);
                        previewImport(values, code, true);
                    } catch (Exception ex) { lastParsedCode = null; validated = null; validatedDecoded = null; apply.IsEnabled = false; applyScopeRow.Visibility = Visibility.Collapsed; summary.Text = ShareError(ex); }
                };
                apply.Click += delegate {
                    if (validated == null || validatedDecoded == null || !CanUseIniGame(game)) return;
                    if (validatedGame.Length > 0 && !MochizukiShareCode.GameTagMatches(validatedGame, executable) &&
                        DialogTheme.Show(dialog,
                            L("这段画面来自「" + validatedGame + "」，和当前游戏不是同一个，还要换上吗？",
                              "This look was made for '" + validatedGame + "', not this game. Apply anyway?"),
                            L("游戏不一样", "Different game"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    bool doNr = validatedDecoded.HasDlssnr && hasDlssnrIni && (!validatedDecoded.HasCameraFilters || applyNrCheck.IsChecked == true);
                    bool doCf = validatedDecoded.HasCameraFilters && (!validatedDecoded.HasDlssnr || applyCfCheck.IsChecked == true);
                    if (ApplyShareCode(game, validated, doNr, doCf))
                    {
                        applied = true;
                        dialog.Close();
                    }
                };
                buttons.Children.Add(close); buttons.Children.Add(action); buttons.Children.Add(apply);
                if (presetCode != null) action.Visibility = Visibility.Collapsed;
                DialogTheme.Primary(dialog, presetCode == null ? action : apply);
                DialogTheme.SetContent(dialog, panel, buttons);

                exportRadio.IsChecked = !import; importRadio.IsChecked = import;
                renderMode();

                // Import mode: prefill only when the clipboard already holds a recognizable code —
                // never dump unrelated clipboard text into the box. Runs AFTER renderMode(),
                // whose import branch clears the input (and would wipe the prefill).
                if (presetCode != null) {
                    input.Text = presetCode;
                } else if (import) {
                    try {
                        if (Clipboard.ContainsText()) {
                            var code = ExtractCode(Clipboard.GetText());
                            if (code != null) input.Text = code;
                        }
                    } catch { }
                }

                dialog.Loaded += delegate { if (!isExport) input.Focus(); };
                dialog.ShowDialog();
            } catch (Exception ex) { SetIniStatus("share-error", ShareError(ex)); }
            return applied;
        }

        // Theme brush lookup for controls built in code (avoids the white system-default chrome)
        System.Windows.Media.Brush TryFindResourceString(string key)
        {
            var v = _window.TryFindResource(key);
            return v as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.Transparent;
        }

        bool ApplyShareCode(IniGameIdentity game, string code, bool applyDlssnr = true, bool applyCameraFilters = true)
        {
            if (!CanUseIniGame(game)) return false;
            bool locked = false, busy = false;
            try {
                var decoded = MochizukiShareCode.Decode(code);
                bool doNr = applyDlssnr && decoded.HasDlssnr;
                bool doCf = applyCameraFilters && decoded.HasCameraFilters;
                if (!doNr && !doCf) return false;
                string path = DlssnrLocalData.ResolveActiveDlssnrIni(game.Directory, _selectedGame != null ? _selectedGame.Exe : null);
                if (doNr && (string.IsNullOrEmpty(path) || !File.Exists(path))) { SetIniStatus("noini", ""); return false; }
                locked = TryLockTarget(game.Directory);
                if (!locked) { SetIniStatus("locked", ""); return false; }
                SetBusy(true, "share-code"); busy = true; RefreshProfileActions();
                byte[] nrUpdated = doNr ? MochizukiShareCode.Apply(File.ReadAllBytes(path), code) : null;
                string cfPresetIni = doCf ? MochizukiShareCode.BuildCameraFiltersIniText(decoded) : null;
                string nrBak, cfBak;
                ApplyVisualFilesAtomic(doNr ? path : null, nrUpdated, doCf ? game.Directory : null, cfPresetIni, out nrBak, out cfBak);
                var details = new List<string>(2);
                if (doNr) {
                    RefreshMochiHotkeyHint();
                    if (!string.IsNullOrEmpty(nrBak)) details.Add(Path.GetFileName(nrBak));
                }
                if (doCf) {
                    details.Add(!string.IsNullOrEmpty(cfBak) ? "CameraFilters.ini (" + Path.GetFileName(cfBak) + ")" : "CameraFilters.ini");
                }
                SetIniStatus("share-imported", string.Join(" + ", details.ToArray())); return true;
            } catch (Exception ex) { SetIniStatus("share-error", ShareError(ex)); return false; }
            finally {
                if (locked) ReleaseLock();
                if (busy) { SetBusy(false, ""); UpdatePrimaryButtonState(); }
                RefreshProfileActions();
            }
        }
    }
}
