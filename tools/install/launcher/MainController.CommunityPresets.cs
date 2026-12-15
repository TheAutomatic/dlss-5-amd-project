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
        const string CommunityPresetsEndpoint = "https://klang.top:9999";
        static readonly string[] CommunityPriorityTags = { "balanced", "quality", "performance" };
        static readonly string[] CommunityStyleTags = { "natural", "vivid", "warm", "cool", "low-light" };

        sealed class CommunityPresetListItem : ListBoxItem
        {
            internal CommunityPreset Preset;
            internal TextBlock UseCountText;
        }

        void ShowCommunityPresets()
        {
            var client = new CommunityPresetClient(CommunityPresetsEndpoint);
            var usage = new CommunityPresetUsage(_settingsDir);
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
            var sort = new ComboBox { Width = 135, Height = 30 };
            sort.Items.Add(L("最新发布", "Newest"));
            sort.Items.Add(L("最多应用", "Most Applied"));
            sort.SelectedIndex = 0;
            AutomationProperties.SetName(sort, L("预设排序", "Preset sort order"));
            DockPanel.SetDock(sort, Dock.Right);
            toolbar.Children.Add(sort);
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
                bool retrying = false;
                Action updateActions = delegate
                {
                    refresh.IsEnabled = sort.IsEnabled = !busy;
                    currentGameOnly.IsEnabled = !busy && !string.IsNullOrEmpty(gameTag);
                    publish.IsEnabled = !busy && hasPresetSource;
                    preview.IsEnabled = !busy && hasPresetSource && presets.SelectedItem != null;
                };
                Action<string, int> updateCount = delegate(string id, int count)
                {
                    var row = presets.Items.OfType<CommunityPresetListItem>().FirstOrDefault(x => x.Preset.Id == id);
                    if (row == null || count == row.Preset.UseCount) return;
                    row.Preset.UseCount = count;
                    row.UseCountText.Text = CommunityUseLabel(count);
                    if (sort.SelectedIndex == 1)
                        SortCommunityRows(presets);
                };
                Func<string, Task<bool>> load = async delegate(string focusId)
                {
                    if (busy) return false;
                    var selected = presets.SelectedItem as CommunityPresetListItem;
                    if (focusId == null && selected != null) focusId = selected.Preset.Id;
                    busy = true;
                    updateActions();
                    status.Text = L("正在读取社区预设…", "Loading community presets…");
                    try
                    {
                        var items = await client.ListAsync(currentGameOnly.IsChecked == true ? gameTag : null, sort.SelectedIndex == 1, token);
                        if (closed) return false;
                        presets.Items.Clear();
                        foreach (var item in items)
                        {
                            CommunityPresetListItem row;
                            try { row = MakeCommunityPresetRow(item); }
                            catch (FormatException) { continue; }
                            catch (MochizukiShareCode.CodeException) { continue; }
                            presets.Items.Add(row);
                            if (item.Id == focusId) presets.SelectedItem = row;
                        }
                        if (presets.SelectedItem != null) presets.ScrollIntoView(presets.SelectedItem);
                        status.Text = presets.Items.Count == 0 ? L("这里还没有可用的预设。", "There are no available presets here yet.") : "";
                        return true;
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception)
                    {
                        if (!closed) status.Text = L("暂时无法读取社区预设，请稍后刷新。", "Could not load community presets. Try refreshing in a moment.");
                    }
                    finally { if (!closed) { busy = false; updateActions(); } }
                    return false;
                };
                Func<Task> refreshAndSync = async delegate
                {
                    if (!await load(null) || closed || retrying) return;
                    retrying = true;
                    try { await RetryCommunityUsesAsync(client, usage, updateCount, token); }
                    finally { retrying = false; }
                };
                Func<bool> canAccessGame = delegate
                {
                    if (CanUseIniGame(game)) return true;
                    status.Text = L("当前游戏暂时无法修改，请等启动器处理完毕后重试。", "The selected game is unavailable. Retry when the launcher is ready.");
                    return false;
                };

                refresh.Click += async delegate { await refreshAndSync(); };
                sort.SelectionChanged += async delegate { await load(null); };
                currentGameOnly.Click += async delegate { await load(null); };
                presets.SelectionChanged += delegate { updateActions(); };
                preview.Click += async delegate
                {
                    var row = presets.SelectedItem as CommunityPresetListItem;
                    if (busy || row == null || !canAccessGame() || !ShowShareCode(true, row.Preset.Code, dialog)) return;
                    busy = true;
                    updateActions();
                    status.Text = L("已应用，正在同步使用记录…", "Preset applied. Syncing the usage record…");
                    try
                    {
                        usage.Queue(row.Preset.Id);
                        var count = await SyncCommunityUseAsync(client, usage, row.Preset.Id, token);
                        if (closed) return;
                        if (count.HasValue) updateCount(row.Preset.Id, count.Value);
                        status.Text = L("预设已应用。", "Preset applied.");
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception)
                    {
                        if (!closed) status.Text = L("预设已应用，使用记录暂未同步。", "Preset applied. The usage record has not synced yet.");
                    }
                    finally { if (!closed) { busy = false; updateActions(); } }
                };
                publish.Click += async delegate
                {
                    if (busy || !canAccessGame()) return;
                    string gameName = string.IsNullOrWhiteSpace(selectedGame.Name) ? gameTag : selectedGame.Name.Trim();
                    busy = true;
                    updateActions();
                    string previousStatus = status.Text;
                    status.Text = L("正在读取本机硬件…", "Reading this PC's hardware…");
                    CommunityPreset published = null;
                    try
                    {
                        var hardware = await Task.Run(new Func<CommunityPresetHardware>(CommunityPresetHardwareReader.Read), token);
                        if (closed) return;
                        var tags = ChooseCommunityTags(dialog, gameName, hardware);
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
                        published = await client.PublishAsync(gameTag, gameName, code, hardware, tags, _runningLauncherVersion, token);
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception)
                    {
                        if (!closed) status.Text = L("发布失败。请稍后重试。", "Could not publish the preset. Please retry.");
                    }
                    finally { if (!closed) { busy = false; updateActions(); } }
                    if (closed || published == null) return;

                    bool reloaded = await load(published.Id);
                    if (!closed)
                    {
                        bool listed = presets.Items.OfType<CommunityPresetListItem>().Any(x => x.Preset.Id == published.Id);
                        status.Text = !reloaded
                            ? L("参数已公开，列表暂未刷新。", "Your preset is public. The list could not refresh.")
                            : listed ? L("参数已公开。", "Your preset is public.")
                                : L("参数已公开。可按最新发布排序查看。", "Your preset is public. Sort by newest to find it.");
                    }
                };
                dialog.Loaded += async delegate { await refreshAndSync(); };
                dialog.Closed += delegate { closed = true; lifetime.Cancel(); };
                updateActions();
                dialog.ShowDialog();
            }
        }

        static async Task<int?> SyncCommunityUseAsync(CommunityPresetClient client, CommunityPresetUsage usage, string id, CancellationToken token)
        {
            string clientToken, previous;
            if (!usage.TryReadPending(id, out clientToken, out previous)) return null;
            if (clientToken == null) throw new IOException("Could not read the Windows machine identifier.");
            int count;
            try { count = await client.RecordUseAsync(id, clientToken, previous, token); }
            catch (CommunityPresetServiceException ex)
            {
                if (ex.StatusCode != HttpStatusCode.NotFound) throw;
                usage.MarkComplete(id, clientToken);
                return null;
            }
            usage.MarkComplete(id, clientToken);
            return count;
        }

        static async Task RetryCommunityUsesAsync(CommunityPresetClient client, CommunityPresetUsage usage, Action<string, int> updateCount, CancellationToken token)
        {
            try
            {
                foreach (var id in usage.PendingIds())
                {
                    token.ThrowIfCancellationRequested();
                    var count = await SyncCommunityUseAsync(client, usage, id, token);
                    if (count.HasValue && !token.IsCancellationRequested) updateCount(id, count.Value);
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (TimeoutException) { }
            catch (WebException) { }
        }

        static void SortCommunityRows(ListBox list)
        {
            var original = list.Items.OfType<CommunityPresetListItem>().ToArray();
            var sorted = original.OrderByDescending(row => row.Preset.UseCount)
                .ThenByDescending(row => long.Parse(row.Preset.Id, CultureInfo.InvariantCulture)).ToArray();
            if (original.SequenceEqual(sorted)) return;
            var selected = list.SelectedItem;
            list.Items.Clear();
            foreach (var row in sorted) list.Items.Add(row);
            list.SelectedItem = selected;
        }

        string[] ChooseCommunityTags(Window owner, string gameName, CommunityPresetHardware hardware)
        {
            var dialog = DialogTheme.Create(owner, L("分享当前参数", "Share Current Settings"), 570);
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock {
                Text = gameName, FontSize = 15, FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            var notice = CommunityDetailText(
                L("会公开当前画风参数、启动器版本和下列硬件摘要。", "Your visual settings, launcher version, and this hardware summary will be public."),
                new Thickness(0, 6, 0, 5));
            notice.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(notice);
            panel.Children.Add(new TextBlock {
                Text = "RedOtter " + _runningLauncherVersion + "\n" + CommunityHardwareSummary(hardware, true),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 16)
            });

            var priorityRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var priorityLabel = new TextBlock { Text = L("调校取向", "Tuning focus"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            priorityRow.Children.Add(priorityLabel);
            var priority = new ComboBox { Width = 155, Height = 30, HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(priority, priorityLabel.Text);
            priority.Items.Add(L("不标注", "None"));
            foreach (var tag in CommunityPriorityTags) priority.Items.Add(CommunityTagLabel(tag));
            priority.SelectedIndex = 0;
            priorityRow.Children.Add(priority);
            panel.Children.Add(priorityRow);

            var style = new WrapPanel();
            foreach (var tag in CommunityStyleTags)
                style.Children.Add(new CheckBox { Content = CommunityTagLabel(tag), Tag = tag, Margin = new Thickness(0, 0, 14, 6) });
            panel.Children.Add(style);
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
                var tags = new List<string>(3);
                if (priority.SelectedIndex > 0) tags.Add(CommunityPriorityTags[priority.SelectedIndex - 1]);
                tags.AddRange(style.Children.OfType<CheckBox>().Where(box => box.IsChecked == true).Select(box => (string)box.Tag));
                return tags.ToArray();
            };
            Action updateTags = delegate
            {
                int count = selectedTags().Length;
                submit.IsEnabled = count <= 3;
                tagLimit.Text = L("最多 3 个标签 · 已选 ", "Up to 3 tags · Selected ") + count.ToString(CultureInfo.CurrentCulture);
            };
            priority.SelectionChanged += delegate { updateTags(); };
            foreach (CheckBox check in style.Children) check.Click += delegate { updateTags(); };
            submit.Click += delegate { if (submit.IsEnabled) dialog.DialogResult = true; };
            updateTags();
            return dialog.ShowDialog() == true ? selectedTags() : null;
        }

        CommunityPresetListItem MakeCommunityPresetRow(CommunityPreset item)
        {
            var decoded = MochizukiShareCode.Decode(item.Code);
            long id;
            if (!long.TryParse(item.Id, NumberStyles.None, CultureInfo.InvariantCulture, out id) || id <= 0 ||
                item.Id != id.ToString(CultureInfo.InvariantCulture) ||
                !string.Equals(item.Game, decoded.GameTag, StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(decoded.Note))
                throw new FormatException("Invalid community preset metadata.");

            var stack = new StackPanel { Margin = new Thickness(8, 5, 8, 5) };
            var header = new DockPanel();
            var count = CommunityDetailText(CommunityUseLabel(item.UseCount), new Thickness(12, 0, 0, 0));
            count.ToolTip = L("同一台 Windows 机器成功应用这条预设只计一次。", "A Windows PC counts once when it successfully applies this preset.");
            DockPanel.SetDock(count, Dock.Right);
            header.Children.Add(count);
            header.Children.Add(new TextBlock {
                Text = item.GameName, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis
            });
            stack.Children.Add(header);

            string hardware = CommunityHardwareSummary(item.Hardware, false);
            var summary = CommunityDetailText(hardware, new Thickness(0, 4, 0, 0));
            summary.ToolTip = hardware;
            stack.Children.Add(summary);

            var meta = new List<string>();
            if (!string.IsNullOrWhiteSpace(item.LauncherVersion)) meta.Add("RedOtter " + item.LauncherVersion);
            meta.AddRange((item.Tags ?? new string[0]).Select(CommunityTagLabel).Where(label => label != null));
            DateTimeOffset published;
            if (DateTimeOffset.TryParse(item.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out published))
                meta.Add(published.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
            meta.Add(L("非默认参数 ", "Non-default settings ") + MochizukiShareCode.NonDefaultCount(decoded).ToString(CultureInfo.CurrentCulture));
            var details = CommunityDetailText(string.Join("  ·  ", meta.ToArray()), new Thickness(0, 3, 0, 0));
            details.ToolTip = details.Text;
            stack.Children.Add(details);
            return new CommunityPresetListItem {
                Preset = item, UseCountText = count, Content = stack,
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
            if (!string.IsNullOrWhiteSpace(info.Cpu)) parts.Add("CPU  " + info.Cpu);
            if (!string.IsNullOrWhiteSpace(info.Gpu)) parts.Add("GPU  " + info.Gpu);
            if (info.MemoryGb > 0) parts.Add(L("内存  ", "RAM  ") + info.MemoryGb.ToString(CultureInfo.CurrentCulture) + " GiB");
            return parts.Count > 0 ? string.Join(multiline ? "\n" : "  ·  ", parts.ToArray())
                : L("硬件摘要暂不可用", "Hardware summary unavailable");
        }

        string CommunityUseLabel(int count)
        {
            string number = count.ToString(CultureInfo.CurrentCulture);
            return L(number + " 次应用", "Applied " + number + (count == 1 ? " time" : " times"));
        }

        string CommunityTagLabel(string tag)
        {
            switch (tag)
            {
                case "balanced": return L("均衡", "Balanced");
                case "quality": return L("画质优先", "Quality");
                case "performance": return L("性能优先", "Performance");
                case "natural": return L("自然", "Natural");
                case "vivid": return L("鲜艳", "Vivid");
                case "warm": return L("暖色", "Warm");
                case "cool": return L("冷色", "Cool");
                case "low-light": return L("暗光", "Low Light");
                default: return null;
            }
        }
    }
}
