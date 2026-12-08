using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;

namespace OptScalerNR.Launcher
{
    public sealed partial class MainController
    {
        bool _diagnosticMode;
        static string NormalPackageRoot { get { return Path.GetFullPath(Path.GetDirectoryName(typeof(Program).Assembly.Location)); } }
        string _diagnosticPackageRoot = "";
        ComboBox _rtDiagModeCombo;
        bool _loadingRtDiag;
        bool _rtDiagUnlocked;
        Border _redRtLayerStatusBadge, _redRtDiagLockedBar, _redRtRecommendBar;
        System.Windows.Shapes.Ellipse _redRtLayerStatusDot;
        TextBlock _redRtLayerStatusText, _redRtLayerDesc, _redRtDiagLockedText, _redRtRecommendText;
        Button _redRtInstallButton, _redRtUninstallButton, _unlockRtDiagBtn, _relockRtDiagBtn, _redRtRecommendActionBtn;
        StackPanel _redRtDiagUnlockedPanel;

        void InitDiagnostics()
        {
            _redRtLayerStatusBadge = _window.FindName("RedRtLayerStatusBadge") as Border;
            _redRtLayerStatusDot = _window.FindName("RedRtLayerStatusDot") as System.Windows.Shapes.Ellipse;
            _redRtLayerStatusText = _window.FindName("RedRtLayerStatusText") as TextBlock;
            _redRtLayerDesc = _window.FindName("RedRtLayerDesc") as TextBlock;
            _redRtInstallButton = _window.FindName("RedRtInstallButton") as Button;
            _redRtUninstallButton = _window.FindName("RedRtUninstallButton") as Button;
            _redRtDiagLockedBar = _window.FindName("RedRtDiagLockedBar") as Border;
            _redRtDiagLockedText = _window.FindName("RedRtDiagLockedText") as TextBlock;
            _unlockRtDiagBtn = _window.FindName("UnlockRtDiagBtn") as Button;
            _redRtDiagUnlockedPanel = _window.FindName("RedRtDiagUnlockedPanel") as StackPanel;
            _relockRtDiagBtn = _window.FindName("RelockRtDiagBtn") as Button;
            _redRtRecommendBar = _window.FindName("RedRtRecommendBar") as Border;
            _redRtRecommendText = _window.FindName("RedRtRecommendText") as TextBlock;
            _redRtRecommendActionBtn = _window.FindName("RedRtRecommendActionBtn") as Button;

            if (_redRtInstallButton != null) _redRtInstallButton.Click += delegate { InstallOrUpdateRedRtLayer(); };
            if (_redRtUninstallButton != null) _redRtUninstallButton.Click += delegate { UninstallRedRtLayer(); };
            if (_unlockRtDiagBtn != null) _unlockRtDiagBtn.Click += delegate { UnlockRtDiagnostics(); };
            if (_relockRtDiagBtn != null) _relockRtDiagBtn.Click += delegate { RelockRtDiagnostics(); };
            if (_redRtRecommendActionBtn != null) _redRtRecommendActionBtn.Click += delegate { OnRedRtRecommendAction(); };

            _rtDiagModeCombo = _window.FindName("RtDiagModeCombo") as ComboBox;
            if (_rtDiagModeCombo != null)
            {
                _rtDiagModeCombo.SelectionChanged += delegate { OnRtDiagModeChanged(); };
                RefreshRtDiagModeSelection();
            }
            ((Button)_window.FindName("DiagnosticModeButton")).Click += delegate {
                if (!CanChangePackageSource()) return;
                if (_diagnosticMode) { SetDiagnosticMode(false); return; }
                var answer = DialogTheme.Show(_window,
                    L("诊断模式允许使用其他安装包进行检测和安装，可能与当前启动器版本不同。普通安装无需开启。\n\n仅本次启动有效；关闭启动器后恢复普通模式。是否开启？",
                      "Diagnostic mode allows another package to supply inspection and installation files. Its version may differ from this launcher. Normal installation does not need this mode.\n\nIt lasts only for this session. Enable diagnostic mode?"),
                    L("开启诊断模式", "Enable diagnostic mode"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer == MessageBoxResult.Yes) SetDiagnosticMode(true);
            };
            ((Hyperlink)_window.FindName("AuthorLink")).RequestNavigate += delegate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e) {
                OpenUrl("https://github.com/TheAutomatic/dlss-5-amd-project");
                e.Handled = true;
            };
        }

