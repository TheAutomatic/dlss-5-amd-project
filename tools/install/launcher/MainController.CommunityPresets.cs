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
        }

        sealed class CommunityGameCategory
        {
            internal string Key;
            internal string Label;
            internal int Count;
            internal bool IsCurrentGame;
        }

        void UpdateCommunityPresetsButton(CommunityPresetManifest config)
        {
            var button = _window.FindName("CommunityPresetsButton") as Button;
            if (button != null)
            {
                button.Visibility = config != null && config.IsEnabledFor(_runningLauncherVersion)
                    ? Visibility.Visible : Visibility.Collapsed;
                UpdateCommunityPresetsButtonLabel();
            }
        }

        void UpdateCommunityPresetsButtonLabel()
        {
            var button = _window.FindName("CommunityPresetsButton") as Button;
            if (button == null) return;
            button.Content = WorkshopLabel(L("调色工坊", "Style Workshop"));
            button.ToolTip = L(
                "浏览并应用社区玩家分享的画风参数（与内置预设库相互独立）",
                "Browse and apply community-shared visual presets (separate from built-in presets)");
        }

        static object WorkshopLabel(string text)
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
            icon.SetResourceReference(Shape.FillProperty, "ThemeUpdateDot");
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
            bool hasPresetSource = !string.IsNullOrEmpty(gameTag) && File.Exists(ActiveAsiProfilePath(game));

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
                    preview.IsEnabled = !busy && enabled && hasPresetSource && selectedEntry != null;
                };

                Func<CommunityPresetEntry[]> filteredEntries = delegate
                {
                    if (string.Equals(activeCategory, "all", StringComparison.OrdinalIgnoreCase))
                        return entries;
                    return entries.Where(entry => string.Equals(entry.GameKey, activeCategory, StringComparison.OrdinalIgnoreCase)).ToArray();
                };

                Func<CommunityGameCategory[]> buildCategories = delegate
                {
                    var list = new List<CommunityGameCategory>();
                    list.Add(new CommunityGameCategory {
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
                    var gameCats = new List<CommunityGameCategory>();
                    foreach (var pair in grouped)
                    {
                        var sample = pair.Value[0];
                        bool isCurrent = !string.IsNullOrEmpty(gameTag) &&
                            (CommunityPresetClient.MatchesGameTag(sample.Preset.Exe, gameTag) ||
                             CommunityPresetClient.MatchesGameTag(sample.Preset.Game, gameTag));
                        gameCats.Add(new CommunityGameCategory {
                            Key = pair.Key,
                            Label = sample.Preset.DisplayName(zh),
                            Count = pair.Value.Count,
                            IsCurrentGame = isCurrent
                        });
                    }
                    var ordered = gameCats
                        .OrderByDescending(cat => cat.IsCurrentGame)
                        .ThenByDescending(cat => cat.Count)
                        .ThenBy(cat => cat.Label, StringComparer.CurrentCultureIgnoreCase)
                        .Take(8);
                    list.AddRange(ordered);
                    return list.ToArray();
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

                    // 1. Top badges row: distinct cool-blue Community pill + version pills
                    var topBadges = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
                    topBadges.Children.Add(new Border {
                        Background = commTagBg,
                        BorderBrush = commTagBorder,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(6, 2, 6, 2),
                        Margin = new Thickness(0, 0, 6, 4),
                        Child = new TextBlock {
                            Text = L("社区作品", "Community"),
                            FontSize = 10.5,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = commTagFg
                        }
                    });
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
                    subParts.Add(L("非默认参数 ", "Non-default settings ") + MochizukiShareCode.NonDefaultCount(decoded).ToString(CultureInfo.CurrentCulture) + L(" 项", ""));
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

                    // 7. Missing preset source warning
                    if (!hasPresetSource)
                    {
                        detailPanel.Children.Add(new TextBlock {
                            Text = L(
                                "当前游戏尚未生成 dlssnr-amd.ini，请先选中已配置 Mochizuki NR 的游戏后再发布或应用。",
                                "Select a game with a dlssnr-amd.ini configuration to publish or apply styles."),
                            FontSize = 11.5,
                            Foreground = TryFindResourceString("ThemeWarning"),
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
                        itemContent.Children.Add(new TextBlock {
                            Text = captured.Preset.DisplayName(zh),
                            FontSize = 12.5,
                            FontWeight = isSel ? FontWeights.SemiBold : FontWeights.Normal,
                            Foreground = TryFindResourceString("ThemeInk"),
                            TextTrimming = TextTrimming.CharacterEllipsis
                        });

                        var tags = (captured.Preset.Tags ?? new string[0])
                            .Select(id => tagCatalog.Label(id, zh))
                            .Where(label => !string.IsNullOrEmpty(label))
                            .Take(3)
                            .ToArray();
                        if (tags.Length > 0)
                        {
                            var meta = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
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
                        if (dlssnrVer.Length != 0)
                            microParts.Add("DLSSNR " + dlssnrVer);
                        else
                        {
                            var launcherVer = CommunityPresetClient.DisplayText(
                                captured.Preset.Versions == null ? captured.Preset.LauncherVersion : captured.Preset.Versions.Launcher, 40);
                            if (launcherVer.Length != 0) microParts.Add("RedOtter " + launcherVer);
                        }
                        microParts.Add(L("非默认 ", "Non-default ") + MochizukiShareCode.NonDefaultCount(captured.Decoded).ToString(CultureInfo.CurrentCulture) + L(" 项", ""));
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
                    catPanel.Children.Clear();
                    var categories = buildCategories();
                    if (!string.Equals(activeCategory, "all", StringComparison.OrdinalIgnoreCase) &&
                        !categories.Any(cat => string.Equals(cat.Key, activeCategory, StringComparison.OrdinalIgnoreCase)))
                    {
                        activeCategory = "all";
                    }
                    foreach (var cat in categories)
                    {
                        var capturedCat = cat;
                        bool isActive = string.Equals(activeCategory, capturedCat.Key, StringComparison.OrdinalIgnoreCase);
                        string label = capturedCat.Label + " (" + capturedCat.Count.ToString(CultureInfo.CurrentCulture) + ")" + (capturedCat.IsCurrentGame ? " ★" : "");
                        var btn = new Button {
                            Tag = capturedCat.Key,
                            Content = label,
                            Height = 28,
                            Padding = new Thickness(10, 0, 10, 0),
                            Margin = new Thickness(0, 0, 6, 6),
                            FontSize = 12,
                            FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                            Background = isActive ? commAccent : TryFindResourceString("ThemeControl"),
                            Foreground = isActive ? whiteBrush : TryFindResourceString("ThemeInk"),
                            BorderBrush = isActive ? commAccent : TryFindResourceString("ThemeBorder"),
                            BorderThickness = new Thickness(1),
                            Cursor = Cursors.Hand
                        };
                        btn.Click += delegate
                        {
                            activeCategory = capturedCat.Key;
                            renderCategories();
                            renderList();
                        };
                        catPanel.Children.Add(btn);
                    }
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
                        await Task.WhenAll(indexTask, tagsTask);
                        if (closed) return;

                        tagCatalog = tagsTask.Result;
                        var validEntries = new List<CommunityPresetEntry>();
                        foreach (var item in CommunityPresetClient.SelectPresets(indexTask.Result, null))
                        {
                            var executableName = string.IsNullOrWhiteSpace(item.Exe) ? item.Game : item.Exe;
                            MochizukiShareCode.DecodedCode decoded;
                            try
                            {
                                decoded = MochizukiShareCode.Decode(item.Code);
                                if (!CommunityPresetClient.MatchesGameTag(executableName, decoded.GameTag) || !string.IsNullOrEmpty(decoded.Note))
                                    continue;
                            }
                            catch (FormatException) { continue; }
                            catch (MochizukiShareCode.CodeException) { continue; }
                            var gKey = string.IsNullOrWhiteSpace(item.Game) ? executableName : item.Game;
                            validEntries.Add(new CommunityPresetEntry {
                                Preset = item,
                                Decoded = decoded,
                                GameKey = gKey.Trim()
                            });
                        }
                        entries = validEntries.ToArray();

                        if (!initializedCategory)
                        {
                            initializedCategory = true;
                            if (!string.IsNullOrEmpty(gameTag))
                            {
                                var match = entries.FirstOrDefault(e =>
                                    CommunityPresetClient.MatchesGameTag(e.Preset.Exe, gameTag) ||
                                    CommunityPresetClient.MatchesGameTag(e.Preset.Game, gameTag));
                                activeCategory = match != null ? match.GameKey : "all";
                            }
                            else
                            {
                                activeCategory = "all";
                            }
                        }

                        summaryText.Text = L(
                            "收录 " + entries.Length.ToString(CultureInfo.CurrentCulture) + " 个社区玩家投稿预设 · 与内置预设库相互独立，应用前可预览参数差异。",
                            entries.Length.ToString(CultureInfo.CurrentCulture) + " community-submitted styles · Separate from built-in presets; preview changes before applying.");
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
                        setStatus(L("社区作品已应用（原配置已自动备份）。", "Community style applied (previous config backed up)."), "success");
                };
                publish.Click += async delegate
                {
                    if (busy || !canAccessGame()) return;
                    string gameName = CommunityPresetClient.DisplayText(selectedGame.Name, 120);
                    if (gameName.Length == 0) gameName = gameTag;
                    busy = true;
                    updateActions();
                    string previousStatus = status.Text;
                    string previousKind = statusKind;
                    publish.Content = L("发布中…", "Publishing…");
                    setStatus(L("正在提交到调色工坊中转服务…", "Submitting to Style Workshop relay…"), "info");
                    try
                    {
                        var versions = GetCommunityPresetVersions();
                        var hardwareTask = Task.Run(new Func<CommunityPresetHardware>(CommunityPresetHardwareReader.Read), token);
                        var tagsTask = new CommunityPresetClient(config, CurrentUpdateProxy(), _updates).LoadTagsAsync(token);
                        await Task.WhenAll(hardwareTask, tagsTask);
                        if (closed) return;
                        var hardware = hardwareTask.Result;
                        tagCatalog = tagsTask.Result;
                        var tags = ChooseCommunityTags(dialog, gameName, hardware, versions, tagCatalog);
                        if (tags == null) { setStatus(previousStatus, previousKind); return; }
                        if (!canAccessGame()) return;
                        string code;
                        try
                        {
                            code = MochizukiShareCode.Encode(File.ReadAllBytes(ActiveAsiProfilePath(game)), executable);
                            MochizukiShareCode.Decode(code);
                        }
                        catch (MochizukiShareCode.CodeException ex)
                        {
                            string shareErr = ShareError(ex);
                            setStatus(shareErr, "error");
                            DialogTheme.Show(dialog, shareErr, L("发布失败", "Publish Failed"), MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                        catch (IOException)
                        {
                            string ioErr = L("无法读取当前游戏的画风配置。", "Could not read this game's visual settings.");
                            setStatus(ioErr, "error");
                            DialogTheme.Show(dialog, ioErr, L("发布失败", "Publish Failed"), MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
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
                        string relayId = await new CommunityPresetClient(config, CurrentUpdateProxy(), _updates)
                            .PublishAsync(gameTag, gameName, code, hardware, tags, versions, token);
                        if (!closed)
                        {
                            setStatus(
                                L("投稿已收到（编号 " + relayId + "），将在下次自动校验同步后显示在调色工坊列表。",
                                  "Submission received (ID " + relayId + "). It will appear in Style Workshop after the next automated sync."),
                                "success");
                            DialogTheme.Show(
                                dialog,
                                L("投稿已收到！\n\n你的画风参数已提交至社区中转服务并进入私有收件队列（编号：" + relayId + "），将在下次主仓自动校验同步后显示在调色工坊列表中。",
                                  "Submission received!\n\nYour visual preset has been accepted by the community relay (ID: " + relayId + ") and will appear in Style Workshop after the next automated sync."),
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

        string[] ChooseCommunityTags(Window owner, string gameName, CommunityPresetHardware hardware,
            CommunityPresetVersions versions, CommunityTagCatalog catalog)
        {
            var dialog = DialogTheme.Create(owner, L("分享到调色工坊", "Share to Style Workshop"), 570);
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock {
                Text = gameName, FontSize = 15, FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            var notice = CommunityDetailText(
                L("会公开当前画风参数、组件版本和下列硬件摘要。", "Your visual settings, component versions, and this hardware summary will be public."),
                new Thickness(0, 6, 0, 5));
            notice.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(notice);
            panel.Children.Add(new TextBlock {
                Text = string.Join("  ·  ", CommunityVersionLabels(versions, null)) + "\n" + CommunityHardwareSummary(hardware, true),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 16)
            });

            var tagGroups = new StackPanel();
            panel.Children.Add(new ScrollViewer { Content = tagGroups, MaxHeight = 270, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var choices = new List<ComboBox>();
            var checks = new List<CheckBox>();
            foreach (var group in catalog.Groups)
            {
                bool chinese = _language == "zh";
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
            var tagLimit = CommunityDetailText("", new Thickness(0, 4, 0, 0));
            panel.Children.Add(tagLimit);
            var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = L("取消", "Cancel"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            cancel.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            var submit = new Button { Content = L("公开发布", "Publish") };
            DialogTheme.Primary(dialog, submit);
            controls.Children.Add(cancel);
            controls.Children.Add(submit);
            DialogTheme.SetContent(dialog, panel, controls);

            Func<string[]> selectedTags = delegate
            {
                return choices.Where(combo => combo.SelectedIndex > 0).Select(combo => (string)((ComboBoxItem)combo.SelectedItem).Tag)
                    .Concat(checks.Where(box => box.IsChecked == true).Select(box => (string)box.Tag)).ToArray();
            };
            Action updateTags = delegate
            {
                int count = selectedTags().Length;
                submit.IsEnabled = count <= catalog.MaxTags;
                string maximum = catalog.MaxTags.ToString(CultureInfo.CurrentCulture);
                tagLimit.Text = L("最多 " + maximum + " 个标签 · 已选 ", "Up to " + maximum + " tags · Selected ") + count.ToString(CultureInfo.CurrentCulture);
            };
            foreach (var combo in choices) combo.SelectionChanged += delegate { updateTags(); };
            foreach (var check in checks) check.Click += delegate { updateTags(); };
            submit.Click += delegate { if (submit.IsEnabled) dialog.DialogResult = true; };
            updateTags();
            return dialog.ShowDialog() == true ? selectedTags() : null;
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
