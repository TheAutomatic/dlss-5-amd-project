using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace OptScalerNR.Launcher
{
    public sealed partial class MainController
    {
        LauncherUpdateManager _updates;
        UpdateStatusSnapshot _lastUpdateSnapshot;
        bool _autoCheckUpdates = true;
        bool? _includePrereleaseSetting;
        string _githubMirror = "";
        bool _updatesChecking;
        string _updatesBusyTarget = "";
        bool _updatesMirrorOpen;
        bool _updatingUpdateToggles;
        string _updatesMirrorHintKind = "default";

        Button _updateAvailablePill;
        Button _updatesCheckButton, _updatesRecheckButton, _updatesDownloadButton, _updatesAllButton;
        Button _updatesOptiPatcherButton, _updatesOptiPatcherReset;
        Button _updatesPresetsButton, _updatesPresetsReset;
        Button _updatesOverridesButton, _updatesOverridesReset;
        Button _updatesMirrorToggle, _updatesMirrorSave, _updatesMirrorClear;
        CheckBox _autoCheckUpdatesToggle, _includePrereleaseToggle;
        Border _updatesStatusBadge;
        TextBlock _updatesStatusText, _updatesCurrentVer, _updatesMetaText;
        TextBlock _updatesOptiPatcherMeta, _updatesPresetsMeta, _updatesOverridesMeta;
        TextBlock _updatesMirrorBadge, _updatesMirrorHint;
        TextBox _updatesMirrorBox;
        FrameworkElement _updatesMirrorPanel;
        System.Windows.Shapes.Path _updatesMirrorChevron;
        ScrollViewer _settingsScrollViewer;

        static readonly Regex PrereleasePrefixRegex = new Regex(@"^(?:预览版[：:]\s*|Pre-release:\s*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        bool EffectiveIncludePrerelease
        {
            get
            {
                if (_includePrereleaseSetting.HasValue) return _includePrereleaseSetting.Value;
                return LauncherUpdateManager.IsPrerelease(GetLauncherProductVersion());
            }
        }

        string GetLauncherProductVersion()
        {
            if (!string.IsNullOrEmpty(_productVersion)) return _productVersion.Trim().TrimStart('v', 'V');
            try
            {
                var attrs = System.Reflection.Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false);
                if (attrs != null && attrs.Length > 0)
                {
                    var iv = ((System.Reflection.AssemblyInformationalVersionAttribute)attrs[0]).InformationalVersion;
                    if (!string.IsNullOrEmpty(iv)) return iv.Trim().TrimStart('v', 'V');
                }
            }
            catch { }
            return "2.1.1";
        }

        void InitUpdates()
        {
            _updates = new LauncherUpdateManager(_settingsDir, GetLauncherProductVersion());

            _updateAvailablePill = _window.FindName("UpdateAvailablePill") as Button;
            _updatesCheckButton = _window.FindName("UpdatesCheckButton") as Button;
            _updatesRecheckButton = _window.FindName("UpdatesRecheckButton") as Button;
            _updatesDownloadButton = _window.FindName("UpdatesDownloadButton") as Button;
            _updatesAllButton = _window.FindName("UpdatesAllButton") as Button;
            _updatesOptiPatcherButton = _window.FindName("UpdatesOptiPatcherButton") as Button;
            _updatesOptiPatcherReset = _window.FindName("UpdatesOptiPatcherReset") as Button;
            _updatesPresetsButton = _window.FindName("UpdatesPresetsButton") as Button;
            _updatesPresetsReset = _window.FindName("UpdatesPresetsReset") as Button;
            _updatesOverridesButton = _window.FindName("UpdatesOverridesButton") as Button;
            _updatesOverridesReset = _window.FindName("UpdatesOverridesReset") as Button;
            _updatesMirrorToggle = _window.FindName("UpdatesMirrorToggle") as Button;
            _updatesMirrorSave = _window.FindName("UpdatesMirrorSave") as Button;
            _updatesMirrorClear = _window.FindName("UpdatesMirrorClear") as Button;
            _autoCheckUpdatesToggle = _window.FindName("AutoCheckUpdatesToggle") as CheckBox;
            _includePrereleaseToggle = _window.FindName("IncludePrereleaseToggle") as CheckBox;
            _updatesStatusBadge = _window.FindName("UpdatesStatusBadge") as Border;
            _updatesStatusText = _window.FindName("UpdatesStatusText") as TextBlock;
            _updatesCurrentVer = _window.FindName("UpdatesCurrentVer") as TextBlock;
            _updatesMetaText = _window.FindName("UpdatesMetaText") as TextBlock;
            _updatesOptiPatcherMeta = _window.FindName("UpdatesOptiPatcherMeta") as TextBlock;
            _updatesPresetsMeta = _window.FindName("UpdatesPresetsMeta") as TextBlock;
            _updatesOverridesMeta = _window.FindName("UpdatesOverridesMeta") as TextBlock;
            _updatesMirrorBadge = _window.FindName("UpdatesMirrorBadge") as TextBlock;
            _updatesMirrorHint = _window.FindName("UpdatesMirrorHint") as TextBlock;
            _updatesMirrorBox = _window.FindName("UpdatesMirrorBox") as TextBox;
            _updatesMirrorPanel = _window.FindName("UpdatesMirrorPanel") as FrameworkElement;
            _updatesMirrorChevron = _window.FindName("UpdatesMirrorChevron") as System.Windows.Shapes.Path;
            _settingsScrollViewer = _window.FindName("SettingsScrollViewer") as ScrollViewer;

            if (_updateAvailablePill != null) _updateAvailablePill.Click += delegate { OpenUpdatesInSettings(); };
            if (_updatesCheckButton != null) _updatesCheckButton.Click += delegate { RunUpdateCheckAsync(true, false); };
            if (_updatesRecheckButton != null) _updatesRecheckButton.Click += delegate { RunUpdateCheckAsync(true, false); };
            if (_updatesDownloadButton != null) _updatesDownloadButton.Click += delegate { OpenLatestReleasePage(); };
            if (_updatesAllButton != null) _updatesAllButton.Click += delegate { RunApplyUpdateAsync("all"); };
            if (_updatesOptiPatcherButton != null) _updatesOptiPatcherButton.Click += delegate { RunApplyUpdateAsync("optipatcher"); };
            if (_updatesOptiPatcherReset != null) _updatesOptiPatcherReset.Click += delegate { RunResetUpdateTarget("optipatcher"); };
            if (_updatesPresetsButton != null) _updatesPresetsButton.Click += delegate { RunApplyUpdateAsync("presetsOverlay"); };
            if (_updatesPresetsReset != null) _updatesPresetsReset.Click += delegate { RunResetUpdateTarget("presetsOverlay"); };
            if (_updatesOverridesButton != null) _updatesOverridesButton.Click += delegate { RunApplyUpdateAsync("launcherOverrides"); };
            if (_updatesOverridesReset != null) _updatesOverridesReset.Click += delegate { RunResetUpdateTarget("launcherOverrides"); };
            if (_updatesMirrorToggle != null) _updatesMirrorToggle.Click += delegate { ToggleUpdatesMirrorPanel(); };
            if (_updatesMirrorSave != null) _updatesMirrorSave.Click += delegate { SaveUpdatesMirror(); };
            if (_updatesMirrorClear != null) _updatesMirrorClear.Click += delegate { ClearUpdatesMirror(); };

            if (_autoCheckUpdatesToggle != null)
            {
                _autoCheckUpdatesToggle.Checked += delegate { OnUpdatesToggleChanged(); };
                _autoCheckUpdatesToggle.Unchecked += delegate { OnUpdatesToggleChanged(); };
            }
            if (_includePrereleaseToggle != null)
            {
                _includePrereleaseToggle.Checked += delegate { OnIncludePrereleaseChanged(); };
                _includePrereleaseToggle.Unchecked += delegate { OnIncludePrereleaseChanged(); };
            }

            _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
        }

        void SyncUpdatesControlsFromSettings()
        {
            _updatingUpdateToggles = true;
            try
            {
                if (_autoCheckUpdatesToggle != null) _autoCheckUpdatesToggle.IsChecked = _autoCheckUpdates;
                if (_includePrereleaseToggle != null) _includePrereleaseToggle.IsChecked = EffectiveIncludePrerelease;
                if (_updatesMirrorBox != null) _updatesMirrorBox.Text = _githubMirror ?? "";
            }
            finally { _updatingUpdateToggles = false; }
            if (_updates != null)
                _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            RefreshUpdatesUi();
        }

        void OnUpdatesToggleChanged()
        {
            if (_updatingUpdateToggles || _loadingSettings) return;
            _autoCheckUpdates = _autoCheckUpdatesToggle != null && _autoCheckUpdatesToggle.IsChecked == true;
            SaveSettings();
        }

        void OnIncludePrereleaseChanged()
        {
            if (_updatingUpdateToggles || _loadingSettings) return;
            _includePrereleaseSetting = _includePrereleaseToggle != null && _includePrereleaseToggle.IsChecked == true;
            SaveSettings();
            if (_updates != null)
                _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            RefreshUpdatesUi();
        }

        void ToggleUpdatesMirrorPanel()
        {
            _updatesMirrorOpen = !_updatesMirrorOpen;
            if (_updatesMirrorPanel != null)
                _updatesMirrorPanel.Visibility = _updatesMirrorOpen ? Visibility.Visible : Visibility.Collapsed;
            if (_updatesMirrorChevron != null)
                _updatesMirrorChevron.RenderTransform = _updatesMirrorOpen ? new RotateTransform(90) : null;
            if (_updatesMirrorOpen && _updatesMirrorBox != null)
                _updatesMirrorBox.Text = _githubMirror ?? "";
            RefreshUpdatesMirrorControls();
        }

        void SaveUpdatesMirror()
        {
            var raw = _updatesMirrorBox != null ? (_updatesMirrorBox.Text ?? "").Trim() : "";
            try
            {
                var clean = LauncherUpdateManager.SanitizeMirror(raw);
                _githubMirror = clean;
                if (_updatesMirrorBox != null) _updatesMirrorBox.Text = clean;
                SaveSettings();
                _updatesMirrorHintKind = string.IsNullOrEmpty(clean) ? "direct" : "saved";
                RefreshUpdatesMirrorControls();
            }
            catch
            {
                _updatesMirrorHintKind = "invalid";
                RefreshUpdatesMirrorControls();
            }
        }

        void ClearUpdatesMirror()
        {
            _githubMirror = "";
            if (_updatesMirrorBox != null) _updatesMirrorBox.Text = "";
            SaveSettings();
            _updatesMirrorHintKind = "cleared";
            RefreshUpdatesMirrorControls();
        }

        void OpenUpdatesInSettings()
        {
            if (_settingsPage != null && _settingsPage.Visibility != Visibility.Visible)
                SwitchTab(true);
            if (_settingsScrollViewer != null)
            {
                _window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        var card = _window.FindName("UpdatesSectionHeading") as FrameworkElement;
                        if (card != null && _settingsScrollViewer != null)
                        {
                            var pt = card.TransformToAncestor(_settingsScrollViewer).Transform(new Point(0, 0));
                            _settingsScrollViewer.ScrollToVerticalOffset(Math.Max(0, _settingsScrollViewer.VerticalOffset + pt.Y - 12));
                        }
                    }
                    catch { }
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        void OpenLatestReleasePage()
        {
            var url = _lastUpdateSnapshot != null && !string.IsNullOrEmpty(_lastUpdateSnapshot.LauncherLatestTag)
                ? LauncherUpdateManager.CanonicalReleaseUrl(_lastUpdateSnapshot.LauncherLatestTag)
                : LauncherUpdateManager.ReleasesPageUrl;
            OpenUrl(url);
        }

        void ScheduleStartupUpdateCheck()
        {
            if (!_autoCheckUpdates || _updates == null || LauncherUpdateManager.IsNetworkDisabled()) return;
            RunUpdateCheckAsync(false, true);
        }

        async void RunUpdateCheckAsync(bool force, bool silent)
        {
            if (_updates == null || _updatesChecking) return;
            _updatesChecking = true;
            RefreshUpdatesUi();
            try
            {
                var snap = await _updates.CheckAsync(force, EffectiveIncludePrerelease, _githubMirror, _packageRoot, _recommendations);
                if (_window.Dispatcher.HasShutdownStarted) return;
                _lastUpdateSnapshot = snap;
                if (!silent)
                {
                    if (snap.State == "offline" || snap.State == "error")
                        SetStatus("检查更新失败（网络不可达），可稍后重试或配置加速前缀。", "Update check failed (offline). Retry later or configure a mirror.");
                    else if (snap.LauncherUpdateAvailable && !string.IsNullOrEmpty(snap.LauncherLatestVersion))
                        SetStatus("发现新版本 v" + snap.LauncherLatestVersion + "，可在设置中前往下载。", "New version v" + snap.LauncherLatestVersion + " available in Settings.");
                    else
                        SetStatus("启动器已是最新版本。", "Launcher is up to date.");
                }
            }
            catch
            {
                if (!silent && !_window.Dispatcher.HasShutdownStarted)
                    SetStatus("检查更新失败。", "Update check failed.");
            }
            finally
            {
                _updatesChecking = false;
                if (!_window.Dispatcher.HasShutdownStarted) RefreshUpdatesUi();
            }
        }

        async void RunApplyUpdateAsync(string target)
        {
            if (_updates == null || _updatesChecking || !string.IsNullOrEmpty(_updatesBusyTarget) || _writeBusy) return;
            _updatesBusyTarget = target;
            RefreshUpdatesUi();
            try
            {
                // Ensure we have a fresh manifest before applying.
                await _updates.CheckAsync(false, EffectiveIncludePrerelease, _githubMirror, _packageRoot, _recommendations);
                if (_window.Dispatcher.HasShutdownStarted) return;

                if (target == "all")
                {
                    var targets = new[] { "optipatcher", "presetsOverlay", "launcherOverrides" };
                    var applied = 0;
                    string lastErr = "";
                    for (var i = 0; i < targets.Length; i++)
                    {
                        try
                        {
                            await _updates.ApplyTargetAsync(targets[i], _githubMirror, _packageRoot, _recommendations);
                            applied++;
                        }
                        catch (Exception ex) { lastErr = ex.Message; }
                    }
                    OnHotUpdateStateChanged();
                    if (applied > 0)
                        SetStatus("在线资料更新完成（已更新 " + applied.ToString(CultureInfo.InvariantCulture) + " 项）。", "Online data updated (" + applied.ToString(CultureInfo.InvariantCulture) + " items).");
                    else
                        SetStatus("更新失败：" + lastErr, "Update failed: " + lastErr);
                }
                else
                {
                    await _updates.ApplyTargetAsync(target, _githubMirror, _packageRoot, _recommendations);
                    if (_window.Dispatcher.HasShutdownStarted) return;
                    OnHotUpdateStateChanged();
                    SetStatus("在线资料已更新并验证 SHA-256。", "Online data updated and verified with SHA-256.");
                }
            }
            catch (Exception ex)
            {
                if (!_window.Dispatcher.HasShutdownStarted)
                    SetStatus("更新失败：" + ex.Message, "Update failed: " + ex.Message);
            }
            finally
            {
                _updatesBusyTarget = "";
                if (!_window.Dispatcher.HasShutdownStarted)
                {
                    _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
                    RefreshUpdatesUi();
                }
            }
        }

        void RunResetUpdateTarget(string target)
        {
            if (_updates == null || _updatesChecking || !string.IsNullOrEmpty(_updatesBusyTarget) || _writeBusy) return;
            _updates.ResetTarget(target, _recommendations);
            OnHotUpdateStateChanged();
            _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            RefreshUpdatesUi();
            SetStatus("已还原为随包自带版本。", "Restored bundled version.");
        }

        void OnHotUpdateStateChanged()
        {
            InvalidateOptiPatcherCache();
            if (!_writeBusy && _targetMutex == null && _window.OwnedWindows.Count == 0)
            {
                UpdateProxyRecommendation();
                UpdatePresetLibraryButtonLabel(!IniBusy());
            }
        }

        async Task TryRefreshOverridesAlongsideWikiAsync()
        {
            if (_updates == null || _recommendations == null || LauncherUpdateManager.IsNetworkDisabled()) return;
            try
            {
                await _updates.CheckAsync(false, EffectiveIncludePrerelease, _githubMirror, _packageRoot, _recommendations);
                var snap = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
                if (snap.OverridesUpdateAvailable)
                    await _updates.ApplyTargetAsync("launcherOverrides", _githubMirror, _packageRoot, _recommendations);
                _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            }
            catch { /* Best-effort alongside Wiki refresh. */ }
        }

        static string FormatRelativeChecked(long unixSec, bool zh)
        {
            if (unixSec <= 0) return zh ? "尚未检查更新" : "Not checked yet";
            var now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            var diff = Math.Max(0, now - unixSec);
            if (diff < 60) return zh ? "上次检查：刚刚" : "Last checked: just now";
            if (diff < 3600)
            {
                var mins = (diff / 60).ToString(CultureInfo.InvariantCulture);
                return zh ? "上次检查：" + mins + " 分钟前" : "Last checked: " + mins + "m ago";
            }
            if (diff < 86400)
            {
                var hrs = (diff / 3600).ToString(CultureInfo.InvariantCulture);
                return zh ? "上次检查：" + hrs + " 小时前" : "Last checked: " + hrs + "h ago";
            }
            var days = (diff / 86400).ToString(CultureInfo.InvariantCulture);
            return zh ? "上次检查：" + days + " 天前" : "Last checked: " + days + "d ago";
        }

        void RefreshUpdatesMirrorControls()
        {
            var hasMirror = !string.IsNullOrWhiteSpace(_githubMirror);
            if (_updatesMirrorBadge != null)
            {
                _updatesMirrorBadge.Text = hasMirror ? L("已配置加速", "Custom mirror") : L("直连 GitHub", "Direct");
                _updatesMirrorBadge.Foreground = LauncherTheme.Brush(hasMirror ? "ThemeAccentText" : "ThemeFaint");
                _updatesMirrorBadge.FontWeight = hasMirror ? FontWeights.SemiBold : FontWeights.Normal;
            }
            if (_updatesMirrorClear != null)
                _updatesMirrorClear.Visibility = hasMirror ? Visibility.Visible : Visibility.Collapsed;
            if (_updatesMirrorHint != null)
            {
                switch (_updatesMirrorHintKind)
                {
                    case "saved":
                        _updatesMirrorHint.Text = L("已保存加速前缀，下载时仍强制执行 SHA-256 校验。", "Mirror saved. SHA-256 verification is always enforced.");
                        break;
                    case "direct":
                        _updatesMirrorHint.Text = L("已恢复直连 GitHub，仍强制执行 SHA-256 校验。", "Switched back to direct GitHub. SHA-256 verification is always enforced.");
                        break;
                    case "cleared":
                        _updatesMirrorHint.Text = L("已清空加速前缀，恢复直连 GitHub。", "Mirror cleared; using direct GitHub.");
                        break;
                    case "invalid":
                        _updatesMirrorHint.Text = L("加速前缀仅支持公网 https:// 域名（不支持内网地址或 HTTP）。", "Mirror must be a public https:// host (no HTTP or private addresses).");
                        break;
                    default:
                        _updatesMirrorHint.Text = L("示例：https://gh-proxy.com/（留空直连）。仅加速下载，仍强制执行 SHA-256 校验。", "Example: https://gh-proxy.com/ (leave blank for direct). SHA-256 verification is always enforced.");
                        break;
                }
            }
        }

        void ApplySoftAccentButtonStyle(Button btn, bool highlight)
        {
            if (btn == null) return;
            if (highlight)
            {
                btn.Background = LauncherTheme.Brush("ThemeAccentSoft");
                btn.BorderBrush = LauncherTheme.Brush("ThemeAccentBorder");
                btn.Foreground = LauncherTheme.Brush("ThemeAccentText");
                btn.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                btn.ClearValue(Button.BackgroundProperty);
                btn.ClearValue(Button.BorderBrushProperty);
                btn.ClearValue(Button.ForegroundProperty);
                btn.FontWeight = FontWeights.Normal;
            }
        }

        void RefreshUpdatesUi()
        {
            if (_updates == null) return;
            var zh = _language == "zh";
            var snap = _lastUpdateSnapshot ?? _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            var disabled = _updatesChecking || !string.IsNullOrEmpty(_updatesBusyTarget) || _writeBusy;

            SetLabel("UpdatesSectionHeading", "更新与在线资料", "Updates & Online Data");
            SetLabel("UpdatesLauncherLabel", "启动器", "Launcher");
            SetLabel("UpdatesHotHeading", "在线热更新资料", "Online data & components");
            SetLabel("UpdatesPresetsTitle", "内置预设库 (Al菲比)", "Preset Library (Al菲比)");
            SetLabel("UpdatesOverridesTitle", "代理与游戏推荐规则", "Proxy Recommendations");
            SetLabel("UpdatesMirrorLabel", "GitHub 加速前缀（可选）", "GitHub mirror (optional)");

            if (_autoCheckUpdatesToggle != null) _autoCheckUpdatesToggle.Content = L("启动时检查更新", "Check for updates on startup");
            if (_includePrereleaseToggle != null) _includePrereleaseToggle.Content = L("接收预览版更新 (Pre-release)", "Include pre-release builds");
            if (_updatesAllButton != null)
            {
                _updatesAllButton.Content = _updatesBusyTarget == "all" ? L("更新中…", "Updating…") : L("全部更新", "Update all");
                _updatesAllButton.IsEnabled = !disabled;
            }
            if (_updatesMirrorSave != null) _updatesMirrorSave.Content = L("保存", "Save");
            if (_updatesMirrorClear != null) _updatesMirrorClear.Content = L("清空", "Clear");

            if (_updatesCurrentVer != null)
                _updatesCurrentVer.Text = "v" + (string.IsNullOrEmpty(snap.CurrentVersion) ? "—" : snap.CurrentVersion);

            // Topbar pill
            if (_updateAvailablePill != null)
            {
                if (snap.LauncherUpdateAvailable && !string.IsNullOrEmpty(snap.LauncherLatestVersion))
                {
                    _updateAvailablePill.Content = "↑ v" + snap.LauncherLatestVersion;
                    _updateAvailablePill.ToolTip = L("发现新版本 v" + snap.LauncherLatestVersion + " · 点击查看更新", "Update available: v" + snap.LauncherLatestVersion + " · Click to view");
                    _updateAvailablePill.Visibility = Visibility.Visible;
                }
                else
                {
                    _updateAvailablePill.Visibility = Visibility.Collapsed;
                }
            }

            // Zone 1 status pill & buttons
            if (_updatesStatusBadge != null && _updatesStatusText != null)
            {
                if (_updatesChecking)
                {
                    _updatesStatusBadge.Background = LauncherTheme.Brush("ThemeSubtle");
                    _updatesStatusBadge.BorderBrush = Brushes.Transparent;
                    _updatesStatusText.Foreground = LauncherTheme.Brush("ThemeMuted");
                    _updatesStatusText.Text = L("检查中…", "Checking…");
                }
                else if (snap.LauncherUpdateAvailable && !string.IsNullOrEmpty(snap.LauncherLatestVersion))
                {
                    _updatesStatusBadge.Background = LauncherTheme.Brush("ThemeAccentSoft");
                    _updatesStatusBadge.BorderBrush = LauncherTheme.Brush("ThemeAccentBorder");
                    _updatesStatusText.Foreground = LauncherTheme.Brush("ThemeAccentText");
                    _updatesStatusText.Text = snap.LauncherIsPrerelease
                        ? L("预览版 v" + snap.LauncherLatestVersion, "Pre-release v" + snap.LauncherLatestVersion)
                        : L("新版本 v" + snap.LauncherLatestVersion, "v" + snap.LauncherLatestVersion + " available");
                }
                else if (snap.State == "offline" || snap.State == "error")
                {
                    _updatesStatusBadge.Background = LauncherTheme.Brush("ThemeWarningBg");
                    _updatesStatusBadge.BorderBrush = Brushes.Transparent;
                    _updatesStatusText.Foreground = LauncherTheme.Brush("ThemeWarning");
                    _updatesStatusText.Text = snap.State == "offline" ? L("网络不可达", "Offline") : L("检查失败", "Check failed");
                }
                else if (snap.CheckedAt <= 0)
                {
                    _updatesStatusBadge.Background = LauncherTheme.Brush("ThemeSubtle");
                    _updatesStatusBadge.BorderBrush = Brushes.Transparent;
                    _updatesStatusText.Foreground = LauncherTheme.Brush("ThemeMuted");
                    _updatesStatusText.Text = L("尚未检查", "Not checked");
                }
                else
                {
                    _updatesStatusBadge.Background = LauncherTheme.Brush("ThemeSuccessBg");
                    _updatesStatusBadge.BorderBrush = Brushes.Transparent;
                    _updatesStatusText.Foreground = LauncherTheme.Brush("ThemeSuccess");
                    _updatesStatusText.Text = L("已是最新", "Up to date");
                }
            }

            if (_updatesMetaText != null)
            {
                var rawSummary = zh
                    ? (!string.IsNullOrEmpty(snap.LauncherSummaryZh) ? snap.LauncherSummaryZh : snap.LauncherSummaryEn)
                    : (!string.IsNullOrEmpty(snap.LauncherSummaryEn) ? snap.LauncherSummaryEn : snap.LauncherSummaryZh);
                var cleanSummary = string.IsNullOrEmpty(rawSummary) ? "" : PrereleasePrefixRegex.Replace(rawSummary, "");
                var meta = (snap.LauncherUpdateAvailable && !string.IsNullOrEmpty(cleanSummary))
                    ? cleanSummary
                    : FormatRelativeChecked(snap.CheckedAt, zh);
                _updatesMetaText.Text = meta;
                _updatesMetaText.ToolTip = (snap.LauncherUpdateAvailable && !string.IsNullOrEmpty(rawSummary)) ? ("v" + snap.LauncherLatestVersion + ": " + rawSummary) : meta;
            }

            var showDownload = snap.LauncherUpdateAvailable && !string.IsNullOrEmpty(snap.LauncherLatestVersion);
            if (_updatesDownloadButton != null)
            {
                _updatesDownloadButton.Content = L("前往下载", "Download");
                _updatesDownloadButton.Visibility = showDownload ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_updatesRecheckButton != null)
            {
                _updatesRecheckButton.ToolTip = L("重新检查更新", "Re-check updates");
                _updatesRecheckButton.Visibility = showDownload ? Visibility.Visible : Visibility.Collapsed;
                _updatesRecheckButton.IsEnabled = !disabled;
            }
            if (_updatesCheckButton != null)
            {
                _updatesCheckButton.Content = _updatesChecking ? L("检查中…", "Checking…") : L("立即检查", "Check now");
                _updatesCheckButton.Visibility = showDownload ? Visibility.Collapsed : Visibility.Visible;
                _updatesCheckButton.IsEnabled = !disabled;
            }

            // Zone 3: OptiPatcher.asi
            if (_updatesOptiPatcherMeta != null)
            {
                if (snap.OptiPatcherUpdateAvailable)
                    _updatesOptiPatcherMeta.Text = L("可更新至 " + (string.IsNullOrEmpty(snap.OptiPatcherRemoteVersion) ? snap.OptiPatcherRemoteUpdated : snap.OptiPatcherRemoteVersion),
                        "Update available (" + (string.IsNullOrEmpty(snap.OptiPatcherRemoteVersion) ? snap.OptiPatcherRemoteUpdated : snap.OptiPatcherRemoteVersion) + ")");
                else if (snap.OptiPatcherHasOverride)
                    _updatesOptiPatcherMeta.Text = L("已热更新 (" + (string.IsNullOrEmpty(snap.OptiPatcherOverrideUpdated) ? "cached" : snap.OptiPatcherOverrideUpdated) + " · " + snap.OptiPatcherLocalSha + ")",
                        "Updated (" + (string.IsNullOrEmpty(snap.OptiPatcherOverrideUpdated) ? "cached" : snap.OptiPatcherOverrideUpdated) + " · " + snap.OptiPatcherLocalSha + ")");
                else
                    _updatesOptiPatcherMeta.Text = L("随包版本" + (string.IsNullOrEmpty(snap.OptiPatcherLocalSha) ? "" : " (" + snap.OptiPatcherLocalSha + ")"),
                        "Bundled" + (string.IsNullOrEmpty(snap.OptiPatcherLocalSha) ? "" : " (" + snap.OptiPatcherLocalSha + ")"));
            }
            if (_updatesOptiPatcherButton != null)
            {
                var busyOp = _updatesBusyTarget == "optipatcher" || _updatesBusyTarget == "all";
                _updatesOptiPatcherButton.Content = busyOp ? L("更新中…", "Updating…") : L("更新", "Update");
                _updatesOptiPatcherButton.IsEnabled = !disabled;
                ApplySoftAccentButtonStyle(_updatesOptiPatcherButton, snap.OptiPatcherUpdateAvailable);
            }
            if (_updatesOptiPatcherReset != null)
            {
                _updatesOptiPatcherReset.Content = L("还原", "Reset");
                _updatesOptiPatcherReset.Visibility = snap.OptiPatcherHasOverride ? Visibility.Visible : Visibility.Collapsed;
                _updatesOptiPatcherReset.IsEnabled = !disabled;
            }

            // Zone 3: Built-in Presets Library
            if (_updatesPresetsMeta != null)
            {
                if (snap.PresetsUpdateAvailable)
                    _updatesPresetsMeta.Text = L("有新预设扩展（版本 " + snap.PresetsRemoteRevision.ToString(CultureInfo.InvariantCulture) + "）",
                        "Update available (rev " + snap.PresetsRemoteRevision.ToString(CultureInfo.InvariantCulture) + ")");
                else if (snap.PresetsHasOverride)
                    _updatesPresetsMeta.Text = L("已热更新 · " + snap.PresetsTotalCount.ToString(CultureInfo.InvariantCulture) + " 个预设（版本 " + snap.PresetsActiveRevision.ToString(CultureInfo.InvariantCulture) + "）",
                        "Updated · " + snap.PresetsTotalCount.ToString(CultureInfo.InvariantCulture) + " presets (rev " + snap.PresetsActiveRevision.ToString(CultureInfo.InvariantCulture) + ")");
                else
                    _updatesPresetsMeta.Text = L(snap.PresetsTotalCount.ToString(CultureInfo.InvariantCulture) + " 个内置预设（版本 " + snap.PresetsActiveRevision.ToString(CultureInfo.InvariantCulture) + "）",
                        snap.PresetsTotalCount.ToString(CultureInfo.InvariantCulture) + " presets (rev " + snap.PresetsActiveRevision.ToString(CultureInfo.InvariantCulture) + ")");
            }
            if (_updatesPresetsButton != null)
            {
                var busyPr = _updatesBusyTarget == "presetsOverlay" || _updatesBusyTarget == "all";
                _updatesPresetsButton.Content = busyPr ? L("更新中…", "Updating…") : L("更新", "Update");
                _updatesPresetsButton.IsEnabled = !disabled;
                ApplySoftAccentButtonStyle(_updatesPresetsButton, snap.PresetsUpdateAvailable);
            }
            if (_updatesPresetsReset != null)
            {
                _updatesPresetsReset.Content = L("还原", "Reset");
                _updatesPresetsReset.Visibility = snap.PresetsHasOverride ? Visibility.Visible : Visibility.Collapsed;
                _updatesPresetsReset.IsEnabled = !disabled;
            }

            // Zone 3: Proxy Recommendations Overrides
            if (_updatesOverridesMeta != null)
            {
                if (snap.OverridesUpdateAvailable)
                    _updatesOverridesMeta.Text = L("有新推荐规则（版本 " + snap.OverridesRemoteRevision.ToString(CultureInfo.InvariantCulture) + "）",
                        "Update available (rev " + snap.OverridesRemoteRevision.ToString(CultureInfo.InvariantCulture) + ")");
                else if (snap.OverridesHasOverride)
                    _updatesOverridesMeta.Text = L("已热更新 · " + snap.OverridesCount.ToString(CultureInfo.InvariantCulture) + " 条优先规则（版本 " + snap.OverridesActiveRevision.ToString(CultureInfo.InvariantCulture) + "）",
                        "Updated · " + snap.OverridesCount.ToString(CultureInfo.InvariantCulture) + " overrides (rev " + snap.OverridesActiveRevision.ToString(CultureInfo.InvariantCulture) + ")");
                else
                    _updatesOverridesMeta.Text = L("随包 " + snap.OverridesCount.ToString(CultureInfo.InvariantCulture) + " 条优先规则（版本 " + snap.OverridesActiveRevision.ToString(CultureInfo.InvariantCulture) + "）",
                        "Bundled · " + snap.OverridesCount.ToString(CultureInfo.InvariantCulture) + " overrides (rev " + snap.OverridesActiveRevision.ToString(CultureInfo.InvariantCulture) + ")");
            }
            if (_updatesOverridesButton != null)
            {
                var busyOv = _updatesBusyTarget == "launcherOverrides" || _updatesBusyTarget == "all";
                _updatesOverridesButton.Content = busyOv ? L("更新中…", "Updating…") : L("更新", "Update");
                _updatesOverridesButton.IsEnabled = !disabled;
                ApplySoftAccentButtonStyle(_updatesOverridesButton, snap.OverridesUpdateAvailable);
            }
            if (_updatesOverridesReset != null)
            {
                _updatesOverridesReset.Content = L("还原", "Reset");
                _updatesOverridesReset.Visibility = snap.OverridesHasOverride ? Visibility.Visible : Visibility.Collapsed;
                _updatesOverridesReset.IsEnabled = !disabled;
            }

            RefreshUpdatesMirrorControls();
        }

        // Used exclusively by launcher-smoke.exe for offline UI preview screenshots.
        internal void SeedUpdatesPreviewForSmoke(bool withUpdate, bool openMirror)
        {
            if (_updates == null) return;
            if (withUpdate)
            {
                _updates.SeedPreviewStateForSmoke(
                    "2.2.1-alpha1",
                    "实验性 DLSS-RR 调试采集与新预设。",
                    "Experimental DLSS-RR debug capture & new presets.",
                    true
                );
                _includePrereleaseSetting = true;
            }
            _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            _updatesMirrorOpen = openMirror;
            if (_updatesMirrorPanel != null)
                _updatesMirrorPanel.Visibility = openMirror ? Visibility.Visible : Visibility.Collapsed;
            if (_updatesMirrorChevron != null)
                _updatesMirrorChevron.RenderTransform = openMirror ? new RotateTransform(90) : null;
            SyncUpdatesControlsFromSettings();
        }
    }
}
