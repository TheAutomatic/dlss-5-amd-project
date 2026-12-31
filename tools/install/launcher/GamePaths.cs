using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace OptScalerNR.Launcher
{
    static class GamePaths
    {
        const uint InvalidAttributes = 0xFFFFFFFF;
        const uint DirectoryFlag = 0x10;
        const int ErrorAccessDenied = 5;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFileAttributesW(string lpFileName);

        public static bool CanUse(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            uint attr = GetFileAttributesW(path);
            if (attr != InvalidAttributes) return (attr & DirectoryFlag) == 0;
            return Marshal.GetLastWin32Error() == ErrorAccessDenied;
        }

        public static bool IsWindowsAppsPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try { path = Path.GetFullPath(path); }
            catch { return false; }
            return (path + @"\").IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string Normalize(string path)
        {
            if (string.IsNullOrEmpty(path) || IsWindowsAppsPath(path)) return null;
            try { return Path.GetFullPath(path); }
            catch { return null; }
        }

        public static string PickExe(bool isZh = false, string initialDirectory = null)
        {
            try
            {
                var dlg = new OpenFileDialog();
                dlg.Title = isZh ? "选择游戏启动程序" : "Select game executable";
                dlg.Filter = isZh ? "游戏启动程序 (*.exe)|*.exe" : "Game executable (*.exe)|*.exe";
                dlg.CheckFileExists = false;
                dlg.CheckPathExists = true;
                dlg.DereferenceLinks = false;
                dlg.AddExtension = false;
                dlg.ValidateNames = false;
                if (!string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory))
                {
                    dlg.InitialDirectory = initialDirectory;
                    // Override the shell's remembered location for this specific operation.
                    dlg.FileName = Path.Combine(initialDirectory, "*.exe");
                    dlg.RestoreDirectory = true;
                }
                else if (Directory.Exists(@"C:\XboxGames"))
                    dlg.InitialDirectory = @"C:\XboxGames";
                if (dlg.ShowDialog() != true) return null;
                return dlg.FileName;
            }
            catch { return null; }
        }

        static readonly HashSet<string> GenericSubdirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bin", "binaries", "win64", "win64r", "win32", "wingdk",
            "x64", "x86", "x64_dx12", "dx12", "dx11", "shipping",
            "release", "retail", "windows", "windowsnoeditor",
            "engine", "client", "content", "platform", "game"
        };

        static readonly HashSet<string> LibraryContainers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "common", "steamapps", "steam", "steamlibrary", "games", "pcgames",
            "epic games", "gog games", "xboxgames", "program files", "program files (x86)",
            "users", "desktop", "downloads", "documents"
        };

        public static bool IsGenericSubdirName(string name)
        {
            return !string.IsNullOrWhiteSpace(name) && GenericSubdirs.Contains(name.Trim());
        }

        public static bool IsLibraryContainerName(string name)
        {
            return !string.IsNullOrWhiteSpace(name) && LibraryContainers.Contains(name.Trim());
        }

        static string LeafName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            var trimmed = path.Trim().TrimEnd('\\', '/');
            if (trimmed.Length == 0 || trimmed.EndsWith(":", StringComparison.Ordinal)) return "";
            int sep = trimmed.LastIndexOfAny(new[] { '\\', '/' });
            return sep >= 0 ? trimmed.Substring(sep + 1) : trimmed;
        }

        static string ParentDir(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            var trimmed = path.Trim().TrimEnd('\\', '/');
            if (trimmed.Length == 0 || trimmed.EndsWith(":", StringComparison.Ordinal)) return "";
            int sep = trimmed.LastIndexOfAny(new[] { '\\', '/' });
            if (sep <= 0) return "";
            var parent = trimmed.Substring(0, sep).TrimEnd('\\', '/');
            return (parent.Length == 0 || parent.EndsWith(":", StringComparison.Ordinal)) ? "" : parent;
        }

        public static string InferGameRootFromDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return "";
            var cur = dir.Trim().TrimEnd('\\', '/');
            if (cur.Length == 0 || cur.EndsWith(":", StringComparison.Ordinal)) return "";
            for (int depth = 0; depth <= 4; depth++)
            {
                var leaf = LeafName(cur);
                if (leaf.Length == 0) return "";
                if (!IsGenericSubdirName(leaf))
                    return IsLibraryContainerName(leaf) ? "" : cur;
                var parent = ParentDir(cur);
                if (parent.Length == 0 || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase))
                    return "";
                cur = parent;
            }
            return "";
        }

        public static string InferGameNameFromExe(string exePath, string rootDir = null)
        {
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                var inferred = InferGameRootFromDir(ParentDir(exePath));
                if (inferred.Length != 0)
                {
                    var leaf = LeafName(inferred);
                    if (leaf.Length != 0) return leaf;
                }
            }
            if (!string.IsNullOrWhiteSpace(rootDir))
            {
                var inferred = InferGameRootFromDir(rootDir);
                if (inferred.Length != 0)
                {
                    var leaf = LeafName(inferred);
                    if (leaf.Length != 0) return leaf;
                }
            }
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                var leaf = LeafName(exePath);
                return leaf.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? leaf.Substring(0, leaf.Length - 4) : leaf;
            }
            return "";
        }
    }

    public static class PeProbe
    {
        static readonly string[] CandidateDlls = ProxyRecommendations.ProxyNames;
        static readonly Dictionary<string, Tuple<long, long, bool>> OptiDllCache =
            new Dictionary<string, Tuple<long, long, bool>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Tuple<long, long, HashSet<string>>> ExeImportCache =
            new Dictionary<string, Tuple<long, long, HashSet<string>>>(StringComparer.OrdinalIgnoreCase);

        static bool IsOptiScalerDll(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) return false;
                var full = info.FullName;
                var len = info.Length;
                var ticks = info.LastWriteTimeUtc.Ticks;
                lock (OptiDllCache)
                {
                    Tuple<long, long, bool> cached;
                    if (OptiDllCache.TryGetValue(full, out cached) && cached.Item1 == len && cached.Item2 == ticks)
                        return cached.Item3;
                }
                var vi = FileVersionInfo.GetVersionInfo(full);
                var isOpti = vi != null && (vi.ProductName == "OptiScaler" || vi.FileDescription == "OptiScaler");
                lock (OptiDllCache)
                {
                    if (OptiDllCache.Count > 128) OptiDllCache.Clear();
                    OptiDllCache[full] = Tuple.Create(len, ticks, isOpti);
                }
                return isOpti;
            }
            catch { return false; }
        }

        public static string[] GetOwnedOptiScalerProxies(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return new string[0];
            var owned = new List<string>();
            try
            {
                foreach (var c in CandidateDlls)
                {
                    if (IsOptiScalerDll(Path.Combine(gameDir, c))) owned.Add(c);
                }
            }
            catch { }
            return owned.ToArray();
        }

        public static bool HasForeignProxyFile(string gameDir, string dllName)
        {
            if (string.IsNullOrEmpty(gameDir) || string.IsNullOrEmpty(dllName)) return false;
            try
            {
                var p = Path.Combine(gameDir, dllName);
                return File.Exists(p) && !IsOptiScalerDll(p);
            }
            catch { return false; }
        }

        public static string QuickRecommend(string exePath)
        {
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return null;
            try
            {
                var dir = Path.GetDirectoryName(exePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    var owned = GetOwnedOptiScalerProxies(dir);
                    if (owned.Length == 1) return owned[0];
                    if (owned.Length > 1) return null;
                }

                HashSet<string> imports = null;
                var exeInfo = new FileInfo(exePath);
                var exeFull = exeInfo.FullName;
                var exeLen = exeInfo.Length;
                var exeTicks = exeInfo.LastWriteTimeUtc.Ticks;
                lock (ExeImportCache)
                {
                    Tuple<long, long, HashSet<string>> cached;
                    if (ExeImportCache.TryGetValue(exeFull, out cached) && cached.Item1 == exeLen && cached.Item2 == exeTicks)
                        imports = cached.Item3;
                }
                if (imports == null)
                {
                    imports = ReadImports(exeFull);
                    lock (ExeImportCache)
                    {
                        if (ExeImportCache.Count > 64) ExeImportCache.Clear();
                        ExeImportCache[exeFull] = Tuple.Create(exeLen, exeTicks, imports);
                    }
                }
                if (imports != null)
                {
                    foreach (var c in CandidateDlls)
                    {
                        if (imports.Contains(c)) return c;
                    }
                }
            }
            catch { }
            return null;
        }

        static HashSet<string> ReadImports(string exePath)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var br = new BinaryReader(fs))
            {
                if (fs.Length < 0x200) return null;
                if (br.ReadUInt16() != 0x5A4D) return null;
                fs.Seek(0x3C, SeekOrigin.Begin);
                var peOffset = br.ReadUInt32();
                if (peOffset + 0x100 > fs.Length) return null;
                fs.Seek(peOffset, SeekOrigin.Begin);
                if (br.ReadUInt32() != 0x00004550) return null;

                var machine = br.ReadUInt16();
                var numSections = br.ReadUInt16();
                fs.Seek(12, SeekOrigin.Current);
                var optHeaderSize = br.ReadUInt16();
                fs.Seek(2, SeekOrigin.Current);

                var optStart = fs.Position;
                var magic = br.ReadUInt16();
                int importOffset;
                if (machine == 0x014C && magic == 0x10B) importOffset = 104;
                else if (machine == 0x8664 && magic == 0x20B) importOffset = 120;
                else return null;
                if (optHeaderSize < importOffset + 8) return null;
                fs.Seek(optStart + importOffset, SeekOrigin.Begin);
                var importRva = br.ReadUInt32();
                var importSize = br.ReadUInt32();
                if (importRva == 0 || importSize == 0) return result;

                fs.Seek(optStart + optHeaderSize, SeekOrigin.Begin);
                var sections = new List<PeSection>(numSections);
                for (int i = 0; i < numSections; i++)
                {
                    fs.Seek(8, SeekOrigin.Current);
                    var vSize = br.ReadUInt32();
                    var va = br.ReadUInt32();
                    var rawSize = br.ReadUInt32();
                    var rawPtr = br.ReadUInt32();
                    fs.Seek(16, SeekOrigin.Current);
                    sections.Add(new PeSection { VA = va, VSize = Math.Max(vSize, rawSize), Raw = rawPtr });
                }

                long importFileOffset = RvaToOffset(sections, importRva);
                if (importFileOffset < 0 || importFileOffset >= fs.Length) return result;

                fs.Seek(importFileOffset, SeekOrigin.Begin);
                for (int i = 0; i < 256; i++)
                {
                    if (fs.Position + 20 > fs.Length) break;
                    var originalFirstThunk = br.ReadUInt32();
                    var timeDateStamp = br.ReadUInt32();
                    var forwarderChain = br.ReadUInt32();
                    var nameRva = br.ReadUInt32();
                    var firstThunk = br.ReadUInt32();

                    if (nameRva == 0 && firstThunk == 0) break;

                    long nameOffset = RvaToOffset(sections, nameRva);
                    if (nameOffset > 0 && nameOffset < fs.Length)
                    {
                        var curPos = fs.Position;
                        fs.Seek(nameOffset, SeekOrigin.Begin);
                        var sb = new System.Text.StringBuilder();
                        int b;
                        while ((b = fs.ReadByte()) > 0 && sb.Length < 128)
                        {
                            sb.Append((char)b);
                        }
                        result.Add(sb.ToString().ToLowerInvariant());
                        fs.Seek(curPos, SeekOrigin.Begin);
                    }
                }
            }
            return result;
        }

        static long RvaToOffset(List<PeSection> sections, uint rva)
        {
            foreach (var s in sections)
            {
                if (rva >= s.VA && rva < s.VA + s.VSize)
                {
                    return s.Raw + (rva - s.VA);
                }
            }
            return -1;
        }

        struct PeSection
        {
            public uint VA;
            public uint VSize;
            public uint Raw;
        }

        public static bool IsRtxRemixMinecraftDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                if (!Directory.Exists(dir)) return false;
                if (!File.Exists(Path.Combine(dir, "remixbridge.dll"))) return false;
                return File.Exists(Path.Combine(dir, "d3d9.dll")) ||
                       File.Exists(Path.Combine(dir, "rtxio.dll")) ||
                       File.Exists(Path.Combine(dir, "NRD.dll")) ||
                       File.Exists(Path.Combine(dir, "NRC_Vulkan.dll"));
            }
            catch { return false; }
        }

        public static bool IsRtxRemixMinecraftExe(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return false;
            try
            {
                if (!string.Equals(Path.GetFileName(exePath), "remixbridge.dll", StringComparison.OrdinalIgnoreCase))
                    return false;
                return IsRtxRemixMinecraftDir(Path.GetDirectoryName(exePath));
            }
            catch { return false; }
        }

        public static string ResolveRtxRemixSdkDir(string pickedDir)
        {
            if (string.IsNullOrEmpty(pickedDir)) return null;
            try
            {
                var full = Path.GetFullPath(pickedDir).TrimEnd('\\', '/');
                if (!Directory.Exists(full)) return null;
                if (IsRtxRemixMinecraftDir(full)) return full;
                var candidates = new[]
                {
                    Path.Combine(full, "remix-sdk"),
                    Path.Combine(Path.Combine(full, ".minecraft"), "remix-sdk"),
                    Path.Combine(Path.Combine(full, "minecraft"), "remix-sdk")
                };
                foreach (var c in candidates)
                {
                    if (IsRtxRemixMinecraftDir(c)) return c;
                }
            }
            catch { }
            return null;
        }

        public static string TryFindPrismInstanceDir(string sdkDir)
        {
            if (string.IsNullOrEmpty(sdkDir)) return null;
            try
            {
                var sdkFull = Path.GetFullPath(sdkDir).TrimEnd('\\', '/');
                if (IsRtxRemixMinecraftDir(sdkFull))
                {
                    var mcDir = Path.GetDirectoryName(sdkFull);
                    if (!string.IsNullOrEmpty(mcDir))
                    {
                        var mcLeaf = Path.GetFileName(mcDir);
                        var instDir = Path.GetDirectoryName(mcDir);
                        if (!string.IsNullOrEmpty(instDir) &&
                            (string.Equals(mcLeaf, ".minecraft", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(mcLeaf, "minecraft", StringComparison.OrdinalIgnoreCase)))
                        {
                            return instDir;
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        public static string TryReadPrismInstanceName(string sdkDir)
        {
            try
            {
                var instDir = TryFindPrismInstanceDir(sdkDir);
                if (string.IsNullOrEmpty(instDir)) return null;
                var cfg = Path.Combine(instDir, "instance.cfg");
                if (!File.Exists(cfg)) return null;
                foreach (var line in File.ReadAllLines(cfg, Encoding.UTF8))
                {
                    if (line == null) continue;
                    var trimmed = line.Trim();
                    if (trimmed.StartsWith("name=", StringComparison.OrdinalIgnoreCase))
                    {
                        var val = trimmed.Substring(5).Trim();
                        if (!string.IsNullOrEmpty(val)) return val;
                    }
                }
            }
            catch { }
            return null;
        }

        public static string TryFindPrismLauncherExe(string sdkDir, out string instanceDirName)
        {
            instanceDirName = null;
            try
            {
                var instDir = TryFindPrismInstanceDir(sdkDir);
                if (string.IsNullOrEmpty(instDir)) return null;
                instanceDirName = Path.GetFileName(instDir.TrimEnd('\\', '/'));
                var instancesDir = Path.GetDirectoryName(instDir);
                var launcherDir = string.IsNullOrEmpty(instancesDir) ? null : Path.GetDirectoryName(instancesDir);
                if (!string.IsNullOrEmpty(launcherDir))
                {
                    var exeCand = Path.Combine(launcherDir, "prismlauncher.exe");
                    if (File.Exists(exeCand)) return exeCand;
                }
            }
            catch { }
            return null;
        }

        public sealed class RtxRemixMcVersionInfo
        {
            public string MarkerVersion = "";
            public string ModVersion = "";
            public bool PeLegacy01x;
            public string WarningKind = "";
            public string DetectedVersion = "";
        }

        static readonly Regex McSemverRegex = new Regex(@"^\s*v?(\d+)\.(\d+)\.(\d+)(?!\d)", RegexOptions.IgnoreCase);
        static readonly Regex McJarMcSegmentRegex = new Regex(@"(?:^|[-_.])mc\d+\.\d+(?:\.\d+)?(?=$|[-_.])", RegexOptions.IgnoreCase);
        static readonly Regex McJarVerRegex = new Regex(@"(?:^|[-_])(\d+\.\d+\.\d+)(?=$|[-_.])");
        static readonly Regex FabricModIdRegex = new Regex("\"id\"\\s*:\\s*\"rtx[-_]remix[-_]renderer\"", RegexOptions.IgnoreCase);
        static readonly Regex FabricVersionRegex = new Regex("\"version\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);
        static readonly Regex TomlModIdRegex = new Regex("modId\\s*=\\s*\"rtx[-_]remix[-_]renderer\"", RegexOptions.IgnoreCase);
        static readonly Regex TomlVersionRegex = new Regex("version\\s*=\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);

        static bool TryParseMcSemver(string text, out int major, out int minor, out int patch, out string normalized)
        {
            major = 0; minor = 0; patch = 0; normalized = "";
            if (string.IsNullOrEmpty(text)) return false;
            var m = McSemverRegex.Match(text);
            if (!m.Success) return false;
            if (!int.TryParse(m.Groups[1].Value, out major) ||
                !int.TryParse(m.Groups[2].Value, out minor) ||
                !int.TryParse(m.Groups[3].Value, out patch))
                return false;
            normalized = major.ToString() + "." + minor.ToString() + "." + patch.ToString();
            return true;
        }

        static int CompareMcSemver(int aMaj, int aMin, int aPat, int bMaj, int bMin, int bPat)
        {
            if (aMaj != bMaj) return aMaj.CompareTo(bMaj);
            if (aMin != bMin) return aMin.CompareTo(bMin);
            return aPat.CompareTo(bPat);
        }

        public static bool IsVersionAtLeast(string version, int minMajor, int minMinor, int minPatch)
        {
            int maj, min, pat;
            string norm;
            if (!TryParseMcSemver(version, out maj, out min, out pat, out norm)) return false;
            return CompareMcSemver(maj, min, pat, minMajor, minMinor, minPatch) >= 0;
        }

        static string ReadBoundedUtf8(string path, int maxBytes)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (fs.Length <= 0 || fs.Length > maxBytes) return "";
                var buf = new byte[(int)fs.Length];
                int read = 0;
                while (read < buf.Length)
                {
                    int n = fs.Read(buf, read, buf.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                return Encoding.UTF8.GetString(buf, 0, read);
            }
        }

        static string ReadZipEntryBounded(ZipArchive archive, string entryName, int maxBytes)
        {
            var entry = archive.GetEntry(entryName);
            if (entry == null || entry.Length <= 0 || entry.Length > maxBytes) return "";
            using (var s = entry.Open())
            using (var ms = new MemoryStream())
            {
                var buf = new byte[4096];
                int total = 0;
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    total += n;
                    if (total > maxBytes) return "";
                    ms.Write(buf, 0, n);
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        static string ExtractMcModJarVersion(string jarPath)
        {
            try
            {
                var fileName = Path.GetFileNameWithoutExtension(jarPath) ?? "";
                var stripped = McJarMcSegmentRegex.Replace(fileName, "-");
                var match = McJarVerRegex.Match(stripped);
                int maj, min, pat;
                string norm;
                if (match.Success && TryParseMcSemver(match.Groups[1].Value, out maj, out min, out pat, out norm))
                    return norm;

                using (var fs = new FileStream(jarPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var archive = new ZipArchive(fs, ZipArchiveMode.Read, false))
                {
                    var fabricText = ReadZipEntryBounded(archive, "fabric.mod.json", 65536);
                    if (!string.IsNullOrEmpty(fabricText) && FabricModIdRegex.IsMatch(fabricText))
                    {
                        var vm = FabricVersionRegex.Match(fabricText);
                        if (vm.Success && TryParseMcSemver(vm.Groups[1].Value, out maj, out min, out pat, out norm))
                            return norm;
                    }
                    var tomlCandidates = new[] { "META-INF/neoforge.mods.toml", "META-INF/mods.toml" };
                    for (int i = 0; i < tomlCandidates.Length; i++)
                    {
                        var toml = ReadZipEntryBounded(archive, tomlCandidates[i], 65536);
                        if (!string.IsNullOrEmpty(toml) && TomlModIdRegex.IsMatch(toml))
                        {
                            var vm = TomlVersionRegex.Match(toml);
                            if (vm.Success && TryParseMcSemver(vm.Groups[1].Value, out maj, out min, out pat, out norm))
                                return norm;
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        static uint RvaToFileOffset(byte[] data, int sectionTableOffset, int sectionCount, uint rva)
        {
            for (int i = 0; i < sectionCount; i++)
            {
                int off = sectionTableOffset + i * 40;
                if (off + 40 > data.Length) return 0;
                uint virtSize = BitConverter.ToUInt32(data, off + 8);
                uint virtAddr = BitConverter.ToUInt32(data, off + 12);
                uint rawSize = BitConverter.ToUInt32(data, off + 16);
                uint rawPtr = BitConverter.ToUInt32(data, off + 20);
                uint span = virtSize > rawSize ? virtSize : rawSize;
                if (rva >= virtAddr && rva < virtAddr + span)
                {
                    uint delta = rva - virtAddr;
                    if (delta >= rawSize) return 0;
                    ulong fileOff = (ulong)rawPtr + delta;
                    return fileOff < (ulong)data.Length ? (uint)fileOff : 0;
                }
            }
            return 0;
        }

        static string ReadAsciiZ(byte[] data, uint offset, int maxLen)
        {
            if (offset == 0 || offset >= (uint)data.Length) return "";
            int end = (int)offset;
            int limit = Math.Min(data.Length, (int)offset + maxLen);
            while (end < limit && data[end] != 0) end++;
            if (end >= limit && (end >= data.Length || data[end] != 0)) return "";
            return Encoding.ASCII.GetString(data, (int)offset, end - (int)offset);
        }

        static bool IsPe64LegacyRemixBridge01x(string dllPath)
        {
            try
            {
                var fi = new FileInfo(dllPath);
                if (!fi.Exists || fi.Length < 0x100 || fi.Length > 32 * 1024 * 1024) return false;
                var data = File.ReadAllBytes(dllPath);
                if (data.Length < 0x100 || data[0] != (byte)'M' || data[1] != (byte)'Z') return false;
                var ascii = Encoding.ASCII.GetString(data);
                if (ascii.IndexOf("OptiScaler.dll", StringComparison.OrdinalIgnoreCase) >= 0) return false;

                int peOff = BitConverter.ToInt32(data, 0x3C);
                if (peOff <= 0 || peOff + 24 > data.Length) return false;
                if (data[peOff] != (byte)'P' || data[peOff + 1] != (byte)'E' || data[peOff + 2] != 0 || data[peOff + 3] != 0) return false;
                ushort machine = BitConverter.ToUInt16(data, peOff + 4);
                ushort sectionCount = BitConverter.ToUInt16(data, peOff + 6);
                ushort optSize = BitConverter.ToUInt16(data, peOff + 20);
                if (machine != 0x8664 || optSize < 120) return false;
                int optOff = peOff + 24;
                if (optOff + optSize > data.Length) return false;
                ushort optMagic = BitConverter.ToUInt16(data, optOff);
                if (optMagic != 0x020B) return false;
                uint numRvas = BitConverter.ToUInt32(data, optOff + 108);
                if (numRvas < 1) return false;
                uint exportRva = BitConverter.ToUInt32(data, optOff + 112);
                uint exportSize = BitConverter.ToUInt32(data, optOff + 116);
                if (exportRva == 0 || exportSize < 40) return false;

                int secTableOff = optOff + optSize;
                uint expOff = RvaToFileOffset(data, secTableOff, sectionCount, exportRva);
                if (expOff == 0 || expOff + 40 > (uint)data.Length) return false;
                uint nameCount = BitConverter.ToUInt32(data, (int)expOff + 24);
                uint namesRva = BitConverter.ToUInt32(data, (int)expOff + 32);
                if (nameCount == 0 || nameCount > 16384 || namesRva == 0) return false;
                uint namesOff = RvaToFileOffset(data, secTableOff, sectionCount, namesRva);
                if (namesOff == 0 || (ulong)namesOff + (ulong)nameCount * 4 > (ulong)data.Length) return false;

                bool hasInit = false;
                bool hasV020 = false;
                for (uint i = 0; i < nameCount; i++)
                {
                    uint nrva = BitConverter.ToUInt32(data, (int)namesOff + (int)(i * 4));
                    uint noff = RvaToFileOffset(data, secTableOff, sectionCount, nrva);
                    string nm = ReadAsciiZ(data, noff, 256);
                    if (nm == "Java_com_nvidia_rtxremix_RemixBridge_initialize") hasInit = true;
                    else if (nm == "Java_com_nvidia_rtxremix_RemixBridge_waterNormalsTextureSize" ||
                             nm == "Java_com_nvidia_rtxremix_RemixBridge_setCrashDirectory")
                        hasV020 = true;
                }
                return hasInit && !hasV020;
            }
            catch { return false; }
        }

        public static RtxRemixMcVersionInfo InspectRtxRemixMcVersion(string sdkDir, string patchVersion)
        {
            var info = new RtxRemixMcVersionInfo();
            if (string.IsNullOrEmpty(sdkDir)) return info;
            try
            {
                var fullSdk = Path.GetFullPath(sdkDir).TrimEnd('\\', '/');
                if (!Directory.Exists(fullSdk)) return info;
                var leaf = Path.GetFileName(fullSdk) ?? "";
                var parent = Path.GetDirectoryName(fullSdk);
                string mcDir = null;
                if (!string.IsNullOrEmpty(parent) &&
                    (string.Equals(leaf, "remix-sdk", StringComparison.OrdinalIgnoreCase) ||
                     File.Exists(Path.Combine(parent, ".rtx-remix-version")) ||
                     Directory.Exists(Path.Combine(parent, "mods"))))
                {
                    mcDir = parent;
                }

                int markMaj = 0, markMin = 0, markPat = 0;
                bool hasMarker = false;
                int modMaj = 0, modMin = 0, modPat = 0;
                bool hasMod = false;

                if (!string.IsNullOrEmpty(mcDir))
                {
                    var markerPath = Path.Combine(mcDir, ".rtx-remix-version");
                    if (File.Exists(markerPath))
                    {
                        var markerText = ReadBoundedUtf8(markerPath, 4096).Trim();
                        var pipe = markerText.IndexOf('|');
                        var verToken = pipe >= 0 ? markerText.Substring(0, pipe) : markerText;
                        string norm;
                        if (TryParseMcSemver(verToken, out markMaj, out markMin, out markPat, out norm))
                        {
                            info.MarkerVersion = norm;
                            hasMarker = true;
                        }
                    }

                    var modsDir = Path.Combine(mcDir, "mods");
                    if (Directory.Exists(modsDir))
                    {
                        var jars = Directory.GetFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly);
                        for (int i = 0; i < jars.Length; i++)
                        {
                            var name = Path.GetFileName(jars[i]) ?? "";
                            if (!name.StartsWith("rtx-remix-renderer-", StringComparison.OrdinalIgnoreCase)) continue;
                            if (!name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) continue;
                            var ver = ExtractMcModJarVersion(jars[i]);
                            int jMaj, jMin, jPat;
                            string jNorm;
                            if (TryParseMcSemver(ver, out jMaj, out jMin, out jPat, out jNorm))
                            {
                                if (!hasMod || CompareMcSemver(jMaj, jMin, jPat, modMaj, modMin, modPat) > 0)
                                {
                                    modMaj = jMaj; modMin = jMin; modPat = jPat;
                                    info.ModVersion = jNorm;
                                    hasMod = true;
                                }
                            }
                        }
                    }
                }

                if (!hasMarker && !hasMod)
                {
                    var backupDll = Path.Combine(Path.Combine(fullSdk, "dlssnr-amd-backup"), "remixbridge.dll");
                    var liveDll = Path.Combine(fullSdk, "remixbridge.dll");
                    if (File.Exists(backupDll))
                        info.PeLegacy01x = IsPe64LegacyRemixBridge01x(backupDll);
                    else if (File.Exists(liveDll))
                        info.PeLegacy01x = IsPe64LegacyRemixBridge01x(liveDll);
                }

                bool patchIs020Plus = IsVersionAtLeast(patchVersion, 0, 2, 0);
                string effective = hasMod ? info.ModVersion : (hasMarker ? info.MarkerVersion : (info.PeLegacy01x ? "0.1.x" : ""));
                info.DetectedVersion = effective;

                if (patchIs020Plus && (effective == "0.1.0" || effective == "0.1.1" || effective == "0.1.x"))
                {
                    info.WarningKind = "legacy_01x";
                }
                else if (hasMod && hasMarker &&
                         CompareMcSemver(modMaj, modMin, modPat, markMaj, markMin, markPat) != 0 &&
                         CompareMcSemver(modMaj, modMin, modPat, 0, 2, 0) >= 0)
                {
                    info.WarningKind = "unlaunched_upgrade";
                }
            }
            catch { }
            return info;
        }

        public static PeTargetInfo AnalyzeTarget(string exePath)
        {
            var info = new PeTargetInfo
            {
                RecommendedMode = "optiscaler",
                RecommendedReshadeApi = "reshade-feeder",
                DetectedApi = "Unknown"
            };
            if (string.IsNullOrEmpty(exePath)) return info;
            try
            {
                var targetExe = exePath;
                var dir = Directory.Exists(exePath) ? exePath : Path.GetDirectoryName(exePath);
                if (IsRtxRemixMinecraftDir(dir))
                {
                    info.HasUpscaler = true;
                    info.DetectedApi = "Vulkan (RTX Remix)";
                    info.RecommendedMode = "rtx-remix-mc";
                    info.InstalledMode = DetectInstalledMode(dir);
                    return info;
                }
                if (Directory.Exists(exePath))
                {
                    targetExe = FindPrimaryExeInDir(exePath);
                }
                if (!string.IsNullOrEmpty(targetExe) && File.Exists(targetExe))
                {
                    var leaf = Path.GetFileName(targetExe) ?? "";
                    var leafLower = leaf.ToLowerInvariant();
                    var fullLower = targetExe.ToLowerInvariant();
                    if (leafLower == "obs64.exe" || leafLower == "mpv.exe" || leafLower == "potplayermini64.exe" ||
                        leafLower == "potplayer64.exe" || leafLower == "magpie.exe" || leafLower == "mpc-hc64.exe" ||
                        leafLower == "mpc-be64.exe" || leafLower == "vlc.exe" || leafLower == "losslessscaling.exe" ||
                        fullLower.IndexOf("\\obs-studio\\", StringComparison.Ordinal) >= 0 ||
                        fullLower.IndexOf("\\potplayer\\", StringComparison.Ordinal) >= 0 ||
                        fullLower.IndexOf("\\magpie\\", StringComparison.Ordinal) >= 0 ||
                        fullLower.IndexOf("\\mpv\\", StringComparison.Ordinal) >= 0 ||
                        fullLower.IndexOf("\\mpc-hc\\", StringComparison.Ordinal) >= 0 ||
                        fullLower.IndexOf("\\mpc-be\\", StringComparison.Ordinal) >= 0 ||
                        fullLower.IndexOf("\\vlc\\", StringComparison.Ordinal) >= 0)
                    {
                        info.IsKnownStandaloneApp = true;
                    }

                    HashSet<string> imports = ReadImportsCached(targetExe);
                    bool hasD3d9 = false, hasD3d11 = false, hasD3d12 = false, hasDxgi = false, hasVulkan = false;
                    if (imports != null)
                    {
                        foreach (var rawImp in imports)
                        {
                            var imp = Path.GetFileName(rawImp ?? "").ToLowerInvariant();
                            if (imp == "d3d9.dll") hasD3d9 = true;
                            else if (imp == "d3d11.dll") hasD3d11 = true;
                            else if (imp == "d3d12.dll") hasD3d12 = true;
                            else if (imp == "dxgi.dll") hasDxgi = true;
                            else if (imp == "vulkan-1.dll") hasVulkan = true;
                            if (IsUpscalerDllName(imp)) info.HasUpscaler = true;
                        }
                    }

                    if (!info.HasUpscaler && !string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        try
                        {
                            foreach (var dllPath in Directory.GetFiles(dir, "*.dll"))
                            {
                                if (IsUpscalerDllName(Path.GetFileName(dllPath)))
                                {
                                    info.HasUpscaler = true;
                                    break;
                                }
                            }
                        }
                        catch { }
                    }

                    if (hasVulkan && !(hasD3d11 || hasD3d12 || hasDxgi))
                    {
                        info.DetectedApi = "Vulkan";
                        info.RecommendedReshadeApi = "reshade-feeder-vulkan";
                    }
                    else if (hasD3d9 && !(hasD3d11 || hasD3d12 || hasDxgi || hasVulkan))
                    {
                        info.DetectedApi = "DX9";
                        info.RecommendedReshadeApi = "reshade-feeder-dx9";
                    }
                    else if (hasD3d11 || hasD3d12 || hasDxgi)
                    {
                        info.DetectedApi = "DX11/12";
                        info.RecommendedReshadeApi = "reshade-feeder";
                    }
                    else if (hasVulkan)
                    {
                        info.DetectedApi = "Vulkan";
                        info.RecommendedReshadeApi = "reshade-feeder-vulkan";
                    }

                    if (info.IsKnownStandaloneApp)
                        info.RecommendedMode = "standalone";
                    else if (hasD3d9 && !(hasD3d11 || hasD3d12 || hasDxgi || hasVulkan || info.HasUpscaler))
                        info.RecommendedMode = "reshade";
                    else
                        info.RecommendedMode = "optiscaler";
                }

                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    info.InstalledMode = DetectInstalledMode(dir);
            }
            catch { }
            return info;
        }

        public static string DetectInstalledMode(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
            try
            {
                var mark = Path.Combine(dir, "amd-presr-install.txt");
                if (File.Exists(mark))
                {
                    foreach (var raw in File.ReadAllLines(mark, Encoding.UTF8))
                    {
                        var line = (raw ?? "").TrimStart('\uFEFF').Trim();
                        if (line.StartsWith("installMode=", StringComparison.OrdinalIgnoreCase))
                        {
                            var val = line.Substring("installMode=".Length).Trim().ToLowerInvariant();
                            if (val == "optiscaler" || val == "rtx-remix-mc" || val == "standalone" ||
                                val == "reshade-feeder" || val == "reshade-feeder-dx9" || val == "reshade-feeder-vulkan")
                                return val;
                        }
                    }
                }
                if (IsRtxRemixMinecraftDir(dir) && IsOptiScalerDll(Path.Combine(dir, "OptiScaler.dll")))
                    return "rtx-remix-mc";
                if (File.Exists(Path.Combine(dir, "dlssnr_amd.addon64")) || File.Exists(Path.Combine(dir, "dlssnr_amd.addon32")))
                {
                    if (File.Exists(Path.Combine(dir, "d3d9.dll"))) return "reshade-feeder-dx9";
                    if (File.Exists(Path.Combine(dir, "vulkan-1.dll")) || File.Exists(Path.Combine(dir, "ReShade64.dll")) ||
                        File.Exists(Path.Combine(dir, "ReShade32.dll")))
                        return "reshade-feeder-vulkan";
                    return "reshade-feeder";
                }
                if (File.Exists(Path.Combine(dir, "dlssnr-amd.asi")) &&
                    File.Exists(Path.Combine(dir, @"vk-override\implicit_layer\dlssnr_standalone.json")) &&
                    !File.Exists(Path.Combine(dir, "ReShade64.dll")) &&
                    !File.Exists(Path.Combine(dir, "ReShade32.dll")))
                    return "standalone";
                foreach (var c in CandidateDlls)
                {
                    if (IsOptiScalerDll(Path.Combine(dir, c))) return "optiscaler";
                }
            }
            catch { }
            return null;
        }

        static HashSet<string> ReadImportsCached(string exePath)
        {
            var exeInfo = new FileInfo(exePath);
            var exeFull = exeInfo.FullName;
            var exeLen = exeInfo.Length;
            var exeTicks = exeInfo.LastWriteTimeUtc.Ticks;
            HashSet<string> imports = null;
            lock (ExeImportCache)
            {
                Tuple<long, long, HashSet<string>> cached;
                if (ExeImportCache.TryGetValue(exeFull, out cached) && cached.Item1 == exeLen && cached.Item2 == exeTicks)
                    imports = cached.Item3;
            }
            if (imports == null)
            {
                imports = ReadImports(exeFull);
                lock (ExeImportCache)
                {
                    if (ExeImportCache.Count > 64) ExeImportCache.Clear();
                    ExeImportCache[exeFull] = Tuple.Create(exeLen, exeTicks, imports);
                }
            }
            return imports;
        }

        public static int ReadGameBitness(string exePath)
        {
            try
            {
                using (var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var br = new BinaryReader(fs))
                {
                    if (fs.Length < 64 || br.ReadUInt16() != 0x5A4D) return 0;
                    fs.Seek(0x3C, SeekOrigin.Begin);
                    var peOffset = br.ReadUInt32();
                    if (peOffset < 64 || peOffset > fs.Length - 26) return 0;
                    fs.Seek(peOffset, SeekOrigin.Begin);
                    if (br.ReadUInt32() != 0x00004550) return 0;
                    var machine = br.ReadUInt16();
                    fs.Position = peOffset + 20L;
                    var optionalSize = br.ReadUInt16();
                    if (peOffset + 24L + optionalSize > fs.Length || optionalSize < 2) return 0;
                    fs.Position = peOffset + 24L;
                    var magic = br.ReadUInt16();
                    if (machine == 0x014C && magic == 0x10B && optionalSize >= 96) return 32;
                    return machine == 0x8664 && magic == 0x20B && optionalSize >= 112 ? 64 : 0;
                }
            }
            catch { return 0; }
        }

        static string FindPrimaryExeInDir(string dir)
        {
            try
            {
                string best = null;
                bool bestMatch = false;
                long bestLen = -1;
                foreach (var f in Directory.GetFiles(dir, "*.exe"))
                {
                    var name = Path.GetFileName(f).ToLowerInvariant();
                    if (name == "nr_present_probe.exe" ||
                        FolderGameScanner.Auxiliary(f) ||
                        name.IndexOf("crash", StringComparison.Ordinal) >= 0)
                        continue;
                    long len = 0;
                    try { len = new FileInfo(f).Length; } catch { }
                    bool match = FolderGameScanner.MatchesFolderName(f, dir);
                    if (best == null ||
                        (match && !bestMatch) ||
                        (match == bestMatch && len > bestLen) ||
                        (match == bestMatch && len == bestLen && StringComparer.OrdinalIgnoreCase.Compare(f, best) < 0))
                    {
                        best = f;
                        bestMatch = match;
                        bestLen = len;
                    }
                }
                return best;
            }
            catch { }
            return null;
        }

        static bool IsUpscalerDllName(string lowerLeaf)
        {
            if (string.IsNullOrEmpty(lowerLeaf)) return false;
            return lowerLeaf.StartsWith("nvngx_dlss", StringComparison.Ordinal) ||
                   lowerLeaf.StartsWith("sl.interposer", StringComparison.Ordinal) ||
                   lowerLeaf.StartsWith("libxess", StringComparison.Ordinal) ||
                   lowerLeaf.StartsWith("amd_fidelityfx_", StringComparison.Ordinal) ||
                   lowerLeaf.StartsWith("ffx_fsr", StringComparison.Ordinal) ||
                   lowerLeaf.StartsWith("ffx_backend_", StringComparison.Ordinal);
        }
    }

    public sealed class PeTargetInfo
    {
        public bool HasUpscaler;
        public string DetectedApi;
        public bool IsKnownStandaloneApp;
        public string RecommendedMode;
        public string RecommendedReshadeApi;
        public string InstalledMode;
    }

    public static class DlssnrLocalData
    {
        public static bool IsCurrentProcessElevated()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    return id != null && new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        public static bool IsProtectedDirectory(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            var probe = Path.Combine(dir, ".nr-access-probe-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(probe, "ok");
                try { File.Delete(probe); } catch { }
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
            catch (SecurityException)
            {
                return true;
            }
            catch
            {
                return false;
            }
        }

        // Mirrors nr_path_win.hpp: the process names the tag, the preferred
        // write directory supplies its hash. Both operate on UTF-8 bytes.
        public static string ComputeAppStorageTag(string exePath, string preferredDir)
        {
            var stemRaw = Path.GetFileNameWithoutExtension(exePath) ?? "";
            var norm = preferredDir.Replace('/', '\\');
            while (norm.Length > 1 && norm[norm.Length - 1] == '\\' && !(norm.Length == 3 && norm[1] == ':'))
                norm = norm.Substring(0, norm.Length - 1);

            uint h = 2166136261u;
            var bytes = Encoding.UTF8.GetBytes(norm);
            for (int i = 0; i < bytes.Length; i++)
            {
                byte b = bytes[i];
                if (b >= (byte)'A' && b <= (byte)'Z') b = (byte)(b + 32);
                h ^= b;
                h *= 16777619u;
            }
            var sb = new StringBuilder();
            foreach (byte value in Encoding.UTF8.GetBytes(stemRaw))
            {
                if (sb.Length == 32) break;
                char c = (char)value;
                bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
                sb.Append(ok ? c : '_');
            }
            var stem = sb.Length > 0 ? sb.ToString() : "app";
            return stem + "_" + h.ToString("x8");
        }

        static string NormalizeDirKey(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            var norm = path.Trim().Replace('/', '\\');
            if (norm.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
                norm = @"\\" + norm.Substring(8);
            else if (norm.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
                norm = norm.Substring(4);
            while (norm.Length > 1 && norm[norm.Length - 1] == '\\' && !(norm.Length == 3 && norm[1] == ':'))
                norm = norm.Substring(0, norm.Length - 1);
            return norm;
        }

        const uint FileShareAll = 0x00000001 | 0x00000002 | 0x00000004;
        const uint OpenExisting = 3;
        const uint FileFlagBackupSemantics = 0x02000000;
        static readonly IntPtr InvalidHandle = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        struct ByHandleFileInformation
        {
            public uint FileAttributes;
            public uint CreationTimeLow;
            public uint CreationTimeHigh;
            public uint LastAccessTimeLow;
            public uint LastAccessTimeHigh;
            public uint LastWriteTimeLow;
            public uint LastWriteTimeHigh;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFileW(
            string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
            uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetFileInformationByHandle(IntPtr hFile, out ByHandleFileInformation lpFileInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CloseHandle(IntPtr hObject);

        // Mirrors nr_path_win.hpp folder_identity(): a directory junction and its target resolve
        // to the same (volumeSerial, fileIndex) even when their path strings differ.
        static string GetFolderIdentity(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            var key = NormalizeDirKey(dir);
            if (string.IsNullOrEmpty(key)) return null;
            var handle = CreateFileW(key, 0, FileShareAll, IntPtr.Zero, OpenExisting, FileFlagBackupSemantics, IntPtr.Zero);
            if (handle == IntPtr.Zero || handle == InvalidHandle) return null;
            try
            {
                ByHandleFileInformation info;
                if (!GetFileInformationByHandle(handle, out info)) return null;
                return info.VolumeSerialNumber.ToString("x8") + ":" + info.FileIndexHigh.ToString("x8") + info.FileIndexLow.ToString("x8");
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        // Mirrors DLSSNR-AMD v0.1.0m4+ (nr_path_win.hpp writable_folder_of): read-only game folders
        // redirect dlssnr-amd.ini, logs, and dlssnr-amd\ into Documents\DLSSNR-AMD\<stem>[ (2..9)]
        // claimed by game-folder.txt naming the game directory.
        public static string ResolveDocumentsAppDir(string gameDir, string exePath)
        {
            try
            {
                if (string.IsNullOrEmpty(gameDir) || string.IsNullOrEmpty(exePath)) return null;
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (string.IsNullOrEmpty(docs)) return null;
                var baseDir = Path.Combine(docs, "DLSSNR-AMD");
                if (!Directory.Exists(baseDir)) return null;

                var rawStem = Path.GetFileNameWithoutExtension(exePath) ?? "";
                var sb = new StringBuilder();
                foreach (var c in rawStem)
                {
                    if (c < 32 || "<>:\"/\\|?*".IndexOf(c) >= 0) sb.Append('_');
                    else sb.Append(c);
                }
                var stem = sb.Length > 0 ? sb.ToString() : "game";
                var wantKey = NormalizeDirKey(Path.GetFullPath(gameDir));
                var wantId = GetFolderIdentity(wantKey);

                for (int n = 1; n <= 9; n++)
                {
                    var candidate = Path.Combine(baseDir, n == 1 ? stem : (stem + " (" + n + ")"));
                    var mark = Path.Combine(candidate, "game-folder.txt");
                    if (!File.Exists(mark)) continue;
                    try
                    {
                        var named = File.ReadAllText(mark, Encoding.UTF8).TrimEnd('\r', '\n');
                        if (!string.IsNullOrEmpty(named) &&
                            (string.Equals(NormalizeDirKey(named), wantKey, StringComparison.OrdinalIgnoreCase) ||
                             (!string.IsNullOrEmpty(wantId) && string.Equals(GetFolderIdentity(named), wantId, StringComparison.OrdinalIgnoreCase))))
                            return candidate;
                    }
                    catch { }
                }
                return null;
            }
            catch { return null; }
        }

        public static string ResolveAppDir(string gameDir, string exePath)
        {
            try
            {
                if (string.IsNullOrEmpty(gameDir) || string.IsNullOrEmpty(exePath)) return null;
                var localApp = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (string.IsNullOrEmpty(localApp)) localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(localApp)) return null;
                return Path.Combine(localApp, @"DLSSNR-AMD\apps", ComputeAppStorageTag(exePath, Path.GetFullPath(gameDir)));
            }
            catch { return null; }
        }

        public static string ResolveActiveDlssnrIni(string gameDir, string exePath)
        {
            var docDir = ResolveDocumentsAppDir(gameDir, exePath);
            var docIni = !string.IsNullOrEmpty(docDir) ? Path.Combine(docDir, "dlssnr-amd.ini") : null;
            var appDir = ResolveAppDir(gameDir, exePath);
            var appIni = !string.IsNullOrEmpty(appDir) ? Path.Combine(appDir, "dlssnr-amd.ini") : null;
            var gameIni = !string.IsNullOrEmpty(gameDir) ? Path.Combine(gameDir, "dlssnr-amd.ini") : null;
            if (!string.IsNullOrEmpty(gameDir) && IsProtectedDirectory(gameDir))
            {
                if (!string.IsNullOrEmpty(docIni) && File.Exists(docIni)) return docIni;
                if (!string.IsNullOrEmpty(appIni) && File.Exists(appIni)) return appIni;
                return gameIni ?? docIni ?? appIni;
            }
            if (!string.IsNullOrEmpty(gameIni) && File.Exists(gameIni)) return gameIni;
            if (!string.IsNullOrEmpty(docIni) && File.Exists(docIni)) return docIni;
            if (!string.IsNullOrEmpty(appIni) && File.Exists(appIni)) return appIni;
            return gameIni;
        }

        public static string[] GetModelReuseDirectories()
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> add = delegate(string p)
            {
                if (string.IsNullOrEmpty(p) || !Directory.Exists(p)) return;
                if (seen.Add(p)) list.Add(p);
            };
            try
            {
                var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(localApp))
                {
                    var baseDir = Path.Combine(localApp, "DLSSNR-AMD");
                    add(Path.Combine(baseDir, "models"));
                    add(Path.Combine(baseDir, "dlssnr-amd"));
                    add(baseDir);
                    var appsDir = Path.Combine(baseDir, "apps");
                    if (Directory.Exists(appsDir))
                    {
                        foreach (var sub in Directory.GetDirectories(appsDir))
                        {
                            add(sub);
                            add(Path.Combine(sub, "dlssnr-amd"));
                        }
                    }
                }
            }
            catch { }
            try
            {
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(docs))
                {
                    var docsBase = Path.Combine(docs, "DLSSNR-AMD");
                    if (Directory.Exists(docsBase))
                    {
                        foreach (var sub in Directory.GetDirectories(docsBase))
                        {
                            add(sub);
                            add(Path.Combine(sub, "dlssnr-amd"));
                        }
                    }
                }
            }
            catch { }
            return list.ToArray();
        }
    }

    public sealed class UeShippingRedirect
    {
        public string OriginalPath;
        public string RecommendedExe;
        public string[] Candidates;
        public string GameRoot;
        public bool MatchedBootstrapVersionInfo;
        public bool HasEngineDir;
    }

    public static class UeBootstrapper
    {
        static readonly string[] ExcludedProjectDirs = new[]
        {
            "engine", "_commonredist", "redist", "__installer", "directx",
            "windowsapps", ".git", "optiscaler", "optiscaler-compat-backup", "otterrr", "openrr-amd", "opennr-rr", "opensr-amd", "dlssnr-amd", "dlssnr-amd-backup", "lmxxf-modules", "person-model", "vk-override", "reshade-shaders", "model-tools", "updates"
        };

        static bool IsReparsePoint(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
            catch { return true; }
        }

        static bool IsExcludedProjectDir(string dirName)
        {
            if (string.IsNullOrEmpty(dirName)) return true;
            if (dirName.StartsWith("backup-amd-presr", StringComparison.OrdinalIgnoreCase)) return true;
            for (int i = 0; i < ExcludedProjectDirs.Length; i++)
            {
                if (string.Equals(dirName, ExcludedProjectDirs[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static bool IsInsideUeBinariesDir(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return false;
            try
            {
                var dir = Path.GetDirectoryName(exePath);
                if (string.IsNullOrEmpty(dir)) return false;
                var parts = dir.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) return false;
                var leaf = parts[parts.Length - 1];
                var parent = parts[parts.Length - 2];
                if (!string.Equals(parent, "Binaries", StringComparison.OrdinalIgnoreCase)) return false;
                return string.Equals(leaf, "Win64", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(leaf, "WinGDK", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(leaf, "Win32", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static bool IsShippingExeName(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                var leaf = Path.GetFileName(path);
                return !string.IsNullOrEmpty(leaf) && leaf.EndsWith("-Shipping.exe", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static bool IsBootstrapVersionInfo(string internalName, string originalFilename, string fileDescription)
        {
            return ContainsBootstrapToken(internalName) ||
                   ContainsBootstrapToken(originalFilename) ||
                   ContainsBootstrapToken(fileDescription);
        }

        static bool ContainsBootstrapToken(string value)
        {
            return !string.IsNullOrEmpty(value) &&
                   value.IndexOf("BootstrapPackagedGame", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool HasBootstrapVersionInfo(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return false;
            try
            {
                if (!File.Exists(exePath) || IsReparsePoint(exePath)) return false;
                var vi = FileVersionInfo.GetVersionInfo(exePath);
                if (vi == null) return false;
                return IsBootstrapVersionInfo(vi.InternalName, vi.OriginalFilename, vi.FileDescription);
            }
            catch { return false; }
        }

        public static bool HasUeEngineDir(string rootDir)
        {
            if (string.IsNullOrEmpty(rootDir)) return false;
            try
            {
                var direct = Path.Combine(rootDir, "Engine");
                if (Directory.Exists(direct) && !IsReparsePoint(direct)) return true;
                var content = Path.Combine(rootDir, "Content");
                if (Directory.Exists(content) && !IsReparsePoint(content))
                {
                    var contentEngine = Path.Combine(content, "Engine");
                    if (Directory.Exists(contentEngine) && !IsReparsePoint(contentEngine)) return true;
                }
            }
            catch { }
            return false;
        }

        static bool IsExcludedShippingExe(string fullPath)
        {
            if (FolderGameScanner.Auxiliary(fullPath)) return true;
            var stem = Path.GetFileNameWithoutExtension(fullPath) ?? "";
            var lower = stem.ToLowerInvariant();
            if (lower.IndexOf("crashreport", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("dedicatedserver", StringComparison.Ordinal) >= 0)
                return true;
            var suffixes = new[] { "-win64-shipping", "-wingdk-shipping", "-win32-shipping", "-shipping" };
            for (int i = 0; i < suffixes.Length; i++)
            {
                if (lower.EndsWith(suffixes[i], StringComparison.Ordinal) && stem.Length > suffixes[i].Length)
                {
                    var stripped = stem.Substring(0, stem.Length - suffixes[i].Length);
                    if (FolderGameScanner.Auxiliary(stripped + ".exe")) return true;
                    break;
                }
            }
            return false;
        }

        static void CollectShippingInProjectRoot(string projDir, string excludeFull, HashSet<string> seen, List<string> results)
        {
            if (string.IsNullOrEmpty(projDir) || !Directory.Exists(projDir) || IsReparsePoint(projDir)) return;
            var binaries = Path.Combine(projDir, "Binaries");
            if (!Directory.Exists(binaries) || IsReparsePoint(binaries)) return;

            var arches = new[] { "Win64", "WinGDK" };
            for (int i = 0; i < arches.Length; i++)
            {
                var archDir = Path.Combine(binaries, arches[i]);
                if (!Directory.Exists(archDir) || IsReparsePoint(archDir)) continue;
                try
                {
                    foreach (var exe in Directory.EnumerateFiles(archDir, "*.exe"))
                    {
                        if (IsReparsePoint(exe)) continue;
                        var full = GamePaths.Normalize(exe);
                        if (string.IsNullOrEmpty(full)) continue;
                        if (!string.IsNullOrEmpty(excludeFull) && string.Equals(full, excludeFull, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!IsShippingExeName(full)) continue;
                        if (IsExcludedShippingExe(full)) continue;
                        if (seen.Add(full)) results.Add(full);
                    }
                }
                catch { }
            }
        }

        static void CollectProjectRoots(string containerDir, string excludeFull, HashSet<string> seen, List<string> results)
        {
            if (string.IsNullOrEmpty(containerDir) || !Directory.Exists(containerDir) || IsReparsePoint(containerDir)) return;
            CollectShippingInProjectRoot(containerDir, excludeFull, seen, results);
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(containerDir))
                {
                    if (IsReparsePoint(sub)) continue;
                    var name = Path.GetFileName(sub);
                    if (IsExcludedProjectDir(name)) continue;
                    CollectShippingInProjectRoot(sub, excludeFull, seen, results);
                }
            }
            catch { }
        }

        static int ShippingTier(string exePath, bool preferGdk)
        {
            var leaf = Path.GetFileName(exePath) ?? "";
            if (leaf.EndsWith("-WinGDK-Shipping.exe", StringComparison.OrdinalIgnoreCase)) return preferGdk ? 0 : 1;
            if (leaf.EndsWith("-Win64-Shipping.exe", StringComparison.OrdinalIgnoreCase)) return preferGdk ? 1 : 0;
            return 2;
        }

        public static string[] FindShippingCandidates(string rootDir, string excludeExePath = null)
        {
            var empty = new string[0];
            if (string.IsNullOrEmpty(rootDir) || GamePaths.IsWindowsAppsPath(rootDir)) return empty;
            try
            {
                var fullRoot = Path.GetFullPath(rootDir).TrimEnd('\\', '/');
                if (fullRoot.EndsWith(":")) fullRoot += "\\";
                if (!Directory.Exists(fullRoot) || IsReparsePoint(fullRoot)) return empty;

                string excludeFull = null;
                if (!string.IsNullOrEmpty(excludeExePath))
                {
                    try { excludeFull = Path.GetFullPath(excludeExePath); } catch { }
                }

                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var found = new List<string>();
                CollectProjectRoots(fullRoot, excludeFull, seen, found);

                var contentDir = Path.Combine(fullRoot, "Content");
                if (Directory.Exists(contentDir) && !IsReparsePoint(contentDir))
                {
                    CollectProjectRoots(contentDir, excludeFull, seen, found);
                }

                if (found.Count == 0) return empty;

                bool preferGdk = File.Exists(Path.Combine(fullRoot, "MicrosoftGame.Config")) ||
                                 File.Exists(Path.Combine(contentDir, "MicrosoftGame.Config")) ||
                                 fullRoot.IndexOf(@"\XboxGames\", StringComparison.OrdinalIgnoreCase) >= 0;

                var lengths = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < found.Count; i++)
                {
                    long len = 0;
                    try { len = new FileInfo(found[i]).Length; } catch { }
                    lengths[found[i]] = len;
                }

                found.Sort(delegate(string a, string b)
                {
                    int ta = ShippingTier(a, preferGdk);
                    int tb = ShippingTier(b, preferGdk);
                    if (ta != tb) return ta.CompareTo(tb);
                    long la = lengths[a];
                    long lb = lengths[b];
                    if (la != lb) return lb.CompareTo(la);
                    return StringComparer.OrdinalIgnoreCase.Compare(a, b);
                });
                return found.ToArray();
            }
            catch { return empty; }
        }

        public static UeShippingRedirect DetectForExe(string exePath)
        {
            var norm = GamePaths.Normalize(exePath);
            if (string.IsNullOrEmpty(norm) || !File.Exists(norm) || IsReparsePoint(norm)) return null;
            if (IsInsideUeBinariesDir(norm) || IsShippingExeName(norm)) return null;

            string dir;
            try { dir = Path.GetDirectoryName(norm); }
            catch { return null; }
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;

            bool hasBootstrapInfo = HasBootstrapVersionInfo(norm);
            bool hasEngineDir = HasUeEngineDir(dir);
            if (!hasBootstrapInfo && !hasEngineDir) return null;

            var candidates = FindShippingCandidates(dir, norm);
            if (candidates.Length == 0) return null;

            return new UeShippingRedirect
            {
                OriginalPath = norm,
                RecommendedExe = candidates[0],
                Candidates = candidates,
                GameRoot = dir,
                MatchedBootstrapVersionInfo = hasBootstrapInfo,
                HasEngineDir = hasEngineDir
            };
        }

        public static UeShippingRedirect DetectForFolder(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath) || GamePaths.IsWindowsAppsPath(folderPath)) return null;
            string root;
            try
            {
                root = Path.GetFullPath(folderPath).TrimEnd('\\', '/');
                if (root.EndsWith(":")) root += "\\";
            }
            catch { return null; }
            if (!Directory.Exists(root) || IsReparsePoint(root)) return null;

            bool hasEngineDir = HasUeEngineDir(root);
            var candidates = FindShippingCandidates(root, null);
            if (candidates.Length == 0) return null;

            bool hasWin64OrGdk = false;
            for (int i = 0; i < candidates.Length; i++)
            {
                var leaf = Path.GetFileName(candidates[i]) ?? "";
                if (leaf.EndsWith("-Win64-Shipping.exe", StringComparison.OrdinalIgnoreCase) ||
                    leaf.EndsWith("-WinGDK-Shipping.exe", StringComparison.OrdinalIgnoreCase))
                {
                    hasWin64OrGdk = true;
                    break;
                }
            }
            if (!hasEngineDir && !hasWin64OrGdk) return null;

            return new UeShippingRedirect
            {
                OriginalPath = root,
                RecommendedExe = candidates[0],
                Candidates = candidates,
                GameRoot = root,
                MatchedBootstrapVersionInfo = false,
                HasEngineDir = hasEngineDir
            };
        }
    }
}
