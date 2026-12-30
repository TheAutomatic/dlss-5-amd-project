using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace OptScalerNR.Launcher
{
    // Standalone CameraFilters formats. Never open a game INI or decode an NR share code here.
    internal static class CameraFilterFiles
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly Dictionary<string, double[]> Bounds = new Dictionary<string, double[]> {
            {"Exposure", new double[]{-3,3}}, {"Temperature", new double[]{-1,1}},
            {"Tint", new double[]{-1,1}}, {"Brightness", new double[]{-1,1}},
            {"Contrast", new double[]{0,2}}, {"Saturation", new double[]{0,2}},
            {"Gamma", new double[]{.5,2}}, {"Sharpen", new double[]{0,5}},
            {"Vignette", new double[]{0,1}}, {"Grain", new double[]{0,.5}},
            {"Highlights", new double[]{-1,1}}, {"Shadows", new double[]{-1,1}},
            {"MidtoneContrast", new double[]{.5,1.5}}, {"HueShift", new double[]{-1,1}}
        };

        internal static string Read(string path, int limit)
        {
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length > limit) throw new InvalidDataException();
                using (var reader = new BinaryReader(stream))
                    return Utf8.GetString(reader.ReadBytes((int)stream.Length));
            }
        }

        internal static List<Dictionary<string,string>> Parse(string text)
        {
            var list = new List<Dictionary<string,string>>();
            Dictionary<string,string> current = null;
            foreach (var raw in text.TrimStart('\uFEFF').Split('\n'))
            {
                var line = raw.Trim();
                if (line.IndexOf((char)0) >= 0) throw new InvalidDataException();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                if (line == "[Preset]")
                {
                    current = new Dictionary<string,string>();
                    list.Add(current);
                    continue;
                }
                int split = line.IndexOf('=');
                if (current == null || split < 1) throw new InvalidDataException();
                string key = line.Substring(0, split).Trim(), value = line.Substring(split+1).Trim();
                if (current.ContainsKey(key)) throw new InvalidDataException();
                if (key == "Name")
                {
                    if (value.Length == 0 || Utf8.GetByteCount(value) > 63 || value.Any(char.IsControl))
                        throw new InvalidDataException();
                }
                else
                {
                    double[] bounds;
                    double number;
                    if (!Bounds.TryGetValue(key, out bounds) ||
                        !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) ||
                        double.IsNaN(number) || number < bounds[0] || number > bounds[1])
                        throw new InvalidDataException();
                    value = number.ToString("R", CultureInfo.InvariantCulture);
                }
                current.Add(key, value);
            }
            if (list.Any(p => !p.ContainsKey("Name") || p.Count < 2)) throw new InvalidDataException();
            return list;
        }

        internal static string Encode(Dictionary<string,string> preset)
        {
            var text = new StringBuilder("[Preset]\nName=").AppendLine(preset["Name"]);
            foreach (string key in Bounds.Keys)
                if (preset.ContainsKey(key)) text.Append(key).Append('=').AppendLine(preset[key]);
            return text.ToString();
        }

        static void PruneLegacyTempBackups(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                string name = Path.GetFileName(path);
                if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name) || !Directory.Exists(dir)) return;
                foreach (string stale in Directory.GetFiles(dir, name + ".*.tmp.bak"))
                {
                    try { File.Delete(stale); } catch { }
                }
            }
            catch { }
        }

        internal static void Append(string path, string snapshot, Dictionary<string,string> row)
        {
            var rows = Parse(snapshot);
            if (rows.Any(p => String.Equals(p["Name"], row["Name"], StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException();
            string next = snapshot + "\n" + Encode(row);
            if (Utf8.GetByteCount(next) > 1048576 || Parse(next).Count != rows.Count + 1)
                throw new InvalidDataException();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            string backup = path + ".bak";
            try
            {
                File.WriteAllText(temp, next, Utf8);
                if (File.Exists(path))
                {
                    if (Read(path, 1048576) != snapshot) throw new IOException();
                    File.Replace(temp, path, backup);
                }
                else if (snapshot.Length == 0) File.Move(temp, path);
                else throw new IOException();
                PruneLegacyTempBackups(path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal static string Analyze(string text, bool zh, HashSet<string> known)
        {
            if (text.Count(c => c == (char)10) > 20000) throw new InvalidDataException();
            var lines = text.TrimStart('\uFEFF').Split('\n').Select(s => s.Trim()).ToArray();
            if (!Regex.IsMatch(lines[0], @"^CameraFilters [a-zA-Z0-9.-]+ feedback-v1$") ||
                !lines.Any(s => s.StartsWith("begin backend_state=")) ||
                !lines.Any(s => s.StartsWith("end backend_state="))) throw new InvalidDataException();
            var summary = new StringBuilder(lines[0]).AppendLine();
            var calls = new Dictionary<string,long>();
            var created = new HashSet<string>();
            int rows = 0, expected = -1;
            bool incomplete = false;
            var draw = new Regex(@"^[a-fA-F0-9]+ (draw|indexed|dispatch) ([0-9A-F]{8}) [0-9]+ [0-9]+ [0-9]+ ([0-9]{1,18})$");
            foreach (string line in lines)
            {
                if (line.Length > 4096) throw new InvalidDataException();
                var m = draw.Match(line);
                if (m.Success)
                {
                    string hash = m.Groups[2].Value;
                    long count;
                    calls.TryGetValue(hash, out count);
                    calls[hash] = checked(count + long.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture));
                    rows++;
                }
                else if (line.StartsWith("created_ps ") && Regex.IsMatch(line, @"^created_ps [0-9A-F]{8} [0-9]+$"))
                    created.Add(line.Substring(11, 8));
                else if (line.StartsWith("end backend_state=") || line.StartsWith("native_candidate=") ||
                         line.StartsWith("elapsed_ms=") || line.StartsWith("presents=") ||
                         line.StartsWith("created_ps_dropped=") || line.StartsWith("exe_version="))
                {
                    foreach (Match field in Regex.Matches(line, @"(?:^| )([a-z0-9_]+)=([a-zA-Z0-9_./-]{1,64})(?= |$)"))
                    {
                        string key = field.Groups[1].Value, val = field.Groups[2].Value;
                        if (key == "reason" && val != "0")
                        {
                            string[] reasons = zh
                                ? new[] { "", "缺少文件", "校验失败", "运行时链接异常", "配置异常", "上次加载中断", "运行时冲突", "运行时加载失败" }
                                : new[] { "", "Missing files", "Integrity failure", "Runtime link error", "Configuration error", "Interrupted startup", "Runtime conflict", "Runtime load failed" };
                            int index;
                            if (int.TryParse(val, out index) && index > 0 && index < reasons.Length)
                                summary.AppendLine(reasons[index]);
                        }
                        if (key == "rows") expected = int.Parse(val, CultureInfo.InvariantCulture);
                        if (key == "presents" && val == "0") incomplete = true;
                        if ((key == "unknown" || key == "dropped" || key == "created_ps_dropped") && val != "0")
                            incomplete = true;
                        if (" native_candidate exe_version elapsed_ms backend_state reason win32 dx11_calls dx12_calls matched replaced redirected fallbacks upgraded presents unknown dropped created_ps_dropped ".Contains(" " + key + " "))
                            summary.Append(key).Append(" = ").AppendLine(val);
                    }
                }
            }
            if (rows == 0) summary.AppendLine(zh ? "没有原生绘制记录，不能据此判断不兼容。" : "No native draw rows. Compatibility is unknown.");
            if (incomplete || (expected != rows && (rows != 0 || expected >= 0))) summary.AppendLine(zh ? "记录缺失或不完整。" : "Some records are missing or incomplete.");
            summary.Append(zh ? "绘制与计算调用 " : "Draw and dispatch calls ").AppendLine(calls.Values.Sum().ToString());
            summary.Append(zh ? "仅创建的着色器 " : "Created only ").AppendLine(created.Except(calls.Keys).Count().ToString());
            if (known != null)
            {
                summary.Append(zh ? "匹配的 CRC " : "Matched CRCs ").AppendLine(calls.Keys.Count(known.Contains).ToString());
                summary.Append(zh ? "未观察到的源 CRC " : "Unseen source CRCs ").AppendLine(known.Except(calls.Keys).Except(created).Count().ToString());
            }
            summary.AppendLine(zh ? "调用次数最高的 CRC（* 表示匹配）" : "Top CRCs by calls (* = match)");
            foreach (var pair in calls.OrderByDescending(x => x.Value).Take(30))
                summary.AppendLine(pair.Key + "  " + pair.Value + (known != null && known.Contains(pair.Key) ? " *" : ""));
            return summary.ToString();
        }
    }

    public sealed partial class MainController
    {
        void InitCameraFilterTools()
        {
            var feedback = _window.FindName("CfFeedbackButton") as Button;
            var presets = _window.FindName("CfPresetButton") as Button;
            if (feedback != null) feedback.Click += delegate { ShowFilterTool(true); };
            if (presets != null) presets.Click += delegate { ShowFilterTool(false); };
        }

        static object CfFeedbackLabel(string text)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 1,10 L 11,10 M 3,10 L 3,6.2 M 6,10 L 6,2 M 9,10 L 9,4.4"),
                StrokeThickness = 1.15,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 12,
                Height = 10.5,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "ThemeInk");
            panel.Children.Add(icon);
            panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            return panel;
        }

        static object CfPresetsLabel(string text)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var glyph = new Grid
            {
                Width = 11.5,
                Height = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            };
            var tracks = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 0.8,2.0 H 10.7 M 0.8,5.75 H 10.7 M 0.8,9.5 H 10.7"),
                StrokeThickness = 1.15,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Stretch = Stretch.None,
                Opacity = 0.6
            };
            tracks.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "ThemeMuted");
            var knobs = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 1.95,2.0 A 1.65,1.65 0 1 0 5.25,2.0 A 1.65,1.65 0 1 0 1.95,2.0 Z M 6.45,5.75 A 1.65,1.65 0 1 0 9.75,5.75 A 1.65,1.65 0 1 0 6.45,5.75 Z M 3.15,9.5 A 1.65,1.65 0 1 0 6.45,9.5 A 1.65,1.65 0 1 0 3.15,9.5 Z"),
                Stretch = Stretch.None
            };
            knobs.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "ThemeUpdateDot");
            glyph.Children.Add(tracks);
            glyph.Children.Add(knobs);
            panel.Children.Add(glyph);
            panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            return panel;
        }

        void ShowFilterTool(bool feedback)
        {
            var title = "CameraFilters · " + (feedback ? L("反馈分析", "Report analysis") : L("基础预设库", "Basic presets"));
            var dialog = DialogTheme.Create(_window, title, 590);
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock {
                TextWrapping = TextWrapping.Wrap,
                Text = feedback
                    ? L("在游戏中采集 60 秒反馈，再选择 TXT。仅在本地分析，CRC 命中不能证明 HDR 生效。",
                        "Select the 60-second feedback TXT from Camera Filters. Local analysis only. CRC matches cannot verify HDR output.")
                    : L("仅管理游戏内 Insert 菜单的 14 项基础调色快切预设（全局 presets.ini，不修改 HDR / Bloom 等设置）。导入前请关闭游戏，现有预设库将自动备份。完整滤镜配置请使用下方「画面风格与配置」或分享码。",
                        "Manages only the 14 basic color quick-switch presets for the in-game Insert menu (global presets.ini; does not change HDR / Bloom / etc.). Close games before importing; the existing library is backed up. For complete filter configs, use Look & config below or Share Code.")
            });
            var actions = new WrapPanel { Margin = new Thickness(0,12,0,12) };
            var output = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 240,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8) };
            Func<string, Action, Button> add = delegate(string label, Action action) {
                var button = new Button { Content = label, Margin = new Thickness(0,0,8,4), Style = dialog.FindResource("GhostButton") as Style };
                button.Click += delegate {
                    try { action(); }
                    catch (Exception ex)
                    {
                        if (!(ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException ||
                              ex is ArgumentException || ex is FormatException || ex is OverflowException)) throw;
                        DialogTheme.Show(dialog, L("文件格式、大小或读写权限不正确，或预设库已更改。请重新打开并检查文件。",
                            "Check file format, size and permissions. Reopen if the library changed."), title);
                    }
                };
                actions.Children.Add(button);
                return button;
            };
            if (feedback)
            {
                string report = null;
                var compare = add(L("对照 HLSL", "Compare HLSL"), delegate {
                    var sources = new OpenFileDialog { Multiselect = true, Filter = "RenoDX HLSL|*.hlsl" };
                    if (sources.ShowDialog(dialog) != true) return;
                    var known = new HashSet<string>();
                    foreach (var file in sources.SafeFileNames)
                    {
                        var match = Regex.Match(file, @"0x([a-fA-F0-9]{8})(?![a-fA-F0-9])", RegexOptions.IgnoreCase);
                        if (match.Success) known.Add(match.Groups[1].Value.ToUpperInvariant());
                    }
                    if (known.Count == 0) throw new InvalidDataException();
                    output.Text = CameraFilterFiles.Analyze(report, _language == "zh", known);
                });
                compare.IsEnabled = false;
                compare.ToolTip = L("选择文件名包含 0x 加八位哈希的上游游戏着色器，可多选。", "Select game shader filenames containing 0x plus eight hex digits.");
                var open = add(L("打开反馈", "Open report"), delegate {
                    var files = new OpenFileDialog { Filter = "CameraFilters|CameraFilters-Feedback-*.txt|TXT|*.txt" };
                    if (files.ShowDialog(dialog) != true) return;
                    var text = CameraFilterFiles.Read(files.FileName, 4194304);
                    output.Text = CameraFilterFiles.Analyze(text, _language == "zh", null);
                    report = text;
                    compare.IsEnabled = true;
                });
                actions.Children.Remove(open);
                actions.Children.Insert(0, open);
                add(L("复制摘要", "Copy summary"), delegate {
                    if (output.Text.Length == 0) return;
                    try { Clipboard.SetText(output.Text); }
                    catch (System.Runtime.InteropServices.ExternalException) { DialogTheme.Show(dialog, L("剪贴板正忙。", "Clipboard busy."), title); }
                });
            }
            else
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CameraFilters", "presets.ini");
                var picker = new ComboBox { Margin = new Thickness(0,12,0,0) };
                panel.Children.Add(picker);
                string snapshot = "";
                var rows = new List<Dictionary<string,string>>();
                picker.SelectionChanged += delegate {
                    int i = picker.SelectedIndex;
                    if (i >= 0 && i < rows.Count) output.Text = CameraFilterFiles.Encode(rows[i]);
                };
                Action refresh = delegate {
                    snapshot = File.Exists(path) ? CameraFilterFiles.Read(path, 1048576) : "";
                    rows = CameraFilterFiles.Parse(snapshot);
                    picker.ItemsSource = rows.Select(p => p["Name"]).ToList();
                    if (rows.Count > 0) picker.SelectedIndex = rows.Count - 1;
                    else output.Text = L("暂无自定义预设。请在游戏中保存或导入一个预设。", "Save a custom preset in game or import one here.");
                };
                add(L("导入滤镜预设", "Import preset"), delegate {
                    refresh();
                    var files = new OpenFileDialog { Filter = "CameraFilters (*.ini)|*.ini" };
                    if (files.ShowDialog(dialog) != true) return;
                    var imported = CameraFilterFiles.Parse(CameraFilterFiles.Read(files.FileName, 65536));
                    if (imported.Count != 1) throw new InvalidDataException();
                    var row = imported[0];
                    if (rows.Any(p => string.Equals(p["Name"],row["Name"],StringComparison.OrdinalIgnoreCase)))
                    {
                        DialogTheme.Show(dialog, L("已存在同名预设，未覆盖。", "Preset name already exists. Nothing overwritten."), title);
                        return;
                    }
                    if (DialogTheme.Show(dialog, L("确认加入滤镜预设库？", "Add to CameraFilters library?") + "\n\n" +
                        CameraFilterFiles.Encode(row), title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                    CameraFilterFiles.Append(path,snapshot,row);
                    refresh();
                });
                add(L("导出所选预设", "Export selection"), delegate {
                    int i = picker.SelectedIndex;
                    if (i < 0) return;
                    var save = new SaveFileDialog { FileName = "CameraFilters-Preset.ini", Filter = "CameraFilters (*.ini)|*.ini", DefaultExt = ".ini", OverwritePrompt = false };
                    if (save.ShowDialog(dialog) != true) return;
                    if (File.Exists(save.FileName))
                    {
                        DialogTheme.Show(dialog, L("请选择新文件名，已有文件不会被覆盖。", "Choose a new filename. Existing files are never replaced."), title);
                        return;
                    }
                    using (var stream = new FileStream(save.FileName,FileMode.CreateNew,FileAccess.Write))
                    using (var writer = new StreamWriter(stream,new UTF8Encoding(false)))
                        writer.Write(CameraFilterFiles.Encode(rows[i]));
                });
                var reload = add(L("刷新", "Refresh"),refresh);
                dialog.Loaded += delegate { reload.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); };
            }
            panel.Children.Add(actions);
            panel.Children.Add(output);
            DialogTheme.SetContent(dialog,panel);
            dialog.ShowDialog();
        }
    }
}
