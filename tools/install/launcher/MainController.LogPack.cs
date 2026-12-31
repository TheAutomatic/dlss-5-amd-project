using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OptScalerNR.Launcher
{
    public sealed partial class MainController
    {
        // One-click log bundle for bug reports, modelled on the Mochizuki installer's
        // "collect logs" route: game-directory logs and configs, the launcher install log,
        // a system summary (GPU/driver/OS/RAM + game-dir listing) and the last two days of
        // driver/crash events, zipped to the desktop.
        void PackLogs()
        {
            var game = _selectedGame;
            var dirs = LogDirectories(game);
            if (dirs.Count == 0)
            {
                DialogTheme.Show(_window,
                    L("请先在游戏库中选择要收集日志的游戏。", "Select a game in the library first."),
                    L("反馈问题日志", "Bug report logs"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string tempDir = null;
            try
            {
                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                tempDir = Path.Combine(Path.GetTempPath(), "redotter-logs-" + stamp);
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                Directory.CreateDirectory(tempDir);

                int copied = CopyGameLogs(dirs, game.Exe, tempDir);
                var diagCfg = RedRtDiagnostics.LoadConfig();
                var diagTargets = new List<string>();
                if (game.IsRtxRemixMinecraft) diagTargets.Add("javaw.exe");
                if (!string.IsNullOrWhiteSpace(game.Exe)) diagTargets.Add(game.Exe);
                var diagRes = RedRtDiagnostics.CollectRedRtDiagFiles(diagTargets, diagCfg.ResolvedOutputDir(), Path.Combine(tempDir, "redrt-diag"));
                copied += diagRes.CopiedLogs;

                if (!string.IsNullOrEmpty(_currentLogPath) && File.Exists(_currentLogPath))
                {
                    File.Copy(_currentLogPath, Path.Combine(tempDir, "launcher-install" + Path.GetExtension(_currentLogPath)), true);
                    copied++;
                }

                File.WriteAllText(Path.Combine(tempDir, "system.txt"), BuildSystemSummary(game, dirs, _currentLogPath), new UTF8Encoding(false));
                var events = BuildRecentEvents(game != null ? game.Exe : null);
                if (events != null)
                    File.WriteAllText(Path.Combine(tempDir, "events.txt"), events, new UTF8Encoding(false));

                if (copied == 0 && events == null)
                {
                    DialogTheme.Show(_window,
                        L("未在游戏目录中找到可收集的日志（无 OptiScaler / mochizuki / OtterRR / ReShade / RedRT 日志）。\n请先运行一次游戏再执行打包。",
                          "No logs found in the game directory (no OptiScaler, mochizuki, OtterRR, ReShade, or RedRT logs).\nPlease run the game once before packing logs."),
                        L("反馈问题日志", "Bug report logs"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var triageTarget = game != null && game.IsRtxRemixMinecraft ? "javaw.exe" : (game != null ? game.Exe : null);
                var triage = RtLogTriage.AnalyzeDirectory(tempDir, triageTarget);
                File.WriteAllText(Path.Combine(tempDir, "rt-triage-report.txt"), triage.FormatText(true, _language == "zh"), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(tempDir, "rt-triage-report.json"), triage.FormatJson(), new UTF8Encoding(false));

                var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var zipPrefix = _language == "zh" ? "红水獭日志包-" : "RedOtter-logs-";
                var zip = Path.Combine(desktop, zipPrefix + stamp + ".zip");
                if (File.Exists(zip)) File.Delete(zip);
                ZipFile.CreateFromDirectory(tempDir, zip, System.IO.Compression.CompressionLevel.Optimal, false);

                ShowLogPackSuccessDialog(zip, triage);
            }
            catch (Exception ex)
            {
                DialogTheme.Show(_window,
                    L("打包反馈问题日志失败：" + ex.Message, "Failed to pack bug report logs: " + ex.Message),
                    L("反馈问题日志", "Bug report logs"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                try { if (tempDir != null && Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        void ShowLogPackSuccessDialog(string zip, RtTriageReport triage = null)
        {
            var title = L("反馈问题日志", "Bug report logs");
            var dialog = DialogTheme.Create(_window, title, 620);
            var panel = new StackPanel { Margin = new Thickness(22) };

            panel.Children.Add(new TextBlock
            {
                Text = L("反馈问题日志与诊断信息已成功打包到桌面：", "Bug report logs and diagnostic info have been packed to your desktop:"),
                Foreground = LauncherTheme.Brush("ThemeInk"),
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 10)
            });

            var pathBox = new Border
            {
                Background = LauncherTheme.Brush("ThemeSubtle"),
                BorderBrush = LauncherTheme.Brush("ThemeBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 14)
            };
            var pathText = new TextBox
            {
                Text = zip,
                IsReadOnly = true,
                Background = Brushes.Transparent,
                Foreground = LauncherTheme.Brush("ThemeInk"),
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap
            };
            pathBox.Child = pathText;
            panel.Children.Add(pathBox);

            if (triage != null && triage.Findings.Count > 0)
            {
                string bgKey = triage.Status == RtTriageSeverity.Red ? "ThemeDangerBg" : triage.Status == RtTriageSeverity.Yellow ? "ThemeWarningBg" : "ThemeSuccessBg";
                string fgKey = triage.Status == RtTriageSeverity.Red ? "ThemeDanger" : triage.Status == RtTriageSeverity.Yellow ? "ThemeWarning" : "ThemeSuccess";
                string badgeText = triage.Status == RtTriageSeverity.Red
                    ? L("光追体检结果：红灯（发现关键异常）", "RT Health Triage: RED (Critical issue found)")
                    : triage.Status == RtTriageSeverity.Yellow
                        ? L("光追体检结果：黄灯（发现警告项）", "RT Health Triage: YELLOW (Warnings)")
                        : L("光追体检结果：绿灯（未见光追/OtterRR 异常）", "RT Health Triage: GREEN (Healthy)");

                var triageBox = new Border
                {
                    Background = LauncherTheme.Brush(bgKey),
                    BorderBrush = LauncherTheme.Brush("ThemeBorder"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(12, 10, 12, 10),
                    Margin = new Thickness(0, 0, 0, 14)
                };
                var triageStack = new StackPanel();
                triageStack.Children.Add(new TextBlock
                {
                    Text = badgeText,
                    Foreground = LauncherTheme.Brush(fgKey),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 12.5,
                    Margin = new Thickness(0, 0, 0, 6)
                });
                var linesPanel = new StackPanel();
                foreach (var f in triage.Findings)
                {
                    string itemFg = f.Severity == RtTriageSeverity.Red ? "ThemeDanger" : f.Severity == RtTriageSeverity.Yellow ? "ThemeWarning" : "ThemeSuccess";
                    string linePrefix = f.Severity == RtTriageSeverity.Red ? "[红] " : f.Severity == RtTriageSeverity.Yellow ? "[黄] " : "[绿] ";
                    if (_language != "zh") linePrefix = f.Severity == RtTriageSeverity.Red ? "[RED] " : f.Severity == RtTriageSeverity.Yellow ? "[WARN] " : "[OK] ";
                    linesPanel.Children.Add(new TextBlock
                    {
                        Text = linePrefix + L(f.TitleZh, f.TitleEn) + "\n    " + L(f.DetailZh, f.DetailEn),
                        Foreground = LauncherTheme.Brush(itemFg),
                        FontSize = 11.5,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 4)
                    });
                }
                triageStack.Children.Add(new ScrollViewer { Content = linesPanel, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
                triageBox.Child = triageStack;
                panel.Children.Add(triageBox);
            }

            panel.Children.Add(new TextBlock
            {
                Text = L(
                    "压缩包包含以下内容：\n" +
                    "• 游戏目录（含受保护目录的 Documents / LocalAppData）下的 OptiScaler / mochizuki / OtterRR / ReShade 运行日志、GPU 挂起转储 (.dred)、崩溃转储与 INI 配置文件\n" +
                    "• 启动器安装日志、系统硬件概况（显卡型号、驱动版本、内存容量、WER LocalDumps 状态）\n" +
                    "• 近两天的显卡驱动超时重置 (TDR) 与游戏崩溃记录\n\n" +
                    "向开发者反馈问题时，请直接发送该压缩包。",
                    "The archive contains:\n" +
                    "• OptiScaler / mochizuki / OtterRR / ReShade runtime logs, GPU hang dumps (.dred), crash dumps, and INI configs (including Documents / LocalAppData for protected folders)\n" +
                    "• Launcher install log and system summary (GPU, driver version, RAM capacity, WER LocalDumps status)\n" +
                    "• Graphics driver timeout reset (TDR) and game crash events from the past 2 days\n\n" +
                    "When reporting an issue to the developer, please share this archive directly."
                ),
                Foreground = LauncherTheme.Brush("ThemeMuted"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 20)
            });

            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };

            var locateBtn = new Button
            {
                Content = L("在文件夹中定位", "Locate File"),
                MinWidth = 100,
                Margin = new Thickness(4)
            };
            locateBtn.Click += delegate
            {
                try { Process.Start("explorer.exe", "/select,\"" + zip + "\""); }
                catch { }
            };

            var copyBtn = new Button
            {
                Content = L("复制路径", "Copy Path"),
                MinWidth = 90,
                Margin = new Thickness(4)
            };
            copyBtn.Click += delegate
            {
                try
                {
                    Clipboard.SetText(zip);
                    copyBtn.Content = L("已复制！", "Copied!");
                }
                catch { }
            };

            var okBtn = new Button
            {
                Content = L("确定", "OK"),
                MinWidth = 90,
                Margin = new Thickness(4)
            };
            DialogTheme.Primary(dialog, okBtn);
            okBtn.Click += delegate { dialog.DialogResult = true; };

            buttons.Children.Add(locateBtn);
            buttons.Children.Add(copyBtn);
            buttons.Children.Add(okBtn);

            panel.Children.Add(buttons);
            DialogTheme.SetContent(dialog, panel);
            dialog.ShowDialog();
        }

        static List<string> LogDirectories(GameInfo game)
        {
            var dirs = new List<string>();
            if (game == null) return dirs;
            var exe = GamePaths.Normalize(game.Exe);
            var exeDir = exe == null ? null : Path.GetDirectoryName(exe);
            if (Directory.Exists(exeDir)) dirs.Add(exeDir);
            var root = GamePaths.Normalize(game.RootDirectory);
            // A manual EXE override may now point to a completely different game.
            if (Directory.Exists(root) && !SamePath(root, exeDir) &&
                (exe == null || exe.StartsWith(root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                dirs.Add(root);
            return dirs;
        }

        static readonly string[] GameLogPatterns = {
            "OptiScaler.log", "OptiScaler.?.log", "OptiScaler.dred", "OptiScaler*.dred", "OptiScaler.ini",
            "OtterRR.log", "OtterRR*.log", "OtterRR.dred", "OtterRR*.dred", "OtterRR.ini", "OtterRR-crash.dmp",
            "opennr_rr.log", "opennr_rr*.log", "openrr.log", "openrr*.log", "openrr.ini", "openrr-amd.log", "openrr-amd*.log", "openrr-amd.dred", "openrr-amd.ini", "openrr-amd-crash.dmp",
            "opensr.log", "opensr*.log", "opensr-amd.log", "opensr-amd*.log", "opensr-amd-crash.dmp",
            "CameraFilters.log", "CameraFilters*.log", "CameraFilters.ini",
            "dlssnr-amd.ini", "dlssnr-amd.default.ini", "nr-report.txt", "nr-report-series.txt",
            "mochizuki_nr.log", "dlssnr-amd*.log", "dlssnr-amd-crash.dmp",
            "ReShade.log", "ReShade.ini", "ReShadePreset.ini", "*_dxgi.log", "*_d3d9.log",
            "remix-dxvk.log", "d3d9.log", "dxvk_remix.log",
            "dx12_rt_summary*.json", "vk_rt_summary*.json", "vk_validation*.log", "vk_validation*.txt", "redrt*.log", "redrt*.jsonl",
            "amd-presr-install.txt", "dlssnr-amd-install.txt"
        };
        static readonly string[] HostLogs = { "dlssnr-amd.ini", "dlssnr-amd.default.ini", "dlssnr-amd*.log", "dlssnr-amd-crash.dmp", "nr-report.txt", "nr-report-series.txt" };
        static readonly string[] ResourceLogs = { "dlssnr-amd.default.ini", "nr-report.txt" };

        static int CopyGameLogs(IList<string> dirs, string exe, string dest)
        {
            int copied = 0;
            foreach (var dir in dirs)
            {
                var group = !string.IsNullOrEmpty(exe) && SamePath(dir, Path.GetDirectoryName(exe)) ? "game-exe" : "game-root";
                var resources = Path.Combine(dir, "dlssnr-amd");
                copied += CopyGlobs(dir, Path.Combine(dest, group), GameLogPatterns);
                copied += CopyGlobs(resources, Path.Combine(dest, group, "dlssnr-amd"), ResourceLogs);

                // A DLL anchor or a folder is not a process name. Never enumerate
                // other apps' data to guess the missing executable.
                if (!string.Equals(Path.GetExtension(exe), ".exe", StringComparison.OrdinalIgnoreCase)) continue;
                var docsApp = DlssnrLocalData.ResolveDocumentsAppDir(dir, exe);
                if (docsApp != null)
                {
                    var docsDest = Path.Combine(dest, "documents", Path.GetFileName(docsApp));
                    copied += CopyGlobs(docsApp, docsDest, HostLogs);
                    copied += CopyGlobs(Path.Combine(docsApp, "dlssnr-amd"), Path.Combine(docsDest, "dlssnr-amd"), ResourceLogs);
                }
                foreach (var preferred in new[] { dir, resources })
                {
                    var local = DlssnrLocalData.ResolveAppDir(preferred, exe);
                    if (local != null)
                        copied += CopyGlobs(local, Path.Combine(dest, "localappdata", Path.GetFileName(local)),
                            preferred == dir ? HostLogs : ResourceLogs);
                }
            }
            return copied;
        }

        static int CopyGlobs(string dir, string dest, IEnumerable<string> patterns)
        {
            if (!Directory.Exists(dir)) return 0;
            int n = 0;
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pattern in patterns)
            {
                string[] files;
                try { files = Directory.GetFiles(dir, pattern); }
                catch { continue; }
                foreach (var file in files)
                {
                    var name = Path.GetFileName(file);
                    if (taken.Contains(name)) continue;
                    try
                    {
                        Directory.CreateDirectory(dest);
                        File.Copy(file, Path.Combine(dest, name), true);
                        taken.Add(name);
                        n++;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            return n;
        }

        static string BuildSystemSummary(GameInfo game, IList<string> dirs, string launcherLog)
        {
            var sb = new StringBuilder();
            sb.AppendLine("game: " + (game != null ? game.DisplayName : "?"));
            sb.AppendLine("exe: " + (game != null ? game.Exe : "?"));
            sb.AppendLine("exe dir: " + (dirs.Count > 0 ? dirs[0] : "?"));
            for (int i = 1; i < dirs.Count; i++)
                sb.AppendLine("extra dir: " + dirs[i]);
            sb.AppendLine("launcher log: " + (launcherLog ?? ""));
            var acList = game != null ? FolderGameScanner.DetectAntiCheats(game.RootDirectory, game.Exe) : new string[0];
            if (acList.Length > 0)
                sb.AppendLine("anti-cheat: " + string.Join(", ", acList));
            sb.AppendLine();

            AppendCrashDiagnosticsSummary(sb, game != null ? game.Exe : null, dirs);
            sb.AppendLine();

            sb.AppendLine("GPU (registry):");
            try
            {
                var presentMap = ReadPresentDisplayDriverSubkeys();
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (key != null)
                        foreach (var name in key.GetSubKeyNames())
                        {
                            if (!char.IsDigit(name[0])) continue;
                            using (var sub = key.OpenSubKey(name))
                            {
                                if (sub == null) continue;
                                var desc = sub.GetValue("DriverDesc") as string;
                                if (string.IsNullOrEmpty(desc)) continue;
                                string state = "";
                                if (presentMap != null)
                                {
                                    bool started;
                                    state = presentMap.TryGetValue(name, out started)
                                        ? (started ? "  [present]" : "  [present, not started]")
                                        : "  [not present]";
                                }
                                sb.AppendLine("  " + name + " " + desc + "  driver " + sub.GetValue("DriverVersion") + "  " + sub.GetValue("DriverDate") + state);
                            }
                        }
                }
            }
            catch (Exception ex) { sb.AppendLine("  (registry read failed: " + ex.Message + ")"); }
            sb.AppendLine();

            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            if (GlobalMemoryStatusEx(ref mem))
                sb.AppendLine("RAM: " + Math.Round(mem.ullTotalPhys / 1073741824.0, 1) + " GB physical; commit limit " +
                              Math.Round(mem.ullTotalPageFile / 1073741824.0, 1) + " GB, available " +
                              Math.Round(mem.ullAvailPageFile / 1073741824.0, 1) + " GB");
            sb.AppendLine();

            sb.AppendLine("game directory listing:");
            try
            {
                foreach (var dir in dirs)
            {
            foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    long size = 0;
                    var file = entry as FileInfo;
                    if (file != null) { try { size = file.Length; } catch { } }
                    sb.AppendLine(string.Format("{0,12} {1}", size, entry.Name));
                }
            }
            }
            catch (Exception ex) { sb.AppendLine("  (listing failed: " + ex.Message + ")"); }
            return sb.ToString();
        }

        static void AppendCrashDiagnosticsSummary(StringBuilder sb, string gameExe, IList<string> dirs)
        {
            var dredFound = new List<string>();
            if (dirs != null)
            {
                for (int i = 0; i < dirs.Count; i++)
                {
                    if (!Directory.Exists(dirs[i])) continue;
                    foreach (var pat in new[] { "OptiScaler*.dred", "OtterRR*.dred", "openrr-amd*.dred" })
                    {
                        try
                        {
                            foreach (var file in Directory.GetFiles(dirs[i], pat))
                            {
                                var fi = new FileInfo(file);
                                dredFound.Add(fi.Name + " (" + fi.Length + " B)");
                            }
                        }
                        catch { }
                    }
                }
            }
            sb.AppendLine("DRED GPU hang dumps: " + (dredFound.Count > 0 ? string.Join(", ", dredFound.ToArray()) : "none found in game dir"));

            var exeName = string.IsNullOrEmpty(gameExe) ? null : Path.GetFileName(gameExe);
            bool globalConfigured = false;
            bool exeConfigured = false;
            string dumpFolder = null;
            object dumpType = null;
            try
            {
                const string werBase = @"SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps";
                using (var rootKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(werBase))
                {
                    if (rootKey != null)
                    {
                        globalConfigured = true;
                        dumpFolder = rootKey.GetValue("DumpFolder") as string;
                        dumpType = rootKey.GetValue("DumpType");
                        if (!string.IsNullOrEmpty(exeName))
                        {
                            using (var exeKey = rootKey.OpenSubKey(exeName))
                            {
                                if (exeKey != null)
                                {
                                    exeConfigured = true;
                                    var subFolder = exeKey.GetValue("DumpFolder") as string;
                                    if (!string.IsNullOrEmpty(subFolder)) dumpFolder = subFolder;
                                    var subType = exeKey.GetValue("DumpType");
                                    if (subType != null) dumpType = subType;
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            if (exeConfigured || globalConfigured)
            {
                sb.AppendLine("WER LocalDumps: configured (" + (exeConfigured ? "per-exe " + exeName : "global") +
                    ", DumpType=" + (dumpType != null ? dumpType.ToString() : "default") +
                    ", DumpFolder=" + (string.IsNullOrEmpty(dumpFolder) ? @"%LOCALAPPDATA%\CrashDumps" : dumpFolder) + ")");
            }
            else
            {
                var target = string.IsNullOrEmpty(exeName) ? "<Game.exe>" : exeName;
                sb.AppendLine("WER LocalDumps: not configured.");
                sb.AppendLine(@"  Hint (for hard CTD crash dumps): enable HKLM\SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps\" + target +
                    @" with REG_DWORD DumpType=2 (or 1 for minidump), DumpCount=5; dumps save to %LOCALAPPDATA%\CrashDumps.");
            }
        }

        // Returns null when event logs cannot be read (permissions, service disabled).
        static string BuildRecentEvents(string gameExe)
        {
            try
            {
                var since = DateTime.Now.AddDays(-2);
                var sb = new StringBuilder();
                var count = 0;

                using (var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName,
                    string.Format("*[System[TimeCreated[timediff(@SystemTime) <= {0}]] and (System[Level=1] or System[Level=2] or System[Level=3])]",
                        (long)TimeSpan.FromDays(2).TotalMilliseconds))))
                {
                    EventRecord rec;
                    while (count < 300 && (rec = reader.ReadEvent()) != null)
                    {
                        using (rec)
                        {
                            if (rec.TimeCreated == null || rec.TimeCreated.Value < since) continue;
                            sb.AppendLine("[" + rec.TimeCreated.Value.ToString("yyyy-MM-dd HH:mm:ss") + "] System " +
                                          rec.ProviderName + " id=" + rec.Id);
                            count++;
                        }
                    }
                }

                var exeName = string.IsNullOrEmpty(gameExe) ? null : Path.GetFileName(gameExe);
                if (exeName != null)
                {
                    using (var reader = new EventLogReader(new EventLogQuery("Application", PathType.LogName,
                        string.Format("*[System[TimeCreated[timediff(@SystemTime) <= {0}]] and (System[EventID=1000] or System[EventID=1001] or System[EventID=1002])]",
                            (long)TimeSpan.FromDays(2).TotalMilliseconds))))
                    {
                        EventRecord rec;
                        while (count < 400 && (rec = reader.ReadEvent()) != null)
                        {
                            using (rec)
                            {
                                if (rec.TimeCreated == null || rec.TimeCreated.Value < since) continue;
                                string message = null;
                                try { message = rec.FormatDescription(); } catch { }
                                if (message == null || (!message.Contains(exeName) && !message.Contains("LiveKernelEvent"))) continue;
                                sb.AppendLine("[" + rec.TimeCreated.Value.ToString("yyyy-MM-dd HH:mm:ss") + "] Application " +
                                              rec.ProviderName + " id=" + rec.Id);
                                count++;
                            }
                        }
                    }
                }
                return sb.Length > 0 ? sb.ToString() : null;
            }
            catch { return null; }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = false)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
    }
}