        bool CanChangePackageSource()
        {
            return !_writeBusy && _targetMutex == null && _folderScan == null &&
                (_session == null || _session.CanKill);
        }

        void SetDiagnosticMode(bool enabled)
        {
            if (!CanChangePackageSource() || _diagnosticMode == enabled) return;
            _diagnosticMode = enabled;
            // Enabling authorizes the remembered path; an empty path keeps the current package.
            _packageRoot = enabled && !string.IsNullOrWhiteSpace(_diagnosticPackageRoot)
                ? _diagnosticPackageRoot : NormalPackageRoot;
            PackageSourceChanged();
        }

        void SetDiagnosticPackageRoot(string path)
        {
            if (!_diagnosticMode || !CanChangePackageSource()) return;
            _diagnosticPackageRoot = (path ?? "").Trim();
            _packageRoot = string.IsNullOrEmpty(_diagnosticPackageRoot) ? NormalPackageRoot : _diagnosticPackageRoot;
            SaveSettings();
            PackageSourceChanged();
        }

        void PackageSourceChanged()
        {
            // An inspection is read-only and killable; never let its result revive the old source.
            if (_session != null) CancelReadSession();
            _resumeInstallAction = "";
            _decisions.ModelSourceDll = null;
            _decisions.MochizukiModels = null;
            _decisions.MochizukiNetworks = null;
            _decisions.MochizukiActiveModel = null;
            _lastInspectResult = null;
            if (_updates != null)
            {
                _updates.SetPackageRoot(_packageRoot);
                _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
            }
            RefreshPackageComparisons(_packageRoot, true);
            RefreshDiagnosticModeUI();
            RefreshUpdatesUi();
            RefreshInspectionText();
            UpdatePrimaryButtonState();
            if (_selectedGame != null && _selectedGame.HasExecutable) InspectGame(_selectedGame);
        }

        void RefreshDiagnosticModeUI()
        {
            SetLabel("DiagnosticModeButton", _diagnosticMode ? "关闭诊断模式" : "诊断模式…",
                _diagnosticMode ? "Disable diagnostic mode" : "Diagnostic mode…");
            var button = (Button)_window.FindName("DiagnosticModeButton");
            button.IsEnabled = CanChangePackageSource();
            var source = (FrameworkElement)_window.FindName("DiagnosticPackagePanel");
            source.Visibility = _diagnosticMode ? Visibility.Visible : Visibility.Collapsed;
            if (_packageRootBox != null) {
                _packageRootBox.IsEnabled = _diagnosticMode && CanChangePackageSource();
                if (!_packageRootBox.IsKeyboardFocusWithin) _packageRootBox.Text = _diagnosticPackageRoot;
            }
            ((Run)_window.FindName("AuthorCaption")).Text = L(" · 作者：", " · Author: ");
            SetLabel("PackageDesc", "仅诊断模式使用此目录；留空则使用当前安装包。关闭模式或重启后恢复普通来源。", "This folder is used only in diagnostic mode. Leave blank for the current package. Disabling the mode or restarting restores the normal source.");
            SetLabel("RtDiagHeading", "光追体检诊断档位", "RT Health Diagnostics");
            SetLabel("RtDiagDesc",
                "轻量体检：<0.1% 帧率开销，记录 DX12/Vulkan 软硬光追、TLAS 构建与 RayQuery 状态；深度排错：额外挂载 Vulkan 规范校验（明显掉帧，仅排查画面发黑/缺失时单次使用）。",
                "Lite: <0.1% FPS impact, records DX12/Vulkan HW vs SW RT & TLAS builds; Full: enables Vulkan validation layer (significant FPS drop, for troubleshooting rendering bugs).");
            RefreshRtDiagModeSelection();
            RefreshRedRtCard();
            if (_packageBrowse != null) _packageBrowse.IsEnabled = _diagnosticMode && CanChangePackageSource();
            var indicator = (TextBlock)_window.FindName("DiagnosticModeIndicator");
            indicator.Text = L("诊断模式", "DIAGNOSTIC MODE");
            indicator.Visibility = _diagnosticMode ? Visibility.Visible : Visibility.Collapsed;
            string version = L("版本未知", "Unknown version");
            try {
                string file = Path.Combine(_packageRoot, "VERSION");
                if (File.Exists(file)) version = File.ReadAllText(file).Trim();
            } catch { }
            indicator.ToolTip = L("本次启动有效\n安装来源：", "Session only\nPackage source: ") + _packageRoot + "\n" + version;
        }

