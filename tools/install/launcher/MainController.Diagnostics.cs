using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace OptScalerNR.Launcher
{
    public sealed partial class MainController
    {
        bool _diagnosticMode;
        static string NormalPackageRoot { get { return Path.GetFullPath(Path.GetDirectoryName(typeof(Program).Assembly.Location)); } }
        string _diagnosticPackageRoot = "";
        ComboBox _rtDiagModeCombo;
        bool _loadingRtDiag;

        void InitDiagnostics()
        {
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
                var valDir = RedRtDiagnostics.FindValidationLayerDir(_packageRoot);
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
            }
            catch (Exception ex)
            {
                DialogTheme.Show(_window,
                    L("保存 RedRT diag.toml 失败：" + ex.Message, "Failed to save RedRT diag.toml: " + ex.Message),
                    L("光追诊断设置", "RT Diagnostics"), MessageBoxButton.OK, MessageBoxImage.Error);
                RefreshRtDiagModeSelection();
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
