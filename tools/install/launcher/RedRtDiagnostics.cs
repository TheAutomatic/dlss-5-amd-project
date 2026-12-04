using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace OptScalerNR.Launcher
{
    public sealed class RedRtDiagConfig
    {
        public string Mode = "off"; // "off" | "lite" | "full"
        public string OutputDir = "";
        public string TargetExe = "";
        public int FlushIntervalSec = 10;

        public string ResolvedOutputDir()
        {
            return string.IsNullOrWhiteSpace(OutputDir)
                ? RedRtDiagnostics.DefaultOutputDir()
                : OutputDir.Trim();
        }
    }

    public struct RedRtDiagCollectionResult
    {
        public int CopiedLogs;
        public bool CopiedConfig;
        public int TotalCopied { get { return CopiedLogs + (CopiedConfig ? 1 : 0); } }
    }

    internal static class RedRtDiagnostics
    {
        public const string ProbeFileName = "redrt_dx12_probe.asi";

        public static string DefaultConfigDir()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local)) local = Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "";
            return string.IsNullOrWhiteSpace(local) ? "" : Path.Combine(local, "RedRT");
        }

        public static string DefaultConfigPath()
        {
            var dir = DefaultConfigDir();
            return string.IsNullOrEmpty(dir) ? "" : Path.Combine(dir, "diag.toml");
        }

        public static string DefaultOutputDir()
        {
            var dir = DefaultConfigDir();
            return string.IsNullOrEmpty(dir) ? Path.Combine(Path.GetTempPath(), "RedRT_diag") : Path.Combine(dir, "diag");
        }

        public static string NormalizeMode(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "off";
            var v = value.Trim().ToLowerInvariant();
            if (v == "lite" || v == "light" || v == "1") return "lite";
            if (v == "full" || v == "2") return "full";
            return "off";
        }

        public static int ClampFlushSeconds(int seconds)
        {
            if (seconds < 2) return 2;
            if (seconds > 300) return 300;
            return seconds;
        }

        public static int ClampFlushSeconds64(long seconds)
        {
            if (seconds < 2L) return 2;
            if (seconds > 300L) return 300;
            return (int)seconds;
        }

        // Byte-identical with C++ rdna4::SanitizeDiagFileToken (operates on UTF-8 bytes after stripping basename + .exe).
        public static string SanitizeDiagFileToken(string exePathOrName)
        {
            var name = (exePathOrName ?? "").Trim();
            var idx = name.LastIndexOfAny(new[] { '\\', '/' });
            if (idx >= 0) name = name.Substring(idx + 1);
            var utf8 = Encoding.UTF8.GetBytes(name);
            var ascii = new byte[utf8.Length];
            for (int i = 0; i < utf8.Length; i++)
            {
                byte b = utf8[i];
                if (b >= (byte)'A' && b <= (byte)'Z')
                    b = (byte)(b - (byte)'A' + (byte)'a');
                ascii[i] = b;
            }
            int effLen = ascii.Length;
            if (effLen > 4 &&
                ascii[effLen - 4] == (byte)'.' &&
                ascii[effLen - 3] == (byte)'e' &&
                ascii[effLen - 2] == (byte)'x' &&
                ascii[effLen - 1] == (byte)'e')
            {
                effLen -= 4;
            }
            var sb = new StringBuilder(effLen);
            for (int i = 0; i < effLen; i++)
            {
                byte b = ascii[i];
                bool ok = (b >= (byte)'a' && b <= (byte)'z') ||
                          (b >= (byte)'0' && b <= (byte)'9') ||
                          b == (byte)'-' ||
                          b == (byte)'_';
                sb.Append(ok ? (char)b : '_');
            }
            var res = sb.ToString().TrimEnd('_');
            return string.IsNullOrEmpty(res) ? "unknown" : res;
        }

        public static RedRtDiagConfig LoadConfig(string overrideConfigPath = null)
        {
            var cfg = new RedRtDiagConfig();
            var path = string.IsNullOrWhiteSpace(overrideConfigPath) ? DefaultConfigPath() : overrideConfigPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return cfg;
            try
            {
                var text = File.ReadAllText(path, Encoding.UTF8);
                ParseTomlIntoConfig(text, cfg);
            }
            catch { }
            cfg.Mode = NormalizeMode(cfg.Mode);
            cfg.FlushIntervalSec = ClampFlushSeconds(cfg.FlushIntervalSec);
            return cfg;
        }

        public static void SaveConfig(RedRtDiagConfig cfg, string overrideConfigPath = null)
        {
            if (cfg == null) cfg = new RedRtDiagConfig();
            var path = string.IsNullOrWhiteSpace(overrideConfigPath) ? DefaultConfigPath() : overrideConfigPath;
            if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("Cannot resolve %LOCALAPPDATA%\\RedRT\\diag.toml.");

            var mode = NormalizeMode(cfg.Mode);
            var outDir = string.IsNullOrWhiteSpace(cfg.OutputDir)
                ? (mode == "off" ? "" : DefaultOutputDir())
                : cfg.OutputDir.Trim();
            var target = (cfg.TargetExe ?? "").Trim();
            var flush = ClampFlushSeconds(cfg.FlushIntervalSec);

            var sb = new StringBuilder();
            sb.AppendLine("# RedRT runtime diagnostics config (managed by OptiScaler NR Launcher)");
            sb.AppendLine("[diag]");
            sb.AppendLine("mode = \"" + EscapeTomlBasicString(mode) + "\"");
            sb.AppendLine("output_dir = \"" + EscapeTomlBasicString(outDir) + "\"");
            sb.AppendLine("target_exe = \"" + EscapeTomlBasicString(target) + "\"");
            sb.AppendLine("flush_interval_sec = " + flush.ToString(CultureInfo.InvariantCulture));

            var parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            var bytes = new UTF8Encoding(false).GetBytes(sb.ToString());
            var tmp = path + ".stage-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        public static string EscapeTomlBasicString(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var sb = new StringBuilder(value.Length + 8);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        sb.Append(c < '\x20' ? ' ' : c);
                        break;
                }
            }
            return sb.ToString();
        }

        static string StripTomlCommentOutsideQuotes(string line)
        {
            bool inDouble = false;
            bool inSingle = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inDouble)
                {
                    if (c == '\\' && i + 1 < line.Length) { i++; continue; }
                    if (c == '"') inDouble = false;
                }
                else if (inSingle)
                {
                    if (c == '\'') inSingle = false;
                }
                else
                {
                    if (c == '"') inDouble = true;
                    else if (c == '\'') inSingle = true;
                    else if (c == '#') return line.Substring(0, i).TrimEnd();
                }
            }
            return line;
        }

        static void ParseTomlIntoConfig(string text, RedRtDiagConfig cfg)
        {
            string section = "";
            foreach (var raw in Regex.Split(text ?? "", @"\r\n|\r|\n"))
            {
                var line = StripTomlCommentOutsideQuotes(raw.TrimStart('\ufeff').Trim());
                if (line.Length == 0) continue;
                if (line.StartsWith("[[", StringComparison.Ordinal))
                {
                    section = "__invalid_array__";
                    continue;
                }
                if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
                {
                    section = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant();
                    continue;
                }
                if (section != "" && section != "diag") continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line.Substring(0, eq).Trim().ToLowerInvariant();
                var rhs = line.Substring(eq + 1).Trim();
                string strVal;
                long intVal;
                if (TryParseTomlString(rhs, out strVal))
                {
                    if (key == "mode") cfg.Mode = NormalizeMode(strVal);
                    else if (key == "output_dir") cfg.OutputDir = strVal.Trim();
                    else if (key == "target_exe") cfg.TargetExe = strVal.Trim();
                }
                else if (TryParseTomlInt(rhs, out intVal))
                {
                    if (key == "flush_interval_sec") cfg.FlushIntervalSec = ClampFlushSeconds64(intVal);
                }
            }
        }

        static bool TryParseTomlString(string raw, out string value)
        {
            value = "";
            if (string.IsNullOrEmpty(raw)) return false;
            char q = raw[0];
            if (q != '"' && q != '\'') return false;
            var sb = new StringBuilder();
            for (int i = 1; i < raw.Length; i++)
            {
                char c = raw[i];
                if (q == '"' && c == '\\')
                {
                    if (i + 1 >= raw.Length) return false;
                    char esc = raw[++i];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        default: return false;
                    }
                    continue;
                }
                if (c == q)
                {
                    var tail = raw.Substring(i + 1).Trim();
                    if (tail.Length == 0 || tail[0] == '#')
                    {
                        value = sb.ToString();
                        return true;
                    }
                    return false;
                }
                sb.Append(c);
            }
            return false;
        }

        // Strict TOML 1.0 decimal 64-bit integer parser (matches C++ toml_parser.cpp).
        static bool TryParseTomlInt(string raw, out long value)
        {
            value = 0;
            if (string.IsNullOrEmpty(raw)) return false;
            var hash = raw.IndexOf('#');
            if (hash >= 0) raw = raw.Substring(0, hash);
            var s = raw.Trim();
            if (s.Length == 0) return false;

            int i = 0;
            bool negative = false;
            if (s[i] == '+' || s[i] == '-')
            {
                negative = s[i] == '-';
                i++;
            }
            if (i >= s.Length || s[i] < '0' || s[i] > '9') return false;
            if (s[i] == '0' && i + 1 < s.Length) return false;

            ulong acc = 0;
            bool prevUnderscore = false;
            for (; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '_')
                {
                    if (prevUnderscore || i + 1 >= s.Length) return false;
                    prevUnderscore = true;
                    continue;
                }
                if (c < '0' || c > '9') return false;
                prevUnderscore = false;
                ulong digit = (ulong)(c - '0');
                ulong limit = negative ? ((ulong)long.MaxValue + 1UL) : (ulong)long.MaxValue;
                if (acc > (limit - digit) / 10UL) return false;
                acc = acc * 10UL + digit;
            }
            if (prevUnderscore) return false;
            value = negative
                ? (acc == (ulong)long.MaxValue + 1UL ? long.MinValue : -(long)acc)
                : (long)acc;
            return true;
        }

        public static string FindProbeSourcePath(string packageRoot)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(packageRoot))
            {
                candidates.Add(Path.Combine(packageRoot, "redrt", ProbeFileName));
                candidates.Add(Path.Combine(packageRoot, ProbeFileName));
            }
            var defDir = DefaultConfigDir();
            if (!string.IsNullOrEmpty(defDir))
                candidates.Add(Path.Combine(defDir, ProbeFileName));
            try
            {
                var selfDir = Path.GetDirectoryName(typeof(RedRtDiagnostics).Assembly.Location);
                if (!string.IsNullOrEmpty(selfDir))
                {
                    candidates.Add(Path.Combine(selfDir, "redrt", ProbeFileName));
                    candidates.Add(Path.Combine(selfDir, ProbeFileName));
                }
            }
            catch { }

            foreach (var cand in candidates)
            {
                try
                {
                    if (!string.IsNullOrEmpty(cand) && File.Exists(cand))
                        return Path.GetFullPath(cand);
                }
                catch { }
            }
            return "";
        }

        public static string FindValidationLayerDir(string packageRoot)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(packageRoot))
                candidates.Add(Path.Combine(packageRoot, "redrt", "validation"));
            var defDir = DefaultConfigDir();
            if (!string.IsNullOrEmpty(defDir))
                candidates.Add(Path.Combine(defDir, "validation"));
            try
            {
                var selfDir = Path.GetDirectoryName(typeof(RedRtDiagnostics).Assembly.Location);
                if (!string.IsNullOrEmpty(selfDir))
                    candidates.Add(Path.Combine(selfDir, "redrt", "validation"));
            }
            catch { }
            var vkSdk = Environment.GetEnvironmentVariable("VULKAN_SDK");
            if (!string.IsNullOrWhiteSpace(vkSdk))
                candidates.Add(Path.Combine(vkSdk, "Bin"));

            foreach (var dir in candidates)
            {
                try
                {
                    if (!string.IsNullOrEmpty(dir) &&
                        File.Exists(Path.Combine(dir, "VkLayer_khronos_validation.json")) &&
                        File.Exists(Path.Combine(dir, "VkLayer_khronos_validation.dll")))
                        return Path.GetFullPath(dir);
                }
                catch { }
            }
            return "";
        }

        public static string GetInstalledProbePath(string gameDirectory)
        {
            if (string.IsNullOrWhiteSpace(gameDirectory)) return "";
            var iniPath = Path.Combine(gameDirectory, "OptiScaler.ini");
            var pluginDir = UnlockerPlugin.DestinationDirectory(gameDirectory, UnlockerPlugin.ReadIni(iniPath));
            return Path.Combine(pluginDir, ProbeFileName);
        }

        public static bool IsProbeInstalled(string gameDirectory)
        {
            try
            {
                var p = GetInstalledProbePath(gameDirectory);
                return !string.IsNullOrEmpty(p) && File.Exists(p);
            }
            catch { return false; }
        }

        public static RedRtDiagCollectionResult CollectRedRtDiagFiles(string gameExe, string diagOutputDir, string destRoot, string overrideConfigPath = null)
        {
            return CollectRedRtDiagFiles(new[] { gameExe }, diagOutputDir, destRoot, overrideConfigPath);
        }

        public static RedRtDiagCollectionResult CollectRedRtDiagFiles(IEnumerable<string> gameExes, string diagOutputDir, string destRoot, string overrideConfigPath = null)
        {
            var result = new RedRtDiagCollectionResult();
            if (string.IsNullOrWhiteSpace(destRoot)) return result;

            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var cfgPath = string.IsNullOrWhiteSpace(overrideConfigPath) ? DefaultConfigPath() : overrideConfigPath;
            if (!string.IsNullOrEmpty(cfgPath) && File.Exists(cfgPath))
            {
                if (TryCopySafe(cfgPath, destRoot, taken))
                    result.CopiedConfig = true;
            }

            var tokens = new List<string>();
            var seenTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (gameExes != null)
            {
                foreach (var exe in gameExes)
                {
                    if (string.IsNullOrWhiteSpace(exe)) continue;
                    var tok = SanitizeDiagFileToken(exe);
                    if (seenTokens.Add(tok)) tokens.Add(tok);
                }
            }
            if (tokens.Count == 0) tokens.Add("unknown");

            var dirs = new List<string>();
            Action<string> addDir = delegate(string d)
            {
                if (string.IsNullOrWhiteSpace(d)) return;
                try
                {
                    var full = Path.GetFullPath(d);
                    if (!Directory.Exists(full)) return;
                    for (int i = 0; i < dirs.Count; i++)
                        if (string.Equals(dirs[i], full, StringComparison.OrdinalIgnoreCase)) return;
                    dirs.Add(full);
                }
                catch { }
            };
            addDir(diagOutputDir);
            addDir(DefaultOutputDir());

            var matchedFiles = new List<FileInfo>();
            foreach (var dir in dirs)
            {
                try
                {
                    foreach (var fi in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                    {
                        var low = fi.Name.ToLowerInvariant();
                        bool match =
                            ((low == "vk_validation.log" || low == "vk_validation.txt") &&
                             (low.EndsWith(".log", StringComparison.Ordinal) || low.EndsWith(".txt", StringComparison.Ordinal))) ||
                            (low.StartsWith("redrt", StringComparison.Ordinal) &&
                             (low.EndsWith(".jsonl", StringComparison.Ordinal) || low.EndsWith(".log", StringComparison.Ordinal)));

                        if (!match)
                        {
                            for (int ti = 0; ti < tokens.Count; ti++)
                            {
                                var tok = tokens[ti];
                                if (((low.StartsWith("dx12_rt_summary_" + tok + "_", StringComparison.Ordinal) ||
                                      low == "dx12_rt_summary_" + tok + ".json") && low.EndsWith(".json", StringComparison.Ordinal)) ||
                                    ((low.StartsWith("vk_rt_summary_" + tok + "_", StringComparison.Ordinal) ||
                                      low == "vk_rt_summary_" + tok + ".json") && low.EndsWith(".json", StringComparison.Ordinal)) ||
                                    ((low.StartsWith("vk_validation_" + tok + "_", StringComparison.Ordinal) ||
                                      low.StartsWith("vk_validation_" + tok + ".", StringComparison.Ordinal)) &&
                                     (low.EndsWith(".log", StringComparison.Ordinal) || low.EndsWith(".txt", StringComparison.Ordinal))))
                                {
                                    match = true;
                                    break;
                                }
                            }
                        }

                        if (match && fi.Length <= 16L * 1024 * 1024)
                            matchedFiles.Add(fi);
                    }
                }
                catch { }
            }

            matchedFiles.Sort(delegate(FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });
            int cap = 12;
            for (int i = 0; i < matchedFiles.Count && result.CopiedLogs < cap; i++)
            {
                if (TryCopySafe(matchedFiles[i].FullName, destRoot, taken))
                    result.CopiedLogs++;
            }
            return result;
        }

        static bool TryCopySafe(string srcFile, string destDir, HashSet<string> taken)
        {
            var leaf = Path.GetFileName(srcFile);
            if (string.IsNullOrEmpty(leaf) || taken.Contains(leaf)) return false;
            try
            {
                Directory.CreateDirectory(destDir);
                File.Copy(srcFile, Path.Combine(destDir, leaf), true);
                taken.Add(leaf);
                return true;
            }
            catch { return false; }
        }
    }
}