        void RefreshRtDiagModeSelection()
        {
            if (_rtDiagModeCombo == null) return;
            var currentMode = RedRtDiagnostics.LoadConfig().Mode;
            bool prev = _loadingRtDiag;
            _loadingRtDiag = true;
            try
            {
                var defs = new[]
                {
                    new[] { "off", L("关闭（0 开销）", "Off (0% overhead)") },
                    new[] { "lite", L("轻量体检（几乎 0 掉帧）", "Lite (<0.1% overhead)") },
                    new[] { "full", L("深度排错（含 Vulkan 校验）", "Full (+Vulkan Validation)") }
                };
                bool needRebuild = _rtDiagModeCombo.Items.Count != defs.Length;
                if (!needRebuild)
                {
                    for (int i = 0; i < defs.Length; i++)
                    {
                        var existing = _rtDiagModeCombo.Items[i] as ComboBoxItem;
                        if (existing == null || !string.Equals(existing.Tag as string, defs[i][0], StringComparison.OrdinalIgnoreCase))
                        {
                            needRebuild = true;
                            break;
                        }
                        existing.Content = defs[i][1];
                    }
                }
                if (needRebuild)
                {
                    _rtDiagModeCombo.Items.Clear();
                    for (int i = 0; i < defs.Length; i++)
                        _rtDiagModeCombo.Items.Add(new ComboBoxItem { Tag = defs[i][0], Content = defs[i][1] });
                }
                if (!_rtDiagModeCombo.IsDropDownOpen)
                {
                    for (int i = 0; i < _rtDiagModeCombo.Items.Count; i++)
                    {
                        var item = _rtDiagModeCombo.Items[i] as ComboBoxItem;
                        if (item != null && string.Equals(item.Tag as string, currentMode, StringComparison.OrdinalIgnoreCase))
                        {
                            _rtDiagModeCombo.SelectedIndex = i;
                            break;
                        }
                    }
                    if (_rtDiagModeCombo.SelectedIndex < 0 && _rtDiagModeCombo.Items.Count > 0)
                        _rtDiagModeCombo.SelectedIndex = 0;
                }
            }
            finally { _loadingRtDiag = prev; }
        }

