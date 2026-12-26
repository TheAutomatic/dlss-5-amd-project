using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace OptScalerNR.Launcher
{
    public sealed partial class MainController
    {
        const string AmdSpoofingFileName = "AmdSpoofing.asi";
        const string AmdSpoofingReleaseUrl = "https://github.com/Overclockers/OptiScaler-Releases/releases/tag/amd_spoofing_enhance_0.0.1";
        Button _unlockerImportButton, _openPluginsFolderButton, _rtProbeToggleButton, _wwmSpoofPluginButton;
        TextBlock _rtProbeGameLabel;

        void InitUnlockerPlugin()
        {
            _unlockerImportButton = _window.FindName("UnlockerImportButton") as Button;
            if (_unlockerImportButton != null) _unlockerImportButton.Click += delegate { ImportUnlockerPlugin(); };
            _wwmSpoofPluginButton = _window.FindName("WwmSpoofPluginButton") as Button;
            if (_wwmSpoofPluginButton != null) _wwmSpoofPluginButton.Click += delegate { ToggleWwmSpoofPlugin(); };
            _openPluginsFolderButton = _window.FindName("OpenPluginsFolderButton") as Button;
            if (_openPluginsFolderButton != null) _openPluginsFolderButton.Click += delegate { OpenPluginsFolder(); };
            _rtProbeToggleButton = _window.FindName("RtProbeToggleButton") as Button;
            if (_rtProbeToggleButton != null) _rtProbeToggleButton.Click += delegate { ToggleRtProbe(); };
            _rtProbeGameLabel = _window.FindName("RtProbeGameLabel") as TextBlock;
            if (_optiPatcherToggle != null)
            {
                _optiPatcherToggle.Checked += delegate { RefreshUnlockerPlugin(); };
                _optiPatcherToggle.Unchecked += delegate { RefreshUnlockerPlugin(); };
            }
        }

        void RefreshUnlockerLanguage()
        {
            if (_unlockerImportButton != null)
            {
                _unlockerImportButton.Content = L("导入 XeFG 解锁插件…", "Import XeFG unlocker…");
                _unlockerImportButton.ToolTip = L("可选 MFGUnlocker.asi、XeFGUnlock.asi 或对应 .dll（.dll 会改名为 .asi 复制）", "Pick MFGUnlocker.asi, XeFGUnlock.asi or their .dll (a .dll is copied renamed to .asi).");
            }
            if (_openPluginsFolderButton != null) _openPluginsFolderButton.Content = L("打开插件文件夹", "Open plugins folder");
            RefreshWwmSpoofPluginButton(CaptureIniGame());
            RefreshRtProbeButtonLabel(CaptureIniGame());
        }

        void RefreshRtProbeButtonLabel(IniGameIdentity game)
        {
            if (_rtProbeToggleButton == null && _rtProbeGameLabel == null) return;
            bool optiInstalled = game != null && Directory.Exists(Path.Combine(game.Directory, "OptiScaler"));
            string destDir;
            bool asiEnabled;
            bool probeInstalled = false;
            if (optiInstalled && TryGetCachedAsiInfo(game, out asiEnabled, out destDir) && !string.IsNullOrEmpty(destDir))
                probeInstalled = File.Exists(Path.Combine(destDir, RedRtDiagnostics.ProbeFileName));
            else if (optiInstalled)
                probeInstalled = RedRtDiagnostics.IsProbeInstalled(game.Directory);

            if (_rtProbeGameLabel != null)
            {
                if (game == null)
                    _rtProbeGameLabel.Text = L("DX12 光追探针：请先在首页选择一款已安装 OptiScaler 的游戏。",
                        "DX12 RT probe: Select an OptiScaler-installed game on the main view first.");
                else if (!optiInstalled)
                    _rtProbeGameLabel.Text = L("DX12 光追探针（" + game.Name + "）：需先为该游戏安装 OptiScaler。",
                        "DX12 RT probe (" + game.Name + "): Install OptiScaler for this game first.");
                else if (probeInstalled)
                    _rtProbeGameLabel.Text = L("当前游戏探针（" + game.Name + "）：已部署 redrt_dx12_probe.asi（只读统计 DX12 软硬光追，不改渲染）。",
                        "Selected game probe (" + game.Name + "): redrt_dx12_probe.asi deployed (read-only DX12 RT telemetry).");
                else
                    _rtProbeGameLabel.Text = L("当前游戏探针（" + game.Name + "）：未部署，可用于区分 DX12 硬件光追与软件回退。",
                        "Selected game probe (" + game.Name + "): Not deployed. Use to tell DX12 HW RT vs software fallback.");
            }
            if (_rtProbeToggleButton != null)
            {
                _rtProbeToggleButton.IsEnabled = optiInstalled && !IniBusy();
                _rtProbeToggleButton.Content = probeInstalled
                    ? L("移除 DX12 光追探针", "Remove DX12 RT probe")
                    : L("启用 DX12 光追探针", "Enable DX12 RT probe");
                _rtProbeToggleButton.ToolTip = L(
                    "仅在游戏运行 DX12 时按需零开销统计硬件 TLAS / DispatchRays / RayQuery 状态，不修改任何渲染行为。",
                    "Counts DX12 HW TLAS / DispatchRays / RayQuery usage with near-zero overhead without altering rendering.");
            }
        }

        string _cachedAsiIniPath;
        long _cachedAsiIniLen = -1, _cachedAsiIniTicks = -1;
        bool _cachedAsiEnabled;
        string _cachedAsiDestDir = "";

        bool TryGetCachedAsiInfo(IniGameIdentity game, out bool asiEnabled, out string destDir)
        {
            asiEnabled = false;
            destDir = "";
            if (game == null || !Directory.Exists(Path.Combine(game.Directory, "OptiScaler"))) return false;
            try
            {
                var iniPath = Path.Combine(game.Directory, "OptiScaler.ini");
                var info = new FileInfo(iniPath);
                if (!info.Exists) return false;
                if (string.Equals(_cachedAsiIniPath, info.FullName, StringComparison.OrdinalIgnoreCase) &&
                    _cachedAsiIniLen == info.Length && _cachedAsiIniTicks == info.LastWriteTimeUtc.Ticks)
                {
                    asiEnabled = _cachedAsiEnabled;
                    destDir = _cachedAsiDestDir;
                    return true;
                }
                var iniText = UnlockerPlugin.ReadIni(iniPath);
                var enabled = string.Equals(UnlockerPlugin.LoadAsiValue(iniText), "true", StringComparison.OrdinalIgnoreCase);
                var dir = UnlockerPlugin.DestinationDirectory(game.Directory, iniText);
                _cachedAsiIniPath = info.FullName;
                _cachedAsiIniLen = info.Length;
                _cachedAsiIniTicks = info.LastWriteTimeUtc.Ticks;
                _cachedAsiEnabled = enabled;
                _cachedAsiDestDir = dir;
                asiEnabled = enabled;
                destDir = dir;
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        bool CanShowUnlockerPlugin(IniGameIdentity game)
        {
            if (game == null || !Directory.Exists(Path.Combine(game.Directory, "OptiScaler"))) return false;
            // ASI plugins are on by default now; OptiPatcher still implies plugin loading.
            if (_optiPatcherToggle != null && _optiPatcherToggle.IsChecked == true) return true;
            bool enabled;
            string destDir;
            return TryGetCachedAsiInfo(game, out enabled, out destDir) && enabled;
        }

        static bool IsWwmGame(GameInfo game)
        {
            return game != null && string.Equals(BuiltInAsiPresets.DetectCategory(game), "wwm", StringComparison.OrdinalIgnoreCase);
        }

        bool IsWwmIniGame(IniGameIdentity game)
        {
            if (game == null) return false;
            if (_selectedGame != null && !string.IsNullOrEmpty(_selectedGame.Exe) &&
                SamePath(Path.GetDirectoryName(_selectedGame.Exe), game.Directory) && IsWwmGame(_selectedGame))
                return true;
            return string.Equals(BuiltInAsiPresets.DetectCategory("", game.Directory, game.Directory, game.Name), "wwm", StringComparison.OrdinalIgnoreCase);
        }

        static string FindAmdSpoofingSourcePath(string packageRoot)
        {
            if (string.IsNullOrWhiteSpace(packageRoot)) return "";
            foreach (var rel in new[]
            {
                Path.Combine("OptiScaler", "plugins", AmdSpoofingFileName),
                Path.Combine("plugins", AmdSpoofingFileName),
                AmdSpoofingFileName
            })
            {
                var cand = Path.Combine(packageRoot, rel);
                if (File.Exists(cand)) return cand;
            }
            return "";
        }

        void RefreshWwmSpoofPluginButton(IniGameIdentity game)
        {
            if (_wwmSpoofPluginButton == null) return;
            bool optiInstalled = game != null && Directory.Exists(Path.Combine(game.Directory, "OptiScaler"));
            bool show = optiInstalled && IsWwmIniGame(game);
            _wwmSpoofPluginButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _wwmSpoofPluginButton.IsEnabled = show && !IniBusy();
            if (!show) return;
            bool installed = false;
            string destDir;
            bool asiEnabled;
            if (TryGetCachedAsiInfo(game, out asiEnabled, out destDir) && !string.IsNullOrEmpty(destDir))
                installed = File.Exists(Path.Combine(destDir, AmdSpoofingFileName));
            else
                installed = File.Exists(Path.Combine(UnlockerPlugin.DestinationDirectory(game.Directory, UnlockerPlugin.ReadIni(Path.Combine(game.Directory, "OptiScaler.ini"))), AmdSpoofingFileName));
            _wwmSpoofPluginButton.Content = installed
                ? L("移除燕云 DLSS 扩展插件", "Remove WWM DLSS plugin")
                : L("启用燕云 DLSS 扩展插件", "Enable WWM DLSS plugin");
            _wwmSpoofPluginButton.ToolTip = L(
                "AmdSpoofing.asi（不保证是否存在反作弊影响，请自行决定是否使用）\n" + AmdSpoofingReleaseUrl,
                "AmdSpoofing.asi (anti-cheat impact is not guaranteed; use at your own discretion)\n" + AmdSpoofingReleaseUrl);
        }

        void RefreshUnlockerPlugin()
        {
            var game = CaptureIniGame();
            if (_unlockerImportButton != null)
            {
                _unlockerImportButton.Visibility = CanShowUnlockerPlugin(game) ? Visibility.Visible : Visibility.Collapsed;
                _unlockerImportButton.IsEnabled = !IniBusy();
            }
            RefreshWwmSpoofPluginButton(game);
            if (_openPluginsFolderButton != null)
            {
                bool installed = game != null && Directory.Exists(Path.Combine(game.Directory, "OptiScaler"));
                _openPluginsFolderButton.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
                _openPluginsFolderButton.IsEnabled = installed && !IniBusy();
            }
            if (_rtProbeToggleButton != null)
            {
                bool installed = game != null && Directory.Exists(Path.Combine(game.Directory, "OptiScaler"));
                _rtProbeToggleButton.Visibility = Visibility.Visible;
                _rtProbeToggleButton.IsEnabled = installed && !IniBusy();
                RefreshRtProbeButtonLabel(game);
            }
            else if (_rtProbeGameLabel != null)
            {
                RefreshRtProbeButtonLabel(game);
            }
            RefreshRedRtRecommendBar();
        }

        void OpenPluginsFolder()
        {
            if (IniBusy()) return;
            var game = CaptureIniGame();
            if (game == null) return;
            try
            {
                var directory = UnlockerPlugin.DestinationDirectory(game.Directory, UnlockerPlugin.ReadIni(Path.Combine(game.Directory, "OptiScaler.ini")));
                if (!Directory.Exists(Path.Combine(game.Directory, "OptiScaler")) || !Directory.Exists(directory))
                {
                    SetIniStatus("plugins-missing", "");
                    return;
                }
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + directory + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) { UnlockerStatus(L("无法打开插件文件夹：", "Could not open plugins folder: ") + ex.Message); }
        }

        void UnlockerStatus(string text)
        {
            SetIniStatus("unlocker", text);
            AppendLog("unlocker: " + text);
        }

        bool UnlockerGameRunning(string executable)
        {
            if (string.IsNullOrWhiteSpace(executable)) return false;
            var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable));
            try
            {
                foreach (var process in processes)
                {
                    try
                    {
                        if (process.HasExited) continue;
                        var module = process.MainModule;
                        if (module == null || SamePath(module.FileName, executable)) return true;
                    }
                    catch (System.ComponentModel.Win32Exception) { return true; }
                    catch (InvalidOperationException) { if (!process.HasExited) return true; }
                    catch (NotSupportedException) { return true; }
                }
                return false;
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }

        bool RefuseRunningUnlockerGame(string executable)
        {
            if (!UnlockerGameRunning(executable)) return false;
            UnlockerStatus(L("请先关闭游戏，再导入解锁插件（同名进程无法验证路径时也需先关闭）。", "Close the game before importing the unlocker (also close a same-name process whose path cannot be verified)."));
            return true;
        }

        void ImportUnlockerPlugin()
        {
            var game = CaptureIniGame();
            if (!CanUseIniGame(game)) { AppendLog("unlocker: " + _iniStatus); return; }
            if (!CanShowUnlockerPlugin(game))
            {
                UnlockerStatus(L("请先为所选游戏安装 OptiScaler 并启用 ASI 加载。", "Install OptiScaler for the selected game and enable ASI loading first."));
                return;
            }
            var executable = _selectedGame.Exe;
            var comparisonGame = _selectedGame;
            var picker = new OpenFileDialog {
                Title = L("导入解锁插件：MFGUnlocker.asi / XeFGUnlock.asi", "Import unlocker: MFGUnlocker.asi / XeFGUnlock.asi"),
                Filter = "Plugin files (*.asi;*.dll)|*.asi;*.dll", CheckFileExists = true, RestoreDirectory = true
            };
            if (picker.ShowDialog(_window) != true) { UnlockerStatus(L("已取消导入。", "Import cancelled.")); return; }
            if (!CanUseIniGame(game)) { AppendLog("unlocker: " + _iniStatus); return; }
            var locked = false;
            var busy = false;
            var copied = false;
            var outcome = "";
            try
            {
                var name = UnlockerPlugin.DestinationName(picker.FileName);
                UnlockerPlugin.ValidatePe(picker.FileName);
                if (RefuseRunningUnlockerGame(executable)) return;
                locked = TryLockTarget(game.Directory);
                if (!locked) { UnlockerStatus(L("游戏文件夹已被另一个启动器锁定。", "The game folder is locked by another launcher.")); return; }
                SetBusy(true, "unlocker-plugin"); busy = true;
                var iniPath = Path.Combine(game.Directory, "OptiScaler.ini");
                var directory = UnlockerPlugin.DestinationDirectory(game.Directory, UnlockerPlugin.ReadIni(iniPath));
                var destination = Path.Combine(directory, name);
                var exists = File.Exists(destination);
                if (exists)
                {
                    var identical = SamePath(picker.FileName, destination) || UnlockerPlugin.Identical(picker.FileName, destination);
                    if (identical)
                    {
                        var same = L("已是同一文件，无需覆盖", "Same file already installed");
                        UnlockerStatus(same);
                        if (DialogTheme.Show(_window, same + L("。仍要强制重新复制吗？", ". Force re-copy anyway?"), L("导入 XeFG 解锁插件", "Import XeFG unlocker"), MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes) return;
                    }
                    else
                    {
                        var choice = DialogTheme.Show(_window,
                            L("目标已存在不同文件：", "A different file already exists: ") + destination + "\n\n" +
                            L("是：覆盖（旧文件先复制为 <name>.bak-<yyyyMMdd-HHmmss-fff>，再同盘原子替换）\n否：保留现有文件\n取消：取消导入", "Yes: overwrite (copy the old file to <name>.bak-<yyyyMMdd-HHmmss-fff>, then atomically replace on the same volume)\nNo: keep the existing file\nCancel: cancel import"),
                            L("覆盖解锁插件？", "Overwrite unlocker plugin?"), MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
                        if (choice != MessageBoxResult.Yes)
                        {
                            UnlockerStatus(choice == MessageBoxResult.No ? L("已保留现有插件。", "Kept the existing plugin.") : L("已取消导入。", "Import cancelled."));
                            return;
                        }
                    }
                }
                if (RefuseRunningUnlockerGame(executable)) return;
                var backup = UnlockerPlugin.CopyAtomic(picker.FileName, destination, exists);
                copied = true;
                outcome = L("已导入解锁插件：", "Unlocker imported: ") + destination;
                if (backup.Length > 0) outcome += "\n" + L("旧插件备份：", "Original plugin backup: ") + backup;
                if (UnlockerPlugin.HasMultipleUnlockers(directory)) outcome += "\n" + L("建议只保留一个帧生成解锁器（多解锁器可能冲突）", "Keep only one frame-generation unlocker (multiple unlockers can conflict).");
                var value = UnlockerPlugin.LoadAsiValue(UnlockerPlugin.ReadIni(iniPath));
                var enable = value.Length == 0 || string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase);
                if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
                    enable = DialogTheme.Show(_window, L("游戏 INI 明确关闭了 LoadAsiPlugins。要启用 ASI 插件加载吗？", "The game INI explicitly disables LoadAsiPlugins. Enable ASI plugin loading?"), L("启用 ASI 加载？", "Enable ASI loading?"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
                if (enable)
                {
                    var iniBackup = UnlockerPlugin.EnableAsi(iniPath);
                    outcome += "\n" + L("已启用 LoadAsiPlugins。", "LoadAsiPlugins enabled.");
                    if (iniBackup.Length > 0) outcome += " " + L("INI 备份：", "INI backup: ") + iniBackup;
                }
                else if (!string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                    outcome += "\n" + L("插件在启用 LoadAsiPlugins 前不会加载。", "The plugin will not load until LoadAsiPlugins is enabled.");
                UnlockerStatus(outcome);
            }
            catch (Exception ex)
            {
                UnlockerStatus((copied ? outcome + "\n" + L("插件已复制，但后续操作失败：", "Plugin copied, but a subsequent operation failed: ") : L("导入失败（需为 4KB–100MB 的 AMD64 PE .asi/.dll 插件）：", "Import failed (requires a 4 KB–100 MB AMD64 PE .asi/.dll plugin): ")) + ex.Message);
            }
            finally
            {
                if (locked) ReleaseLock();
                if (busy) { SetBusy(false, ""); UpdatePrimaryButtonState(); }
                RefreshProfileActions();
                // The whole library kept its verdicts; only this game's folder was written.
                if (copied) RecheckPackageComparison(comparisonGame);
            }
        }

        void ToggleRtProbe()
        {
            var game = CaptureIniGame();
            if (!CanUseIniGame(game)) { AppendLog("rt-probe: " + _iniStatus); return; }
            if (!Directory.Exists(Path.Combine(game.Directory, "OptiScaler")))
            {
                UnlockerStatus(L("请先为所选游戏安装 OptiScaler。", "Install OptiScaler for the selected game first."));
                return;
            }
            var executable = _selectedGame != null ? _selectedGame.Exe : "";
            var comparisonGame = _selectedGame;
            var installedPath = RedRtDiagnostics.GetInstalledProbePath(game.Directory);
            var removing = !string.IsNullOrEmpty(installedPath) && File.Exists(installedPath);
            if (RefuseRunningUnlockerGame(executable)) return;

            string sourcePath = "";
            if (!removing)
            {
                sourcePath = RedRtDiagnostics.FindProbeSourcePath(_packageRoot, ActiveRedRtUpdateDir());
                if (string.IsNullOrEmpty(sourcePath))
                {
                    var picker = new OpenFileDialog
                    {
                        Title = L("选择 redrt_dx12_probe.asi 探针文件", "Select redrt_dx12_probe.asi"),
                        Filter = "RedRT DX12 Probe (redrt_dx12_probe.asi;*.asi;*.dll)|redrt_dx12_probe.asi;*.asi;*.dll",
                        CheckFileExists = true,
                        RestoreDirectory = true
                    };
                    if (picker.ShowDialog(_window) != true)
                    {
                        UnlockerStatus(L("未找到 redrt_dx12_probe.asi（可先运行 RedRT 安装脚本写入 %LOCALAPPDATA%\\RedRT\\），已取消。",
                            "redrt_dx12_probe.asi not found (install RedRT to %LOCALAPPDATA%\\RedRT\\ or select it manually). Cancelled."));
                        return;
                    }
                    sourcePath = picker.FileName;
                }
            }

            if (!CanUseIniGame(game)) { AppendLog("rt-probe: " + _iniStatus); return; }
            bool locked = false;
            bool busy = false;
            bool changed = false;
            try
            {
                if (!removing) UnlockerPlugin.ValidatePe(sourcePath);
                if (RefuseRunningUnlockerGame(executable)) return;
                locked = TryLockTarget(game.Directory);
                if (!locked) { UnlockerStatus(L("游戏文件夹已被另一个启动器锁定。", "The game folder is locked by another launcher.")); return; }
                SetBusy(true, "rt-probe"); busy = true;

                var iniPath = Path.Combine(game.Directory, "OptiScaler.ini");
                var destDir = UnlockerPlugin.DestinationDirectory(game.Directory, UnlockerPlugin.ReadIni(iniPath));
                var destPath = Path.Combine(destDir, RedRtDiagnostics.ProbeFileName);

                if (removing)
                {
                    if (File.Exists(destPath)) File.Delete(destPath);
                    changed = true;
                    UnlockerStatus(L("已从该游戏移除 DX12 光追探针：", "Removed DX12 RT probe: ") + destPath);
                }
                else
                {
                    bool probeCopied = false;
                    bool iniUpdated = false;
                    bool diagUpdated = false;
                    string iniBackup = "";
                    var exists = File.Exists(destPath);
                    if (!exists || !UnlockerPlugin.Identical(sourcePath, destPath))
                    {
                        UnlockerPlugin.CopyAtomic(sourcePath, destPath, exists);
                        probeCopied = true;
                    }
                    var value = UnlockerPlugin.LoadAsiValue(UnlockerPlugin.ReadIni(iniPath));
                    var enableAsi = value.Length == 0 || string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase);
                    if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
                        enableAsi = DialogTheme.Show(_window, L("游戏 INI 明确关闭了 LoadAsiPlugins。要启用 ASI 插件加载吗？", "The game INI explicitly disables LoadAsiPlugins. Enable ASI plugin loading?"), L("启用 ASI 加载？", "Enable ASI loading?"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
                    if (enableAsi)
                    {
                        iniBackup = UnlockerPlugin.EnableAsi(iniPath);
                        iniUpdated = true;
                    }

                    var cfg = RedRtDiagnostics.LoadConfig();
                    if (cfg.Mode == "off")
                    {
                        cfg.Mode = "lite";
                        cfg.TargetExe = "";
                        if (string.IsNullOrWhiteSpace(cfg.OutputDir)) cfg.OutputDir = RedRtDiagnostics.DefaultOutputDir();
                        RedRtDiagnostics.SaveConfig(cfg);
                        diagUpdated = true;
                        RefreshRtDiagModeSelection();
                    }
                    changed = probeCopied || iniUpdated;
                    var msg = (probeCopied
                        ? L("已部署 DX12 光追探针（当前诊断档位：" + cfg.Mode + "）：", "Deployed DX12 RT probe (active diag mode=" + cfg.Mode + "): ")
                        : L("DX12 光追探针已是最新（当前诊断档位：" + cfg.Mode + "）：", "DX12 RT probe up to date (active diag mode=" + cfg.Mode + "): ")) + destPath;
                    if (iniUpdated)
                    {
                        msg += "\n" + L("已启用 LoadAsiPlugins。", "LoadAsiPlugins enabled.");
                        if (iniBackup.Length > 0) msg += " " + L("INI 备份：", "INI backup: ") + iniBackup;
                    }
                    else if (!string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                    {
                        msg += "\n" + L("注意：LoadAsiPlugins 未启用，游戏启动时不会加载探针。", "Note: LoadAsiPlugins is not enabled; probe will not load until enabled.");
                    }
                    if (diagUpdated)
                        msg += "\n" + L("已自动开启 RedRT 轻量体检。", "Automatically enabled RedRT Lite diagnostics.");
                    UnlockerStatus(msg);
                }
            }
            catch (Exception ex)
            {
                UnlockerStatus(L("DX12 光追探针操作失败：", "DX12 RT probe update failed: ") + ex.Message);
            }
            finally
            {
                if (locked) ReleaseLock();
                if (busy) { SetBusy(false, ""); UpdatePrimaryButtonState(); }
                RefreshProfileActions();
                RefreshUnlockerPlugin();
                RefreshRedRtCard();
                if (changed && comparisonGame != null) RecheckPackageComparison(comparisonGame);
            }
        }

        void ToggleWwmSpoofPlugin()
        {
            var game = CaptureIniGame();
            if (!CanUseIniGame(game)) { AppendLog("wwm-spoof: " + _iniStatus); return; }
            if (!IsWwmIniGame(game) || !Directory.Exists(Path.Combine(game.Directory, "OptiScaler")))
            {
                UnlockerStatus(L("请先选择已安装 OptiScaler 的《燕云十六声 / Where Winds Meet》。", "Select a Where Winds Meet installation with OptiScaler first."));
                return;
            }
            var executable = _selectedGame != null ? _selectedGame.Exe : "";
            var comparisonGame = _selectedGame;
            var iniPath = Path.Combine(game.Directory, "OptiScaler.ini");
            var destDir = UnlockerPlugin.DestinationDirectory(game.Directory, UnlockerPlugin.ReadIni(iniPath));
            var destPath = Path.Combine(destDir, AmdSpoofingFileName);
            var removing = File.Exists(destPath);
            if (RefuseRunningUnlockerGame(executable)) return;

            string sourcePath = "";
            if (!removing)
            {
                var prompt = L(
                    "是否为《燕云十六声 / Where Winds Meet》提供额外的 DLSS 支持（安装 AmdSpoofing.asi）？\n\n不保证是否存在反作弊影响，请自行决定是否使用。",
                    "Provide extra DLSS support for Where Winds Meet (install AmdSpoofing.asi)?\n\nAnti-cheat impact is not guaranteed; use at your own discretion.");
                if (DialogTheme.Show(_window, prompt, _window.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;

                sourcePath = FindAmdSpoofingSourcePath(_packageRoot);
                if (string.IsNullOrEmpty(sourcePath))
                {
                    var picker = new OpenFileDialog
                    {
                        Title = L("选择 AmdSpoofing.asi 插件文件", "Select AmdSpoofing.asi"),
                        Filter = "AmdSpoofing plugin (AmdSpoofing.asi;*.asi;*.dll)|AmdSpoofing.asi;*.asi;*.dll",
                        CheckFileExists = true,
                        RestoreDirectory = true
                    };
                    if (picker.ShowDialog(_window) != true)
                    {
                        UnlockerStatus(L("当前安装包未包含 AmdSpoofing.asi，已取消。发布页：", "AmdSpoofing.asi is not bundled in this package. Cancelled. Release: ") + AmdSpoofingReleaseUrl);
                        return;
                    }
                    sourcePath = picker.FileName;
                }
            }

            if (!CanUseIniGame(game)) { AppendLog("wwm-spoof: " + _iniStatus); return; }
            bool locked = false;
            bool busy = false;
            bool changed = false;
            try
            {
                if (!removing) UnlockerPlugin.ValidatePe(sourcePath);
                if (RefuseRunningUnlockerGame(executable)) return;
                locked = TryLockTarget(game.Directory);
                if (!locked) { UnlockerStatus(L("游戏文件夹已被另一个启动器锁定。", "The game folder is locked by another launcher.")); return; }
                SetBusy(true, "wwm-spoof"); busy = true;

                iniPath = Path.Combine(game.Directory, "OptiScaler.ini");
                destDir = UnlockerPlugin.DestinationDirectory(game.Directory, UnlockerPlugin.ReadIni(iniPath));
                destPath = Path.Combine(destDir, AmdSpoofingFileName);

                if (removing)
                {
                    if (File.Exists(destPath)) File.Delete(destPath);
                    changed = true;
                    UnlockerStatus(L("已移除 AmdSpoofing.asi：", "Removed AmdSpoofing.asi: ") + destPath);
                }
                else
                {
                    bool pluginCopied = false;
                    bool iniUpdated = false;
                    string iniBackup = "";
                    var exists = File.Exists(destPath);
                    if (!exists || !UnlockerPlugin.Identical(sourcePath, destPath))
                    {
                        UnlockerPlugin.CopyAtomic(sourcePath, destPath, exists);
                        pluginCopied = true;
                    }
                    var value = UnlockerPlugin.LoadAsiValue(UnlockerPlugin.ReadIni(iniPath));
                    var enableAsi = value.Length == 0 || string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase);
                    if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
                        enableAsi = DialogTheme.Show(_window, L("游戏 INI 明确关闭了 LoadAsiPlugins。要启用 ASI 插件加载吗？", "The game INI explicitly disables LoadAsiPlugins. Enable ASI plugin loading?"), L("启用 ASI 加载？", "Enable ASI loading?"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
                    if (enableAsi)
                    {
                        iniBackup = UnlockerPlugin.EnableAsi(iniPath);
                        iniUpdated = true;
                    }
                    changed = pluginCopied || iniUpdated;
                    var msg = (pluginCopied
                        ? L("已安装 AmdSpoofing.asi：", "Installed AmdSpoofing.asi: ")
                        : L("AmdSpoofing.asi 已是最新：", "AmdSpoofing.asi up to date: ")) + destPath;
                    if (iniUpdated)
                    {
                        msg += "\n" + L("已启用 LoadAsiPlugins。", "LoadAsiPlugins enabled.");
                        if (iniBackup.Length > 0) msg += " " + L("INI 备份：", "INI backup: ") + iniBackup;
                    }
                    else if (!string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                    {
                        msg += "\n" + L("注意：LoadAsiPlugins 未启用，游戏启动时不会加载插件。", "Note: LoadAsiPlugins is not enabled; plugin will not load until enabled.");
                    }
                    UnlockerStatus(msg);
                }
            }
            catch (Exception ex)
            {
                UnlockerStatus(L("AmdSpoofing.asi 操作失败：", "AmdSpoofing.asi update failed: ") + ex.Message);
            }
            finally
            {
                if (locked) ReleaseLock();
                if (busy) { SetBusy(false, ""); UpdatePrimaryButtonState(); }
                RefreshProfileActions();
                RefreshUnlockerPlugin();
                if (changed && comparisonGame != null) RecheckPackageComparison(comparisonGame);
            }
        }
    }
}
