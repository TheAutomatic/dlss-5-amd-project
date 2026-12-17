using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace OptScalerNR.Launcher
{
    public sealed partial class MainController
    {
        sealed class CommunityPresetListItem : ListBoxItem
        {
            internal CommunityPreset Preset;
        }

        void UpdateCommunityPresetsButton(CommunityPresetManifest config)
        {
            var button = _window.FindName("CommunityPresetsButton") as Button;
            if (button != null)
                button.Visibility = config != null && config.IsEnabledFor(_runningLauncherVersion)
                    ? Visibility.Visible : Visibility.Collapsed;
        }

        void ShowCommunityPresets()
        {
            var snapshot = _lastUpdateSnapshot ?? _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            var config = snapshot.CommunityPresets;
            if (config == null || !config.IsEnabledFor(_runningLauncherVersion)) return;
            var game = CaptureIniGame();
            var selectedGame = _selectedGame;
            var executable = selectedGame == null ? null : selectedGame.Exe;
            var gameTag = MochizukiShareCode.NormalizeGameTag(executable);
            bool hasPresetSource = !string.IsNullOrEmpty(gameTag) && File.Exists(ActiveAsiProfilePath(game));

            var dialog = DialogTheme.Create(_window, L("参数分享", "Shared Presets"), 740);
            var panel = new StackPanel { Margin = new Thickness(20) };
            var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var refresh = new Button { Content = L("刷新", "Refresh"), Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0) };
            refresh.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            DockPanel.SetDock(refresh, Dock.Right);
            toolbar.Children.Add(refresh);
            var currentGameOnly = new CheckBox {
                Content = game == null ? L("仅看当前游戏", "Selected game only") : L("仅看当前游戏 · ", "Selected game only · ") + game.Name,
                IsChecked = !string.IsNullOrEmpty(gameTag),
                VerticalAlignment = VerticalAlignment.Center
            };
            toolbar.Children.Add(currentGameOnly);
            panel.Children.Add(toolbar);

            var presets = new ListBox { Height = 330, Padding = new Thickness(4) };
            presets.SetResourceReference(Control.BackgroundProperty, "ThemeLayer");
            presets.SetResourceReference(Control.ForegroundProperty, "ThemeInk");
            presets.SetResourceReference(Control.BorderBrushProperty, "ThemeBorder");
            ScrollViewer.SetHorizontalScrollBarVisibility(presets, ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(presets, L("社区预设列表", "Community preset list"));
            panel.Children.Add(presets);
            var status = CommunityDetailText("", new Thickness(0, 8, 0, 0));
            status.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            panel.Children.Add(status);
            if (!hasPresetSource)
                panel.Children.Add(CommunityDetailText(
                    L("选中有 dlssnr-amd 配置的游戏后，即可发布或应用参数。", "Select a game with a dlssnr-amd configuration to publish or apply presets."),
                    new Thickness(0, 6, 0, 0)));

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var publish = new Button { Content = L("分享当前参数", "Share Current Settings"), Margin = new Thickness(0, 0, 8, 0) };
            publish.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            ToolTipService.SetShowOnDisabled(publish, true);
            buttons.Children.Add(publish);
            var preview = new Button { Content = L("预览并应用", "Preview and Apply") };
            preview.SetResourceReference(FrameworkElement.StyleProperty, "DialogPrimary");
            buttons.Children.Add(preview);
            DialogTheme.SetContent(dialog, panel, buttons);

            using (var lifetime = new CancellationTokenSource())
            {
                var token = lifetime.Token;
                bool busy = false;
                bool closed = false;
                CommunityPreset[] items = new CommunityPreset[0];
                var tagCatalog = CommunityTagCatalog.Default;
                string communityUnavailable = L("社区预设暂不可用。", "Community presets are unavailable.");
                string publishingUnavailable = L("投稿暂不可用，仍可浏览和应用预设。", "Publishing is unavailable. You can still browse and apply presets.");
                Func<bool> featureEnabled = delegate { return config != null && config.IsEnabledFor(_runningLauncherVersion); };
                Action updateActions = delegate
                {
                    bool enabled = featureEnabled();
                    refresh.IsEnabled = !busy;
                    currentGameOnly.IsEnabled = !busy && enabled && !string.IsNullOrEmpty(gameTag);
                    bool relayAvailable = enabled && CommunityPresetManifest.HttpsUrl(config.RelayEndpoint, true) != null;
                    publish.IsEnabled = !busy && hasPresetSource && relayAvailable;
                    publish.ToolTip = enabled ? (relayAvailable ? null : publishingUnavailable) : communityUnavailable;
                    preview.IsEnabled = !busy && enabled && hasPresetSource && presets.SelectedItem != null;
                };
                Action render = delegate
                {
                    var selected = presets.SelectedItem as CommunityPresetListItem;
                    presets.Items.Clear();
                    foreach (var item in CommunityPresetClient.SelectPresets(items,
                        currentGameOnly.IsChecked == true ? gameTag : null))
                    {
                        CommunityPresetListItem row;
                        try { row = MakeCommunityPresetRow(item, tagCatalog); }
                        catch (FormatException) { continue; }
                        catch (MochizukiShareCode.CodeException) { continue; }
                        presets.Items.Add(row);
                        if (selected != null && item.Id == selected.Preset.Id) presets.SelectedItem = row;
                    }
                    if (presets.SelectedItem != null) presets.ScrollIntoView(presets.SelectedItem);
                    updateActions();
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
                        items = new CommunityPreset[0];
                        render();
                    }
                };
                Func<bool, Task> load = async delegate (bool refreshManifest)
                {
                    if (busy) return;
                    busy = true;
                    updateActions();
                    status.Text = L("正在读取社区预设…", "Loading community presets…");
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
                            status.Text = communityUnavailable;
                            return;
                        }
                        var client = new CommunityPresetClient(config, CurrentUpdateProxy());
                        var indexTask = client.ListAsync(token);
                        var tagsTask = client.LoadTagsAsync(token);
                        await Task.WhenAll(indexTask, tagsTask);
                        if (closed) return;
                        items = indexTask.Result;
                        tagCatalog = tagsTask.Result;
                        render();
                        status.Text = presets.Items.Count == 0 ? L("这里还没有可用的预设。", "There are no available presets here yet.") : "";
                    }
                    catch (OperationCanceledException) { }
                    catch (CommunityPresetServiceException error)
                    {
                        if (!closed) status.Text = CommunityServiceError(error);
                    }
                    catch (Exception)
                    {
                        if (!closed) status.Text = L("暂时无法读取社区预设，请稍后刷新。", "Could not load community presets. Try refreshing in a moment.");
                    }
                    finally { if (!closed) { busy = false; updateActions(); } }
                };
                Func<bool> canAccessGame = delegate
                {
                    if (CanUseIniGame(game)) return true;
                    status.Text = L("当前游戏暂时无法修改，请等启动器处理完毕后重试。", "The selected game is unavailable. Retry when the launcher is ready.");
                    return false;
                };

                refresh.Click += async delegate { await load(true); };
                currentGameOnly.Click += delegate
                {
                    render();
                    status.Text = presets.Items.Count == 0 ? L("这里还没有可用的预设。", "There are no available presets here yet.") : "";
                };
                presets.SelectionChanged += delegate { updateActions(); };
                preview.Click += delegate
                {
                    var row = presets.SelectedItem as CommunityPresetListItem;
                    if (!busy && row != null && canAccessGame() && ShowShareCode(true, row.Preset.Code, dialog))
                        status.Text = L("预设已应用。", "Preset applied.");
                };
                publish.Click += async delegate
                {
                    if (busy || !canAccessGame()) return;
                    string gameName = CommunityPresetClient.DisplayText(selectedGame.Name, 120);
                    if (gameName.Length == 0) gameName = gameTag;
                    busy = true;
                    updateActions();
                    string previousStatus = status.Text;
                    status.Text = L("正在读取本机硬件…", "Reading this PC's hardware…");
                    try
                    {
                        var versions = GetCommunityPresetVersions();
                        var hardwareTask = Task.Run(new Func<CommunityPresetHardware>(CommunityPresetHardwareReader.Read), token);
                        var tagsTask = new CommunityPresetClient(config, CurrentUpdateProxy()).LoadTagsAsync(token);
                        await Task.WhenAll(hardwareTask, tagsTask);
                        if (closed) return;
                        var hardware = hardwareTask.Result;
                        tagCatalog = tagsTask.Result;
                        var tags = ChooseCommunityTags(dialog, gameName, hardware, versions, tagCatalog);
                        if (tags == null) { status.Text = previousStatus; return; }
                        if (!canAccessGame()) return;
                        string code;
                        try
                        {
                            code = MochizukiShareCode.Encode(File.ReadAllBytes(ActiveAsiProfilePath(game)), executable);
                            MochizukiShareCode.Decode(code);
                        }
                        catch (MochizukiShareCode.CodeException ex) { status.Text = ShareError(ex); return; }
                        catch (IOException)
                        {
                            status.Text = L("无法读取当前游戏的画风配置。", "Could not read this game's visual settings.");
                            return;
                        }
                        status.Text = L("正在发布…", "Publishing…");
                        var latest = await _updates.ReadCommunityPresetManifestAsync(CurrentUpdateProxy(), token);
                        if (closed) return;
                        useManifestConfig(latest);
                        if (!featureEnabled())
                        {
                            status.Text = communityUnavailable;
                            return;
                        }
                        if (CommunityPresetManifest.HttpsUrl(config.RelayEndpoint, true) == null)
                        {
                            status.Text = publishingUnavailable;
                            return;
                        }
                        await new CommunityPresetClient(config, CurrentUpdateProxy())
                            .PublishAsync(gameTag, gameName, code, hardware, tags, versions, token);
                        if (!closed) status.Text = L("投稿已收到，预计很快同步到社区列表。", "Submission received. It will appear in the community list after the next successful sync.");
                    }
                    catch (OperationCanceledException) { }
                    catch (CommunityPresetServiceException error)
                    {
                        if (!closed) status.Text = CommunityServiceError(error);
                    }
                    catch (Exception)
                    {
                        if (!closed) status.Text = L("发布失败。请稍后重试。", "Could not publish the preset. Please retry.");
                    }
                    finally { if (!closed) { busy = false; updateActions(); } }
                };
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
            var dialog = DialogTheme.Create(owner, L("分享当前参数", "Share Current Settings"), 570);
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

        CommunityPresetListItem MakeCommunityPresetRow(CommunityPreset item, CommunityTagCatalog tagCatalog)
        {
            var decoded = MochizukiShareCode.Decode(item.Code);
            var executable = string.IsNullOrWhiteSpace(item.Exe) ? item.Game : item.Exe;
            if (!CommunityPresetClient.MatchesGameTag(executable, decoded.GameTag) || !string.IsNullOrEmpty(decoded.Note))
                throw new FormatException("Invalid community preset metadata.");

            var stack = new StackPanel { Margin = new Thickness(8, 5, 8, 5) };
            stack.Children.Add(new TextBlock {
                Text = item.DisplayName(_language == "zh"), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis
            });

            string hardware = CommunityHardwareSummary(item.Hardware, false);
            var summary = CommunityDetailText(hardware, new Thickness(0, 4, 0, 0));
            summary.ToolTip = hardware;
            stack.Children.Add(summary);

            var meta = new List<string>();
            meta.AddRange(CommunityVersionLabels(item.Versions, item.LauncherVersion));
            meta.AddRange((item.Tags ?? new string[0]).Select(id => tagCatalog.Label(id, _language == "zh")).Where(label => label != null).Take(3));
            DateTimeOffset published;
            if (DateTimeOffset.TryParse(item.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out published))
                meta.Add(published.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
            meta.Add(L("非默认参数 ", "Non-default settings ") + MochizukiShareCode.NonDefaultCount(decoded).ToString(CultureInfo.CurrentCulture));
            var details = CommunityDetailText(string.Join("  ·  ", meta.ToArray()), new Thickness(0, 3, 0, 0));
            details.ToolTip = details.Text;
            stack.Children.Add(details);
            return new CommunityPresetListItem {
                Preset = item, Content = stack,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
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