        void OnRtDiagModeChanged()
        {
            if (_loadingRtDiag || _rtDiagModeCombo == null) return;
            var item = _rtDiagModeCombo.SelectedItem as ComboBoxItem;
            if (item == null) return;
            var nextMode = RedRtDiagnostics.NormalizeMode(item.Tag as string);
            var cfg = RedRtDiagnostics.LoadConfig();
            if (string.Equals(nextMode, cfg.Mode, StringComparison.OrdinalIgnoreCase)) return;

            if (nextMode == "full")
            {
                var updateDir = ActiveRedRtUpdateDir();
                var valDir = RedRtDiagnostics.FindValidationLayerDir(_packageRoot, updateDir);
                var missingWarn = string.IsNullOrEmpty(valDir)
                    ? L("\n\n警告：当前未在安装包、%LOCALAPPDATA%\\RedRT\\validation 或 %VULKAN_SDK%\\Bin 找到 VkLayer_khronos_validation.dll/.json；启动游戏时将仅记录 RedRT 审计日志，无法捕获 Vulkan VUID 校验。",
                        "\n\nWarning: VkLayer_khronos_validation.dll/.json was not found under the package, %LOCALAPPDATA%\\RedRT\\validation, or %VULKAN_SDK%\\Bin. RedRT audit logs will still be recorded, but Vulkan VUID validation will not load.")
                    : "";
                var confirm = DialogTheme.Show(_window,
                    L("深度排错模式会在游戏启动时挂载 VK_LAYER_KHRONOS_validation 规范校验，用于抓取“N 卡放行、A 卡发黑/贴图丢失”的 VUID 报错。\n\n注意：该模式会导致游戏帧率明显下降（30%–70%），排查完后请切换回“关闭”或“轻量体检”。确定开启吗？",
                      "Full diagnostic mode enables VK_LAYER_KHRONOS_validation to catch VUID API violations (dark geometry / missing effects on AMD).\n\nNote: This significantly lowers FPS (30%–70%). Switch back to Off or Lite after collecting logs. Continue?") + missingWarn,
                    L("开启深度排错模式", "Enable Full Diagnostics"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (confirm != MessageBoxResult.Yes)
                {
                    RefreshRtDiagModeSelection();
                    return;
                }
            }

            try
            {
                cfg.Mode = nextMode;
                cfg.TargetExe = "";
                if (nextMode != "off" && string.IsNullOrWhiteSpace(cfg.OutputDir))
                    cfg.OutputDir = RedRtDiagnostics.DefaultOutputDir();
                RedRtDiagnostics.SaveConfig(cfg);
                AppendLog("rt-diag: mode=" + cfg.Mode + " output_dir=" + cfg.ResolvedOutputDir());
                SetStatus("已更新光追诊断档位：" + nextMode, "RT diagnostics mode set to: " + nextMode);

                if (nextMode != "off")
                {
                    var layerStatus = RedRtDiagnostics.InspectLayerStatus(_packageRoot, ActiveRedRtUpdateDir());
                    if (!layerStatus.IsInstalledAndActive && layerStatus.SourceAvailable)
                    {
                        var installNow = DialogTheme.Show(_window,
                            L("已将光追诊断档位设为 " + nextMode + "，但全局 RedRT Vulkan 层尚未安装/启用。\n是否立即安装并启用 RedRT Vulkan 层？",
                              "RT diagnostics mode is now " + nextMode + ", but the RedRT Vulkan layer is not installed/enabled yet.\nInstall and enable RedRT Vulkan layer now?"),
                            L("启用 RedRT Vulkan 层？", "Enable RedRT Vulkan layer?"),
                            MessageBoxButton.YesNo, MessageBoxImage.Question);
                        if (installNow == MessageBoxResult.Yes)
                        {
                            RedRtDiagnostics.InstallOrUpdateLayer(layerStatus.SourceDir);
                            AppendLog("redrt: installed layer to " + RedRtDiagnostics.DefaultConfigDir());
                        }
                    }
                }
                RefreshRedRtCard();
            }
            catch (Exception ex)
            {
                DialogTheme.Show(_window,
                    L("保存 RedRT diag.toml 失败：" + ex.Message, "Failed to save RedRT diag.toml: " + ex.Message),
                    L("光追诊断设置", "RT Diagnostics"), MessageBoxButton.OK, MessageBoxImage.Error);
                RefreshRtDiagModeSelection();
                RefreshRedRtCard();
            }
        }

        string ActiveRedRtUpdateDir()
        {
            return _updates != null ? _updates.ResolveActiveRedRtDir() : null;
        }

        void RefreshRedRtCard()
        {
            if (_redRtLayerStatusBadge == null && _redRtDiagLockedBar == null) return;
            var status = RedRtDiagnostics.InspectLayerStatus(_packageRoot, ActiveRedRtUpdateDir());
            var cfg = RedRtDiagnostics.LoadConfig();

            SetLabel("RedRtSectionHeading", "RedRT 光追加速与修复层（RTX Remix 专用）", "RedRT Ray-Tracing Layer (RTX Remix)");
            SetLabel("RedRtLayerTitle", "RedRT Vulkan 光追层", "RedRT Vulkan RT Layer");
            if (_redRtLayerDesc != null)
            {
                _redRtLayerDesc.Text = L(
                    "当前版本仅对 RTX Remix 这一大类（约 360+ 款 Vulkan 光追重制游戏）生效：搭配 OtterRR 光线重建可解锁最高约 2.5× 光追性能与 2× 以上游戏帧数，并修复远景黑贴图；对 DX11 / DX12 及其他非 Remix 游戏零影响（全局 HKCU 隐式层，无需修改游戏目录，默认关闭诊断日志零开销）。",
                    "Currently applies only to RTX Remix titles (~360+ Vulkan ray-traced games): paired with OtterRR Ray Reconstruction, unlocks up to ~2.5× ray-tracing performance and 2×+ game FPS while fixing distant black mipmap textures. Zero effect on DX11/DX12 or non-Remix games (global HKCU implicit layer, no game files modified, diagnostics off by default).");
            }

            if (_redRtLayerStatusBadge != null && _redRtLayerStatusText != null)
            {
                if (status.IsInstalledAndActive && !status.NeedsUpdate)
                {
                    _redRtLayerStatusBadge.Background = LauncherTheme.Brush("ThemeSuccessBg");
                    _redRtLayerStatusBadge.BorderBrush = LauncherTheme.Brush("ThemeSuccessBorder");
                    _redRtLayerStatusText.Foreground = LauncherTheme.Brush("ThemeSuccess");
                    var verTag = string.IsNullOrEmpty(status.InstalledVersion) ? "" : " " + status.InstalledVersion;
                    _redRtLayerStatusText.Text = L("已启用" + verTag, "Active" + verTag);
                    if (_redRtLayerStatusDot != null)
                    {
                        _redRtLayerStatusDot.Fill = LauncherTheme.Brush("ThemeSuccess");
                        _redRtLayerStatusDot.Visibility = Visibility.Visible;
                    }
                }
                else if (status.IsInstalledAndActive && status.NeedsUpdate)
                {
                    _redRtLayerStatusBadge.Background = LauncherTheme.Brush("ThemeSubtle");
                    _redRtLayerStatusBadge.BorderBrush = LauncherTheme.Brush("ThemeBorder");
                    _redRtLayerStatusText.Foreground = LauncherTheme.Brush("ThemeInk");
                    _redRtLayerStatusText.Text = L("可更新 / 需同步", "Update ready");
                    if (_redRtLayerStatusDot != null)
                    {
                        _redRtLayerStatusDot.Fill = LauncherTheme.Brush("ThemeUpdateDot");
                        _redRtLayerStatusDot.Visibility = Visibility.Visible;
                    }
                }
                else if (status.RegistryDisabled)
                {
                    _redRtLayerStatusBadge.Background = LauncherTheme.Brush("ThemeWarningBg");
                    _redRtLayerStatusBadge.BorderBrush = Brushes.Transparent;
                    _redRtLayerStatusText.Foreground = LauncherTheme.Brush("ThemeWarning");
                    _redRtLayerStatusText.Text = L("注册表已禁用", "Disabled in registry");
                    if (_redRtLayerStatusDot != null)
                    {
                        _redRtLayerStatusDot.Fill = LauncherTheme.Brush("ThemeWarning");
                        _redRtLayerStatusDot.Visibility = Visibility.Visible;
                    }
                }
                else if (status.LayerFilesPresent)
                {
                    _redRtLayerStatusBadge.Background = LauncherTheme.Brush("ThemeWarningBg");
                    _redRtLayerStatusBadge.BorderBrush = Brushes.Transparent;
                    _redRtLayerStatusText.Foreground = LauncherTheme.Brush("ThemeWarning");
                    _redRtLayerStatusText.Text = L("未注册", "Not registered");
                    if (_redRtLayerStatusDot != null)
                    {
                        _redRtLayerStatusDot.Fill = LauncherTheme.Brush("ThemeWarning");
                        _redRtLayerStatusDot.Visibility = Visibility.Visible;
                    }
                }
                else
                {
                    _redRtLayerStatusBadge.Background = LauncherTheme.Brush("ThemeSubtle");
                    _redRtLayerStatusBadge.BorderBrush = Brushes.Transparent;
                    _redRtLayerStatusText.Foreground = LauncherTheme.Brush("ThemeMuted");
                    _redRtLayerStatusText.Text = L("未安装", "Not installed");
                    if (_redRtLayerStatusDot != null)
                    {
                        _redRtLayerStatusDot.Fill = LauncherTheme.Brush("ThemeMuted");
                        _redRtLayerStatusDot.Visibility = Visibility.Visible;
                    }
                }
            }

            if (_redRtInstallButton != null)
            {
                _redRtInstallButton.IsEnabled = !_writeBusy;
                if (status.IsInstalledAndActive && status.NeedsUpdate)
                    _redRtInstallButton.Content = status.SourceAvailable ? L("更新 / 同步", "Update / Sync") : L("从本地导入更新…", "Update from zip…");
                else if (status.IsInstalledAndActive)
                    _redRtInstallButton.Content = status.SourceAvailable ? L("重新安装 / 修复", "Reinstall / Repair") : L("从本地导入…", "Import .zip…");
                else if (status.LayerFilesPresent || status.RegistryDisabled)
                    _redRtInstallButton.Content = status.SourceAvailable ? L("修复并启用", "Repair & Enable") : L("导入并修复…", "Import & Repair…");
                else
                    _redRtInstallButton.Content = status.SourceAvailable ? L("安装并启用", "Install & Enable") : L("导入安装 (.zip)…", "Install from .zip…");
                _redRtInstallButton.ToolTip = status.SourceAvailable
                    ? L("来源：" + status.SourceDir + "\n安装目录：" + status.InstalledDir, "Source: " + status.SourceDir + "\nTarget: " + status.InstalledDir)
                    : L("选择本地 RedRT-*-win64.zip 或 redrt_layer.dll 安装到 %LOCALAPPDATA%\\RedRT", "Pick local RedRT-*-win64.zip or redrt_layer.dll to install under %LOCALAPPDATA%\\RedRT");
            }

            if (_redRtUninstallButton != null)
            {
                bool canUninstall = status.LayerFilesPresent || status.RegistryEnabled || status.RegistryDisabled;
                _redRtUninstallButton.Visibility = canUninstall ? Visibility.Visible : Visibility.Collapsed;
                _redRtUninstallButton.IsEnabled = !_writeBusy && canUninstall;
                _redRtUninstallButton.Content = L("卸载层", "Uninstall");
                _redRtUninstallButton.ToolTip = L("移除 HKCU 注册表项并清理 %LOCALAPPDATA%\\RedRT\\（保留诊断配置与日志）",
                    "Remove HKCU ImplicitLayers entry and layer files under %LOCALAPPDATA%\\RedRT\\ (keeps diag.toml & logs)");
            }

            if (_redRtDiagLockedBar != null)
                _redRtDiagLockedBar.Visibility = _rtDiagUnlocked ? Visibility.Collapsed : Visibility.Visible;
            if (_redRtDiagUnlockedPanel != null)
                _redRtDiagUnlockedPanel.Visibility = _rtDiagUnlocked ? Visibility.Visible : Visibility.Collapsed;

            if (_redRtDiagLockedText != null)
            {
                var modeNote = cfg.Mode != "off"
                    ? L("（当前诊断档位：" + cfg.Mode + "）", " (active diag mode: " + cfg.Mode + ")")
                    : "";
                _redRtDiagLockedText.Text = L(
                    "高级排错选项默认锁定（光追体检档位与 DX12 光追探针）；普通游玩无需开启。" + modeNote,
                    "Advanced RT diagnostics (health telemetry & DX12 probe) are locked by default. Normal gameplay does not need them." + modeNote);
            }
            if (_unlockRtDiagBtn != null)
                _unlockRtDiagBtn.Content = L("解锁高级诊断", "Unlock diagnostics");
            if (_relockRtDiagBtn != null)
                _relockRtDiagBtn.Content = L("重新锁定", "Lock");

            RefreshRtProbeButtonLabel(CaptureIniGame());
            RefreshRedRtRecommendBar(status);
        }

        void RefreshRedRtRecommendBar()
        {
            var status = RedRtDiagnostics.InspectLayerStatus(_packageRoot, ActiveRedRtUpdateDir());
            RefreshRedRtRecommendBar(status);
        }

        void RefreshRedRtRecommendBar(RedRtLayerInstallStatus status)
        {
            if (_redRtRecommendBar == null) return;
            string gameExeDir = "";
            try
            {
                if (_selectedGame != null && !string.IsNullOrWhiteSpace(_selectedGame.Exe))
                    gameExeDir = Path.GetDirectoryName(_selectedGame.Exe) ?? "";
            }
            catch { }
            string gameRootDir = _selectedGame != null ? (_selectedGame.Root ?? "") : "";
            bool isRemix = _selectedGame != null &&
                (IsRtxRemixMinecraftSelected() ||
                 RedRtDiagnostics.IsRtxRemixGameDirectory(gameExeDir) ||
                 (!string.IsNullOrEmpty(gameRootDir) &&
                  !string.Equals(gameRootDir, gameExeDir, StringComparison.OrdinalIgnoreCase) &&
                  RedRtDiagnostics.IsRtxRemixGameDirectory(gameRootDir)));
            bool show = isRemix && (status == null || !status.IsInstalledAndActive);
            _redRtRecommendBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;

            if (_redRtRecommendText != null)
            {
                _redRtRecommendText.Text = L(
                    "检测到 RTX Remix 游戏（Vulkan 光追）：强烈推荐启用 RedRT！搭配 OtterRR 光线重建可解锁最高约 2.5× 光追性能与 2× 以上游戏帧数，并独立修复远景黑贴图（仅对 RTX Remix 生效，对 DX11 / DX12 及其他游戏无任何影响）。",
                    "RTX Remix (Vulkan RT) detected: Enable RedRT to unlock up to ~2.5× ray-tracing performance and 2×+ game FPS alongside OtterRR Ray Reconstruction, plus standalone distant black-texture fixes (RTX Remix only; zero effect on DX11/DX12 or other games).");
            }
            if (_redRtRecommendActionBtn != null)
            {
                _redRtRecommendActionBtn.Content = (status != null && status.SourceAvailable)
                    ? L("一键启用 RedRT", "Enable RedRT")
                    : L("前往 RedRT 设置", "Open RedRT settings");
                _redRtRecommendActionBtn.IsEnabled = !_writeBusy;
            }
        }

        void OpenRedRtInSettings()
        {
            if (_settingsPage != null && _settingsPage.Visibility != Visibility.Visible)
                SwitchTab(true);
            if (_settingsScrollViewer != null)
            {
                _window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        var card = _window.FindName("RedRtSectionHeading") as FrameworkElement;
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

        void OnRedRtRecommendAction()
        {
            if (_writeBusy) return;
            var status = RedRtDiagnostics.InspectLayerStatus(_packageRoot, ActiveRedRtUpdateDir());
            if (status.SourceAvailable)
                InstallOrUpdateRedRtLayer();
            else
                OpenRedRtInSettings();
        }

        void UnlockRtDiagnostics()
        {
            if (_rtDiagUnlocked) return;
            var ans = DialogTheme.Show(_window,
                L("光追体检档位与 DX12 光追探针用于排查 RDNA4 硬件光追失效、误走软件回退或黑屏/校验报错。正常游戏无需解锁操作。\n\n确定要解锁高级诊断选项吗？",
                  "RT health diagnostics and the DX12 RT probe are intended for diagnosing RDNA4 HW ray-tracing issues, software fallback, or validation errors. Normal gameplay does not need them.\n\nUnlock advanced RT diagnostics?"),
                L("解锁高级诊断选项？", "Unlock RT diagnostics?"),
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ans != MessageBoxResult.Yes) return;
            _rtDiagUnlocked = true;
            RefreshUnlockerPlugin();
            RefreshRedRtCard();
        }

        void RelockRtDiagnostics()
        {
            if (!_rtDiagUnlocked) return;
            _rtDiagUnlocked = false;
            RefreshRedRtCard();
        }

        void InstallOrUpdateRedRtLayer()
        {
            if (_writeBusy) return;
            var sourceDir = RedRtDiagnostics.ResolveRedRtSourceDir(_packageRoot, ActiveRedRtUpdateDir());
            if (string.IsNullOrEmpty(sourceDir))
            {
                var picker = new OpenFileDialog
                {
                    Title = L("选择 RedRT 安装包 (.zip) 或 redrt_layer.dll", "Select RedRT package (.zip) or redrt_layer.dll"),
                    Filter = "RedRT Package or Layer (RedRT*.zip;*.zip;redrt_layer.dll)|*.zip;redrt_layer.dll",
                    CheckFileExists = true,
                    RestoreDirectory = true
                };
                if (picker.ShowDialog(_window) != true) return;
                var picked = picker.FileName;
                if (picked.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    if (_updates == null)
                    {
                        DialogTheme.Show(_window,
                            L("更新管理器尚未就绪，无法导入 zip 压缩包。", "Update manager is not initialized; cannot stage .zip archive."),
                            L("导入 RedRT 失败", "RedRT Import Failed"), MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }
                    try
                    {
                        sourceDir = _updates.InstallLocalRedRtZip(picked);
                    }
                    catch (Exception ex)
                    {
                        DialogTheme.Show(_window,
                            L("导入 RedRT 压缩包失败：" + ex.Message, "Failed to import RedRT archive: " + ex.Message),
                            L("导入 RedRT 失败", "RedRT Import Failed"), MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }
                }
                else
                {
                    var dir = Path.GetDirectoryName(picked);
                    if (!RedRtDiagnostics.HasLayerSourceFiles(dir))
                    {
                        DialogTheme.Show(_window,
                            L("所选 redrt_layer.dll 同目录缺少 VK_LAYER_REDRT_unlock_autostart.json 或 VK_LAYER_REDRT_unlock.json。请选择完整的 RedRT 发布压缩包 (.zip) 或 dist-win64 目录。",
                              "The selected redrt_layer.dll folder is missing VK_LAYER_REDRT_unlock_autostart.json / VK_LAYER_REDRT_unlock.json. Please select the full RedRT release .zip or extracted dist-win64 folder."),
                            L("缺少层清单文件", "Missing Layer JSON"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    sourceDir = dir;
                }
            }

            try
            {
                var installedDir = RedRtDiagnostics.InstallOrUpdateLayer(sourceDir);
                AppendLog("redrt: installed/updated Vulkan layer -> " + installedDir);
                SetStatus("RedRT Vulkan 光追层已安装并启用。", "RedRT Vulkan RT layer installed and enabled.");
                if (_updates != null)
                    _lastUpdateSnapshot = _updates.GetSnapshot(EffectiveIncludePrerelease, _packageRoot, _recommendations);
                RefreshRedRtCard();
                RefreshUpdatesUi();
            }
            catch (Exception ex)
            {
                var ioLocked = ex is IOException || ex is UnauthorizedAccessException;
                DialogTheme.Show(_window,
                    ioLocked
                        ? L("安装或更新 RedRT Vulkan 层失败（如果游戏正在运行，请先关闭 Vulkan 游戏后再试）：\n\n" + ex.Message,
                            "Failed to install/update RedRT Vulkan layer (if a Vulkan game is running, close it first and retry):\n\n" + ex.Message)
                        : L("安装或更新 RedRT Vulkan 层失败：\n\n" + ex.Message,
                            "Failed to install/update RedRT Vulkan layer:\n\n" + ex.Message),
                    L("RedRT 安装失败", "RedRT Install Failed"), MessageBoxButton.OK, MessageBoxImage.Error);
                RefreshRedRtCard();
            }
        }

        void UninstallRedRtLayer()
        {
            if (_writeBusy) return;
            var confirm = DialogTheme.Show(_window,
                L("确定卸载全局 RedRT Vulkan 隐式层吗？\n\n将删除 HKCU\\SOFTWARE\\Khronos\\Vulkan\\ImplicitLayers 注册表项，并移除 %LOCALAPPDATA%\\RedRT\\ 下的层文件（会保留 diag.toml 与历史诊断日志）。",
                  "Uninstall the global RedRT Vulkan implicit layer?\n\nThis removes the HKCU\\SOFTWARE\\Khronos\\Vulkan\\ImplicitLayers entry and deletes layer binaries under %LOCALAPPDATA%\\RedRT\\ (diag.toml and diagnostic logs are preserved)."),
                L("卸载 RedRT Vulkan 层", "Uninstall RedRT Layer"),
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                RedRtDiagnostics.UninstallLayer(true);
                AppendLog("redrt: uninstalled Vulkan layer and cleaned HKCU ImplicitLayers");
                SetStatus("已卸载 RedRT Vulkan 光追层。", "Uninstalled RedRT Vulkan RT layer.");
                RefreshRedRtCard();
            }
            catch (Exception ex)
            {
                DialogTheme.Show(_window,
                    L("卸载 RedRT Vulkan 层失败（如有 Vulkan 游戏正在加载 redrt_layer.dll，请先关闭游戏后重试）：\n\n" + ex.Message,
                      "Failed to uninstall RedRT Vulkan layer (if a Vulkan game currently holds redrt_layer.dll loaded, close the game and retry):\n\n" + ex.Message),
                    L("RedRT 卸载失败", "RedRT Uninstall Failed"), MessageBoxButton.OK, MessageBoxImage.Error);
                RefreshRedRtCard();
            }
        }

        bool HasLocalPackage()
        {
            try {
                return Path.IsPathRooted(_packageRoot) &&
                    File.Exists(Path.Combine(_packageRoot, "OptiScaler.dll")) &&
                    File.Exists(Path.Combine(_packageRoot, "launcher-worker.ps1")) &&
                    (File.Exists(Path.Combine(_packageRoot, "Setup.ps1")) ||
                     File.Exists(Path.Combine(_packageRoot, "install.ps1")) || File.Exists(Path.Combine(_packageRoot, "install-amd-presr.ps1")));
            } catch (ArgumentException) { return false; }
              catch (NotSupportedException) { return false; }
              catch (PathTooLongException) { return false; }
        }
    }
}
