using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace OptScalerNR.Launcher
{
    public sealed partial class MainController
    {
        LauncherUpdateManager _updates;
        UpdateStatusSnapshot _lastUpdateSnapshot;
        bool _autoCheckUpdates = true;
        bool? _includePrereleaseSetting;
        string _githubMirror = "";
        string _updateManifestUrl = "";
        string _dlssnrUpdateSource = "";
        string _cameraFiltersUpdateSource = "";
        string _proxyMode = "system";
        string _proxyHost = "";
        int _proxyPort;
        bool _notifyLauncher = true;
        bool _notifyData = true;
        bool _notifyDlssnr = true;
        bool _notifyOpenRr = true;
        bool _notifyOpenSr = true;
        bool _notifyCameraFilters = true;

        bool _updatesChecking;
        string _updatesBusyTarget = "";
        CancellationTokenSource _updateCancellation;
        readonly object _updateCommitLock = new object();
        volatile bool _updateCommitting;
        string _updatesActiveItem = "";
        long _updatesDlReceived;
        long _updatesDlTotal = -1;
        string _updatesDlStageZh = "";
        string _updatesDlStageEn = "";
        string _updatesInlineError = "";
        bool _updatesAlertsOpen;
        bool _updatesMirrorOpen;
        bool _updatesSourcesOpen;
        bool _updatingUpdateToggles;
        string _updatesMirrorHintKind = "default";
        string _updatesSourcesHintKind = "default";
        string _updatesSourcesLastError = "";

        static readonly string[] ProxyModeKeys = new[] { "system", "direct", "http", "https", "socks4", "socks5" };
        static readonly string[] DlssnrSourceKeys = new[] { "", "gitlab", "custom" };
        static readonly string[] CfSourceKeys = new[] { "", "custom" };

        Button _updateAvailablePill;
        Button _mochiUpdatePill, _openRrUpdatePill, _openSrUpdatePill, _cameraFiltersUpdatePill, _rtxMcUpdatePill, _optiPatcherUpdatePill, _presetUpdatePill;
        Button _updatesCheckButton, _updatesRecheckButton, _updatesDownloadButton, _updatesAllButton;
        Button _updatesDlssnrButton, _updatesDlssnrReset;
        Button _updatesOpenRrButton, _updatesOpenRrReset;
        Button _updatesOpenSrButton, _updatesOpenSrReset;
        Button _updatesCameraFiltersButton, _updatesCameraFiltersReset;
        Button _updatesRtxMcButton, _updatesRtxMcReset;
        Button _updatesRedRtButton, _updatesRedRtReset;
        Button _updatesOptiPatcherButton, _updatesOptiPatcherReset;
        Button _updatesPresetsButton, _updatesPresetsReset;
        Button _updatesOverridesButton, _updatesOverridesReset;
        Button _updatesAlertsToggle, _updatesMirrorToggle, _updatesSourcesToggle;
        Button _updatesProxySave, _updatesMirrorSave, _updatesMirrorClear, _updatesSourcesSave, _updatesSourcesReset;
        Button _updatesStorageOpenButton, _clearLocalDataButton;
        CheckBox _autoCheckUpdatesToggle, _includePrereleaseToggle;
        CheckBox _notifyLauncherCheck, _notifyDataCheck, _notifyDlssnrCheck, _notifyOpenRrCheck, _notifyOpenSrCheck, _notifyCameraFiltersCheck;
        ComboBox _updatesProxyModeCombo, _updatesDlssnrSourceCombo, _updatesCfSourceCombo;
        Border _updatesStatusBadge, _updatesMirrorBadgePill, _updatesErrorBanner;
        Ellipse _updatesStatusDot, _updatesMirrorConnDot;
        TextBlock _updatesStatusText, _updatesCurrentVer, _updatesMetaText, _updatesErrorText;
        TextBlock _updatesDlssnrMeta, _updatesOpenRrMeta, _updatesOpenSrMeta, _updatesCameraFiltersMeta, _updatesRtxMcMeta, _updatesRedRtMeta, _updatesOptiPatcherMeta, _updatesPresetsMeta, _updatesOverridesMeta;
        TextBlock _updatesAlertsBadge, _updatesAlertsHint;
        TextBlock _updatesMirrorBadge, _updatesMirrorHint;
        TextBlock _updatesSourcesBadge, _updatesSourcesHint;
        TextBlock _updatesStorageMeta, _localDataSummary, _localDataDesc;
        TextBox _updatesProxyHostBox, _updatesProxyPortBox, _updatesMirrorBox, _updatesManifestUrlBox, _updatesDlssnrSourceBox, _updatesCfSourceBox;
        FrameworkElement _updatesAlertsPanel, _updatesMirrorPanel, _updatesProxyHostPanel, _updatesSourcesPanel, _updatesDlssnrSourceCustomRow, _updatesCfSourceCustomRow;
        FrameworkElement _updatesRedRtRow, _updatesRedRtDivider;
        System.Windows.Shapes.Path _updatesAlertsChevron, _updatesMirrorChevron, _updatesSourcesChevron;
        ScrollViewer _settingsScrollViewer;

        bool _storageSizesLoaded;
        long _updatesDirBytes;
        bool _updatesDirWritableCached = true;
        long _localOptScalerBytes, _localDlssnrBytes, _localRedRtBytes;
        bool _hasLocalOptScaler, _hasLocalDlssnr, _hasLocalRedRt;
        int _storageSizeGen;
        bool _localDataCleaning;

        static readonly Regex PrereleasePrefixRegex = new Regex(@"^(?:预览版[：:]\s*|Pre-release:\s*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        bool EffectiveIncludePrerelease
        {
            get
            {
                if (_includePrereleaseSetting.HasValue) return _includePrereleaseSetting.Value;
                return LauncherUpdateManager.IsPrerelease(GetLauncherProductVersion());
            }
        }

        UpdateProxyConfig CurrentUpdateProxy()
        {
            try { return LauncherUpdateManager.SanitizeProxy(_proxyMode, _proxyHost, _proxyPort); }
            catch { return new UpdateProxyConfig { Mode = "system", Host = "", Port = 0 }; }
        }

        string GetLauncherProductVersion()
        {
            if (!string.IsNullOrEmpty(_productVersion)) return _productVersion.Trim().TrimStart('v', 'V');
            var asmVer = ReadAssemblyInformationalVersion();
            if (!string.IsNullOrEmpty(asmVer)) return asmVer;
            return "2.1.1";
        }

        void InitUpdates()
        {
            _updates = _isCustomSettingsDir
                ? new LauncherUpdateManager(_settingsDir, GetLauncherProductVersion(), null)
                : new LauncherUpdateManager(NormalPackageRoot, GetLauncherProductVersion(), Path.Combine(_settingsDir, "updates"));
            _updates.SetPackageRoot(_packageRoot);
            var startupOverlay = _updates.ResolveActivePresetsOverlayPath();
            if (!string.IsNullOrEmpty(startupOverlay)) BuiltInAsiPresets.LoadOverlay(startupOverlay);

            _updateAvailablePill = _window.FindName("UpdateAvailablePill") as Button;
            _mochiUpdatePill = _window.FindName("MochiUpdatePill") as Button;
            _openRrUpdatePill = _window.FindName("OpenRrUpdatePill") as Button;
            _openSrUpdatePill = _window.FindName("OpenSrUpdatePill") as Button;
            _cameraFiltersUpdatePill = _window.FindName("CameraFiltersUpdatePill") as Button;
            _rtxMcUpdatePill = _window.FindName("RtxMcUpdatePill") as Button;
            _optiPatcherUpdatePill = _window.FindName("OptiPatcherUpdatePill") as Button;
            _presetUpdatePill = _window.FindName("PresetUpdatePill") as Button;

            _updatesCheckButton = _window.FindName("UpdatesCheckButton") as Button;
            _updatesRecheckButton = _window.FindName("UpdatesRecheckButton") as Button;
            _updatesDownloadButton = _window.FindName("UpdatesDownloadButton") as Button;
            _updatesAllButton = _window.FindName("UpdatesAllButton") as Button;
            _updatesDlssnrButton = _window.FindName("UpdatesDlssnrButton") as Button;
            _updatesDlssnrReset = _window.FindName("UpdatesDlssnrReset") as Button;
            _updatesOpenRrButton = _window.FindName("UpdatesOpenRrButton") as Button;
            _updatesOpenRrReset = _window.FindName("UpdatesOpenRrReset") as Button;
            _updatesOpenSrButton = _window.FindName("UpdatesOpenSrButton") as Button;
            _updatesOpenSrReset = _window.FindName("UpdatesOpenSrReset") as Button;
            _updatesCameraFiltersButton = _window.FindName("UpdatesCameraFiltersButton") as Button;
            _updatesCameraFiltersReset = _window.FindName("UpdatesCameraFiltersReset") as Button;
            _updatesRtxMcButton = _window.FindName("UpdatesRtxMcButton") as Button;
            _updatesRtxMcReset = _window.FindName("UpdatesRtxMcReset") as Button;
            _updatesRedRtRow = _window.FindName("UpdatesRedRtRow") as FrameworkElement;
            _updatesRedRtDivider = _window.FindName("UpdatesRedRtDivider") as FrameworkElement;
            _updatesRedRtButton = _window.FindName("UpdatesRedRtButton") as Button;
            _updatesRedRtReset = _window.FindName("UpdatesRedRtReset") as Button;
            _updatesOptiPatcherButton = _window.FindName("UpdatesOptiPatcherButton") as Button;
            _updatesOptiPatcherReset = _window.FindName("UpdatesOptiPatcherReset") as Button;
            _updatesPresetsButton = _window.FindName("UpdatesPresetsButton") as Button;
            _updatesPresetsReset = _window.FindName("UpdatesPresetsReset") as Button;
            _updatesOverridesButton = _window.FindName("UpdatesOverridesButton") as Button;
            _updatesOverridesReset = _window.FindName("UpdatesOverridesReset") as Button;

            _updatesAlertsToggle = _window.FindName("UpdatesAlertsToggle") as Button;
            _updatesAlertsPanel = _window.FindName("UpdatesAlertsPanel") as FrameworkElement;
            _updatesAlertsChevron = _window.FindName("UpdatesAlertsChevron") as System.Windows.Shapes.Path;
            _updatesAlertsBadge = _window.FindName("UpdatesAlertsBadge") as TextBlock;
            _updatesAlertsHint = _window.FindName("UpdatesAlertsHint") as TextBlock;
            _notifyLauncherCheck = _window.FindName("NotifyLauncherCheck") as CheckBox;
            _notifyDataCheck = _window.FindName("NotifyDataCheck") as CheckBox;
            _notifyDlssnrCheck = _window.FindName("NotifyDlssnrCheck") as CheckBox;
            _notifyOpenRrCheck = _window.FindName("NotifyOpenRrCheck") as CheckBox;
            _notifyOpenSrCheck = _window.FindName("NotifyOpenSrCheck") as CheckBox;
            _notifyCameraFiltersCheck = _window.FindName("NotifyCameraFiltersCheck") as CheckBox;

            _updatesMirrorToggle = _window.FindName("UpdatesMirrorToggle") as Button;
            _updatesMirrorPanel = _window.FindName("UpdatesMirrorPanel") as FrameworkElement;
            _updatesMirrorChevron = _window.FindName("UpdatesMirrorChevron") as System.Windows.Shapes.Path;
            _updatesMirrorBadgePill = _window.FindName("UpdatesMirrorBadgePill") as Border;
            _updatesMirrorConnDot = _window.FindName("UpdatesMirrorConnDot") as Ellipse;
            _updatesMirrorBadge = _window.FindName("UpdatesMirrorBadge") as TextBlock;
            _updatesMirrorHint = _window.FindName("UpdatesMirrorHint") as TextBlock;
            _updatesProxyModeCombo = _window.FindName("UpdatesProxyModeCombo") as ComboBox;
            _updatesProxyHostPanel = _window.FindName("UpdatesProxyHostPanel") as FrameworkElement;
            _updatesProxyHostBox = _window.FindName("UpdatesProxyHostBox") as TextBox;
            _updatesProxyPortBox = _window.FindName("UpdatesProxyPortBox") as TextBox;
            _updatesProxySave = _window.FindName("UpdatesProxySave") as Button;
            _updatesMirrorBox = _window.FindName("UpdatesMirrorBox") as TextBox;
            _updatesMirrorSave = _window.FindName("UpdatesMirrorSave") as Button;
            _updatesMirrorClear = _window.FindName("UpdatesMirrorClear") as Button;

            _updatesSourcesToggle = _window.FindName("UpdatesSourcesToggle") as Button;
            _updatesSourcesPanel = _window.FindName("UpdatesSourcesPanel") as FrameworkElement;
            _updatesSourcesChevron = _window.FindName("UpdatesSourcesChevron") as System.Windows.Shapes.Path;
            _updatesSourcesBadge = _window.FindName("UpdatesSourcesBadge") as TextBlock;
            _updatesSourcesHint = _window.FindName("UpdatesSourcesHint") as TextBlock;
            _updatesManifestUrlBox = _window.FindName("UpdatesManifestUrlBox") as TextBox;
            _updatesDlssnrSourceCombo = _window.FindName("UpdatesDlssnrSourceCombo") as ComboBox;
            _updatesDlssnrSourceCustomRow = _window.FindName("UpdatesDlssnrSourceCustomRow") as FrameworkElement;
            _updatesDlssnrSourceBox = _window.FindName("UpdatesDlssnrSourceBox") as TextBox;
            _updatesCfSourceCombo = _window.FindName("UpdatesCfSourceCombo") as ComboBox;
            _updatesCfSourceCustomRow = _window.FindName("UpdatesCfSourceCustomRow") as FrameworkElement;
            _updatesCfSourceBox = _window.FindName("UpdatesCfSourceBox") as TextBox;
            _updatesSourcesSave = _window.FindName("UpdatesSourcesSave") as Button;
            _updatesSourcesReset = _window.FindName("UpdatesSourcesReset") as Button;

            _autoCheckUpdatesToggle = _window.FindName("AutoCheckUpdatesToggle") as CheckBox;
            _includePrereleaseToggle = _window.FindName("IncludePrereleaseToggle") as CheckBox;
            _updatesStatusBadge = _window.FindName("UpdatesStatusBadge") as Border;
            _updatesStatusDot = _window.FindName("UpdatesStatusDot") as Ellipse;
            _updatesStatusText = _window.FindName("UpdatesStatusText") as TextBlock;
            _updatesErrorBanner = _window.FindName("UpdatesErrorBanner") as Border;
            _updatesErrorText = _window.FindName("UpdatesErrorText") as TextBlock;
            _updatesCurrentVer = _window.FindName("UpdatesCurrentVer") as TextBlock;
            _updatesMetaText = _window.FindName("UpdatesMetaText") as TextBlock;
            _updatesDlssnrMeta = _window.FindName("UpdatesDlssnrMeta") as TextBlock;
            _updatesOpenRrMeta = _window.FindName("UpdatesOpenRrMeta") as TextBlock;
            _updatesOpenSrMeta = _window.FindName("UpdatesOpenSrMeta") as TextBlock;
            _updatesCameraFiltersMeta = _window.FindName("UpdatesCameraFiltersMeta") as TextBlock;
            _updatesRtxMcMeta = _window.FindName("UpdatesRtxMcMeta") as TextBlock;
            _updatesRedRtMeta = _window.FindName("UpdatesRedRtMeta") as TextBlock;
            _updatesOptiPatcherMeta = _window.FindName("UpdatesOptiPatcherMeta") as TextBlock;
            _updatesPresetsMeta = _window.FindName("UpdatesPresetsMeta") as TextBlock;
            _updatesOverridesMeta = _window.FindName("UpdatesOverridesMeta") as TextBlock;
            _updatesStorageMeta = _window.FindName("UpdatesStorageMeta") as TextBlock;
            _updatesStorageOpenButton = _window.FindName("UpdatesStorageOpenButton") as Button;
            _localDataSummary = _window.FindName("LocalDataSummary") as TextBlock;
            _localDataDesc = _window.FindName("LocalDataDesc") as TextBlock;
            _clearLocalDataButton = _window.FindName("ClearLocalDataButton") as Button;
            _settingsScrollViewer = _window.FindName("SettingsScrollViewer") as ScrollViewer;

            if (_updateAvailablePill != null) _updateAvailablePill.Click += delegate { OpenUpdatesInSettings(); };
            if (_mochiUpdatePill != null) _mochiUpdatePill.Click += delegate { OpenUpdatesInSettings(); };
            if (_openRrUpdatePill != null) _openRrUpdatePill.Click += delegate { OpenUpdatesInSettings(); };
            if (_openSrUpdatePill != null) _openSrUpdatePill.Click += delegate { OpenUpdatesInSettings(); };
            if (_cameraFiltersUpdatePill != null) _cameraFiltersUpdatePill.Click += delegate { OpenUpdatesInSettings(); };
            if (_rtxMcUpdatePill != null) _rtxMcUpdatePill.Click += delegate { OpenUpdatesInSettings(); };
            if (_optiPatcherUpdatePill != null) _optiPatcherUpdatePill.Click += delegate { OpenUpdatesInSettings(); };
            if (_presetUpdatePill != null) _presetUpdatePill.Click += delegate { OpenUpdatesInSettings(); };

            if (_updatesCheckButton != null) _updatesCheckButton.Click += delegate { RunUpdateCheckAsync(true, false); };
            if (_updatesRecheckButton != null) _updatesRecheckButton.Click += delegate { RunUpdateCheckAsync(true, false); };
            if (_updatesDownloadButton != null) _updatesDownloadButton.Click += delegate { OnLauncherUpdateCtaClick(); };
            if (_updatesAllButton != null) _updatesAllButton.Click += delegate { RunApplyUpdateAsync("all"); };
            if (_updatesDlssnrButton != null) _updatesDlssnrButton.Click += delegate { RunApplyUpdateAsync("dlssnr"); };
            if (_updatesDlssnrReset != null) _updatesDlssnrReset.Click += delegate { RunResetUpdateTarget("dlssnr"); };
            if (_updatesOpenRrButton != null) _updatesOpenRrButton.Click += delegate { RunApplyUpdateAsync("openrr"); };
            if (_updatesOpenRrReset != null) _updatesOpenRrReset.Click += delegate { RunResetUpdateTarget("openrr"); };
            if (_updatesOpenSrButton != null) _updatesOpenSrButton.Click += delegate { RunApplyUpdateAsync("opensr"); };
            if (_updatesOpenSrReset != null) _updatesOpenSrReset.Click += delegate { RunResetUpdateTarget("opensr"); };
            if (_updatesCameraFiltersButton != null) _updatesCameraFiltersButton.Click += delegate { RunApplyUpdateAsync("cameraFilters"); };
            if (_updatesCameraFiltersReset != null) _updatesCameraFiltersReset.Click += delegate { RunResetUpdateTarget("cameraFilters"); };
            if (_updatesRtxMcButton != null) _updatesRtxMcButton.Click += delegate { RunApplyUpdateAsync("rtxRemixMc"); };
            if (_updatesRtxMcReset != null) _updatesRtxMcReset.Click += delegate { RunResetUpdateTarget("rtxRemixMc"); };
            if (_updatesRedRtButton != null) _updatesRedRtButton.Click += delegate { RunApplyUpdateAsync("redrt"); };
            if (_updatesRedRtReset != null) _updatesRedRtReset.Click += delegate { RunResetUpdateTarget("redrt"); };
            if (_updatesOptiPatcherButton != null) _updatesOptiPatcherButton.Click += delegate { RunApplyUpdateAsync("optipatcher"); };
            if (_updatesOptiPatcherReset != null) _updatesOptiPatcherReset.Click += delegate { RunResetUpdateTarget("optipatcher"); };
            if (_updatesPresetsButton != null) _updatesPresetsButton.Click += delegate { RunApplyUpdateAsync("presetsOverlay"); };
            if (_updatesPresetsReset != null) _updatesPresetsReset.Click += delegate { RunResetUpdateTarget("presetsOverlay"); };
            if (_updatesOverridesButton != null) _updatesOverridesButton.Click += delegate { RunApplyUpdateAsync("launcherOverrides"); };
            if (_updatesOverridesReset != null) _updatesOverridesReset.Click += delegate { RunResetUpdateTarget("launcherOverrides"); };

            if (_updatesAlertsToggle != null) _updatesAlertsToggle.Click += delegate { ToggleUpdatesAlertsPanel(); };
            if (_updatesMirrorToggle != null) _updatesMirrorToggle.Click += delegate { ToggleUpdatesMirrorPanel(); };
            if (_updatesSourcesToggle != null) _updatesSourcesToggle.Click += delegate { ToggleUpdatesSourcesPanel(); };
            if (_updatesProxySave != null) _updatesProxySave.Click += delegate { SaveUpdatesProxy(); };
            if (_updatesMirrorSave != null) _updatesMirrorSave.Click += delegate { SaveUpdatesMirror(); };
            if (_updatesMirrorClear != null) _updatesMirrorClear.Click += delegate { ClearUpdatesMirror(); };
            if (_updatesSourcesSave != null) _updatesSourcesSave.Click += delegate { SaveUpdatesSources(); };
            if (_updatesSourcesReset != null) _updatesSourcesReset.Click += delegate { ResetUpdatesSources(); };
            if (_updatesStorageOpenButton != null) _updatesStorageOpenButton.Click += delegate { OpenUpdatesStorageFolder(); };
            if (_clearLocalDataButton != null) _clearLocalDataButton.Click += delegate { RunClearLocalData(); };

            if (_updatesProxyModeCombo != null)
                _updatesProxyModeCombo.SelectionChanged += delegate { OnProxyModeComboChanged(); };
            if (_updatesDlssnrSourceCombo != null)
                _updatesDlssnrSourceCombo.SelectionChanged += delegate { OnDlssnrSourceComboChanged(); };
            if (_updatesCfSourceCombo != null)
                _updatesCfSourceCombo.SelectionChanged += delegate { OnCfSourceComboChanged(); };

            BindNotifyCheck(_notifyLauncherCheck);
            BindNotifyCheck(_notifyDataCheck);
            BindNotifyCheck(_notifyDlssnrCheck);
            BindNotifyCheck(_notifyOpenRrCheck);
            BindNotifyCheck(_notifyOpenSrCheck);
            BindNotifyCheck(_notifyCameraFiltersCheck);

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

        void BindNotifyCheck(CheckBox chk)
        {
            if (chk == null) return;
            chk.Checked += delegate { OnNotifyChecksChanged(); };
            chk.Unchecked += delegate { OnNotifyChecksChanged(); };
        }

        void PopulateProxyModeCombo(string selectedMode)
        {
            if (_updatesProxyModeCombo == null) return;
            var prev = _updatingUpdateToggles;
            _updatingUpdateToggles = true;
            try
            {
                var labels = new[]
                {
                    L("跟随系统", "System"),
                    L("直接连接", "Direct"),
                    "HTTP",
                    "HTTPS",
                    "SOCKS4",
                    "SOCKS5"
                };
                _updatesProxyModeCombo.Items.Clear();
                var selIdx = 0;
                for (var i = 0; i < ProxyModeKeys.Length; i++)
                {
                    _updatesProxyModeCombo.Items.Add(labels[i]);
                    if (string.Equals(ProxyModeKeys[i], selectedMode, StringComparison.OrdinalIgnoreCase)) selIdx = i;
                }
                _updatesProxyModeCombo.SelectedIndex = selIdx;
            }
            finally { _updatingUpdateToggles = prev; }
        }

        string SelectedProxyModeInCombo()
        {
            if (_updatesProxyModeCombo == null) return _proxyMode ?? "system";
            var idx = _updatesProxyModeCombo.SelectedIndex;
            if (idx < 0 || idx >= ProxyModeKeys.Length) return "system";
            return ProxyModeKeys[idx];
        }

        void UpdateProxyHostPanelVisibility(string mode)
        {
            if (_updatesProxyHostPanel == null) return;
            var needHost = mode == "http" || mode == "https" || mode == "socks4" || mode == "socks5";
            _updatesProxyHostPanel.Visibility = needHost ? Visibility.Visible : Visibility.Collapsed;
            if (needHost)
            {
                if (_updatesProxyHostBox != null && string.IsNullOrWhiteSpace(_updatesProxyHostBox.Text))
                    _updatesProxyHostBox.Text = string.IsNullOrEmpty(_proxyHost) ? "127.0.0.1" : _proxyHost;
                if (_updatesProxyPortBox != null && string.IsNullOrWhiteSpace(_updatesProxyPortBox.Text))
                    _updatesProxyPortBox.Text = _proxyPort > 0 ? _proxyPort.ToString(CultureInfo.InvariantCulture) : "7890";
            }
        }

        void OnProxyModeComboChanged()
        {
            if (_updatingUpdateToggles) return;
            UpdateProxyHostPanelVisibility(SelectedProxyModeInCombo());
        }

        void SyncUpdatesControlsFromSettings()
        {
            _updatingUpdateToggles = true;
            try
            {
                if (_autoCheckUpdatesToggle != null) _autoCheckUpdatesToggle.IsChecked = _autoCheckUpdates;
                if (_includePrereleaseToggle != null) _includePrereleaseToggle.IsChecked = EffectiveIncludePrerelease;
                if (_notifyLauncherCheck != null) _notifyLauncherCheck.IsChecked = _notifyLauncher;
                if (_notifyDataCheck != null) _notifyDataCheck.IsChecked = _notifyData;
                if (_notifyDlssnrCheck != null) _notifyDlssnrCheck.IsChecked = _notifyDlssnr;
                if (_notifyOpenRrCheck != null) _notifyOpenRrCheck.IsChecked = _notifyOpenRr;
                if (_notifyOpenSrCheck != null) _notifyOpenSrCheck.IsChecked = _notifyOpenSr;
                if (_notifyCameraFiltersCheck != null) _notifyCameraFiltersCheck.IsChecked = _notifyCameraFilters;
                PopulateProxyModeCombo(_proxyMode);
                if (_updatesProxyHostBox != null) _updatesProxyHostBox.Text = _proxyHost ?? "";
                if (_updatesProxyPortBox != null) _updatesProxyPortBox.Text = _proxyPort > 0 ? _proxyPort.ToString(CultureInfo.InvariantCulture) : "";
                UpdateProxyHostPanelVisibility(_proxyMode);
                if (_updatesMirrorBox != null) _updatesMirrorBox.Text = _githubMirror ?? "";
                SyncUpdatesSourcesInputs();
            }
            finally { _updatingUpdateToggles = false; }
            if (_updates != null)
            {
                _updates.SetUpdateSources(_updateManifestUrl, _dlssnrUpdateSource, _cameraFiltersUpdateSource);
                _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            }
            RefreshUpdatesUi();
        }

        void PopulateDlssnrSourceCombo(string selectedKey)
        {
            if (_updatesDlssnrSourceCombo == null) return;
            var prev = _updatingUpdateToggles;
            _updatingUpdateToggles = true;
            try
            {
                var labels = new[]
                {
                    L("默认（随清单 / RedOtter）", "Default (Manifest / RedOtter)"),
                    L("上游 GitLab (mochizuki0323)", "Upstream GitLab (mochizuki0323)"),
                    L("自定义仓库 URL", "Custom repo URL")
                };
                _updatesDlssnrSourceCombo.Items.Clear();
                var selIdx = 0;
                for (var i = 0; i < DlssnrSourceKeys.Length; i++)
                {
                    _updatesDlssnrSourceCombo.Items.Add(labels[i]);
                    if (string.Equals(DlssnrSourceKeys[i], selectedKey, StringComparison.OrdinalIgnoreCase)) selIdx = i;
                }
                _updatesDlssnrSourceCombo.SelectedIndex = selIdx;
            }
            finally { _updatingUpdateToggles = prev; }
        }

        void PopulateCfSourceCombo(string selectedKey)
        {
            if (_updatesCfSourceCombo == null) return;
            var prev = _updatingUpdateToggles;
            _updatingUpdateToggles = true;
            try
            {
                var labels = new[]
                {
                    L("默认（D-PhoebeFOX）", "Default (D-PhoebeFOX)"),
                    L("自定义仓库 URL", "Custom repo URL")
                };
                _updatesCfSourceCombo.Items.Clear();
                var selIdx = 0;
                for (var i = 0; i < CfSourceKeys.Length; i++)
                {
                    _updatesCfSourceCombo.Items.Add(labels[i]);
                    if (string.Equals(CfSourceKeys[i], selectedKey, StringComparison.OrdinalIgnoreCase)) selIdx = i;
                }
                _updatesCfSourceCombo.SelectedIndex = selIdx;
            }
            finally { _updatingUpdateToggles = prev; }
        }

        static string ComboSourceKey(ComboBox combo, string[] keys, string customValue)
        {
            if (combo == null)
            {
                if (string.IsNullOrEmpty(customValue)) return "";
                for (var i = 0; i < keys.Length; i++)
                    if (keys[i] != "custom" && string.Equals(keys[i], customValue, StringComparison.OrdinalIgnoreCase)) return keys[i];
                return "custom";
            }
            var idx = combo.SelectedIndex;
            if (idx < 0 || idx >= keys.Length) return "";
            return keys[idx];
        }

        void SyncUpdatesSourcesInputs()
        {
            if (_updatesManifestUrlBox != null) _updatesManifestUrlBox.Text = _updateManifestUrl ?? "";
            var dnrKey = string.IsNullOrEmpty(_dlssnrUpdateSource) ? "" : (string.Equals(_dlssnrUpdateSource, "gitlab", StringComparison.OrdinalIgnoreCase) ? "gitlab" : "custom");
            PopulateDlssnrSourceCombo(dnrKey);
            if (_updatesDlssnrSourceBox != null) _updatesDlssnrSourceBox.Text = dnrKey == "custom" ? (_dlssnrUpdateSource ?? "") : "";
            if (_updatesDlssnrSourceCustomRow != null) _updatesDlssnrSourceCustomRow.Visibility = dnrKey == "custom" ? Visibility.Visible : Visibility.Collapsed;

            var cfDisplay = string.Equals(_cameraFiltersUpdateSource, "theautomatic", StringComparison.OrdinalIgnoreCase)
                ? LauncherUpdateManager.ResolveComponentRepoUrl("cameraFilters", _cameraFiltersUpdateSource)
                : (_cameraFiltersUpdateSource ?? "");
            var cfKey = "";
            if (!string.IsNullOrEmpty(cfDisplay) && !string.Equals(cfDisplay, "upstream", StringComparison.OrdinalIgnoreCase))
                cfKey = "custom";
            PopulateCfSourceCombo(cfKey);
            if (_updatesCfSourceBox != null) _updatesCfSourceBox.Text = cfKey == "custom" ? cfDisplay : "";
            if (_updatesCfSourceCustomRow != null) _updatesCfSourceCustomRow.Visibility = cfKey == "custom" ? Visibility.Visible : Visibility.Collapsed;
        }

        void OnDlssnrSourceComboChanged()
        {
            if (_updatingUpdateToggles) return;
            var key = ComboSourceKey(_updatesDlssnrSourceCombo, DlssnrSourceKeys, _dlssnrUpdateSource);
            if (_updatesDlssnrSourceCustomRow != null)
                _updatesDlssnrSourceCustomRow.Visibility = key == "custom" ? Visibility.Visible : Visibility.Collapsed;
        }

        void OnCfSourceComboChanged()
        {
            if (_updatingUpdateToggles) return;
            var key = ComboSourceKey(_updatesCfSourceCombo, CfSourceKeys, _cameraFiltersUpdateSource);
            if (_updatesCfSourceCustomRow != null)
                _updatesCfSourceCustomRow.Visibility = key == "custom" ? Visibility.Visible : Visibility.Collapsed;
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

        void OnNotifyChecksChanged()
        {
            if (_updatingUpdateToggles || _loadingSettings) return;
            _notifyLauncher = _notifyLauncherCheck == null || _notifyLauncherCheck.IsChecked == true;
            _notifyData = _notifyDataCheck == null || _notifyDataCheck.IsChecked == true;
            _notifyDlssnr = _notifyDlssnrCheck == null || _notifyDlssnrCheck.IsChecked == true;
            _notifyOpenRr = _notifyOpenRrCheck == null || _notifyOpenRrCheck.IsChecked == true;
            _notifyOpenSr = _notifyOpenSrCheck == null || _notifyOpenSrCheck.IsChecked == true;
            _notifyCameraFilters = _notifyCameraFiltersCheck == null || _notifyCameraFiltersCheck.IsChecked == true;
            SaveSettings();
            RefreshUpdatesUi();
        }

        void ToggleUpdatesAlertsPanel()
        {
            _updatesAlertsOpen = !_updatesAlertsOpen;
            if (_updatesAlertsPanel != null)
                _updatesAlertsPanel.Visibility = _updatesAlertsOpen ? Visibility.Visible : Visibility.Collapsed;
            if (_updatesAlertsChevron != null)
                _updatesAlertsChevron.RenderTransform = _updatesAlertsOpen ? new RotateTransform(90) : null;
        }

        void ToggleUpdatesMirrorPanel()
        {
            _updatesMirrorOpen = !_updatesMirrorOpen;
            if (_updatesMirrorPanel != null)
                _updatesMirrorPanel.Visibility = _updatesMirrorOpen ? Visibility.Visible : Visibility.Collapsed;
            if (_updatesMirrorChevron != null)
                _updatesMirrorChevron.RenderTransform = _updatesMirrorOpen ? new RotateTransform(90) : null;
            if (_updatesMirrorOpen)
            {
                PopulateProxyModeCombo(_proxyMode);
                if (_updatesProxyHostBox != null) _updatesProxyHostBox.Text = _proxyHost ?? "";
                if (_updatesProxyPortBox != null) _updatesProxyPortBox.Text = _proxyPort > 0 ? _proxyPort.ToString(CultureInfo.InvariantCulture) : "";
                UpdateProxyHostPanelVisibility(_proxyMode);
                if (_updatesMirrorBox != null) _updatesMirrorBox.Text = _githubMirror ?? "";
            }
            RefreshUpdatesMirrorControls();
        }

        void SaveUpdatesProxy()
        {
            var mode = SelectedProxyModeInCombo();
            var host = _updatesProxyHostBox != null ? (_updatesProxyHostBox.Text ?? "").Trim() : "";
            var portRaw = _updatesProxyPortBox != null ? (_updatesProxyPortBox.Text ?? "").Trim() : "";
            int port = 0;
            if (mode == "http" || mode == "https" || mode == "socks4" || mode == "socks5")
            {
                if (!int.TryParse(portRaw, NumberStyles.None, CultureInfo.InvariantCulture, out port))
                {
                    _updatesMirrorHintKind = "invalid_proxy";
                    RefreshUpdatesMirrorControls();
                    return;
                }
            }
            try
            {
                var clean = LauncherUpdateManager.SanitizeProxy(mode, host, port);
                _proxyMode = clean.Mode;
                _proxyHost = clean.Host;
                _proxyPort = clean.Port;
                SaveSettings();
                _updatesMirrorHintKind = "proxy_saved";
                RefreshUpdatesMirrorControls();
            }
            catch
            {
                _updatesMirrorHintKind = "invalid_proxy";
                RefreshUpdatesMirrorControls();
            }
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

        void ToggleUpdatesSourcesPanel()
        {
            _updatesSourcesOpen = !_updatesSourcesOpen;
            if (_updatesSourcesPanel != null)
                _updatesSourcesPanel.Visibility = _updatesSourcesOpen ? Visibility.Visible : Visibility.Collapsed;
            if (_updatesSourcesChevron != null)
                _updatesSourcesChevron.RenderTransform = _updatesSourcesOpen ? new RotateTransform(90) : null;
            if (_updatesSourcesOpen)
            {
                var prev = _updatingUpdateToggles;
                _updatingUpdateToggles = true;
                try { SyncUpdatesSourcesInputs(); }
                finally { _updatingUpdateToggles = prev; }
            }
            RefreshUpdatesSourcesControls();
        }

        void SaveUpdatesSources()
        {
            var rawManifest = _updatesManifestUrlBox != null ? (_updatesManifestUrlBox.Text ?? "").Trim() : "";
            var dnrKey = ComboSourceKey(_updatesDlssnrSourceCombo, DlssnrSourceKeys, _dlssnrUpdateSource);
            var rawDnr = dnrKey == "custom" ? (_updatesDlssnrSourceBox != null ? (_updatesDlssnrSourceBox.Text ?? "").Trim() : "") : dnrKey;
            var cfKey = ComboSourceKey(_updatesCfSourceCombo, CfSourceKeys, _cameraFiltersUpdateSource);
            var rawCf = cfKey == "custom" ? (_updatesCfSourceBox != null ? (_updatesCfSourceBox.Text ?? "").Trim() : "") : cfKey;

            if ((dnrKey == "custom" && string.IsNullOrEmpty(rawDnr)) || (cfKey == "custom" && string.IsNullOrEmpty(rawCf)))
            {
                _updatesSourcesHintKind = "invalid";
                _updatesSourcesLastError = L("请输入有效的 GitHub 或 GitLab 仓库 https:// 地址。", "Enter a valid GitHub or GitLab repository https:// URL.");
                RefreshUpdatesSourcesControls();
                return;
            }

            string nextManifest, nextDnr, nextCf;
            try
            {
                nextManifest = LauncherUpdateManager.SanitizeManifestUrl(rawManifest);
                nextDnr = LauncherUpdateManager.SanitizeComponentSource("dlssnr", rawDnr);
                nextCf = LauncherUpdateManager.SanitizeComponentSource("cameraFilters", rawCf);
                if (string.Equals(nextCf, "upstream", StringComparison.OrdinalIgnoreCase))
                    nextCf = "";
            }
            catch (Exception ex)
            {
                _updatesSourcesHintKind = "invalid";
                _updatesSourcesLastError = ex.Message;
                RefreshUpdatesSourcesControls();
                return;
            }

            var needConfirm =
                (!string.IsNullOrEmpty(nextManifest) && !string.Equals(nextManifest, _updateManifestUrl, StringComparison.OrdinalIgnoreCase)) ||
                (nextDnr.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !string.Equals(nextDnr, _dlssnrUpdateSource, StringComparison.OrdinalIgnoreCase)) ||
                (nextCf.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !string.Equals(nextCf, _cameraFiltersUpdateSource, StringComparison.OrdinalIgnoreCase));
            if (needConfirm)
            {
                var msg = L(
                    "你正在配置第三方自定义更新源。请仅使用你信任的仓库或清单地址；配置自定义 manifest.json 后，将禁用启动器本体的一键自更新。\n\n确定保存并立即检查更新吗？",
                    "You are configuring a third-party custom update source. Only use repositories or manifests you trust. Setting a custom manifest.json disables in-app launcher self-updates.\n\nSave and check for updates now?");
                if (MessageBox.Show(_window, msg, L("确认第三方更新源", "Confirm Third-Party Source"), MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
                    return;
            }

            _updateManifestUrl = nextManifest;
            _dlssnrUpdateSource = nextDnr;
            _cameraFiltersUpdateSource = nextCf;
            _updatesSourcesLastError = "";
            _updatesSourcesHintKind = (!string.IsNullOrEmpty(nextManifest) || !string.IsNullOrEmpty(nextDnr) || !string.IsNullOrEmpty(nextCf)) ? "saved" : "reset";
            SaveSettings();
            SyncUpdatesControlsFromSettings();
            RunUpdateCheckAsync(true, false);
        }

        void ResetUpdatesSources()
        {
            _updateManifestUrl = "";
            _dlssnrUpdateSource = "";
            _cameraFiltersUpdateSource = "";
            _updatesSourcesLastError = "";
            _updatesSourcesHintKind = "reset";
            SaveSettings();
            SyncUpdatesControlsFromSettings();
            RunUpdateCheckAsync(true, false);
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
            var url = _lastUpdateSnapshot != null && !string.IsNullOrEmpty(_lastUpdateSnapshot.LauncherDownloadUrl)
                && _lastUpdateSnapshot.LauncherDownloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? _lastUpdateSnapshot.LauncherDownloadUrl
                : (_lastUpdateSnapshot != null && !string.IsNullOrEmpty(_lastUpdateSnapshot.LauncherLatestTag)
                    ? LauncherUpdateManager.CanonicalReleaseUrl(_lastUpdateSnapshot.LauncherLatestTag)
                    : LauncherUpdateManager.ReleasesPageUrl);
            OpenUrl(url);
        }

        void OnLauncherUpdateCtaClick()
        {
            if (CancelUpdate("launcher")) return;
            var snap = _lastUpdateSnapshot;
            if (snap != null && snap.LauncherCanSelfUpdate)
                RunLauncherSelfUpdateAsync();
            else
                OpenLatestReleasePage();
        }

        void ReportUpdateDownloadProgress(string itemKey, long received, long total)
        {
            if (_window.Dispatcher.HasShutdownStarted) return;
            _window.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (_window.Dispatcher.HasShutdownStarted || string.IsNullOrEmpty(_updatesBusyTarget)) return;
                if (!string.IsNullOrEmpty(itemKey) && !string.Equals(_updatesActiveItem, itemKey, StringComparison.Ordinal)) return;
                _updatesDlReceived = received;
                _updatesDlTotal = total;
                RefreshUpdatesUi();
            }));
        }

        void ReportUpdateDownloadStage(string itemKey, string stageZh, string stageEn)
        {
            if (_window.Dispatcher.HasShutdownStarted) return;
            _window.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (_window.Dispatcher.HasShutdownStarted || string.IsNullOrEmpty(_updatesBusyTarget)) return;
                if (!string.IsNullOrEmpty(itemKey) && !string.Equals(_updatesActiveItem, itemKey, StringComparison.Ordinal)) return;
                _updatesDlStageZh = stageZh ?? "";
                _updatesDlStageEn = stageEn ?? "";
                _updatesDlReceived = 0;
                _updatesDlTotal = -1;
                RefreshUpdatesUi();
            }));
        }

        string FormatDownloadProgressShort(bool zh)
        {
            if (_updatesDlTotal > 0 && _updatesDlReceived > 0)
            {
                var pct = (int)Math.Min(100, (_updatesDlReceived * 100L) / _updatesDlTotal);
                return pct.ToString(CultureInfo.InvariantCulture) + "%";
            }
            if (_updatesDlReceived > 0)
            {
                var mb = _updatesDlReceived / (1024.0 * 1024.0);
                return mb.ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            }
            return "";
        }

        string FormatDownloadProgressMeta(bool zh)
        {
            var stage = zh ? _updatesDlStageZh : _updatesDlStageEn;
            var stagePrefix = string.IsNullOrEmpty(stage) ? "" : (stage + " · ");
            if (_updatesDlTotal > 0 && _updatesDlReceived > 0)
            {
                var pct = (int)Math.Min(100, (_updatesDlReceived * 100L) / _updatesDlTotal);
                var gotMb = (_updatesDlReceived / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture);
                var totMb = (_updatesDlTotal / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture);
                return zh
                    ? ("正在下载 " + stagePrefix + pct.ToString(CultureInfo.InvariantCulture) + "% (" + gotMb + " / " + totMb + " MB)…")
                    : ("Downloading " + stagePrefix + pct.ToString(CultureInfo.InvariantCulture) + "% (" + gotMb + " / " + totMb + " MB)…");
            }
            if (_updatesDlReceived > 0)
            {
                var gotMb = (_updatesDlReceived / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture);
                return zh ? ("正在下载 " + stagePrefix + gotMb + " MB…") : ("Downloading " + stagePrefix + gotMb + " MB…");
            }
            if (!string.IsNullOrEmpty(stage))
                return zh ? ("正在连接并下载 " + stage + "…") : ("Connecting & downloading " + stage + "…");
            return zh ? "正在连接并下载…" : "Connecting & downloading…";
        }

        bool CanCancelUpdate(string target)
        {
            return _updatesBusyTarget == target && !_updateCommitting && _updateCancellation != null && !_updateCancellation.IsCancellationRequested;
        }

        bool CancelUpdate(string target)
        {
            lock (_updateCommitLock)
            {
                if (!CanCancelUpdate(target)) return false;
                _updateCancellation.Cancel();
            }
            RefreshUpdatesUi();
            return true;
        }

        void BeginUpdateCommit()
        {
            lock (_updateCommitLock)
            {
                _updateCancellation.Token.ThrowIfCancellationRequested();
                _updateCommitting = true;
            }
            if (!_window.Dispatcher.HasShutdownStarted)
                _window.Dispatcher.BeginInvoke(new Action(RefreshUpdatesUi));
        }

        void ReportUpdateCancelled()
        {
            if (_window.Dispatcher.HasShutdownStarted) return;
            SetStatus("已取消更新下载。", "Update download cancelled.");
            AppendLog(L("已取消更新下载。", "Update download cancelled."));
        }

        string BusyButtonLabel(string targetKey, bool available, bool zh)
        {
            if (_updatesBusyTarget == targetKey)
                return _updateCancellation != null && !_updateCommitting ? L("取消", "Cancel") : L("更新中…", "Updating…");
            if (_updatesBusyTarget == "all")
            {
                var progress = _updatesActiveItem == targetKey ? FormatDownloadProgressShort(zh) : "";
                if (!string.IsNullOrEmpty(progress)) return L("下载 ", "DL ") + progress;
                return L("更新中…", "Updating…");
            }
            return available ? L("更新", "Update") : L("检查", "Check");
        }

        async void RunLauncherSelfUpdateAsync()
        {
            if (_updates == null || _updatesChecking || !string.IsNullOrEmpty(_updatesBusyTarget) || _writeBusy) return;
            if (_session != null && _session.IsRunning && !_session.CanKill) return;
            _updatesBusyTarget = "launcher";
            _updateCancellation = new CancellationTokenSource();
            _updatesActiveItem = "launcher";
            _updatesDlReceived = 0;
            _updatesDlTotal = -1;
            _updatesDlStageZh = "";
            _updatesDlStageEn = "";
            _updatesInlineError = "";
            RefreshUpdatesUi();
            SetStatus("正在下载并校验启动器更新…", "Downloading and verifying launcher update…");
            try
            {
                await _updates.SelfUpdateLauncherAsync(
                    EffectiveIncludePrerelease,
                    _githubMirror,
                    CurrentUpdateProxy(),
                    delegate
                    {
                        _window.Dispatcher.Invoke(new Action(delegate
                        {
                            if (_session != null && _session.IsRunning && _session.CanKill)
                            {
                                _session.CancelInspect();
                                Detach(_session);
                                _session = null;
                            }
                        }));
                    },
                    delegate(long got, long tot) { ReportUpdateDownloadProgress("launcher", got, tot); },
                    _updateCancellation.Token, BeginUpdateCommit);
                if (!_window.Dispatcher.HasShutdownStarted)
                {
                    SetStatus("启动器更新完成，正在重启…", "Launcher updated. Restarting…");
                    Application.Current.Shutdown();
                }
            }
            catch (OperationCanceledException)
            {
                ReportUpdateCancelled();
            }
            catch (UnauthorizedAccessException)
            {
                if (!_window.Dispatcher.HasShutdownStarted)
                {
                    _updatesInlineError = L("当前目录无写入权限，无法原地更新启动器，已打开下载页面。", "Install folder is read-only; opened release download page.");
                    SetStatus("当前目录无写入权限（建议将启动器文件夹移动到其他位置），已为你打开下载页面。", "Install folder is read-only (move launcher folder to a writable location); opened release download page.");
                    OpenLatestReleasePage();
                }
            }
            catch (Exception ex)
            {
                if (!_window.Dispatcher.HasShutdownStarted)
                {
                    _updatesInlineError = L("启动器更新失败：" + ex.Message, "Launcher update failed: " + ex.Message);
                    SetStatus("启动器更新失败：" + ex.Message, "Launcher update failed: " + ex.Message);
                }
            }
            finally
            {
                _updateCancellation.Dispose();
                _updateCancellation = null;
                _updateCommitting = false;
                _updatesBusyTarget = "";
                _updatesActiveItem = "";
                _updatesDlReceived = 0;
                _updatesDlTotal = -1;
                _updatesDlStageZh = "";
                _updatesDlStageEn = "";
                if (!_window.Dispatcher.HasShutdownStarted) RefreshUpdatesUi();
            }
        }

        async void StartStartupMaintenanceAndUpdateCheck()
        {
            if (_updates != null)
            {
                try
                {
                    var root = _packageRoot;
                    var changed = await Task.Run(delegate
                    {
                        var m = _updates.MigrateLegacyUpdates(root);
                        var s = _updates.SweepStaleUpdates(root);
                        return m + s;
                    });
                    if (_closed || _window.Dispatcher.HasShutdownStarted) return;
                    if (changed > 0)
                    {
                        var ovPath = _updates.ResolveActivePresetsOverlayPath();
                        if (!string.IsNullOrEmpty(ovPath)) BuiltInAsiPresets.LoadOverlay(ovPath);
                        OnHotUpdateStateChanged();
                        _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
                        RefreshUpdatesUi();
                    }
                }
                catch { }
            }
            RefreshStorageSizesAsync();
            ScheduleStartupUpdateCheck();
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
            if (!silent) _updatesInlineError = "";
            RefreshUpdatesUi();
            try
            {
                var snap = await _updates.CheckAsync(force, EffectiveIncludePrerelease, _githubMirror, _packageRoot, _recommendations, CurrentUpdateProxy());
                if (_window.Dispatcher.HasShutdownStarted) return;
                _lastUpdateSnapshot = snap;
                if (!silent)
                {
                    if (snap.State == "offline" || snap.State == "error")
                    {
                        var detail = string.IsNullOrEmpty(snap.Error) ? "" : (" (" + snap.Error + ")");
                        _updatesInlineError = L("检查更新失败（网络不可达）" + detail + "，请检查代理或稍后重试。", "Update check failed (offline)" + detail + ". Check proxy or retry later.");
                        SetStatus("检查更新失败（网络不可达），可稍后重试或配置代理/加速。", "Update check failed (offline). Retry later or configure proxy/mirror.");
                    }
                    else if (!string.IsNullOrEmpty(snap.DlssnrSourceError) || !string.IsNullOrEmpty(snap.CameraFiltersSourceError))
                    {
                        _updatesInlineError = L("自定义组件更新源检查失败，请检查设置中的更新源配置。", "Custom component source check failed; review update sources in Settings.");
                        SetStatus("自定义组件更新源检查失败，请检查设置中的更新源配置。", "Custom component source check failed; review update sources in Settings.");
                    }
                    else if (snap.LauncherUpdateAvailable && !string.IsNullOrEmpty(snap.LauncherLatestVersion))
                        SetStatus("发现新版 v" + snap.LauncherLatestVersion + "，可在设置中一键更新。", "New version v" + snap.LauncherLatestVersion + " available in Settings.");
                    else
                        SetStatus("启动器已是最新版本。", "Launcher is up to date.");
                }
            }
            catch (Exception ex)
            {
                if (!silent && !_window.Dispatcher.HasShutdownStarted)
                {
                    _updatesInlineError = L("检查更新失败：" + ex.Message, "Update check failed: " + ex.Message);
                    SetStatus("检查更新失败。", "Update check failed.");
                }
            }
            finally
            {
                _updatesChecking = false;
                if (!_window.Dispatcher.HasShutdownStarted) RefreshUpdatesUi();
            }
        }

        void ShowUpdatesDirReadOnlyDialog()
        {
            var dir = _updates != null ? Path.GetDirectoryName(_updates.UpdatesDir) : NormalPackageRoot;
            if (string.IsNullOrEmpty(dir)) dir = NormalPackageRoot;
            var msg = L(
                "当前启动器所在目录不可写入：\n" + dir + "\n\n无法在此保存组件更新。建议将整个启动器文件夹移动到其他可写位置（例如 D 盘或非系统受保护目录）后再尝试更新组件。",
                "The launcher folder is not writable:\n" + dir + "\n\nComponent updates cannot be saved here. Move the launcher folder to a writable location (for example, another drive outside Program Files) and try again.");
            DialogTheme.Show(_window, msg, L("目录不可写入", "Folder Not Writable"), MessageBoxButton.OK, MessageBoxImage.Warning);
            SetStatus("当前启动器目录不可写入，请将启动器文件夹移动到其他位置后再试。", "Launcher folder is read-only. Move it to a writable location and retry.");
        }

        internal static bool IsTargetUpdateAvailable(UpdateStatusSnapshot snap, string target)
        {
            if (snap == null || string.IsNullOrEmpty(target)) return false;
            if (target == "dlssnr") return snap.DlssnrUpdateAvailable;
            if (target == "openrr") return snap.OpenRrUpdateAvailable;
            if (target == "opensr") return snap.OpenSrUpdateAvailable;
            if (target == "cameraFilters") return snap.CameraFiltersUpdateAvailable;
            if (target == "rtxRemixMc") return snap.RtxMcUpdateAvailable;
            if (target == "redrt") return snap.RedRtUpdateAvailable;
            if (target == "optipatcher") return snap.OptiPatcherUpdateAvailable;
            if (target == "presetsOverlay") return snap.PresetsUpdateAvailable;
            if (target == "launcherOverrides") return snap.OverridesUpdateAvailable;
            return false;
        }

        internal static bool ShouldForceCheckOnRowAction(UpdateStatusSnapshot snap, string target)
        {
            if (snap == null || snap.CheckedAt <= 0 || snap.State != "ok") return true;
            if (target == "all" || target == "optipatcher") return true;
            return !IsTargetUpdateAvailable(snap, target);
        }

        async void RunApplyUpdateAsync(string target)
        {
            if (CancelUpdate(target)) return;
            if (_updates == null || _updatesChecking || !string.IsNullOrEmpty(_updatesBusyTarget) || _writeBusy) return;
            var forceCheck = ShouldForceCheckOnRowAction(_lastUpdateSnapshot, target);
            _updatesBusyTarget = target;
            _updateCancellation = new CancellationTokenSource();
            var cancellation = _updateCancellation.Token;
            _updatesActiveItem = target == "all" ? "" : target;
            _updatesDlReceived = 0;
            _updatesDlTotal = -1;
            _updatesDlStageZh = "";
            _updatesDlStageEn = "";
            _updatesInlineError = "";
            RefreshUpdatesUi();
            try
            {
                var proxy = CurrentUpdateProxy();
                var snapAfterCheck = await _updates.CheckAsync(forceCheck, EffectiveIncludePrerelease, _githubMirror, _packageRoot, _recommendations, proxy);
                if (_window.Dispatcher.HasShutdownStarted) return;
                _lastUpdateSnapshot = snapAfterCheck;
                cancellation.ThrowIfCancellationRequested();
                if (forceCheck &&
                    (snapAfterCheck.State == "offline" || snapAfterCheck.State == "error") &&
                    (target == "all" || !IsTargetUpdateAvailable(snapAfterCheck, target)))
                {
                    var detail = string.IsNullOrEmpty(snapAfterCheck.Error) ? "" : (" (" + snapAfterCheck.Error + ")");
                    _updatesInlineError = L("检查更新失败（网络不可达）" + detail + "，请检查代理或稍后重试。", "Update check failed (offline)" + detail + ". Check proxy or retry later.");
                    SetStatus("检查更新失败（网络不可达），可稍后重试或配置代理/加速。", "Update check failed (offline). Retry later or configure proxy/mirror.");
                    return;
                }

                if (target == "all")
                {
                    var snapBefore = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
                    var targetList = new List<string>(new[] { "dlssnr", "openrr", "opensr", "cameraFilters", "rtxRemixMc", "presetsOverlay", "launcherOverrides", "optipatcher" });
                    if (!string.IsNullOrEmpty(snapBefore.RedRtRemoteVersion)) targetList.Add("redrt");
                    var targets = targetList.ToArray();
                    var applied = 0;
                    string lastErr = "";
                    string lastErrTarget = "";
                    bool hitReadOnly = false;
                    for (var i = 0; i < targets.Length; i++)
                    {
                        _updateCommitting = false;
                        var curTarget = targets[i];
                        _updatesActiveItem = curTarget;
                        _updatesDlReceived = 0;
                        _updatesDlTotal = -1;
                        _updatesDlStageZh = "";
                        _updatesDlStageEn = "";
                        if (!_window.Dispatcher.HasShutdownStarted) RefreshUpdatesUi();
                        try
                        {
                            if (await _updates.ApplyTargetAsync(curTarget, _githubMirror, _packageRoot, _recommendations, proxy,
                                delegate(long got, long tot) { ReportUpdateDownloadProgress(curTarget, got, tot); }, cancellation, BeginUpdateCommit,
                                delegate(string sz, string se) { ReportUpdateDownloadStage(curTarget, sz, se); }))
                            {
                                applied++;
                                if (curTarget == "redrt") TrySyncInstalledRedRtAfterUpdate();
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            if (applied > 0) OnHotUpdateStateChanged();
                            throw;
                        }
                        catch (UnauthorizedAccessException)
                        {
                            hitReadOnly = true;
                            break;
                        }
                        catch (Exception ex) { lastErr = ex.Message; lastErrTarget = curTarget; }
                    }
                    if (_recommendations != null && !hitReadOnly)
                    {
                        try { await _recommendations.RefreshAsync(_updates, CurrentUpdateProxy()); } catch { }
                    }
                    if (applied > 0 || !hitReadOnly) OnHotUpdateStateChanged();
                    if (hitReadOnly && !_window.Dispatcher.HasShutdownStarted)
                        ShowUpdatesDirReadOnlyDialog();
                    else if (applied > 0 && string.IsNullOrEmpty(lastErr))
                        SetStatus("更新完成（已更新 " + applied.ToString(CultureInfo.InvariantCulture) + " 项）。", "Updated " + applied.ToString(CultureInfo.InvariantCulture) + " item(s).");
                    else if (applied > 0 && !string.IsNullOrEmpty(lastErr))
                    {
                        _updatesInlineError = L("部分组件更新失败（" + lastErrTarget + "）：" + lastErr, "Partial update failure (" + lastErrTarget + "): " + lastErr);
                        SetStatus("已更新 " + applied.ToString(CultureInfo.InvariantCulture) + " 项，但 " + lastErrTarget + " 失败：" + lastErr,
                            "Updated " + applied.ToString(CultureInfo.InvariantCulture) + " item(s), but " + lastErrTarget + " failed: " + lastErr);
                    }
                    else if (!string.IsNullOrEmpty(lastErr))
                    {
                        _updatesInlineError = L("更新失败（" + lastErrTarget + "）：" + lastErr, "Update failed (" + lastErrTarget + "): " + lastErr);
                        SetStatus("更新失败：" + lastErr, "Update failed: " + lastErr);
                    }
                    else
                        SetStatus("所有组件与资料均已是最新。", "All components & data are up to date.");
                }
                else
                {
                    var changed = await _updates.ApplyTargetAsync(target, _githubMirror, _packageRoot, _recommendations, proxy,
                        delegate(long got, long tot) { ReportUpdateDownloadProgress(target, got, tot); }, cancellation, BeginUpdateCommit,
                        delegate(string sz, string se) { ReportUpdateDownloadStage(target, sz, se); });
                    if (target == "redrt" && changed) TrySyncInstalledRedRtAfterUpdate();
                    if (target == "launcherOverrides" && _recommendations != null)
                    {
                        try
                        {
                            var outcome = await _recommendations.RefreshAsync(_updates, CurrentUpdateProxy());
                            if (!string.IsNullOrEmpty(outcome) && outcome.StartsWith("updated:", StringComparison.OrdinalIgnoreCase)) changed = true;
                        }
                        catch { }
                    }
                    if (_window.Dispatcher.HasShutdownStarted) return;
                    OnHotUpdateStateChanged();
                    if (changed)
                        SetStatus("已更新并验证 SHA-256。", "Updated and verified with SHA-256.");
                    else
                        SetStatus("当前已是最新版本。", "Already up to date.");
                }
            }
            catch (OperationCanceledException)
            {
                ReportUpdateCancelled();
            }
            catch (UnauthorizedAccessException)
            {
                if (!_window.Dispatcher.HasShutdownStarted)
                    ShowUpdatesDirReadOnlyDialog();
            }
            catch (PathTooLongException ex)
            {
                if (!_window.Dispatcher.HasShutdownStarted)
                {
                    _updatesInlineError = L(
                        "更新失败：" + ex.Message + "（建议将启动器目录移动到更短的路径，例如 D:\\RedOtter）",
                        "Update failed: " + ex.Message + " (Try moving the launcher folder to a shorter path, e.g. D:\\RedOtter.)");
                    SetStatus(
                        "更新失败：" + ex.Message + "（建议将启动器目录移动到更短的路径，例如 D:\\RedOtter）",
                        "Update failed: " + ex.Message + " (Try moving the launcher folder to a shorter path, e.g. D:\\RedOtter.)");
                }
            }
            catch (Exception ex)
            {
                if (!_window.Dispatcher.HasShutdownStarted)
                {
                    _updatesInlineError = L("更新失败：" + ex.Message, "Update failed: " + ex.Message);
                    SetStatus("更新失败：" + ex.Message, "Update failed: " + ex.Message);
                }
            }
            finally
            {
                _updateCancellation.Dispose();
                _updateCancellation = null;
                _updateCommitting = false;
                _updatesBusyTarget = "";
                _updatesActiveItem = "";
                _updatesDlReceived = 0;
                _updatesDlTotal = -1;
                _updatesDlStageZh = "";
                _updatesDlStageEn = "";
                if (!_window.Dispatcher.HasShutdownStarted)
                {
                    _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
                    RefreshUpdatesUi();
                    RefreshStorageSizesAsync();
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
            RefreshStorageSizesAsync();
            SetStatus("已还原为随包自带版本。", "Restored bundled version.");
        }

        void TrySyncInstalledRedRtAfterUpdate()
        {
            if (_updates == null) return;
            var activeDir = _updates.ResolveActiveRedRtDir();
            if (string.IsNullOrEmpty(activeDir)) return;
            var status = RedRtDiagnostics.InspectLayerStatus(_packageRoot, activeDir);
            if (!status.LayerFilesPresent) return;
            try
            {
                RedRtDiagnostics.InstallOrUpdateLayer(activeDir);
                AppendLog("redrt: synced updated Vulkan layer to " + status.InstalledDir);
            }
            catch (Exception ex)
            {
                AppendLog("redrt: staged update; global layer sync skipped (" + ex.Message + ")");
            }
        }

        void OnHotUpdateStateChanged()
        {
            InvalidateOptiPatcherCache();
            if (!_writeBusy && _targetMutex == null && _window.OwnedWindows.Count == 0)
            {
                UpdateProxyRecommendation();
                UpdatePresetLibraryButtonLabel(!IniBusy());
                RefreshModelImportBar();
                RefreshPackageComparisons(_packageRoot, true);
                RefreshRedRtCard();
            }
        }

        async Task TryRefreshOverridesAlongsideWikiAsync()
        {
            if (_updates == null || _recommendations == null || LauncherUpdateManager.IsNetworkDisabled() ||
                _updatesChecking || !string.IsNullOrEmpty(_updatesBusyTarget) || _writeBusy) return;
            _updatesBusyTarget = "launcherOverrides";
            RefreshUpdatesUi();
            try
            {
                var proxy = CurrentUpdateProxy();
                await _updates.CheckAsync(false, EffectiveIncludePrerelease, _githubMirror, _packageRoot, _recommendations, proxy);
                var snap = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
                if (snap.OverridesUpdateAvailable)
                    await _updates.ApplyTargetAsync("launcherOverrides", _githubMirror, _packageRoot, _recommendations, proxy);
                _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            }
            catch { }
            finally
            {
                _updatesBusyTarget = "";
                if (!_window.Dispatcher.HasShutdownStarted) RefreshUpdatesUi();
            }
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
            var isCustomProxy = _proxyMode == "http" || _proxyMode == "https" || _proxyMode == "socks4" || _proxyMode == "socks5";
            var netCustom = isCustomProxy || hasMirror;
            if (_updatesMirrorBadge != null)
            {
                var proxyTag = isCustomProxy ? _proxyMode.ToUpperInvariant() : (_proxyMode == "direct" ? L("直连", "Direct") : L("跟随系统", "System"));
                _updatesMirrorBadge.Text = (isCustomProxy && hasMirror)
                    ? (proxyTag + " · " + L("镜像", "Mirror"))
                    : (hasMirror ? L("镜像", "Mirror") : proxyTag);
                _updatesMirrorBadge.Foreground = LauncherTheme.Brush(netCustom ? "ThemeInk" : "ThemeFaint");
                _updatesMirrorBadge.FontWeight = netCustom ? FontWeights.Medium : FontWeights.Normal;
            }
            if (_updatesMirrorConnDot != null)
                _updatesMirrorConnDot.Visibility = netCustom ? Visibility.Visible : Visibility.Collapsed;
            if (_updatesMirrorBadgePill != null)
            {
                _updatesMirrorBadgePill.Background = netCustom ? LauncherTheme.Brush("ThemeSubtle") : Brushes.Transparent;
                _updatesMirrorBadgePill.Padding = netCustom ? new Thickness(8, 2, 8, 2) : new Thickness(0);
            }
            if (_updatesMirrorClear != null)
                _updatesMirrorClear.Visibility = hasMirror ? Visibility.Visible : Visibility.Collapsed;
            if (_updatesMirrorHint != null)
            {
                switch (_updatesMirrorHintKind)
                {
                    case "proxy_saved":
                        _updatesMirrorHint.Text = L("已保存更新代理设置。", "Update proxy saved.");
                        break;
                    case "invalid_proxy":
                        _updatesMirrorHint.Text = L("请输入有效的代理主机和端口 (1–65535)。", "Enter a valid proxy host and port (1–65535).");
                        break;
                    case "saved":
                        _updatesMirrorHint.Text = L("已保存加速前缀，仅用于清单中带 SHA-256 的文件。", "Mirror saved. Used only for files with SHA-256 hashes from the update manifest.");
                        break;
                    case "direct":
                        _updatesMirrorHint.Text = L("已恢复直连 GitHub，仍强制执行 SHA-256 校验。", "Switched back to direct GitHub.");
                        break;
                    case "cleared":
                        _updatesMirrorHint.Text = L("已清空加速前缀，恢复直连 GitHub。", "Mirror cleared; using direct GitHub.");
                        break;
                    case "invalid":
                        _updatesMirrorHint.Text = L("加速前缀仅支持公网 https:// 域名（不支持内网地址或 HTTP）。", "Mirror must be a public https:// host.");
                        break;
                    default:
                        _updatesMirrorHint.Text = L("更新清单从源站获取；加速前缀仅用于清单中带 SHA-256 的文件。", "Update manifests come from the source. The mirror is used only for files with SHA-256 hashes from the manifest.");
                        break;
                }
            }
        }

        void ApplyRowUpdateButtonStyle(Button btn, bool avail)
        {
            if (btn == null) return;
            if (avail)
            {
                btn.ClearValue(Button.BackgroundProperty);
                btn.ClearValue(Button.BorderBrushProperty);
                btn.ClearValue(Button.ForegroundProperty);
                btn.FontWeight = FontWeights.Medium;
            }
            else
            {
                btn.Background = Brushes.Transparent;
                btn.BorderBrush = LauncherTheme.Brush("ThemeHairline");
                btn.Foreground = LauncherTheme.Brush("ThemeFaint");
                btn.FontWeight = FontWeights.Normal;
            }
        }

        void SetPlainUpdateMeta(TextBlock tb, string text)
        {
            if (tb == null) return;
            tb.Inlines.Clear();
            tb.Foreground = LauncherTheme.Brush("ThemeMuted");
            tb.FontWeight = FontWeights.Normal;
            tb.Text = text ?? "";
        }

        void SetTwoToneUpdateMeta(TextBlock tb, string prefix, string target)
        {
            if (tb == null) return;
            tb.Inlines.Clear();
            tb.Inlines.Add(new Run(prefix ?? "") { Foreground = LauncherTheme.Brush("ThemeFaint") });
            var dot = new Ellipse
            {
                Width = 5,
                Height = 5,
                Fill = LauncherTheme.Brush("ThemeUpdateDot"),
                Margin = new Thickness(5, 0, 5, 1),
                VerticalAlignment = VerticalAlignment.Center
            };
            tb.Inlines.Add(new InlineUIContainer(dot) { BaselineAlignment = BaselineAlignment.Center });
            tb.Inlines.Add(new Run(target ?? "")
            {
                Foreground = LauncherTheme.Brush("ThemeInk"),
                FontWeight = FontWeights.Medium
            });
        }

        void RefreshInlinePill(Button pill, bool show, string text)
        {
            if (pill == null) return;
            if (show && !string.IsNullOrEmpty(text))
            {
                pill.Content = text;
                pill.ToolTip = L("有可用更新 · 点击打开设置", "Update available · Open Settings");
                pill.Visibility = Visibility.Visible;
            }
            else
            {
                pill.Visibility = Visibility.Collapsed;
            }
        }

        string CurrentBundledVersion(string component)
        {
            if (_updates != null) return _updates.GetBundledVersion(component, _packageRoot);
            if (string.Equals(component, "dlssnr", StringComparison.OrdinalIgnoreCase)) return BundledVersions.Dlssnr;
            if (string.Equals(component, "openrr", StringComparison.OrdinalIgnoreCase)) return BundledVersions.OpenRr;
            if (string.Equals(component, "opensr", StringComparison.OrdinalIgnoreCase)) return BundledVersions.OpenSr;
            if (string.Equals(component, "cameraFilters", StringComparison.OrdinalIgnoreCase)) return BundledVersions.CameraFilters;
            if (string.Equals(component, "rtxRemixMc", StringComparison.OrdinalIgnoreCase)) return BundledVersions.RtxRemixMc;
            if (string.Equals(component, "redrt", StringComparison.OrdinalIgnoreCase)) return BundledVersions.RedRt;
            return "";
        }

        static string FormatSourceTag(string src)
        {
            if (string.IsNullOrEmpty(src)) return "";
            if (string.Equals(src, "gitlab", StringComparison.OrdinalIgnoreCase)) return "GitLab";
            if (string.Equals(src, "upstream", StringComparison.OrdinalIgnoreCase)) return "D-PhoebeFOX";
            if (string.Equals(src, "theautomatic", StringComparison.OrdinalIgnoreCase)) return "TheAutomatic";
            Uri u;
            if (Uri.TryCreate(src, UriKind.Absolute, out u)) return u.Host;
            return src;
        }

        void RefreshUpdatesSourcesControls()
        {
            var hasManifest = !string.IsNullOrEmpty(_updateManifestUrl);
            var hasDnr = !string.IsNullOrEmpty(_dlssnrUpdateSource);
            var hasCf = !string.IsNullOrEmpty(_cameraFiltersUpdateSource);
            var nCustom = (hasManifest ? 1 : 0) + (hasDnr ? 1 : 0) + (hasCf ? 1 : 0);

            if (_updatesSourcesBadge != null)
            {
                _updatesSourcesBadge.Text = nCustom == 0 ? L("默认源", "Default") : L("已自定义 (" + nCustom.ToString(CultureInfo.InvariantCulture) + ")", "Custom (" + nCustom.ToString(CultureInfo.InvariantCulture) + ")");
                _updatesSourcesBadge.Foreground = LauncherTheme.Brush(nCustom > 0 ? "ThemeInk" : "ThemeFaint");
                _updatesSourcesBadge.FontWeight = nCustom > 0 ? FontWeights.Medium : FontWeights.Normal;
            }
            if (_updatesSourcesReset != null)
                _updatesSourcesReset.Visibility = nCustom > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_updatesSourcesSave != null) _updatesSourcesSave.Content = L("保存并检查", "Save & check");
            if (_updatesSourcesReset != null) _updatesSourcesReset.Content = L("恢复默认", "Reset default");
            if (_updatesSourcesHint != null)
            {
                if (_updatesSourcesHintKind == "invalid")
                    _updatesSourcesHint.Text = L("无效的更新源地址：" + _updatesSourcesLastError, "Invalid update source URL: " + _updatesSourcesLastError);
                else if (_updatesSourcesHintKind == "saved")
                    _updatesSourcesHint.Text = L("已保存更新源配置并重新检查；自定义 manifest 将禁用启动器一键自更新。", "Update sources saved and checked. Custom manifests disable in-app launcher self-updates.");
                else if (_updatesSourcesHintKind == "reset")
                    _updatesSourcesHint.Text = L("已恢复默认官方更新源。", "Restored default official update sources.");
                else
                    _updatesSourcesHint.Text = L("可为 mochizuki / CameraFilters 指定 GitHub 或 GitLab 分支（dlssnr 自动优先极速精简包并兜底完整包），或填写社区托管的 manifest.json。", "Override mochizuki / CameraFilters with any GitHub or GitLab repo (dlssnr prefers slim packages and falls back to full), or set a community manifest.json.");
            }
        }

        void RefreshUpdatesUi()
        {
            if (_updates == null) return;
            var zh = _language == "zh";
            var snap = _lastUpdateSnapshot ?? _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            UpdateCommunityPresetsButton(snap.CommunityPresets);
            var disabled = _updatesChecking || !string.IsNullOrEmpty(_updatesBusyTarget) || _writeBusy;

            SetLabel("UpdatesSectionHeading", "更新与在线资料", "Updates & Online Data");
            SetLabel("UpdatesLauncherLabel", "启动器", "Launcher");
            SetLabel("UpdatesHotHeading", "组件与在线资料", "Components & online data");
            SetLabel("UpdatesDlssnrTitle", "mochizuki", "mochizuki");
            SetLabel("UpdatesOpenRrTitle", "OtterRR", "OtterRR");
            SetLabel("UpdatesOpenSrTitle", "OpenSR", "OpenSR");
            SetLabel("UpdatesCameraFiltersTitle", "CameraFilters", "CameraFilters");
            SetLabel("UpdatesRtxMcTitle", "RTX Remix Minecraft", "RTX Remix Minecraft");
            SetLabel("UpdatesRedRtTitle", "RedRT 光追层（RTX Remix 专用）", "RedRT RT Layer (RTX Remix)");
            SetLabel("UpdatesPresetsTitle", "推荐预设 (Al菲比)", "Curated Presets (Al菲比)");
            SetLabel("UpdatesOverridesTitle", "游戏代理与兼容规则", "Game Proxy & Compat Rules");
            SetLabel("UpdatesOptiPatcherTitle", "OptiPatcher", "OptiPatcher");
            SetLabel("UpdatesAlertsLabel", "更新提醒项目", "Update alerts");
            SetLabel("UpdatesMirrorLabel", "网络代理与加速（可选）", "Proxy & mirror (optional)");
            SetLabel("UpdatesProxyLabel", "代理协议", "Proxy protocol");
            SetLabel("UpdatesMirrorSubLabel", "GitHub 加速前缀（可选）", "GitHub mirror (optional)");
            SetLabel("UpdatesSourcesLabel", "更新源与自定义清单（高级）", "Update sources (advanced)");
            SetLabel("UpdatesManifestLabel", "自定义 manifest.json URL（留空使用官方清单）", "Custom manifest.json URL (blank for official)");
            SetLabel("UpdatesDlssnrSourceLabel", "mochizuki 更新源（优先精简包，兜底完整包）", "mochizuki source (prefers slim, falls back to full)");
            SetLabel("UpdatesCfSourceLabel", "CameraFilters 更新源", "CameraFilters source");
            PopulateDlssnrSourceCombo(ComboSourceKey(_updatesDlssnrSourceCombo, DlssnrSourceKeys, _dlssnrUpdateSource));
            PopulateCfSourceCombo(ComboSourceKey(_updatesCfSourceCombo, CfSourceKeys, _cameraFiltersUpdateSource));

            if (_autoCheckUpdatesToggle != null) _autoCheckUpdatesToggle.Content = L("启动时检查更新", "Check for updates on startup");
            if (_includePrereleaseToggle != null) _includePrereleaseToggle.Content = L("包含预览版", "Include pre-releases");
            if (_notifyLauncherCheck != null) _notifyLauncherCheck.Content = L("启动器本体", "Launcher");
            if (_notifyDataCheck != null) _notifyDataCheck.Content = L("预设库与热更资料", "Presets & online data");
            if (_notifyDlssnrCheck != null) _notifyDlssnrCheck.Content = "mochizuki";
            if (_notifyOpenRrCheck != null) _notifyOpenRrCheck.Content = "OtterRR";
            if (_notifyOpenSrCheck != null) _notifyOpenSrCheck.Content = "OpenSR";
            if (_notifyCameraFiltersCheck != null) _notifyCameraFiltersCheck.Content = "CameraFilters";
            if (_updatesAlertsHint != null)
                _updatesAlertsHint.Text = L("启动器更新提示在顶部栏，组件与预设仅在主界面对应项旁轻提示。", "Launcher alerts appear in the top bar; component hints appear inline beside each item.");
            if (_updatesAlertsBadge != null)
            {
                var nOn = (_notifyLauncher ? 1 : 0) + (_notifyData ? 1 : 0) + (_notifyDlssnr ? 1 : 0) + (_notifyOpenRr ? 1 : 0) + (_notifyOpenSr ? 1 : 0) + (_notifyCameraFilters ? 1 : 0);
                _updatesAlertsBadge.Text = nOn == 6 ? L("全部开启", "All on") : nOn == 0 ? L("已关闭", "Off") : L("已选 " + nOn.ToString(CultureInfo.InvariantCulture) + "/6", nOn.ToString(CultureInfo.InvariantCulture) + "/6 on");
            }

            var availCount =
                (snap.DlssnrUpdateAvailable ? 1 : 0) +
                (snap.OpenRrUpdateAvailable ? 1 : 0) +
                (snap.OpenSrUpdateAvailable ? 1 : 0) +
                (snap.CameraFiltersUpdateAvailable ? 1 : 0) +
                (snap.RtxMcUpdateAvailable ? 1 : 0) +
                (snap.RedRtUpdateAvailable ? 1 : 0) +
                (snap.PresetsUpdateAvailable ? 1 : 0) +
                (snap.OverridesUpdateAvailable ? 1 : 0) +
                (snap.OptiPatcherUpdateAvailable ? 1 : 0);

            var showCta = snap.LauncherUpdateAvailable && !string.IsNullOrEmpty(snap.LauncherLatestVersion);
            var busySelf = _updatesBusyTarget == "launcher";

            if (_updatesAllButton != null)
            {
                var allBase = L("全部更新", "Update all");
                _updatesAllButton.Content = _updatesBusyTarget == "all"
                    ? L("取消", "Cancel")
                    : (availCount > 0 ? allBase + " (" + availCount.ToString(CultureInfo.InvariantCulture) + ")" : allBase);
                _updatesAllButton.IsEnabled = !disabled || CanCancelUpdate("all");
                if (!showCta && availCount > 0)
                {
                    _updatesAllButton.Background = LauncherTheme.Brush("ThemeInk");
                    _updatesAllButton.BorderBrush = LauncherTheme.Brush("ThemeInk");
                    _updatesAllButton.Foreground = LauncherTheme.Brush("ThemeOnInk");
                    _updatesAllButton.FontWeight = FontWeights.SemiBold;
                }
                else
                {
                    _updatesAllButton.Background = Brushes.Transparent;
                    _updatesAllButton.BorderBrush = LauncherTheme.Brush("ThemeBorder");
                    _updatesAllButton.Foreground = LauncherTheme.Brush(availCount > 0 ? "ThemeInk" : "ThemeMuted");
                    _updatesAllButton.FontWeight = FontWeights.Medium;
                }
            }
            if (_updatesProxySave != null) _updatesProxySave.Content = L("保存", "Save");
            if (_updatesMirrorSave != null) _updatesMirrorSave.Content = L("保存", "Save");
            if (_updatesMirrorClear != null) _updatesMirrorClear.Content = L("清空", "Clear");
            PopulateProxyModeCombo(SelectedProxyModeInCombo());

            if (_updatesCurrentVer != null)
                _updatesCurrentVer.Text = "v" + (string.IsNullOrEmpty(snap.CurrentVersion) ? "—" : snap.CurrentVersion);

            // Topbar pill: strictly Launcher-only + respects _notifyLauncher (6px Cobalt dot is in XAML template)
            if (_updateAvailablePill != null)
            {
                if (_notifyLauncher && snap.LauncherUpdateAvailable && !string.IsNullOrEmpty(snap.LauncherLatestVersion))
                {
                    _updateAvailablePill.Content = "v" + snap.LauncherLatestVersion;
                    _updateAvailablePill.ToolTip = L("发现新版 v" + snap.LauncherLatestVersion + " · 点击查看更新", "Update v" + snap.LauncherLatestVersion + " · Click to view");
                    _updateAvailablePill.Visibility = Visibility.Visible;
                }
                else
                {
                    _updateAvailablePill.Visibility = Visibility.Collapsed;
                }
            }

            // Main-page component active version labels + neutral inline component pills (5px Cobalt dot is in InlineUpdatePill style)
            var dnrActVer = !string.IsNullOrEmpty(snap.DlssnrActiveVersion) ? snap.DlssnrActiveVersion : CurrentBundledVersion("dlssnr");
            var orrActVer = !string.IsNullOrEmpty(snap.OpenRrActiveVersion) ? snap.OpenRrActiveVersion : CurrentBundledVersion("openrr");
            var osrActVer = !string.IsNullOrEmpty(snap.OpenSrActiveVersion) ? snap.OpenSrActiveVersion : CurrentBundledVersion("opensr");
            var cfActVer = !string.IsNullOrEmpty(snap.CameraFiltersActiveVersion) ? snap.CameraFiltersActiveVersion : CurrentBundledVersion("cameraFilters");
            if (_mochiCheck != null) _mochiCheck.Content = "mochizuki " + dnrActVer;
            if (_openRrToggle != null) _openRrToggle.Content = "OtterRR " + orrActVer;
            if (_openSrToggle != null) _openSrToggle.Content = "OpenSR " + osrActVer;
            if (_cameraFiltersToggle != null) _cameraFiltersToggle.Content = "CameraFilters " + cfActVer;
            RefreshInlinePill(_mochiUpdatePill, _notifyDlssnr && snap.DlssnrUpdateAvailable && !string.IsNullOrEmpty(snap.DlssnrRemoteVersion), snap.DlssnrRemoteVersion);
            RefreshInlinePill(_openRrUpdatePill, _notifyOpenRr && snap.OpenRrUpdateAvailable && !string.IsNullOrEmpty(snap.OpenRrRemoteVersion), snap.OpenRrRemoteVersion);
            RefreshInlinePill(_openSrUpdatePill, _notifyOpenSr && snap.OpenSrUpdateAvailable && !string.IsNullOrEmpty(snap.OpenSrRemoteVersion), snap.OpenSrRemoteVersion);
            RefreshInlinePill(_cameraFiltersUpdatePill, _notifyCameraFilters && snap.CameraFiltersUpdateAvailable && !string.IsNullOrEmpty(snap.CameraFiltersRemoteVersion), snap.CameraFiltersRemoteVersion);
            RefreshInlinePill(_rtxMcUpdatePill, _notifyData && snap.RtxMcUpdateAvailable && !string.IsNullOrEmpty(snap.RtxMcRemoteVersion), snap.RtxMcRemoteVersion);
            RefreshInlinePill(_optiPatcherUpdatePill, _notifyData && snap.OptiPatcherUpdateAvailable, L("可更新", "Update"));
            RefreshInlinePill(_presetUpdatePill, _notifyData && snap.PresetsUpdateAvailable, L("新预设", "New"));

            // Zone 1 status pill (Refined Option B: neutral capsule + 5px Cobalt dot)
            if (_updatesStatusBadge != null && _updatesStatusText != null)
            {
                var showDot = false;
                if (_updatesChecking)
                {
                    _updatesStatusBadge.Background = LauncherTheme.Brush("ThemeSubtle");
                    _updatesStatusBadge.BorderBrush = Brushes.Transparent;
                    _updatesStatusText.Foreground = LauncherTheme.Brush("ThemeMuted");
                    _updatesStatusText.Text = L("检查中…", "Checking…");
                }
                else if (busySelf || showCta)
                {
                    showDot = true;
                    _updatesStatusBadge.Background = LauncherTheme.Brush("ThemeSubtle");
                    _updatesStatusBadge.BorderBrush = LauncherTheme.Brush("ThemeBorder");
                    _updatesStatusText.Foreground = LauncherTheme.Brush("ThemeInk");
                    var progress = busySelf ? FormatDownloadProgressShort(zh) : "";
                    _updatesStatusText.Text = busySelf
                        ? (string.IsNullOrEmpty(progress) ? L("正在下载…", "Downloading…") : L("下载 ", "DL ") + progress)
                        : "v" + snap.LauncherLatestVersion;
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
                    _updatesStatusBadge.Background = LauncherTheme.Brush("ThemeSubtle");
                    _updatesStatusBadge.BorderBrush = Brushes.Transparent;
                    _updatesStatusText.Foreground = LauncherTheme.Brush("ThemeMuted");
                    _updatesStatusText.Text = L("已是最新", "Up to date");
                }
                if (_updatesStatusDot != null)
                    _updatesStatusDot.Visibility = showDot ? Visibility.Visible : Visibility.Collapsed;
            }

            if (_updatesMetaText != null)
            {
                var rawSummary = zh
                    ? (!string.IsNullOrEmpty(snap.LauncherSummaryZh) ? snap.LauncherSummaryZh : snap.LauncherSummaryEn)
                    : (!string.IsNullOrEmpty(snap.LauncherSummaryEn) ? snap.LauncherSummaryEn : snap.LauncherSummaryZh);
                var cleanSummary = string.IsNullOrEmpty(rawSummary) ? "" : PrereleasePrefixRegex.Replace(rawSummary, "");
                var meta = (showCta && !string.IsNullOrEmpty(cleanSummary))
                    ? cleanSummary
                    : FormatRelativeChecked(snap.CheckedAt, zh);
                _updatesMetaText.Text = meta;
                _updatesMetaText.ToolTip = (showCta && !string.IsNullOrEmpty(rawSummary)) ? ("v" + snap.LauncherLatestVersion + ": " + rawSummary) : meta;
            }

            // Section header Check button (always visible & anchored cleanly at top-right of Updates section)
            if (_updatesCheckButton != null)
            {
                _updatesCheckButton.Content = _updatesChecking ? L("检查中…", "Checking…") : L("检查更新", "Check");
                _updatesCheckButton.ToolTip = L("重新检查启动器与组件更新", "Check for launcher & component updates");
                _updatesCheckButton.Visibility = Visibility.Visible;
                _updatesCheckButton.IsEnabled = !disabled;
            }
            if (_updatesRecheckButton != null)
                _updatesRecheckButton.Visibility = Visibility.Collapsed;

            // Solo Monochrome Ink primary CTA in Zone 1
            if (_updatesDownloadButton != null)
            {
                _updatesDownloadButton.Content = busySelf
                    ? BusyButtonLabel("launcher", showCta, zh)
                    : (snap.LauncherCanSelfUpdate ? L("立即更新", "Update now") : L("前往下载", "Download"));
                _updatesDownloadButton.Visibility = busySelf || showCta ? Visibility.Visible : Visibility.Collapsed;
                _updatesDownloadButton.IsEnabled = !disabled || CanCancelUpdate("launcher");
            }
            if (_updatesErrorBanner != null && _updatesErrorText != null)
            {
                var hasErr = !string.IsNullOrEmpty(_updatesInlineError);
                _updatesErrorBanner.Visibility = hasErr ? Visibility.Visible : Visibility.Collapsed;
                _updatesErrorText.Text = hasErr ? _updatesInlineError : "";
            }

            // Zone 3 Row 1: mochizuki
            if (_updatesDlssnrMeta != null)
            {
                var dnrSrcTag = FormatSourceTag(!string.IsNullOrEmpty(snap.DlssnrConfiguredSource) ? snap.DlssnrConfiguredSource : snap.DlssnrActiveSource);
                var dnrSuffix = string.IsNullOrEmpty(dnrSrcTag) ? "" : " · " + dnrSrcTag;
                if (_updatesActiveItem == "dlssnr")
                {
                    SetPlainUpdateMeta(_updatesDlssnrMeta, FormatDownloadProgressMeta(zh));
                    _updatesDlssnrMeta.ToolTip = null;
                }
                else if (!string.IsNullOrEmpty(snap.DlssnrSourceError) && !string.IsNullOrEmpty(snap.DlssnrConfiguredSource))
                {
                    SetPlainUpdateMeta(_updatesDlssnrMeta, L("更新源错误" + dnrSuffix, "Source error" + dnrSuffix));
                    _updatesDlssnrMeta.ToolTip = snap.DlssnrSourceError;
                }
                else
                {
                    _updatesDlssnrMeta.ToolTip = string.IsNullOrEmpty(dnrSrcTag) ? null : LauncherUpdateManager.ResolveComponentRepoUrl("dlssnr", !string.IsNullOrEmpty(snap.DlssnrConfiguredSource) ? snap.DlssnrConfiguredSource : snap.DlssnrActiveSource);
                    if (snap.DlssnrUpdateAvailable && !string.IsNullOrEmpty(snap.DlssnrRemoteVersion))
                        SetTwoToneUpdateMeta(_updatesDlssnrMeta, snap.DlssnrActiveVersion + " →", snap.DlssnrRemoteVersion + dnrSuffix);
                    else if (snap.DlssnrHasOverride)
                        SetPlainUpdateMeta(_updatesDlssnrMeta, L("已热更新 " + snap.DlssnrActiveVersion + dnrSuffix, "Hot-updated " + snap.DlssnrActiveVersion + dnrSuffix));
                    else
                        SetPlainUpdateMeta(_updatesDlssnrMeta, L("内置 " + snap.DlssnrBundledVersion + dnrSuffix, "Bundled " + snap.DlssnrBundledVersion + dnrSuffix));
                }
            }
            if (_updatesDlssnrButton != null)
            {
                _updatesDlssnrButton.Content = BusyButtonLabel("dlssnr", snap.DlssnrUpdateAvailable, zh);
                _updatesDlssnrButton.IsEnabled = !disabled || CanCancelUpdate("dlssnr");
                ApplyRowUpdateButtonStyle(_updatesDlssnrButton, snap.DlssnrUpdateAvailable);
            }
            if (_updatesDlssnrReset != null)
            {
                _updatesDlssnrReset.Content = L("还原", "Reset");
                _updatesDlssnrReset.Visibility = snap.DlssnrHasOverride ? Visibility.Visible : Visibility.Collapsed;
                _updatesDlssnrReset.IsEnabled = !disabled;
            }

            // Zone 3 Row 2: OpenRR
            if (_updatesOpenRrMeta != null)
            {
                if (_updatesActiveItem == "openrr")
                    SetPlainUpdateMeta(_updatesOpenRrMeta, FormatDownloadProgressMeta(zh));
                else if (snap.OpenRrUpdateAvailable && !string.IsNullOrEmpty(snap.OpenRrRemoteVersion))
                    SetTwoToneUpdateMeta(_updatesOpenRrMeta, snap.OpenRrActiveVersion + " →", snap.OpenRrRemoteVersion);
                else if (snap.OpenRrHasOverride)
                    SetPlainUpdateMeta(_updatesOpenRrMeta, L("已热更新 " + snap.OpenRrActiveVersion, "Hot-updated " + snap.OpenRrActiveVersion));
                else
                    SetPlainUpdateMeta(_updatesOpenRrMeta, L("内置 " + snap.OpenRrBundledVersion, "Bundled " + snap.OpenRrBundledVersion));
            }
            if (_updatesOpenRrButton != null)
            {
                _updatesOpenRrButton.Content = BusyButtonLabel("openrr", snap.OpenRrUpdateAvailable, zh);
                _updatesOpenRrButton.IsEnabled = !disabled || CanCancelUpdate("openrr");
                ApplyRowUpdateButtonStyle(_updatesOpenRrButton, snap.OpenRrUpdateAvailable);
            }
            if (_updatesOpenRrReset != null)
            {
                _updatesOpenRrReset.Content = L("还原", "Reset");
                _updatesOpenRrReset.Visibility = snap.OpenRrHasOverride ? Visibility.Visible : Visibility.Collapsed;
                _updatesOpenRrReset.IsEnabled = !disabled;
            }

            // Zone 3 Row 3: OpenSR
            if (_updatesOpenSrMeta != null)
            {
                if (_updatesActiveItem == "opensr")
                    SetPlainUpdateMeta(_updatesOpenSrMeta, FormatDownloadProgressMeta(zh));
                else if (snap.OpenSrUpdateAvailable && !string.IsNullOrEmpty(snap.OpenSrRemoteVersion))
                    SetTwoToneUpdateMeta(_updatesOpenSrMeta, snap.OpenSrActiveVersion + " →", snap.OpenSrRemoteVersion);
                else if (snap.OpenSrHasOverride)
                    SetPlainUpdateMeta(_updatesOpenSrMeta, L("已热更新 " + snap.OpenSrActiveVersion, "Hot-updated " + snap.OpenSrActiveVersion));
                else
                    SetPlainUpdateMeta(_updatesOpenSrMeta, L("内置 " + snap.OpenSrBundledVersion, "Bundled " + snap.OpenSrBundledVersion));
            }
            if (_updatesOpenSrButton != null)
            {
                _updatesOpenSrButton.Content = BusyButtonLabel("opensr", snap.OpenSrUpdateAvailable, zh);
                _updatesOpenSrButton.IsEnabled = !disabled || CanCancelUpdate("opensr");
                ApplyRowUpdateButtonStyle(_updatesOpenSrButton, snap.OpenSrUpdateAvailable);
            }
            if (_updatesOpenSrReset != null)
            {
                _updatesOpenSrReset.Content = L("还原", "Reset");
                _updatesOpenSrReset.Visibility = snap.OpenSrHasOverride ? Visibility.Visible : Visibility.Collapsed;
                _updatesOpenSrReset.IsEnabled = !disabled;
            }

            // Zone 3 Row 3b: CameraFilters
            if (_updatesCameraFiltersMeta != null)
            {
                var cfSrcTag = FormatSourceTag(!string.IsNullOrEmpty(snap.CameraFiltersConfiguredSource) ? snap.CameraFiltersConfiguredSource : snap.CameraFiltersActiveSource);
                var cfSuffix = string.IsNullOrEmpty(cfSrcTag) ? "" : " · " + cfSrcTag;
                if (_updatesActiveItem == "cameraFilters")
                {
                    SetPlainUpdateMeta(_updatesCameraFiltersMeta, FormatDownloadProgressMeta(zh));
                    _updatesCameraFiltersMeta.ToolTip = null;
                }
                else if (!string.IsNullOrEmpty(snap.CameraFiltersSourceError) && !string.IsNullOrEmpty(snap.CameraFiltersConfiguredSource))
                {
                    SetPlainUpdateMeta(_updatesCameraFiltersMeta, L("更新源错误" + cfSuffix, "Source error" + cfSuffix));
                    _updatesCameraFiltersMeta.ToolTip = snap.CameraFiltersSourceError;
                }
                else
                {
                    _updatesCameraFiltersMeta.ToolTip = string.IsNullOrEmpty(cfSrcTag) ? null : LauncherUpdateManager.ResolveComponentRepoUrl("cameraFilters", !string.IsNullOrEmpty(snap.CameraFiltersConfiguredSource) ? snap.CameraFiltersConfiguredSource : snap.CameraFiltersActiveSource);
                    if (snap.CameraFiltersUpdateAvailable && !string.IsNullOrEmpty(snap.CameraFiltersRemoteVersion))
                        SetTwoToneUpdateMeta(_updatesCameraFiltersMeta, snap.CameraFiltersActiveVersion + " →", snap.CameraFiltersRemoteVersion + cfSuffix);
                    else if (snap.CameraFiltersHasOverride)
                        SetPlainUpdateMeta(_updatesCameraFiltersMeta, L("已热更新 " + snap.CameraFiltersActiveVersion + cfSuffix, "Hot-updated " + snap.CameraFiltersActiveVersion + cfSuffix));
                    else
                        SetPlainUpdateMeta(_updatesCameraFiltersMeta, L("内置 " + snap.CameraFiltersBundledVersion + cfSuffix, "Bundled " + snap.CameraFiltersBundledVersion + cfSuffix));
                }
            }
            if (_updatesCameraFiltersButton != null)
            {
                _updatesCameraFiltersButton.Content = BusyButtonLabel("cameraFilters", snap.CameraFiltersUpdateAvailable, zh);
                _updatesCameraFiltersButton.IsEnabled = !disabled || CanCancelUpdate("cameraFilters");
                ApplyRowUpdateButtonStyle(_updatesCameraFiltersButton, snap.CameraFiltersUpdateAvailable);
            }
            if (_updatesCameraFiltersReset != null)
            {
                _updatesCameraFiltersReset.Content = L("还原", "Reset");
                _updatesCameraFiltersReset.Visibility = snap.CameraFiltersHasOverride ? Visibility.Visible : Visibility.Collapsed;
                _updatesCameraFiltersReset.IsEnabled = !disabled;
            }

            // Zone 3 Row 3: RTX Remix Minecraft
            if (_updatesRtxMcMeta != null)
            {
                if (_updatesActiveItem == "rtxRemixMc")
                    SetPlainUpdateMeta(_updatesRtxMcMeta, FormatDownloadProgressMeta(zh));
                else if (snap.RtxMcUpdateAvailable && !string.IsNullOrEmpty(snap.RtxMcRemoteVersion))
                    SetTwoToneUpdateMeta(_updatesRtxMcMeta, snap.RtxMcActiveVersion + " →", snap.RtxMcRemoteVersion);
                else if (snap.RtxMcHasOverride)
                    SetPlainUpdateMeta(_updatesRtxMcMeta, L("已热更新 " + snap.RtxMcActiveVersion, "Hot-updated " + snap.RtxMcActiveVersion));
                else
                    SetPlainUpdateMeta(_updatesRtxMcMeta, L("内置 " + snap.RtxMcBundledVersion, "Bundled " + snap.RtxMcBundledVersion));
            }
            if (_updatesRtxMcButton != null)
            {
                _updatesRtxMcButton.Content = BusyButtonLabel("rtxRemixMc", snap.RtxMcUpdateAvailable, zh);
                _updatesRtxMcButton.IsEnabled = !disabled || CanCancelUpdate("rtxRemixMc");
                ApplyRowUpdateButtonStyle(_updatesRtxMcButton, snap.RtxMcUpdateAvailable);
            }
            if (_updatesRtxMcReset != null)
            {
                _updatesRtxMcReset.Content = L("还原", "Reset");
                _updatesRtxMcReset.Visibility = snap.RtxMcHasOverride ? Visibility.Visible : Visibility.Collapsed;
                _updatesRtxMcReset.IsEnabled = !disabled;
            }

            // Zone 3 Row 4b: RedRT (shown only when present in manifest or staged/bundled)
            var redRtRowVis = snap.RedRtPresent ? Visibility.Visible : Visibility.Collapsed;
            if (_updatesRedRtRow != null) _updatesRedRtRow.Visibility = redRtRowVis;
            if (_updatesRedRtDivider != null) _updatesRedRtDivider.Visibility = redRtRowVis;
            if (_updatesRedRtMeta != null)
            {
                _updatesRedRtMeta.ToolTip = L(
                    "仅对 RTX Remix 约 360+ 款 Vulkan 光追游戏生效：搭配 OtterRR 可解锁约 2.5× 光追性能与 2× 以上游戏帧数",
                    "RTX Remix (~360+ Vulkan RT games) only: unlocks ~2.5× RT performance and 2×+ FPS with OtterRR");
                var redCur = !string.IsNullOrEmpty(snap.RedRtActiveVersion) ? snap.RedRtActiveVersion : (!string.IsNullOrEmpty(snap.RedRtBundledVersion) ? snap.RedRtBundledVersion : "");
                if (_updatesActiveItem == "redrt")
                    SetPlainUpdateMeta(_updatesRedRtMeta, FormatDownloadProgressMeta(zh));
                else if (snap.RedRtUpdateAvailable && !string.IsNullOrEmpty(snap.RedRtRemoteVersion))
                    SetTwoToneUpdateMeta(_updatesRedRtMeta, (string.IsNullOrEmpty(redCur) ? L("未下载", "Not downloaded") : redCur) + " →", snap.RedRtRemoteVersion);
                else if (snap.RedRtHasOverride)
                    SetPlainUpdateMeta(_updatesRedRtMeta, L("已热更新 " + snap.RedRtActiveVersion, "Hot-updated " + snap.RedRtActiveVersion));
                else if (!string.IsNullOrEmpty(snap.RedRtBundledVersion))
                    SetPlainUpdateMeta(_updatesRedRtMeta, L("内置 " + snap.RedRtBundledVersion, "Bundled " + snap.RedRtBundledVersion));
                else if (!string.IsNullOrEmpty(snap.RedRtRemoteVersion))
                    SetPlainUpdateMeta(_updatesRedRtMeta, L("可下载 " + snap.RedRtRemoteVersion, "Available " + snap.RedRtRemoteVersion));
                else
                    SetPlainUpdateMeta(_updatesRedRtMeta, L("未内置", "Not bundled"));
            }
            if (_updatesRedRtButton != null)
            {
                _updatesRedRtButton.Content = BusyButtonLabel("redrt", snap.RedRtUpdateAvailable, zh);
                _updatesRedRtButton.IsEnabled = !disabled || CanCancelUpdate("redrt");
                ApplyRowUpdateButtonStyle(_updatesRedRtButton, snap.RedRtUpdateAvailable);
            }
            if (_updatesRedRtReset != null)
            {
                _updatesRedRtReset.Content = L("还原", "Reset");
                _updatesRedRtReset.Visibility = snap.RedRtHasOverride ? Visibility.Visible : Visibility.Collapsed;
                _updatesRedRtReset.IsEnabled = !disabled;
            }

            // Zone 3 Row 4: Built-in Preset Library
            if (_updatesPresetsMeta != null)
            {
                if (_updatesActiveItem == "presetsOverlay")
                    SetPlainUpdateMeta(_updatesPresetsMeta, FormatDownloadProgressMeta(zh));
                else if (snap.PresetsUpdateAvailable)
                    SetTwoToneUpdateMeta(_updatesPresetsMeta, L("新预设", "Update"), "rev " + snap.PresetsRemoteRevision.ToString(CultureInfo.InvariantCulture));
                else if (snap.PresetsHasOverride)
                    SetPlainUpdateMeta(_updatesPresetsMeta, L("已热更新 · " + snap.PresetsTotalCount.ToString(CultureInfo.InvariantCulture) + " 套预设 · rev " + snap.PresetsActiveRevision.ToString(CultureInfo.InvariantCulture),
                        "Hot-updated · " + snap.PresetsTotalCount.ToString(CultureInfo.InvariantCulture) + " presets · rev " + snap.PresetsActiveRevision.ToString(CultureInfo.InvariantCulture)));
                else
                    SetPlainUpdateMeta(_updatesPresetsMeta, L(snap.PresetsTotalCount.ToString(CultureInfo.InvariantCulture) + " 套预设 · rev " + snap.PresetsActiveRevision.ToString(CultureInfo.InvariantCulture),
                        snap.PresetsTotalCount.ToString(CultureInfo.InvariantCulture) + " presets · rev " + snap.PresetsActiveRevision.ToString(CultureInfo.InvariantCulture)));
            }
            if (_updatesPresetsButton != null)
            {
                _updatesPresetsButton.Content = BusyButtonLabel("presetsOverlay", snap.PresetsUpdateAvailable, zh);
                _updatesPresetsButton.IsEnabled = !disabled || CanCancelUpdate("presetsOverlay");
                ApplyRowUpdateButtonStyle(_updatesPresetsButton, snap.PresetsUpdateAvailable);
            }
            if (_updatesPresetsReset != null)
            {
                _updatesPresetsReset.Content = L("还原", "Reset");
                _updatesPresetsReset.Visibility = snap.PresetsHasOverride ? Visibility.Visible : Visibility.Collapsed;
                _updatesPresetsReset.IsEnabled = !disabled;
            }

            // Zone 3 Row 5: Game Proxy & Compatibility Rules
            if (_updatesOverridesMeta != null)
            {
                if (_updatesActiveItem == "launcherOverrides")
                    SetPlainUpdateMeta(_updatesOverridesMeta, FormatDownloadProgressMeta(zh));
                else if (snap.OverridesUpdateAvailable)
                    SetTwoToneUpdateMeta(_updatesOverridesMeta, L("可更新", "Update"), "rev " + snap.OverridesRemoteRevision.ToString(CultureInfo.InvariantCulture));
                else if (snap.OverridesHasOverride)
                    SetPlainUpdateMeta(_updatesOverridesMeta, L("已热更新 · rev " + snap.OverridesActiveRevision.ToString(CultureInfo.InvariantCulture),
                        "Hot-updated · rev " + snap.OverridesActiveRevision.ToString(CultureInfo.InvariantCulture)));
                else
                    SetPlainUpdateMeta(_updatesOverridesMeta, L("内置规则 · rev " + snap.OverridesActiveRevision.ToString(CultureInfo.InvariantCulture),
                        "Bundled · rev " + snap.OverridesActiveRevision.ToString(CultureInfo.InvariantCulture)));
            }
            if (_updatesOverridesButton != null)
            {
                _updatesOverridesButton.Content = BusyButtonLabel("launcherOverrides", snap.OverridesUpdateAvailable, zh);
                _updatesOverridesButton.IsEnabled = !disabled || CanCancelUpdate("launcherOverrides");
                ApplyRowUpdateButtonStyle(_updatesOverridesButton, snap.OverridesUpdateAvailable);
            }
            if (_updatesOverridesReset != null)
            {
                _updatesOverridesReset.Content = L("还原", "Reset");
                _updatesOverridesReset.Visibility = snap.OverridesHasOverride ? Visibility.Visible : Visibility.Collapsed;
                _updatesOverridesReset.IsEnabled = !disabled;
            }

            // Zone 3 Row 6: OptiPatcher (last)
            if (_updatesOptiPatcherMeta != null)
            {
                if (_updatesActiveItem == "optipatcher")
                    SetPlainUpdateMeta(_updatesOptiPatcherMeta, FormatDownloadProgressMeta(zh));
                else if (snap.OptiPatcherUpdateAvailable)
                    SetTwoToneUpdateMeta(_updatesOptiPatcherMeta, L("可更新", "Update"), string.IsNullOrEmpty(snap.OptiPatcherRemoteVersion) ? snap.OptiPatcherRemoteUpdated : snap.OptiPatcherRemoteVersion);
                else if (snap.OptiPatcherHasOverride)
                    SetPlainUpdateMeta(_updatesOptiPatcherMeta, L("已热更新 (" + (string.IsNullOrEmpty(snap.OptiPatcherOverrideUpdated) ? "cached" : snap.OptiPatcherOverrideUpdated) + ") · " + snap.OptiPatcherLocalSha,
                        "Hot-updated (" + (string.IsNullOrEmpty(snap.OptiPatcherOverrideUpdated) ? "cached" : snap.OptiPatcherOverrideUpdated) + ") · " + snap.OptiPatcherLocalSha));
                else
                    SetPlainUpdateMeta(_updatesOptiPatcherMeta, L("内置" + (string.IsNullOrEmpty(snap.OptiPatcherLocalSha) ? "" : " · " + snap.OptiPatcherLocalSha),
                        "Bundled" + (string.IsNullOrEmpty(snap.OptiPatcherLocalSha) ? "" : " · " + snap.OptiPatcherLocalSha)));
            }
            if (_updatesOptiPatcherButton != null)
            {
                _updatesOptiPatcherButton.Content = BusyButtonLabel("optipatcher", snap.OptiPatcherUpdateAvailable, zh);
                _updatesOptiPatcherButton.IsEnabled = !disabled || CanCancelUpdate("optipatcher");
                ApplyRowUpdateButtonStyle(_updatesOptiPatcherButton, snap.OptiPatcherUpdateAvailable);
            }
            if (_updatesOptiPatcherReset != null)
            {
                _updatesOptiPatcherReset.Content = L("还原", "Reset");
                _updatesOptiPatcherReset.Visibility = snap.OptiPatcherHasOverride ? Visibility.Visible : Visibility.Collapsed;
                _updatesOptiPatcherReset.IsEnabled = !disabled;
            }

            RefreshUpdatesMirrorControls();
            RefreshUpdatesSourcesControls();
            RefreshStorageLabels();
        }

        internal sealed class LocalDataTarget
        {
            public string Label;
            public string Path;
            public bool IsRedRt;
        }

        internal static LocalDataTarget[] CollectLocalDataTargets(bool isCustomSettingsDir, string settingsDir, string localAppDataRoot)
        {
            var list = new List<LocalDataTarget>();
            if (isCustomSettingsDir)
            {
                if (!string.IsNullOrWhiteSpace(settingsDir) && Directory.Exists(settingsDir))
                {
                    var name = Path.GetFileName(settingsDir.TrimEnd('\\', '/'));
                    list.Add(new LocalDataTarget { Label = string.IsNullOrEmpty(name) ? "Settings" : name, Path = settingsDir, IsRedRt = false });
                }
                return list.ToArray();
            }
            if (string.IsNullOrWhiteSpace(localAppDataRoot)) return list.ToArray();
            var candidates = new[]
            {
                new LocalDataTarget { Label = "OptScalerNR", Path = Path.Combine(localAppDataRoot, "OptScalerNR"), IsRedRt = false },
                new LocalDataTarget { Label = "DLSSNR-AMD", Path = Path.Combine(localAppDataRoot, "DLSSNR-AMD"), IsRedRt = false },
                new LocalDataTarget { Label = "RedRT", Path = Path.Combine(localAppDataRoot, "RedRT"), IsRedRt = true }
            };
            for (var i = 0; i < candidates.Length; i++)
            {
                try
                {
                    if (Directory.Exists(candidates[i].Path)) list.Add(candidates[i]);
                }
                catch { }
            }
            return list.ToArray();
        }

        static string FormatByteSize(long bytes)
        {
            if (bytes < 1024L) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            if (bytes < 1024L * 1024L) return (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
            if (bytes < 1024L * 1024L * 1024L) return (bytes / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
            return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.##", CultureInfo.InvariantCulture) + " GB";
        }

        void RefreshStorageLabels()
        {
            SetLabel("UpdatesStorageTitle", "更新缓存位置", "Update cache folder");
            SetLabel("LocalDataSectionHeading", "本地数据与卸载清理", "Local Data & Cleanup");
            SetLabel("LocalDataTitle", "C 盘本地数据（%LOCALAPPDATA%）", "Local AppData (C: drive)");

            var updatesDir = _updates != null ? _updates.UpdatesDir : "";
            if (_updatesStorageOpenButton != null)
            {
                _updatesStorageOpenButton.Content = L("打开目录", "Open folder");
                var parent = string.IsNullOrEmpty(updatesDir) ? "" : Path.GetDirectoryName(updatesDir);
                _updatesStorageOpenButton.IsEnabled = _updates != null && (Directory.Exists(updatesDir) || (!string.IsNullOrEmpty(parent) && Directory.Exists(parent)));
            }
            if (_updatesStorageMeta != null)
            {
                if (!_updatesDirWritableCached)
                {
                    _updatesStorageMeta.Text = L("不可写（请将启动器文件夹移至可写目录）· " + updatesDir, "Read-only (move launcher to a writable folder) · " + updatesDir);
                    _updatesStorageMeta.Foreground = LauncherTheme.Brush("ThemeWarning");
                }
                else
                {
                    var sizeStr = _storageSizesLoaded ? (" · " + FormatByteSize(_updatesDirBytes)) : "";
                    _updatesStorageMeta.Text = updatesDir + sizeStr;
                    _updatesStorageMeta.Foreground = LauncherTheme.Brush("ThemeMuted");
                }
                _updatesStorageMeta.ToolTip = updatesDir;
            }
            if (_localDataSummary != null)
            {
                if (!_storageSizesLoaded)
                {
                    _localDataSummary.Text = L("正在统计占用空间…", "Calculating size…");
                }
                else
                {
                    var parts = new List<string>();
                    long total = 0;
                    if (_isCustomSettingsDir)
                    {
                        if (_hasLocalOptScaler)
                        {
                            parts.Add("Settings (" + FormatByteSize(_localOptScalerBytes) + ")");
                            total += _localOptScalerBytes;
                        }
                    }
                    else
                    {
                        if (_hasLocalOptScaler) { parts.Add("OptScalerNR (" + FormatByteSize(_localOptScalerBytes) + ")"); total += _localOptScalerBytes; }
                        if (_hasLocalDlssnr) { parts.Add("DLSSNR-AMD (" + FormatByteSize(_localDlssnrBytes) + ")"); total += _localDlssnrBytes; }
                        if (_hasLocalRedRt) { parts.Add("RedRT (" + FormatByteSize(_localRedRtBytes) + ")"); total += _localRedRtBytes; }
                    }
                    if (parts.Count == 0)
                        _localDataSummary.Text = L("未检测到 C 盘本地数据", "No LocalAppData found");
                    else
                        _localDataSummary.Text = string.Join(" · ", parts.ToArray()) + " · " + L("共 ", "Total ") + FormatByteSize(total);
                }
            }
            if (_localDataDesc != null)
            {
                _localDataDesc.Text = L(
                    "组件热更新现已默认保存在启动器目录的 updates 文件夹内。%LOCALAPPDATA% 仅保留设置、游戏库、INI 预设与运行时数据；如需彻底卸载，可点击右侧按钮清理后直接删除启动器文件夹。",
                    "Component updates are stored in the launcher's updates folder. %LOCALAPPDATA% only keeps settings, library, profiles, and runtime data. Clean it here before deleting the launcher folder for a full uninstall.");
            }
            if (_clearLocalDataButton != null)
            {
                _clearLocalDataButton.Content = _localDataCleaning ? L("清理中…", "Cleaning…") : L("清理全部本地数据…", "Clean all LocalAppData…");
                var anyLocal = _hasLocalOptScaler || _hasLocalDlssnr || _hasLocalRedRt;
                _clearLocalDataButton.IsEnabled = !_localDataCleaning && !_updatesChecking && string.IsNullOrEmpty(_updatesBusyTarget) && !_writeBusy && (!_storageSizesLoaded || anyLocal);
            }
        }

        void RefreshStorageSizesAsync()
        {
            if (_closed || _window.Dispatcher.HasShutdownStarted) return;
            var gen = ++_storageSizeGen;
            var updMgr = _updates;
            var updatesDir = updMgr != null ? updMgr.UpdatesDir : "";
            var isCustom = _isCustomSettingsDir;
            var settingsDir = _settingsDir;
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Task.Run(delegate
            {
                var writable = updMgr != null && updMgr.IsUpdatesDirWritable();
                var updBytes = LauncherUpdateManager.MeasureDirectoryBytes(updatesDir);
                bool hasOpt = false, hasDnr = false, hasRed = false;
                long optBytes = 0, dnrBytes = 0, redBytes = 0;
                if (isCustom)
                {
                    hasOpt = !string.IsNullOrWhiteSpace(settingsDir) && Directory.Exists(settingsDir);
                    if (hasOpt) optBytes = LauncherUpdateManager.MeasureDirectoryBytes(settingsDir);
                }
                else if (!string.IsNullOrWhiteSpace(localApp))
                {
                    var pOpt = Path.Combine(localApp, "OptScalerNR");
                    var pDnr = Path.Combine(localApp, "DLSSNR-AMD");
                    var pRed = Path.Combine(localApp, "RedRT");
                    hasOpt = Directory.Exists(pOpt);
                    hasDnr = Directory.Exists(pDnr);
                    hasRed = Directory.Exists(pRed);
                    if (hasOpt) optBytes = LauncherUpdateManager.MeasureDirectoryBytes(pOpt);
                    if (hasDnr) dnrBytes = LauncherUpdateManager.MeasureDirectoryBytes(pDnr);
                    if (hasRed) redBytes = LauncherUpdateManager.MeasureDirectoryBytes(pRed);
                }
                try
                {
                    _window.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (_closed || _window.Dispatcher.HasShutdownStarted || gen != _storageSizeGen) return;
                        _updatesDirWritableCached = writable;
                        _updatesDirBytes = updBytes;
                        _hasLocalOptScaler = hasOpt;
                        _hasLocalDlssnr = hasDnr;
                        _hasLocalRedRt = hasRed;
                        _localOptScalerBytes = optBytes;
                        _localDlssnrBytes = dnrBytes;
                        _localRedRtBytes = redBytes;
                        _storageSizesLoaded = true;
                        RefreshStorageLabels();
                    }));
                }
                catch { }
            });
        }

        void OpenUpdatesStorageFolder()
        {
            if (_updates == null) return;
            var dir = _updates.UpdatesDir;
            var target = Directory.Exists(dir) ? dir : Path.GetDirectoryName(dir);
            if (string.IsNullOrEmpty(target) || !Directory.Exists(target)) return;
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch { }
        }

        async void RunClearLocalData()
        {
            if (_localDataCleaning || _writeBusy || _updatesChecking || !string.IsNullOrEmpty(_updatesBusyTarget)) return;
            var isCustom = _isCustomSettingsDir;
            var settingsDir = _settingsDir;
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var targets = CollectLocalDataTargets(isCustom, settingsDir, localApp);
            if (targets.Length == 0)
            {
                RefreshStorageSizesAsync();
                DialogTheme.Show(_window,
                    L("未检测到任何 %LOCALAPPDATA% 本地数据。", "No LocalAppData folders were found."),
                    L("无需清理", "Nothing to Clean"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _localDataCleaning = true;
            RefreshStorageLabels();
            try
            {
                var sized = await Task.Run(delegate
                {
                    var items = new Tuple<LocalDataTarget, long>[targets.Length];
                    for (var i = 0; i < targets.Length; i++)
                        items[i] = Tuple.Create(targets[i], LauncherUpdateManager.MeasureDirectoryBytes(targets[i].Path));
                    return items;
                });
                if (_closed || _window.Dispatcher.HasShutdownStarted) return;

                var lines = new List<string>();
                for (var i = 0; i < sized.Length; i++)
                    lines.Add("• " + sized[i].Item1.Path + " (" + FormatByteSize(sized[i].Item2) + ")");

                var confirmMsg = L(
                    "将永久删除以下 %LOCALAPPDATA% 本地目录（包含设置、游戏库、配置文件与运行时数据；若存在 RedRT 全局层也会注销相关注册表项）：\n\n" +
                    string.Join("\n", lines.ToArray()) +
                    "\n\n已安装到各游戏目录中的文件不会被修改。\n\n清理完成后启动器将立即退出，避免退出时重新写入配置；之后直接删除启动器文件夹即可完成彻底卸载。\n\n确定继续吗？",
                    "This will permanently delete the %LOCALAPPDATA% folders below (settings, library, profiles, and runtime data; if RedRT is present, its global Vulkan layer registry entry will also be removed):\n\n" +
                    string.Join("\n", lines.ToArray()) +
                    "\n\nFiles already installed in game folders will NOT be touched.\n\nThe launcher will exit immediately afterward so settings are not recreated; then delete the launcher folder to finish uninstalling.\n\nContinue?");

                var confirm = DialogTheme.Show(_window, confirmMsg, L("确认清理全部本地数据", "Confirm Clean LocalAppData"), MessageBoxButton.OKCancel, MessageBoxImage.Warning);
                if (confirm != MessageBoxResult.OK) return;

                _suppressLocalDataWrites = true;
                if (_folderScan != null)
                {
                    try { _folderScan.Cancel(); } catch { }
                    _folderScan = null;
                }
                if (_session != null && _session.IsRunning && _session.CanKill)
                {
                    try
                    {
                        _session.CancelInspect();
                        Detach(_session);
                        _session = null;
                    }
                    catch { }
                }
                if (_recommendations != null) { try { _recommendations.Dispose(); } catch { } }
                if (_updates != null) { try { _updates.Dispose(); } catch { } }

                var failures = await Task.Run(delegate
                {
                    var errs = new List<string>();
                    if (!isCustom)
                    {
                        for (var i = 0; i < targets.Length; i++)
                        {
                            if (targets[i].IsRedRt)
                            {
                                try { RedRtDiagnostics.UninstallLayer(false); } catch { }
                                break;
                            }
                        }
                    }
                    for (var i = 0; i < targets.Length; i++)
                    {
                        string err;
                        if (!LauncherUpdateManager.SafeDeleteDirectory(targets[i].Path, out err))
                            errs.Add(targets[i].Label + ": " + err);
                    }
                    return errs;
                });

                if (_closed || _window.Dispatcher.HasShutdownStarted) return;

                if (failures.Count > 0)
                {
                    DialogTheme.Show(_window,
                        L("部分目录清理失败（可能正被运行中的游戏或程序占用）：\n\n" + string.Join("\n", failures.ToArray()) + "\n\n请先关闭相关游戏并重启启动器后重试，或手动删除上述目录。",
                          "Some folders could not be deleted (files may be in use by a running game or app):\n\n" + string.Join("\n", failures.ToArray()) + "\n\nClose any running games and restart the launcher to retry, or delete the remaining folders manually."),
                        L("清理未完全完成", "Partial Cleanup"),
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    RefreshStorageSizesAsync();
                    return;
                }

                DialogTheme.Show(_window,
                    L("已清理全部 %LOCALAPPDATA% 本地数据。点击确定后将关闭启动器，之后可直接删除启动器文件夹完成彻底卸载。",
                      "All LocalAppData has been cleaned. Click OK to close the launcher, then delete the launcher folder to finish a clean uninstall."),
                    L("清理完成", "Cleanup Complete"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                Application.Current.Shutdown();
            }
            finally
            {
                _localDataCleaning = false;
                if (!_closed && !_window.Dispatcher.HasShutdownStarted) RefreshStorageLabels();
            }
        }

        // Used exclusively by launcher-smoke.exe for offline UI preview screenshots.
        internal void SeedUpdatesPreviewForSmoke(bool withUpdate, bool openMirror)
        {
            if (_updates == null) return;
            if (withUpdate)
            {
                _updates.SeedPreviewStateForSmoke(
                    "9.9.9-alpha1",
                    "新增启动器内一键更新、组件热更与代理支持。",
                    "In-app launcher self-update, component hot-updates & proxy selector.",
                    true
                );
                _includePrereleaseSetting = true;
            }
            _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            _updatesAlertsOpen = openMirror;
            if (_updatesAlertsPanel != null)
                _updatesAlertsPanel.Visibility = openMirror ? Visibility.Visible : Visibility.Collapsed;
            if (_updatesAlertsChevron != null)
                _updatesAlertsChevron.RenderTransform = openMirror ? new RotateTransform(90) : null;
            _updatesMirrorOpen = openMirror;
            if (_updatesMirrorPanel != null)
                _updatesMirrorPanel.Visibility = openMirror ? Visibility.Visible : Visibility.Collapsed;
            if (_updatesMirrorChevron != null)
                _updatesMirrorChevron.RenderTransform = openMirror ? new RotateTransform(90) : null;
            if (openMirror)
            {
                _proxyMode = "socks5";
                _proxyHost = "127.0.0.1";
                _proxyPort = 7890;
            }
            SyncUpdatesControlsFromSettings();
        }
    }
}
