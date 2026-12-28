using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace OptScalerNR.Launcher
{
    public sealed partial class MainController
    {
        sealed class CommunityPresetEntry
        {
            internal CommunityPreset Preset;
            internal MochizukiShareCode.DecodedCode Decoded;
            internal string GameKey;
            internal string ContentFingerprint;
        }

        sealed class CommunityPublishSelection
        {
            internal string GameName;
            internal bool Whitelisted;
            internal string[] Tags;
            internal string Kind;
            internal string Code;
            internal CommunityPresetVersions Versions;
        }

        string CommunityScopeBadge(string kind, bool chinese)
        {
            return CommunityPresetClient.ScopeBadge(kind, chinese);
        }

        string CommunityParamCountLabel(MochizukiShareCode.DecodedCode decoded, bool detail)
        {
            if (decoded == null) return "";
            if (!decoded.HasDlssnr && decoded.HasCameraFilters)
                return L("CameraFilters ", "CameraFilters ") + decoded.CameraFiltersEntries.Count.ToString(CultureInfo.CurrentCulture) + L(" 项", " settings");
            if (decoded.HasDlssnr && decoded.HasCameraFilters)
                return (detail ? L("DLSSNR 非默认 ", "DLSSNR ") : "NR ") +
                       MochizukiShareCode.NonDefaultCount(decoded).ToString(CultureInfo.CurrentCulture) +
                       L(" + 滤镜 ", " + CF ") +
                       decoded.CameraFiltersEntries.Count.ToString(CultureInfo.CurrentCulture);
            return (detail ? L("非默认参数 ", "Non-default settings ") : L("非默认 ", "Non-default ")) +
                   MochizukiShareCode.NonDefaultCount(decoded).ToString(CultureInfo.CurrentCulture) + L(" 项", "");
        }

        void UpdateCommunityPresetsButton(CommunityPresetManifest config)
        {
            var vis = config != null && config.IsEnabledFor(_runningLauncherVersion)
                ? Visibility.Visible : Visibility.Collapsed;
            var button = _window.FindName("CommunityPresetsButton") as Button;
            if (button != null) button.Visibility = vis;
            var cardButton = _window.FindName("CommunityPresetsCardButton") as Button;
            if (cardButton != null) cardButton.Visibility = vis;
            UpdateCommunityPresetsButtonLabel();
        }

        void UpdateCommunityPresetsButtonLabel()
        {
            var tip = L(
                "浏览并应用社区玩家分享的画风参数（与推荐预设相互独立）",
                "Browse and apply community-shared visual presets (separate from curated presets)");
            var button = _window.FindName("CommunityPresetsButton") as Button;
            if (button != null)
            {
                button.Content = WorkshopLabel(L("调色工坊", "Style Workshop"), false);
                button.ToolTip = tip;
            }
            var cardButton = _window.FindName("CommunityPresetsCardButton") as Button;
            if (cardButton != null)
            {
                cardButton.Content = WorkshopLabel(L("调色工坊", "Style Workshop"), true);
                cardButton.ToolTip = tip;
            }
        }

        static object WorkshopLabel(string text, bool onAccent = false)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = new System.Windows.Shapes.Path {
                Data = Geometry.Parse("M 6 0.8 A 5.2 5.2 0 1 0 10.6 8.3 A 1.35 1.35 0 0 0 9.4 6.3 H 8.2 A 1.2 1.2 0 0 1 7.0 5.1 V 3.9 A 1.2 1.2 0 0 0 6 0.8 Z M 3.8 5.2 A 0.75 0.75 0 1 1 3.79 5.2 Z M 5.2 3.1 A 0.75 0.75 0 1 1 5.19 3.1 Z M 3.9 8.1 A 0.75 0.75 0 1 1 3.89 8.1 Z M 6.4 9.2 A 0.75 0.75 0 1 1 6.39 9.2 Z"),
                Width = 11.5,
                Height = 11.5,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            };
            if (onAccent) icon.Fill = Brushes.White;
            else icon.SetResourceReference(Shape.FillProperty, "ThemeUpdateDot");
            panel.Children.Add(icon);
            panel.Children.Add(new TextBlock {
                Text = text,
                VerticalAlignment = VerticalAlignment.Center
            });
            return panel;
        }

        static SolidColorBrush FrozenBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        void ShowCommunityPresets()
        {
            var snapshot = _lastUpdateSnapshot ?? _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            var config = snapshot.CommunityPresets;
            if (config == null || !config.IsEnabledFor(_runningLauncherVersion)) return;

            bool zh = _language == "zh";
            var game = CaptureIniGame();
            var selectedGame = _selectedGame;
            var executable = selectedGame == null ? null : selectedGame.Exe;
            var gameTag = MochizukiShareCode.NormalizeGameTag(executable);
            var detectedCategory = BuiltInAsiPresets.DetectCategory(selectedGame);
            var resolvedGameName = CommunityPresetClient.ResolvePublishGameName(selectedGame, gameTag);
            string dlssnrPath = "";
            string cfPath = "";
            bool hasDlssnrSource = false;
            bool hasCfSource = false;
            bool hasCfPlugin = false;
            bool hasPresetSource = false;
            Action refreshSourceState = delegate
            {
                dlssnrPath = ActiveAsiProfilePath(game);
                cfPath = game == null ? "" : System.IO.Path.Combine(game.Directory, "CameraFilters.ini");
                hasDlssnrSource = game != null && !string.IsNullOrEmpty(gameTag) && !string.IsNullOrEmpty(dlssnrPath) && File.Exists(dlssnrPath);
                hasCfSource = game != null && !string.IsNullOrEmpty(gameTag) && !string.IsNullOrEmpty(cfPath) && File.Exists(cfPath);
                hasCfPlugin = game != null && File.Exists(System.IO.Path.Combine(game.Directory, "OptiScaler", "plugins", "CameraFilters.asi"));
                hasPresetSource = hasDlssnrSource || hasCfSource;
            };
            refreshSourceState();

            bool dark = LauncherTheme.IsDark;
            var commAccent = dark ? FrozenBrush(0x60, 0xA5, 0xFA) : FrozenBrush(0x25, 0x63, 0xEB);
            var commBg = dark ? FrozenBrush(0x1A, 0x25, 0x38) : FrozenBrush(0xF2, 0xF7, 0xFF);
            var commBgSel = dark ? FrozenBrush(0x20, 0x30, 0x4A) : FrozenBrush(0xE8, 0xF1, 0xFF);
            var commBorder = dark ? FrozenBrush(0x31, 0x51, 0x82) : FrozenBrush(0x93, 0xC5, 0xFD);
            var commBorderSel = dark ? FrozenBrush(0x60, 0xA5, 0xFA) : FrozenBrush(0x25, 0x63, 0xEB);
            var commTagBg = dark ? FrozenBrush(0x1E, 0x31, 0x50) : FrozenBrush(0xE6, 0xF0, 0xFF);
            var commTagBorder = dark ? FrozenBrush(0x3B, 0x67, 0xA8) : FrozenBrush(0x93, 0xC5, 0xFD);
            var commTagFg = dark ? FrozenBrush(0x93, 0xC5, 0xFD) : FrozenBrush(0x1D, 0x4E, 0xD8);
            var whiteBrush = FrozenBrush(0xFF, 0xFF, 0xFF);

            var dialog = DialogTheme.Create(_window, L("调色工坊", "Style Workshop"), 760);
            var root = new StackPanel { Margin = new Thickness(20) };

            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var refresh = new Button {
                Content = L("刷新", "Refresh"),
                Height = 28,
                MinHeight = 28,
                Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            refresh.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            DockPanel.SetDock(refresh, Dock.Right);
            header.Children.Add(refresh);

            var summaryText = new TextBlock {
                Text = L("正在读取社区作品…", "Loading community styles…"),
                FontSize = 11.5,
                Foreground = TryFindResourceString("ThemeMuted"),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            header.Children.Add(summaryText);
            root.Children.Add(header);

            var filterBar = PresetBrowserChrome.CreateFilterBar(
                TryFindResourceString,
                L("搜索游戏名、#编号、exe、标签或范围…", "Search game, #ID, exe, tag, or scope…"),
                L("选择游戏筛选", "Select game filter"),
                L("搜索社区作品", "Search community styles"));
            root.Children.Add(filterBar.Root);

            var catPanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            root.Children.Add(catPanel);

            var split = new Grid { Height = 390 };
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var listPanel = new StackPanel();
            var listScroll = new ScrollViewer {
                Content = listPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            AutomationProperties.SetName(listScroll, L("调色工坊作品列表", "Style Workshop list"));
            var listBorder = new Border {
                Background = TryFindResourceString("ThemeLayer"),
                BorderBrush = TryFindResourceString("ThemeBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6),
                Child = listScroll
            };
            Grid.SetColumn(listBorder, 0);
            split.Children.Add(listBorder);

            var detailPanel = new StackPanel();
            var detailScroll = new ScrollViewer {
                Content = detailPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var detailBorder = new Border {
                Background = TryFindResourceString("ThemeCardBg"),
                BorderBrush = TryFindResourceString("ThemeBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14),
                Child = detailScroll
            };
            Grid.SetColumn(detailBorder, 2);
            split.Children.Add(detailBorder);
            root.Children.Add(split);

            var status = new TextBlock {
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            };
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            var statusBanner = new Border {
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 8, 0, 0),
                Visibility = Visibility.Collapsed,
                Child = status
            };
            root.Children.Add(statusBanner);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var publish = new Button { Content = L("分享当前参数", "Share Current Settings"), Margin = new Thickness(0, 0, 8, 0) };
            publish.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            ToolTipService.SetShowOnDisabled(publish, true);
            var closeBtn = new Button { Content = L("关闭", "Close"), IsCancel = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
            closeBtn.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            var preview = new Button { Content = L("预览并应用", "Preview and Apply"), MinWidth = 110 };
            preview.SetResourceReference(FrameworkElement.StyleProperty, "DialogPrimary");
            buttons.Children.Add(publish);
            buttons.Children.Add(closeBtn);
            buttons.Children.Add(preview);
            DialogTheme.SetContent(dialog, root, buttons);

            using (var lifetime = new CancellationTokenSource())
            {
                var token = lifetime.Token;
                bool busy = false;
                bool closed = false;
                bool initializedCategory = false;
                CommunityPresetEntry[] entries = new CommunityPresetEntry[0];
                CommunityPresetEntry selectedEntry = null;
                string activeCategory = "all";
                var tagCatalog = CommunityTagCatalog.Default;
                var gameCatalog = CommunityGameCatalog.Default;
                string communityUnavailable = L("调色工坊暂不可用。", "Style Workshop is unavailable.");
                string publishingUnavailable = L("投稿暂不可用，仍可浏览和应用社区作品。", "Publishing is unavailable. You can still browse and apply community styles.");

                Func<bool> featureEnabled = delegate { return config != null && config.IsEnabledFor(_runningLauncherVersion); };

                string statusKind = "info";
                Action<string, string> setStatus = delegate (string message, string kind)
                {
                    statusKind = string.IsNullOrEmpty(kind) ? "info" : kind;
                    status.Text = message ?? "";
                    if (string.IsNullOrEmpty(message))
                    {
                        statusBanner.Visibility = Visibility.Collapsed;
                        return;
                    }
                    if (statusKind == "success")
                    {
                        statusBanner.Background = TryFindResourceString("ThemeSuccessBg");
                        statusBanner.BorderBrush = TryFindResourceString("ThemeSuccessBorder");
                        status.Foreground = TryFindResourceString("ThemeSuccess");
                    }
                    else if (statusKind == "error")
                    {
                        statusBanner.Background = TryFindResourceString("ThemeDangerBg");
                        statusBanner.BorderBrush = TryFindResourceString("ThemeDanger");
                        status.Foreground = TryFindResourceString("ThemeDanger");
                    }
                    else
                    {
                        statusBanner.Background = commBg;
                        statusBanner.BorderBrush = commBorder;
                        status.Foreground = commTagFg;
                    }
                    statusBanner.Visibility = Visibility.Visible;
                };

                Action updateActions = delegate
                {
                    bool enabled = featureEnabled();
                    refresh.IsEnabled = !busy;
                    bool relayAvailable = enabled && CommunityPresetManifest.HttpsUrl(config.RelayEndpoint, true) != null;
                    publish.IsEnabled = !busy && hasPresetSource && relayAvailable;
                    publish.ToolTip = enabled ? (relayAvailable ? null : publishingUnavailable) : communityUnavailable;
                    bool canPreviewSelected = game != null && !string.IsNullOrEmpty(gameTag) && selectedEntry != null &&
                        ((selectedEntry.Decoded.HasDlssnr && hasDlssnrSource) ||
                         (selectedEntry.Decoded.HasCameraFilters && (hasCfSource || hasCfPlugin || hasDlssnrSource)));
                    preview.IsEnabled = !busy && enabled && canPreviewSelected;
                };

                Func<CommunityPresetEntry[]> filteredEntries = delegate
                {
                    var query = filterBar.Query;
                    return entries.Where(entry =>
                    {
                        if (!string.Equals(activeCategory, "all", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(entry.GameKey, activeCategory, StringComparison.OrdinalIgnoreCase))
                            return false;
                        return CommunityPresetClient.MatchesSearch(entry.Preset, query, tagCatalog, zh);
                    }).ToArray();
                };

                Func<PresetBrowserCategory[]> buildCategories = delegate
                {
                    var list = new List<PresetBrowserCategory>();
                    list.Add(new PresetBrowserCategory {
                        Key = "all",
                        Label = L("全部", "All"),
                        Count = entries.Length,
                        IsCurrentGame = false
                    });
                    var grouped = new Dictionary<string, List<CommunityPresetEntry>>(StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in entries)
                    {
                        List<CommunityPresetEntry> bucket;
                        if (!grouped.TryGetValue(entry.GameKey, out bucket))
                        {
                            bucket = new List<CommunityPresetEntry>();
                            grouped[entry.GameKey] = bucket;
                        }
                        bucket.Add(entry);
                    }
                    foreach (var pair in grouped)
                    {
                        var sample = pair.Value[0];
                        bool isBottom = string.Equals(pair.Key, "unclassified", StringComparison.OrdinalIgnoreCase);
                        bool isCurrent = !isBottom && !string.IsNullOrEmpty(gameTag) &&
                            pair.Value.Any(e =>
                                CommunityPresetClient.MatchesCurrentGame(e.Preset, selectedGame, gameTag, detectedCategory, resolvedGameName, gameCatalog));
                        list.Add(new PresetBrowserCategory {
                            Key = pair.Key,
                            Label = sample.Preset.DisplayName(zh),
                            Count = pair.Value.Count,
                            IsCurrentGame = isCurrent,
                            IsBottom = isBottom
                        });
                    }
                    return PresetBrowserChrome.OrderCategories(list);
                };

                Action renderDetail = delegate
                {
                    detailPanel.Children.Clear();
                    if (selectedEntry == null)
                    {
                        detailPanel.Children.Add(new TextBlock {
                            Text = entries.Length == 0
                                ? L("这里还没有可用的社区作品。", "There are no community styles available here yet.")
                                : L("请在左侧选择一个社区作品以查看详情。", "Select a community style on the left to inspect its details."),
                            FontSize = 12,
                            Foreground = TryFindResourceString("ThemeMuted"),
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 12, 0, 0)
                        });
                        updateActions();
                        return;
                    }

                    var preset = selectedEntry.Preset;
                    var decoded = selectedEntry.Decoded;

                    // 1. Top badges row: distinct cool-blue Community pill + optional MZ6 scope pill + version pills
                    var topBadges = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
                    topBadges.Children.Add(new Border {
                        Background = commTagBg,
                        BorderBrush = commTagBorder,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(6, 2, 6, 2),
                        Margin = new Thickness(0, 0, 6, 4),
                        Child = new TextBlock {
                            Text = L("社区作品 #", "Community #") + preset.Id,
                            FontSize = 10.5,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = commTagFg
                        }
                    });
                    var detailScope = CommunityScopeBadge(preset.Kind, zh);
                    if (detailScope != null)
                    {
                        topBadges.Children.Add(new Border {
                            Background = commBgSel,
                            BorderBrush = commBorderSel,
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(6, 2, 6, 2),
                            Margin = new Thickness(0, 0, 6, 4),
                            Child = new TextBlock {
                                Text = detailScope,
                                FontSize = 10.5,
                                FontWeight = FontWeights.SemiBold,
                                Foreground = commTagFg
                            }
                        });
                    }
                    foreach (var vLabel in CommunityVersionLabels(preset.Versions, preset.LauncherVersion))
                    {
                        topBadges.Children.Add(new Border {
                            Background = TryFindResourceString("ThemeSubtle"),
                            BorderBrush = TryFindResourceString("ThemeBorder"),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(6, 2, 6, 2),
                            Margin = new Thickness(0, 0, 6, 4),
                            Child = new TextBlock {
                                Text = vLabel,
                                FontSize = 10.5,
                                Foreground = TryFindResourceString("ThemeMuted")
                            }
                        });
                    }
                    detailPanel.Children.Add(topBadges);

                    // 2. Title
                    detailPanel.Children.Add(new TextBlock {
                        Text = preset.DisplayName(zh),
                        FontSize = 15,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = TryFindResourceString("ThemeInk"),
                        TextWrapping = TextWrapping.Wrap
                    });

                    // 3. Timestamp + non-default count subtitle
                    var subParts = new List<string>(2);
                    DateTimeOffset published;
                    if (DateTimeOffset.TryParse(preset.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out published))
                        subParts.Add(published.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
                    subParts.Add(CommunityParamCountLabel(decoded, true));
                    detailPanel.Children.Add(new TextBlock {
                        Text = string.Join("  ·  ", subParts.ToArray()),
                        FontSize = 11.5,
                        Foreground = TryFindResourceString("ThemeMuted"),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 3, 0, 10)
                    });

                    // 4. Tag pills
                    var tagLabels = (preset.Tags ?? new string[0])
                        .Select(id => tagCatalog.Label(id, zh))
                        .Where(label => !string.IsNullOrEmpty(label))
                        .Take(3)
                        .ToArray();
                    if (tagLabels.Length > 0)
                    {
                        var tagsWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
                        foreach (var tLabel in tagLabels)
                        {
                            tagsWrap.Children.Add(new Border {
                                Background = commTagBg,
                                BorderBrush = commTagBorder,
                                BorderThickness = new Thickness(1),
                                CornerRadius = new CornerRadius(10),
                                Padding = new Thickness(8, 2, 8, 2),
                                Margin = new Thickness(0, 0, 6, 4),
                                Child = new TextBlock {
                                    Text = tLabel,
                                    FontSize = 11,
                                    Foreground = commTagFg
                                }
                            });
                        }
                        detailPanel.Children.Add(tagsWrap);
                    }

                    // 5. Submission environment / hardware card
                    var envCard = new Border {
                        Background = TryFindResourceString("ThemeLayer"),
                        BorderBrush = TryFindResourceString("ThemeBorder"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(11, 9, 11, 9),
                        Margin = new Thickness(0, 0, 0, 10)
                    };
                    var envStack = new StackPanel();
                    envStack.Children.Add(new TextBlock {
                        Text = L("投稿环境", "Submission Environment"),
                        FontSize = 11.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = TryFindResourceString("ThemeMuted"),
                        Margin = new Thickness(0, 0, 0, 5)
                    });
                    envStack.Children.Add(new TextBlock {
                        Text = CommunityHardwareSummary(preset.Hardware, true),
                        FontSize = 12,
                        LineHeight = 19,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = TryFindResourceString("ThemeInk")
                    });
                    envCard.Child = envStack;
                    detailPanel.Children.Add(envCard);

                    // 6. Community notice box (clear visual & copy separation from built-in presets)
                    var noticeBox = new Border {
                        Background = commBg,
                        BorderBrush = commBorder,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10, 8, 10, 8),
                        Margin = new Thickness(0, 0, 0, 8)
                    };
                    noticeBox.Child = new TextBlock {
                        Text = L(
                            "由社区玩家匿名分享，非官方内置预设。点击「预览并应用」可逐项核对差异；应用后保留原有快捷键与语言并自动备份当前 dlssnr-amd.ini。",
                            "Anonymously shared by community players (not an official built-in preset). Click \"Preview and Apply\" to review every change; hotkeys and language are preserved and your current dlssnr-amd.ini is backed up automatically."),
                        FontSize = 11.5,
                        LineHeight = 18,
                        Foreground = commTagFg,
                        TextWrapping = TextWrapping.Wrap
                    };
                    detailPanel.Children.Add(noticeBox);

                    // 7. Missing plugin / preset source notices
                    if (decoded.HasCameraFilters && !hasCfPlugin)
                    {
                        detailPanel.Children.Add(new TextBlock {
                            Text = L(
                                "提示：当前游戏尚未安装 CameraFilters.asi，应用后写入的 CameraFilters.ini 将在安装插件后生效。",
                                "Note: CameraFilters.asi is not installed yet; CameraFilters.ini will take effect once installed."),
                            FontSize = 11.5,
                            Foreground = commTagFg,
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 2, 0, 4)
                        });
                    }
                    if (!hasPresetSource && !(decoded.HasCameraFilters && hasCfPlugin))
                    {
                        detailPanel.Children.Add(new TextBlock {
                            Text = L(
                                "当前游戏尚未生成 dlssnr-amd.ini 或 CameraFilters.ini，请先配置游戏后再发布或应用。",
                                "Select a game with dlssnr-amd.ini or CameraFilters.ini to publish or apply styles."),
                            FontSize = 11.5,
                            Foreground = TryFindResourceString("ThemeWarning"),
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 2, 0, 0)
                        });
                    }
                    else if (!hasPresetSource && decoded.HasCameraFilters && hasCfPlugin)
                    {
                        detailPanel.Children.Add(new TextBlock {
                            Text = L(
                                "可直接预览并应用滤镜配置；如需投稿分享当前参数，请先生成 dlssnr-amd.ini 或 CameraFilters.ini。",
                                "You can preview and apply filter settings now; generate dlssnr-amd.ini or CameraFilters.ini first to publish."),
                            FontSize = 11.5,
                            Foreground = commTagFg,
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 2, 0, 0)
                        });
                    }

                    updateActions();
                };

                Action renderList = null;
                Action renderCategories = null;

                renderList = delegate
                {
                    listPanel.Children.Clear();
                    var visible = filteredEntries();
                    if (visible.Length == 0)
                    {
                        selectedEntry = null;
                        listPanel.Children.Add(new TextBlock {
                            Text = L("暂无匹配的社区作品", "No matching community styles"),
                            FontSize = 12,
                            Foreground = TryFindResourceString("ThemeMuted"),
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Margin = new Thickness(8, 24, 8, 0)
                        });
                        renderDetail();
                        return;
                    }
                    if (selectedEntry == null || !visible.Any(e => e.Preset.Id == selectedEntry.Preset.Id))
                        selectedEntry = visible[0];
                    else
                        selectedEntry = visible.First(e => e.Preset.Id == selectedEntry.Preset.Id);

                    foreach (var entry in visible)
                    {
                        var captured = entry;
                        bool isSel = selectedEntry != null && captured.Preset.Id == selectedEntry.Preset.Id;

                        var itemContent = new StackPanel();
                        var titleRow = new DockPanel();
                        var idBadge = new TextBlock {
                            Text = "#" + captured.Preset.Id,
                            FontSize = 11,
                            FontWeight = FontWeights.SemiBold,
                            Margin = new Thickness(8, 0, 0, 0),
                            VerticalAlignment = VerticalAlignment.Center,
                            Foreground = isSel ? commTagFg : TryFindResourceString("ThemeMuted")
                        };
                        DockPanel.SetDock(idBadge, Dock.Right);
                        titleRow.Children.Add(idBadge);
                        titleRow.Children.Add(new TextBlock {
                            Text = captured.Preset.DisplayName(zh),
                            FontSize = 12.5,
                            FontWeight = isSel ? FontWeights.SemiBold : FontWeights.Normal,
                            Foreground = TryFindResourceString("ThemeInk"),
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            VerticalAlignment = VerticalAlignment.Center
                        });
                        itemContent.Children.Add(titleRow);

                        var cardScope = CommunityScopeBadge(captured.Preset.Kind, zh);
                        var tags = (captured.Preset.Tags ?? new string[0])
                            .Select(id => tagCatalog.Label(id, zh))
                            .Where(label => !string.IsNullOrEmpty(label))
                            .Take(3)
                            .ToArray();
                        if (cardScope != null || tags.Length > 0)
                        {
                            var meta = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
                            if (cardScope != null)
                            {
                                meta.Children.Add(new Border {
                                    Background = commBgSel,
                                    BorderBrush = commBorderSel,
                                    BorderThickness = new Thickness(1),
                                    CornerRadius = new CornerRadius(4),
                                    Padding = new Thickness(5, 1, 5, 1),
                                    Margin = new Thickness(0, 0, 4, 2),
                                    Child = new TextBlock {
                                        Text = cardScope,
                                        FontSize = 10.5,
                                        FontWeight = FontWeights.SemiBold,
                                        Foreground = commTagFg
                                    }
                                });
                            }
                            foreach (var tagLabel in tags)
                            {
                                meta.Children.Add(new Border {
                                    Background = isSel ? commTagBg : TryFindResourceString("ThemeSubtle"),
                                    BorderBrush = isSel ? commTagBorder : TryFindResourceString("ThemeBorder"),
                                    BorderThickness = new Thickness(1),
                                    CornerRadius = new CornerRadius(4),
                                    Padding = new Thickness(5, 1, 5, 1),
                                    Margin = new Thickness(0, 0, 4, 2),
                                    Child = new TextBlock {
                                        Text = tagLabel,
                                        FontSize = 10.5,
                                        Foreground = isSel ? commTagFg : TryFindResourceString("ThemeMuted")
                                    }
                                });
                            }
                            itemContent.Children.Add(meta);
                        }

                        var microParts = new List<string>(2);
                        var dlssnrVer = CommunityPresetClient.DisplayText(captured.Preset.Versions == null ? null : captured.Preset.Versions.Dlssnr, 40);
                        var cfVer = CommunityPresetClient.DisplayText(captured.Preset.Versions == null ? null : captured.Preset.Versions.CameraFilters, 40);
                        if (!captured.Decoded.HasDlssnr && captured.Decoded.HasCameraFilters)
                        {
                            if (cfVer.Length != 0) microParts.Add("CF " + cfVer);
                        }
                        else if (dlssnrVer.Length != 0)
                        {
                            microParts.Add("DLSSNR " + dlssnrVer);
                        }
                        else
                        {
                            var launcherVer = CommunityPresetClient.DisplayText(
                                captured.Preset.Versions == null ? captured.Preset.LauncherVersion : captured.Preset.Versions.Launcher, 40);
                            if (launcherVer.Length != 0) microParts.Add("RedOtter " + launcherVer);
                        }
                        microParts.Add(CommunityParamCountLabel(captured.Decoded, false));
                        itemContent.Children.Add(new TextBlock {
                            Text = string.Join("  ·  ", microParts.ToArray()),
                            FontSize = 10.5,
                            Foreground = TryFindResourceString("ThemeMuted"),
                            Margin = new Thickness(0, 3, 0, 0),
                            TextTrimming = TextTrimming.CharacterEllipsis
                        });

                        var card = new Border {
                            Tag = captured.Preset.Id,
                            Background = isSel ? commBgSel : Brushes.Transparent,
                            BorderBrush = isSel ? commBorderSel : Brushes.Transparent,
                            BorderThickness = new Thickness(isSel ? 1.5 : 1),
                            CornerRadius = new CornerRadius(7),
                            Padding = isSel ? new Thickness(8.5, 6.5, 8.5, 6.5) : new Thickness(9, 7, 9, 7),
                            Margin = new Thickness(0, 0, 0, 4),
                            Cursor = Cursors.Hand,
                            Child = itemContent
                        };
                        card.MouseLeftButtonUp += delegate
                        {
                            if (selectedEntry != null && selectedEntry.Preset.Id == captured.Preset.Id) return;
                            selectedEntry = captured;
                            renderList();
                            renderDetail();
                        };
                        listPanel.Children.Add(card);
                    }
                    renderDetail();
                };

                renderCategories = delegate
                {
                    var categories = buildCategories();
                    if (!string.Equals(activeCategory, "all", StringComparison.OrdinalIgnoreCase) &&
                        !categories.Any(cat => string.Equals(cat.Key, activeCategory, StringComparison.OrdinalIgnoreCase)))
                    {
                        activeCategory = "all";
                    }
                    filterBar.SetCategories(categories, activeCategory, zh);
                    PresetBrowserChrome.RenderQuickPills(
                        catPanel,
                        categories,
                        activeCategory,
                        6,
                        (cat, isActive) => (object)(cat.Label + " (" + cat.Count.ToString(CultureInfo.CurrentCulture) + ")" + (cat.IsCurrentGame ? " ★" : "")),
                        isActive => isActive ? commAccent : TryFindResourceString("ThemeControl"),
                        isActive => isActive ? whiteBrush : TryFindResourceString("ThemeInk"),
                        isActive => isActive ? commAccent : TryFindResourceString("ThemeBorder"),
                        delegate (string key)
                        {
                            activeCategory = key;
                            renderCategories();
                            renderList();
                        });
                };
                filterBar.Changed = delegate
                {
                    activeCategory = filterBar.SelectedCategory;
                    renderCategories();
                    renderList();
                };

                Action<CommunityPresetManifest> useManifestConfig = delegate (CommunityPresetManifest latest)
                {
                    config = latest;
                    snapshot = _lastUpdateSnapshot ?? snapshot;
                    snapshot.CommunityPresets = config;
                    _lastUpdateSnapshot = snapshot;
                    UpdateCommunityPresetsButton(config);
                    if (!featureEnabled())
                    {
                        entries = new CommunityPresetEntry[0];
                        selectedEntry = null;
                        renderCategories();
                        renderList();
                    }
                };

                Func<bool, Task> load = async delegate (bool refreshManifest)
                {
                    if (busy) return;
                    busy = true;
                    refreshSourceState();
                    updateActions();
                    summaryText.Text = L("正在读取社区作品…", "Loading community styles…");
                    setStatus("", "info");
                    try
                    {
                        if (refreshManifest)
                        {
                            try
                            {
                                var latest = await _updates.ReadCommunityPresetManifestAsync(CurrentUpdateProxy(), token);
                                if (closed) return;
                                useManifestConfig(latest);
                            }
                            catch (Exception ex)
                            {
                                if (!CommunityPresetClient.IsRequestFailure(ex)) throw;
                                // A transient manifest failure can leave a configured index mirror usable.
                            }
                        }
                        if (closed) return;
                        if (!featureEnabled())
                        {
                            summaryText.Text = communityUnavailable;
                            setStatus(communityUnavailable, "error");
                            return;
                        }
                        var client = new CommunityPresetClient(config, CurrentUpdateProxy(), _updates);
                        var indexTask = client.ListAsync(token);
                        var tagsTask = client.LoadTagsAsync(token);
                        var aliasesTask = client.LoadAliasesAsync(token);
                        await Task.WhenAll(indexTask, tagsTask, aliasesTask);
                        if (closed) return;

                        tagCatalog = tagsTask.Result;
                        gameCatalog = aliasesTask.Result;
                        var validEntries = new List<CommunityPresetEntry>();
                        foreach (var item in CommunityPresetClient.SelectPresets(indexTask.Result, null))
                        {
                            var executableName = string.IsNullOrWhiteSpace(item.Exe) ? item.Game : item.Exe;
                            MochizukiShareCode.DecodedCode decoded;
                            try
                            {
                                decoded = MochizukiShareCode.Decode(item.Code);
                                if (!CommunityPresetClient.MatchesKindAndCode(item.Kind, decoded) ||
                                    !CommunityPresetClient.MatchesGameTag(executableName, decoded.GameTag) ||
                                    !string.IsNullOrEmpty(decoded.Note))
                                    continue;
                            }
                            catch (FormatException) { continue; }
                            catch (MochizukiShareCode.CodeException) { continue; }
                            var gKey = string.IsNullOrWhiteSpace(item.Game) ? executableName : item.Game;
                            validEntries.Add(new CommunityPresetEntry {
                                Preset = item,
                                Decoded = decoded,
                                GameKey = gKey.Trim(),
                                ContentFingerprint = MochizukiShareCode.ContentFingerprint(decoded)
                            });
                        }
                        entries = validEntries.ToArray();

                        if (!initializedCategory)
                        {
                            initializedCategory = true;
                            if (!string.IsNullOrEmpty(gameTag))
                            {
                                var match = entries.FirstOrDefault(e =>
                                    CommunityPresetClient.MatchesCurrentGame(e.Preset, selectedGame, gameTag, detectedCategory, resolvedGameName, gameCatalog));
                                activeCategory = match != null ? match.GameKey : "all";
                            }
                            else
                            {
                                activeCategory = "all";
                            }
                        }

                        summaryText.Text = L(
                            "收录 " + entries.Length.ToString(CultureInfo.CurrentCulture) + " 个社区玩家投稿预设 · 与推荐预设相互独立，应用前可预览参数差异。",
                            entries.Length.ToString(CultureInfo.CurrentCulture) + " community-submitted styles · Separate from curated presets; preview changes before applying.");
                        renderCategories();
                        renderList();
                    }
                    catch (OperationCanceledException) { }
                    catch (CommunityPresetServiceException error)
                    {
                        if (!closed)
                        {
                            summaryText.Text = L("暂时无法读取社区作品。", "Could not load community styles.");
                            setStatus(CommunityServiceError(error), "error");
                        }
                    }
                    catch (Exception)
                    {
                        if (!closed)
                        {
                            summaryText.Text = L("暂时无法读取社区作品，请稍后刷新。", "Could not load community styles. Try refreshing in a moment.");
                            setStatus(L("暂时无法读取社区作品，请稍后刷新。", "Could not load community styles. Try refreshing in a moment."), "error");
                        }
                    }
                    finally { if (!closed) { busy = false; updateActions(); } }
                };

                Func<bool> canAccessGame = delegate
                {
                    if (CanUseIniGame(game)) return true;
                    setStatus(L("当前游戏暂时无法修改，请等启动器处理完毕后重试。", "The selected game is unavailable. Retry when the launcher is ready."), "error");
                    return false;
                };

                refresh.Click += async delegate { await load(true); };
                preview.Click += delegate
                {
                    if (!busy && selectedEntry != null && canAccessGame() && ShowShareCode(true, selectedEntry.Preset.Code, dialog))
                    {
                        refreshSourceState();
                        renderDetail();
                        updateActions();
                        setStatus(L("社区作品已应用（原配置已自动备份）。", "Community style applied (previous config backed up)."), "success");
                    }
                };
                publish.Click += async delegate
                {
                    refreshSourceState();
                    updateActions();
                    if (busy || !hasPresetSource || !canAccessGame()) return;
                    string gameName = resolvedGameName;
                    if (string.IsNullOrEmpty(gameName)) gameName = gameTag;
                    busy = true;
                    updateActions();
                    string previousStatus = status.Text;
                    string previousKind = statusKind;
                    publish.Content = L("发布中…", "Publishing…");
                    setStatus(L("正在提交到调色工坊中转服务…", "Submitting to Style Workshop relay…"), "info");
                    try
                    {
                        byte[] dlssnrBytes = null;
                        byte[] cfBytes = null;
                        if (hasDlssnrSource)
                        {
                            try { dlssnrBytes = File.ReadAllBytes(dlssnrPath); }
                            catch (IOException) { dlssnrBytes = null; }
                        }
                        if (hasCfSource)
                        {
                            try { cfBytes = File.ReadAllBytes(cfPath); }
                            catch (IOException) { cfBytes = null; }
                        }
                        if (dlssnrBytes == null && cfBytes == null)
                        {
                            string missingErr = L("未找到可读取的 dlssnr-amd.ini 或 CameraFilters.ini。", "No readable dlssnr-amd.ini or CameraFilters.ini found to share.");
                            setStatus(missingErr, "error");
                            DialogTheme.Show(dialog, missingErr, L("发布失败", "Publish Failed"), MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                        var versions = GetCommunityPresetVersions();
                        var hardwareTask = Task.Run(new Func<CommunityPresetHardware>(CommunityPresetHardwareReader.Read), token);
                        var refreshClient = new CommunityPresetClient(config, CurrentUpdateProxy(), _updates);
                        var tagsTask = refreshClient.LoadTagsAsync(token);
                        var aliasesTask = refreshClient.LoadAliasesAsync(token);
                        await Task.WhenAll(hardwareTask, tagsTask, aliasesTask);
                        if (closed) return;
                        var hardware = hardwareTask.Result;
                        tagCatalog = tagsTask.Result;
                        gameCatalog = aliasesTask.Result;
                        bool hasCustomGameName = selectedGame != null && !string.IsNullOrWhiteSpace(selectedGame.CustomName);
                        var selection = ChooseCommunityTags(dialog, gameTag, gameName, hasCustomGameName, executable, dlssnrBytes, cfBytes, hardware, versions, tagCatalog, gameCatalog, entries, selectedGame, detectedCategory, resolvedGameName);
                        if (selection == null) { setStatus(previousStatus, previousKind); return; }
                        if (!canAccessGame()) return;
                        setStatus(L("正在提交到调色工坊中转服务…", "Submitting to Style Workshop relay…"), "info");
                        try
                        {
                            var latest = await _updates.ReadCommunityPresetManifestAsync(CurrentUpdateProxy(), token);
                            if (closed) return;
                            useManifestConfig(latest);
                        }
                        catch (Exception ex)
                        {
                            if (!CommunityPresetClient.IsRequestFailure(ex)) throw;
                            // A transient manifest fetch failure should not block publishing when a cached relay endpoint is available.
                        }
                        if (closed) return;
                        if (!featureEnabled())
                        {
                            setStatus(communityUnavailable, "error");
                            DialogTheme.Show(dialog, communityUnavailable, L("发布失败", "Publish Failed"), MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                        if (CommunityPresetManifest.HttpsUrl(config.RelayEndpoint, true) == null)
                        {
                            setStatus(publishingUnavailable, "error");
                            DialogTheme.Show(dialog, publishingUnavailable, L("发布失败", "Publish Failed"), MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                        var submitGameName = string.IsNullOrEmpty(selection.GameName) ? gameName : selection.GameName;
                        string relayId = await new CommunityPresetClient(config, CurrentUpdateProxy(), _updates)
                            .PublishAsync(selection.Kind, gameTag, submitGameName, selection.Code, hardware, selection.Tags, selection.Versions, token);
                        if (!closed)
                        {
                            string okBanner = selection.Whitelisted
                                ? L("投稿已收到（编号 " + relayId + "），将在下次自动校验同步后显示在调色工坊列表。",
                                    "Submission received (ID " + relayId + "). It will appear in Style Workshop after the next automated sync.")
                                : L("投稿已收到（编号 " + relayId + "），已进入待审核队列，收录该游戏后将自动展示。",
                                    "Submission received (ID " + relayId + ") and queued for review. It will appear once this game is added to the whitelist.");
                            string okBody = selection.Whitelisted
                                ? L("投稿已收到！\n\n你的画风参数已提交至社区中转服务并进入私有收件队列（编号：" + relayId + "），将在下次主仓自动校验同步后显示在调色工坊列表中。",
                                    "Submission received!\n\nYour visual preset has been accepted by the community relay (ID: " + relayId + ") and will appear in Style Workshop after the next automated sync.")
                                : L("投稿已收到！\n\n你填写的游戏名暂未命中白名单，投稿已安全存入私有待审核队列（编号：" + relayId + "），维护者审核并收录该游戏后将自动展示在调色工坊中。",
                                    "Submission received!\n\nYour custom game title is not yet on the whitelist. The submission has been saved to the private review queue (ID: " + relayId + ") and will appear in Style Workshop once the game is added.");
                            setStatus(okBanner, "success");
                            DialogTheme.Show(
                                dialog,
                                okBody,
                                L("投稿已提交", "Submission Sent"),
                                MessageBoxButton.OK,
                                MessageBoxImage.Information);
                        }
                    }
                    catch (OperationCanceledException) { }
                    catch (CommunityPresetServiceException error)
                    {
                        if (!closed)
                        {
                            string errText = CommunityServiceError(error);
                            setStatus(errText, "error");
                            DialogTheme.Show(dialog, errText, L("发布失败", "Publish Failed"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                    }
                    catch (Exception)
                    {
                        if (!closed)
                        {
                            string errText = L("发布失败。请稍后重试。", "Could not publish the preset. Please retry.");
                            setStatus(errText, "error");
                            DialogTheme.Show(dialog, errText, L("发布失败", "Publish Failed"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                    }
                    finally
                    {
                        if (!closed)
                        {
                            publish.Content = L("分享当前参数", "Share Current Settings");
                            busy = false;
                            updateActions();
                        }
                    }
                };

                renderCategories();
                renderList();
                dialog.Loaded += async delegate { await load(false); };
                dialog.Closed += delegate { closed = true; lifetime.Cancel(); };
                updateActions();
                dialog.ShowDialog();
            }
        }

        string CommunityServiceError(CommunityPresetServiceException error)
        {
            var detail = string.IsNullOrEmpty(error.ServerError) ? "" : " " + error.ServerError;
            if ((int)error.StatusCode == 429)
                return L("投稿过于频繁，请稍后重试。", "Too many requests. Please try again later.") + detail;
            var code = ((int)error.StatusCode).ToString(CultureInfo.InvariantCulture);
            return L("社区服务拒绝了请求（HTTP ", "The community service rejected the request (HTTP ") + code +
                L("）。", ").") + detail;
        }

        CommunityPresetVersions GetCommunityPresetVersions()
        {
            var snapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            return new CommunityPresetVersions {
                Launcher = CommunityPresetClient.DisplayText(_runningLauncherVersion, 40),
                Dlssnr = CommunityPresetClient.DisplayText(snapshot.DlssnrActiveVersion, 40),
                CameraFilters = CommunityPresetClient.DisplayText(snapshot.CameraFiltersActiveVersion, 40)
            };
        }

        static string[] CommunityVersionLabels(CommunityPresetVersions versions, string legacyLauncher)
        {
            var labels = new List<string>(3);
            var launcher = CommunityPresetClient.DisplayText(versions == null ? null : versions.Launcher, 40);
            if (launcher.Length == 0) launcher = CommunityPresetClient.DisplayText(legacyLauncher, 40);
            if (launcher.Length != 0) labels.Add("RedOtter " + launcher);
            var dlssnr = CommunityPresetClient.DisplayText(versions == null ? null : versions.Dlssnr, 40);
            if (dlssnr.Length != 0) labels.Add("DLSSNR " + dlssnr);
            var camera = CommunityPresetClient.DisplayText(versions == null ? null : versions.CameraFilters, 40);
            if (camera.Length != 0) labels.Add("CameraFilters " + camera);
            return labels.ToArray();
        }

        bool? ConfirmCommunityGameSuggestion(Window owner, string typed, CommunityGameEntry entry, bool chinese)
        {
            var dlg = DialogTheme.Create(owner, L("确认游戏名称", "Confirm Game Title"), 480);
            var suggested = entry.PromptLabel(chinese);
            var message = chinese
                ? "你输入的是「" + typed + "」，是否是指「" + suggested + "」？\n\n选择「是」将按规范名称走白名单快速上线；选择「否」将按你填写的原名提交至待审核队列。"
                : "You entered \"" + typed + "\". Did you mean \"" + suggested + "\"?\n\nChoose \"Yes\" to publish via the whitelist fast-track, or \"No, submit as entered\" to send your custom title for review.";
            var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 12) };
            panel.Children.Add(new TextBlock {
                Text = message,
                FontSize = 12.5,
                LineHeight = 20,
                TextWrapping = TextWrapping.Wrap
            });
            bool? decision = null;
            var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var back = new Button { Content = L("返回修改", "Back"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            back.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            var submitRaw = new Button { Content = L("否，直接提交审核", "No, submit as entered"), Margin = new Thickness(0, 0, 8, 0) };
            submitRaw.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            var accept = new Button { Content = L("是，使用该名称", "Yes, use this title") };
            DialogTheme.Primary(dlg, accept);
            submitRaw.Click += delegate { decision = false; dlg.DialogResult = true; };
            accept.Click += delegate { decision = true; dlg.DialogResult = true; };
            controls.Children.Add(back);
            controls.Children.Add(submitRaw);
            controls.Children.Add(accept);
            DialogTheme.SetContent(dlg, panel, controls);
            return dlg.ShowDialog() == true ? decision : null;
        }

        CommunityPublishSelection ChooseCommunityTags(Window owner, string gameTag, string gameName, bool hasCustomGameName, string executable,
            byte[] dlssnrBytes, byte[] cfBytes, CommunityPresetHardware hardware,
            CommunityPresetVersions baseVersions, CommunityTagCatalog catalog, CommunityGameCatalog gameCatalog,
            CommunityPresetEntry[] existingEntries, GameInfo selectedGame, string detectedCategory, string resolvedGameName)
        {
            bool chinese = _language == "zh";
            var existingPresets = existingEntries == null ? new CommunityPreset[0] : existingEntries.Select(e => e.Preset).ToArray();
            var existingFingerprints = existingEntries == null ? new string[0] : existingEntries.Select(e => e.ContentFingerprint).ToArray();
            var dialog = DialogTheme.Create(owner, L("分享到调色工坊", "Share to Style Workshop"), 590);
            var body = new StackPanel();
            bool isGenericExe = CommunityPresetClient.IsGenericExeTag(gameTag);
            var exeEntry = !isGenericExe ? gameCatalog.FindByExe(gameTag) : null;
            string initialGameName;
            if (exeEntry != null && !hasCustomGameName)
            {
                initialGameName = exeEntry.LocalizedLabel(chinese);
            }
            else if (isGenericExe)
            {
                if (CommunityPresetClient.IsUsableCustomGameName(gameName, gameTag))
                {
                    var initialMatch = gameCatalog.Match(gameName, gameTag);
                    initialGameName = initialMatch.Kind == CommunityGameMatchKind.Exact
                        ? initialMatch.Entry.LocalizedLabel(chinese)
                        : gameName;
                }
                else
                {
                    initialGameName = "";
                }
            }
            else
            {
                initialGameName = gameName;
            }
            body.Children.Add(new TextBlock {
                Text = isGenericExe ? L("游戏名称（必填）", "Game name (required)") : L("游戏名称", "Game name"),
                FontWeight = FontWeights.SemiBold,
                FontSize = 12
            });
            var gameNameBox = new TextBox {
                Text = initialGameName,
                MaxLength = 120,
                Height = 30,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 5, 0, 4)
            };
            AutomationProperties.SetName(gameNameBox, L("游戏名称", "Game name"));
            body.Children.Add(gameNameBox);
            var nameHint = CommunityDetailText(
                isGenericExe
                    ? L("检测到通用引擎程序名（" + gameTag + "），请填写具体游戏名称。命中白名单将快速上线，未命中将先进入待审核队列。",
                        "Generic engine executable detected (" + gameTag + "). Enter the actual game title. Whitelisted titles publish via fast-track; others go to review.")
                    : L("可核对或修正游戏名称。命中白名单将快速上线，未命中将先进入待审核队列（不会直接公开显示）。",
                        "Confirm or adjust the game title. Whitelisted titles publish via fast-track; others enter a private review queue."),
                new Thickness(0, 0, 0, 4));
            nameHint.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(nameHint);
            var notice = CommunityDetailText(
                L("会公开当前画风参数、组件版本和下列硬件摘要。", "Your visual settings, component versions, and this hardware summary will be public."),
                new Thickness(0, 6, 0, 5));
            notice.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(notice);
            var envInfoText = new TextBlock {
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            };
            body.Children.Add(envInfoText);

            // Share scope selector (All NR+CF / NR only / CameraFilters only)
            bool hasNr = dlssnrBytes != null;
            bool hasCf = cfBytes != null;
            var scopeRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            scopeRow.Children.Add(new TextBlock {
                Text = L("分享范围：", "Scope: "),
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
            var scopeAll = new RadioButton { Content = L("全部 (NR + 滤镜)", "All (NR + CF)"), GroupName = "PublishScope", IsEnabled = hasNr && hasCf, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var scopeNr = new RadioButton { Content = L("仅 DLSSNR", "DLSSNR only"), GroupName = "PublishScope", IsEnabled = hasNr, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var scopeCf = new RadioButton { Content = L("仅 CameraFilters", "CameraFilters only"), GroupName = "PublishScope", IsEnabled = hasCf, VerticalAlignment = VerticalAlignment.Center };
            scopeRow.Children.Add(scopeAll);
            scopeRow.Children.Add(scopeNr);
            scopeRow.Children.Add(scopeCf);
            body.Children.Add(scopeRow);
            if (hasNr && hasCf && MochizukiShareCode.IsCameraFiltersEnabled(cfBytes)) scopeAll.IsChecked = true;
            else if (hasNr) scopeNr.IsChecked = true;
            else scopeCf.IsChecked = true;

            var tagGroups = new StackPanel();
            body.Children.Add(tagGroups);
            var choices = new List<ComboBox>();
            var checks = new List<CheckBox>();
            foreach (var group in catalog.Groups)
            {
                var heading = group.Localize(chinese);
                tagGroups.Children.Add(new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 4) });
                if (group.SingleSelect)
                {
                    var combo = new ComboBox { MinWidth = 155, Height = 30, HorizontalAlignment = HorizontalAlignment.Left };
                    AutomationProperties.SetName(combo, heading);
                    combo.Items.Add(new ComboBoxItem { Content = L("不标注", "None") });
                    foreach (var tag in group.Tags) combo.Items.Add(new ComboBoxItem { Content = tag.Localize(chinese), Tag = tag.Id });
                    combo.SelectedIndex = 0;
                    choices.Add(combo);
                    tagGroups.Children.Add(combo);
                }
                else
                {
                    var style = new WrapPanel();
                    foreach (var tag in group.Tags)
                    {
                        var check = new CheckBox { Content = tag.Localize(chinese), Tag = tag.Id, Margin = new Thickness(0, 0, 14, 6) };
                        checks.Add(check);
                        style.Children.Add(check);
                    }
                    tagGroups.Children.Add(style);
                }
            }
            var tagLimit = CommunityDetailText("", new Thickness(0, 4, 0, 10));
            body.Children.Add(tagLimit);

            // Compact parameter & share-code preview (collapsed by default so footer stays reachable on 1080p).
            var previewCard = new Border {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 2, 0, 0)
            };
            previewCard.SetResourceReference(Border.BackgroundProperty, "ThemeLayer");
            previewCard.SetResourceReference(Border.BorderBrushProperty, "ThemeBorder");
            var previewStack = new StackPanel();
            previewCard.Child = previewStack;

            var previewSummary = new TextBlock {
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            };
            previewSummary.SetResourceReference(TextBlock.ForegroundProperty, "ThemeInk");
            previewStack.Children.Add(previewSummary);

            var defaultWarn = new TextBlock {
                Text = L("⚠ 当前参数与默认配置完全一致，确认要公开发布吗？", "⚠ These settings match the defaults. Are you sure you want to publish?"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8),
                Visibility = Visibility.Collapsed
            };
            defaultWarn.SetResourceReference(TextBlock.ForegroundProperty, "ThemeWarning");
            previewStack.Children.Add(defaultWarn);

            var duplicateWarn = new TextBlock {
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8),
                Visibility = Visibility.Collapsed
            };
            previewStack.Children.Add(duplicateWarn);

            var previewActions = new WrapPanel { Margin = new Thickness(0, 0, 0, 0) };
            var paramsToggle = new Button {
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 8, 4)
            };
            paramsToggle.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            var codeToggle = new Button {
                Content = L("查看分享码 ▸", "View share code ▸"),
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 8, 4)
            };
            codeToggle.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            var copyCodeBtn = new Button {
                Content = L("复制分享码", "Copy share code"),
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 0, 4)
            };
            copyCodeBtn.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            previewActions.Children.Add(paramsToggle);
            previewActions.Children.Add(codeToggle);
            previewActions.Children.Add(copyCodeBtn);
            previewStack.Children.Add(previewActions);

            var paramsWrap = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
            var paramsHost = new StackPanel();
            var paramsScroll = new ScrollViewer {
                Content = paramsHost,
                MaxHeight = 170,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var paramsBorder = new Border {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 4, 8, 6),
                Child = paramsScroll
            };
            paramsBorder.SetResourceReference(Border.BackgroundProperty, "ThemeCardBg");
            paramsBorder.SetResourceReference(Border.BorderBrushProperty, "ThemeBorder");
            paramsWrap.Children.Add(paramsBorder);
            previewStack.Children.Add(paramsWrap);

            var codeBox = new TextBox {
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 78,
                FontFamily = new FontFamily("Consolas, Courier New"),
                FontSize = 11,
                Padding = new Thickness(6),
                Margin = new Thickness(0, 6, 0, 0),
                Visibility = Visibility.Collapsed
            };
            previewStack.Children.Add(codeBox);

            string currentCode = "";
            string currentKind = CommunityPresetClient.PresetKind;
            string currentFingerprint = "";
            CommunityPresetDuplicate currentDuplicate = null;
            CommunityPresetVersions currentVersions = baseVersions;
            int currentEntryCount = 0;
            bool encodingValid = false;

            Func<string[]> selectedTags = delegate
            {
                return choices.Where(combo => combo.SelectedIndex > 0).Select(combo => (string)((ComboBoxItem)combo.SelectedItem).Tag)
                    .Concat(checks.Where(box => box.IsChecked == true).Select(box => (string)box.Tag)).ToArray();
            };

            paramsToggle.Click += delegate
            {
                bool open = paramsWrap.Visibility != Visibility.Visible;
                paramsWrap.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                paramsToggle.Content = L(
                    "查看参数 (" + currentEntryCount + (open ? ") ▾" : ") ▸"),
                    "View parameters (" + currentEntryCount + (open ? ") ▾" : ") ▸"));
            };
            codeToggle.Click += delegate
            {
                bool open = codeBox.Visibility != Visibility.Visible;
                codeBox.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                codeToggle.Content = open ? L("查看分享码 ▾", "View share code ▾") : L("查看分享码 ▸", "View share code ▸");
            };
            copyCodeBtn.Click += async delegate
            {
                if (string.IsNullOrEmpty(currentCode)) return;
                try { Clipboard.SetText(currentCode); }
                catch { return; }
                copyCodeBtn.Content = L("已复制 ✓", "Copied ✓");
                await Task.Delay(1500);
                if (dialog.IsLoaded) copyCodeBtn.Content = L("复制分享码", "Copy share code");
            };

            body.Children.Add(previewCard);

            var panel = new ScrollViewer {
                Content = body,
                Margin = new Thickness(20, 16, 12, 12),
                Padding = new Thickness(0, 0, 8, 0),
                MaxHeight = 560,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = L("取消", "Cancel"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            cancel.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            var submit = new Button { Content = L("公开发布", "Publish") };
            DialogTheme.Primary(dialog, submit);
            controls.Children.Add(cancel);
            controls.Children.Add(submit);
            DialogTheme.SetContent(dialog, panel, controls);

            Action updateSubmitState = delegate
            {
                int count = selectedTags().Length;
                bool gameNameValid = isGenericExe
                    ? CommunityPresetClient.IsUsableCustomGameName(gameNameBox.Text, gameTag)
                    : CommunityPresetClient.DisplayText(gameNameBox.Text, 120).Length > 0;
                currentDuplicate = encodingValid && !string.IsNullOrEmpty(currentFingerprint)
                    ? CommunityPresetClient.FindDuplicatePreset(
                        existingPresets, existingFingerprints, currentFingerprint,
                        gameTag, gameNameBox.Text, selectedGame, detectedCategory, resolvedGameName, gameCatalog)
                    : null;
                if (currentDuplicate != null && currentDuplicate.IsSameGame)
                {
                    var dup = currentDuplicate.Preset;
                    duplicateWarn.Text = L(
                        "⚠ 当前参数与社区作品「" + dup.DisplayName(true) + " #" + dup.Id + "」完全一致，无需重复投稿。",
                        "⚠ These settings are identical to community style \"" + dup.DisplayName(false) + " #" + dup.Id + "\" and cannot be submitted again.");
                    duplicateWarn.FontWeight = FontWeights.Bold;
                    duplicateWarn.SetResourceReference(TextBlock.ForegroundProperty, "ThemeDanger");
                    duplicateWarn.Visibility = Visibility.Visible;
                }
                else if (currentDuplicate != null)
                {
                    var dup = currentDuplicate.Preset;
                    duplicateWarn.Text = L(
                        "提示：当前参数与「" + dup.DisplayName(true) + " #" + dup.Id + "」完全一致；如确认适用于当前游戏仍可发布。",
                        "Note: These settings match \"" + dup.DisplayName(false) + " #" + dup.Id + "\"; you can still publish if intended for this game.");
                    duplicateWarn.FontWeight = FontWeights.Normal;
                    duplicateWarn.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
                    duplicateWarn.Visibility = Visibility.Visible;
                }
                else
                {
                    duplicateWarn.Text = "";
                    duplicateWarn.Visibility = Visibility.Collapsed;
                }
                bool sameGameDuplicate = currentDuplicate != null && currentDuplicate.IsSameGame;
                submit.IsEnabled = encodingValid && gameNameValid && !sameGameDuplicate && count <= catalog.MaxTags;
                string maximum = catalog.MaxTags.ToString(CultureInfo.CurrentCulture);
                tagLimit.Text = L("最多 " + maximum + " 个标签 · 已选 ", "Up to " + maximum + " tags · Selected ") + count.ToString(CultureInfo.CurrentCulture);
            };
            gameNameBox.TextChanged += delegate { updateSubmitState(); };
            Action refreshScopePreview = delegate
            {
                bool useNr = scopeAll.IsChecked == true || scopeNr.IsChecked == true;
                bool useCf = scopeAll.IsChecked == true || scopeCf.IsChecked == true;
                currentCode = "";
                currentFingerprint = "";
                currentDuplicate = null;
                currentEntryCount = 0;
                encodingValid = false;
                paramsHost.Children.Clear();
                paramsWrap.Visibility = Visibility.Collapsed;
                codeBox.Text = "";
                defaultWarn.Visibility = Visibility.Collapsed;
                try {
                    currentCode = MochizukiShareCode.Encode(useNr ? dlssnrBytes : null, useCf ? cfBytes : null, executable);
                    var decoded = MochizukiShareCode.Decode(currentCode);
                    currentKind = decoded.CommunityKind;
                    currentVersions = new CommunityPresetVersions {
                        Launcher = baseVersions.Launcher,
                        Dlssnr = decoded.HasDlssnr ? baseVersions.Dlssnr : "",
                        CameraFilters = decoded.HasCameraFilters ? baseVersions.CameraFilters : ""
                    };
                    var combined = new List<MochizukiShareCode.Entry>(decoded.Entries);
                    combined.AddRange(decoded.CameraFiltersEntries);
                    currentEntryCount = combined.Count;
                    if (useNr && useCf && (!decoded.HasDlssnr || !decoded.HasCameraFilters || decoded.Entries.Count == 0))
                    {
                        currentCode = "";
                        currentFingerprint = "";
                        currentEntryCount = 0;
                        encodingValid = false;
                        envInfoText.Text = string.Join("  ·  ", CommunityVersionLabels(baseVersions, null)) + "\n" + CommunityHardwareSummary(hardware, true);
                        previewSummary.Text = !decoded.HasCameraFilters
                            ? L("CameraFilters.ini 中没有可分享的视觉参数，请改选「仅 DLSSNR」。", "CameraFilters.ini has no shareable visual parameters. Switch to \"DLSSNR only\".")
                            : L("dlssnr-amd.ini 中没有可分享的视觉参数，请改选「仅 CameraFilters」。", "dlssnr-amd.ini has no shareable visual parameters. Switch to \"CameraFilters only\".");
                    }
                    else
                    {
                        encodingValid = !(useCf && !useNr && currentEntryCount == 0);
                        currentFingerprint = encodingValid ? MochizukiShareCode.ContentFingerprint(decoded) : "";
                        envInfoText.Text = string.Join("  ·  ", CommunityVersionLabels(currentVersions, null)) + "\n" + CommunityHardwareSummary(hardware, true);
                        previewSummary.Text = MochizukiShareCode.Summary(decoded, chinese) + "  ·  " + CommunityParamCountLabel(decoded, true);
                        defaultWarn.Visibility = currentEntryCount == 0 ? Visibility.Visible : Visibility.Collapsed;
                        if (currentEntryCount > 0) RenderShareEntries(paramsHost, combined, chinese);
                        codeBox.Text = currentCode;
                    }
                } catch (MochizukiShareCode.CodeException ex) {
                    currentCode = "";
                    currentFingerprint = "";
                    currentEntryCount = 0;
                    encodingValid = false;
                    envInfoText.Text = string.Join("  ·  ", CommunityVersionLabels(baseVersions, null)) + "\n" + CommunityHardwareSummary(hardware, true);
                    previewSummary.Text = ShareError(ex);
                }
                paramsToggle.IsEnabled = currentEntryCount > 0;
                paramsToggle.Content = L("查看参数 (" + currentEntryCount + ") ▸", "View parameters (" + currentEntryCount + ") ▸");
                codeToggle.IsEnabled = !string.IsNullOrEmpty(currentCode);
                copyCodeBtn.IsEnabled = !string.IsNullOrEmpty(currentCode);
                updateSubmitState();
            };
            scopeAll.Checked += delegate { refreshScopePreview(); };
            scopeNr.Checked += delegate { refreshScopePreview(); };
            scopeCf.Checked += delegate { refreshScopePreview(); };
            foreach (var combo in choices) combo.SelectionChanged += delegate { updateSubmitState(); };
            foreach (var check in checks) check.Click += delegate { updateSubmitState(); };
            string finalGameName = "";
            bool finalWhitelisted = false;
            submit.Click += delegate
            {
                if (!submit.IsEnabled) return;
                var typed = CommunityPresetClient.DisplayText(gameNameBox.Text, 120);
                var match = gameCatalog.Match(typed, gameTag);
                if (match.Kind == CommunityGameMatchKind.Exact)
                {
                    finalGameName = match.Entry.DisplayName;
                    finalWhitelisted = isGenericExe || exeEntry != null;
                    dialog.DialogResult = true;
                    return;
                }
                if (match.Kind == CommunityGameMatchKind.Fuzzy)
                {
                    var decision = ConfirmCommunityGameSuggestion(dialog, typed, match.Entry, chinese);
                    if (decision == null) return;
                    if (decision == true)
                    {
                        var confirmedDup = CommunityPresetClient.FindDuplicatePreset(
                            existingPresets, existingFingerprints, currentFingerprint,
                            gameTag, match.Entry.DisplayName, selectedGame, detectedCategory, resolvedGameName, gameCatalog);
                        if (confirmedDup != null && confirmedDup.IsSameGame)
                        {
                            var dup = confirmedDup.Preset;
                            DialogTheme.Show(
                                dialog,
                                L(
                                    "当前参数与社区作品「" + dup.DisplayName(true) + " #" + dup.Id + "」完全一致，无需重复投稿。",
                                    "These settings are identical to community style \"" + dup.DisplayName(false) + " #" + dup.Id + "\" and cannot be submitted again."),
                                L("重复参数", "Duplicate Preset"),
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning);
                            return;
                        }
                        finalGameName = match.Entry.DisplayName;
                        finalWhitelisted = isGenericExe || exeEntry != null;
                    }
                    else
                    {
                        finalGameName = typed;
                        finalWhitelisted = !isGenericExe && exeEntry != null;
                    }
                    dialog.DialogResult = true;
                    return;
                }
                finalGameName = typed;
                finalWhitelisted = !isGenericExe && exeEntry != null;
                dialog.DialogResult = true;
            };
            refreshScopePreview();
            if (dialog.ShowDialog() != true) return null;
            return new CommunityPublishSelection {
                GameName = finalGameName,
                Whitelisted = finalWhitelisted,
                Tags = selectedTags(),
                Kind = currentKind,
                Code = currentCode,
                Versions = currentVersions
            };
        }

        TextBlock CommunityDetailText(string text, Thickness margin)
        {
            var block = new TextBlock { Text = text, FontSize = 11.5, Margin = margin, TextTrimming = TextTrimming.CharacterEllipsis };
            block.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
            return block;
        }

        string CommunityHardwareSummary(CommunityPresetHardware info, bool multiline)
        {
            if (info == null) return L("早期投稿未记录硬件", "Hardware was not recorded for this preset");
            var parts = new List<string>(3);
            string cpu = CommunityPresetClient.DisplayText(info.Cpu, 120);
            string gpu = CommunityPresetClient.DisplayText(info.Gpu, 240);
            if (cpu.Length != 0) parts.Add("CPU  " + cpu);
            if (gpu.Length != 0) parts.Add("GPU  " + gpu);
            if (info.MemoryGb > 0 && info.MemoryGb <= 4096) parts.Add(L("内存  ", "RAM  ") + info.MemoryGb.ToString(CultureInfo.CurrentCulture) + " GiB");
            return parts.Count > 0 ? string.Join(multiline ? "\n" : "  ·  ", parts.ToArray())
                : L("硬件摘要暂不可用", "Hardware summary unavailable");
        }
    }
}
