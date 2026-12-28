using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OptScalerNR.Launcher
{
    public sealed class ExeCandidate
    {
        public string Path, RelativePath, Architecture, Evidence;
        public string[] Apis;
        public bool Auxiliary;
        public bool MatchesRootName;
        public long FileLength;
        public int Rank;
        public string FileName { get { return System.IO.Path.GetFileName(Path); } }
    }
    public sealed class FolderScanResult
    {
        public ExeCandidate[] Candidates;
        public bool Partial;
        public int Directories, Executables;
    }
    public static class FolderGameScanner
    {
        sealed class ImageInfo
        {
            public string Architecture = "unknown";
            public HashSet<string> Direct = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Delayed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        sealed class Section { public uint Va, Size, Raw; }
        static long Offset(List<Section> sections, uint rva, long length)
        {
            foreach (var s in sections) if (rva >= s.Va && (long)rva < (long)s.Va + s.Size) {
                var result = (long)s.Raw + rva - s.Va;
                if (result >= 0 && result < length) return result;
            }
            return -1;
        }
        static string Name(BinaryReader reader, long offset)
        {
            if (offset < 0 || offset >= reader.BaseStream.Length) return null;
            reader.BaseStream.Position = offset;
            var chars = new List<char>();
            for (var i=0; i<260 && reader.BaseStream.Position < reader.BaseStream.Length; i++) {
                var b = reader.ReadByte(); if (b == 0) break; chars.Add((char)b);
            }
            return new string(chars.ToArray()).ToLowerInvariant();
        }
        static ImageInfo ReadImage(string path)
        {
            var result = new ImageInfo();
            try {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new BinaryReader(stream)) {
                    if (stream.Length < 64 || reader.ReadUInt16() != 0x5a4d) return result;
                    stream.Position = 60; var pe = reader.ReadUInt32();
                    if (pe < 64 || (long)pe + 24 > stream.Length) return result;
                    stream.Position = pe; if (reader.ReadUInt32() != 0x4550) return result;
                    var machine = reader.ReadUInt16(); var count = reader.ReadUInt16();
                    result.Architecture = machine == 0x8664 ? "x64" : machine == 0x14c ? "x86" : machine == 0xaa64 ? "arm64" : "unknown";
                    stream.Position = pe + 20; var size = reader.ReadUInt16();
                    long optional = pe + 24; stream.Position = optional; var magic = reader.ReadUInt16();
                    if ((magic != 0x20b && magic != 0x10b) || count > 96 || optional + size + count*40 > stream.Length) return result;
                    var directory = magic == 0x20b ? 112 : 96;
                    var sections = new List<Section>();
                    stream.Position = optional + size;
                    for (int i=0; i<count; i++) {
                        stream.Position += 8;
                        var virtualSize = reader.ReadUInt32(); var va = reader.ReadUInt32();
                        var rawSize = reader.ReadUInt32(); var raw = reader.ReadUInt32(); stream.Position += 16;
                        sections.Add(new Section { Va=va, Size=Math.Max(virtualSize,rawSize), Raw=raw });
                    }
                    foreach (var delayed in new[] {false,true}) {
                        var index = delayed ? 13 : 1;
                        if (size < directory + (index+1)*8) continue;
                        stream.Position = optional + directory + index*8;
                        var rva = reader.ReadUInt32(); if (rva == 0) continue;
                        var at = Offset(sections,rva,stream.Length); if (at < 0) continue;
                        int rowSize=delayed ? 32 : 20;
                        for (int i=0; i<256; i++) {
                            var row=at+i*rowSize; if (row+rowSize>stream.Length) break;
                            stream.Position=row; var first=reader.ReadUInt32();
                            stream.Position=row+(delayed ? 4 : 12); var nameRva=reader.ReadUInt32();
                            if (first==0 && nameRva==0) break;
                            if (delayed && (first & 1)==0) continue; // Legacy VA descriptors are not guessed.
                            var name=Name(reader,Offset(sections,nameRva,stream.Length));
                            if (!string.IsNullOrEmpty(name)) (delayed ? result.Delayed : result.Direct).Add(name);
                        }
                    }
                }
            } catch (IOException) { } catch (UnauthorizedAccessException) { } catch (ArgumentException) { }
            return result;
        }
        static string Api(string dll)
        {
            switch (dll.ToLowerInvariant()) {
                case "d3d11.dll": return "D3D11"; case "d3d12.dll": return "D3D12";
                case "dxgi.dll": return "DXGI"; case "vulkan-1.dll": return "Vulkan";
                case "d3d9.dll": return "D3D9"; case "opengl32.dll": return "OpenGL";
                default: return null;
            }
        }
        static bool Linked(string path)
        { try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; } catch { return true; } }
        static bool LinkedAncestor(string path)
        {
            while (!string.IsNullOrEmpty(path)) {
                if (Linked(path)) return true;
                path = System.IO.Path.GetDirectoryName(path);
            }
            return false;
        }
        static string NormalizeName(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var chars = new char[text.Length];
            int n = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) chars[n++] = c;
                else if (c >= 'A' && c <= 'Z') chars[n++] = (char)(c + ('a' - 'A'));
            }
            return new string(chars, 0, n);
        }
        internal static bool MatchesFolderName(string exePath, string folderPath)
        {
            var stem = NormalizeName(System.IO.Path.GetFileNameWithoutExtension(exePath));
            var folder = NormalizeName(System.IO.Path.GetFileName(folderPath == null ? "" : folderPath.TrimEnd('\\', '/')));
            return stem.Length >= 3 && string.Equals(stem, folder, StringComparison.Ordinal);
        }
        internal static bool Auxiliary(string path)
        {
            var name=System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            if(new[] {"setup","install","unins","crash","unitycrash","vc_redist","dxsetup","easyanticheat","eac_","battleye","beclient","beservice","unrealcef","epicwebhelper","webview","cefsubprocess","person-worker","gamelaunchhelper","shadercompile","bugsplat","crs-","redprelauncher","larilauncher","2klauncher","activationui","cleanup","touchup","8za","7za","checkenv","otterrr-cap-check","openrr-cap-check","nr_present_probe","dlssnr_extract_model","dlssnr-int4-weights","redotter","optiscalernrlauncher","optiscalernr.launcher"}.Any(p=>name.StartsWith(p,StringComparison.Ordinal)))return true;
            if(new[] {"prelauncher","launcher","crashreport","crashhandler","crs-handler","errorreporter","updater","patcher","uninstaller","installer","setup","benchmark","dedicatedserver"}.Any(s=>name.EndsWith(s,StringComparison.Ordinal)))return true;
            if(name.IndexOf("trainer",StringComparison.Ordinal)>=0 || name.IndexOf("cheatengine",StringComparison.Ordinal)>=0)return true;
            return Regex.IsMatch(name,@"(?:^|[_\-\s\.])(setup|installer|cheats?)(?:$|[_\-\s\.\d])");
        }
        static bool HasUpscalerAnchor(string exeDir)
        {
            if(string.IsNullOrEmpty(exeDir))return false;
            foreach(var marker in new[] {"amd-presr-install.txt","nvngx_dlss.dll","nvngx_dlssd.dll","nvngx_dlssg.dll","sl.interposer.dll","libxess.dll","libxess_fg.dll","amd_fidelityfx_dx12.dll","amd_fidelityfx_upscaler_dx12.dll","amd_fidelityfx_vk.dll"})
                if(File.Exists(System.IO.Path.Combine(exeDir,marker)))return true;
            return false;
        }
        static ExeCandidate Inspect(string path,string root, CancellationToken token,Stopwatch timer)
        {
            var image=ReadImage(path); var apis=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string evidence="none";
            foreach (var name in image.Direct) { var api=Api(name); if(api!=null) { apis.Add(api); evidence="direct"; } }
            foreach (var name in image.Delayed) { var api=Api(name); if(api!=null) { apis.Add(api); if(evidence=="none") evidence="delay"; } }
            // Search only bounded local dependencies, never the OS directories or arbitrary import paths.
            var queue=new Queue<Tuple<string,int>>(); queue.Enqueue(Tuple.Create(path,0));
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase); int files=0;
            while(queue.Count>0 && files<16 && !token.IsCancellationRequested && timer.ElapsedMilliseconds<10000) {
                var next=queue.Dequeue(); if(!seen.Add(next.Item1))continue; files++;
                var info=next.Item2==0 ? image : ReadImage(next.Item1);
                foreach(var name in info.Direct.Concat(info.Delayed)) {
                    var api=Api(name);
                    if(api!=null) { apis.Add(api); if(evidence=="none") evidence="dependency"; continue; }
                    if(next.Item2>=2 || System.IO.Path.GetFileName(name)!=name || !name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))continue;
                    foreach(var dir in new[] {System.IO.Path.GetDirectoryName(next.Item1),root,System.IO.Path.Combine(root,"Engine/Binaries/Win64"),System.IO.Path.Combine(root,"Binaries/Win64")}) {
                        var dll=System.IO.Path.Combine(dir,name);
                        if(File.Exists(dll) && !LinkedAncestor(dll)) { queue.Enqueue(Tuple.Create(dll,next.Item2+1)); break; }
                    }
                }
            }
            bool auxiliary=Auxiliary(path)||UeBootstrapper.HasBootstrapVersionInfo(path);
            var rel=path.Substring(root.Length).TrimStart('\\','/');
            int rank=(apis.Count==0 ? 50 : apis.All(a=>a=="DXGI") ? 20 : 0)+(auxiliary ? 100 : 0)+(image.Architecture=="x64" ? 0 : 200);
            if(path.IndexOf("shipping.exe",StringComparison.OrdinalIgnoreCase)>=0)rank-=3;
            if(rel.IndexOf("x64_dx12",StringComparison.OrdinalIgnoreCase)>=0 || rel.IndexOf("dx12",StringComparison.OrdinalIgnoreCase)>=0)rank-=4;
            if(HasUpscalerAnchor(System.IO.Path.GetDirectoryName(path)))rank-=10;
            long fileLength=0;
            try { fileLength=new FileInfo(path).Length; } catch { }
            bool matchesRoot=MatchesFolderName(path,root);
            return new ExeCandidate {Path=path,RelativePath=rel,Architecture=image.Architecture,
                Apis=apis.OrderBy(a=>a).ToArray(),Evidence=evidence,Auxiliary=auxiliary,MatchesRootName=matchesRoot,FileLength=fileLength,Rank=rank};
        }
        sealed class State
        {
            public readonly object Gate=new object();
            public readonly List<ExeCandidate> Found=new List<ExeCandidate>();
            public int Directories,Executables;
            public bool Limited;
            public FolderScanResult Snapshot(bool partial) { lock(Gate) return new FolderScanResult {Candidates=Found.OrderBy(c=>c.Rank).ThenBy(c=>c.MatchesRootName?0:1).ThenByDescending(c=>c.FileLength).ThenBy(c=>c.RelativePath,StringComparer.OrdinalIgnoreCase).ToArray(),Partial=partial||Limited,Directories=Directories,Executables=Executables}; }
        }
        sealed class DirectoryItem { public string Path; public int Depth,Priority; }
        static int Priority(string path)
        {
            var name=System.IO.Path.GetFileName(path).ToLowerInvariant();
            return new[] {"binaries","win64","wingdk","x64_dx12","x64","windowsnoeditor","client","bin","platform"}.Contains(name) ? 0 : name=="engine" || name=="content" ? 1 : 2;
        }
        public static async Task<FolderScanResult> ScanAsync(string directory,CancellationToken cancellation,Action<int,int> progress)
        {
            var absolute=System.IO.Path.GetFullPath(directory);
            var root=string.Equals(absolute,System.IO.Path.GetPathRoot(absolute),StringComparison.OrdinalIgnoreCase)?absolute:absolute.TrimEnd('\\','/');
            if (GamePaths.IsWindowsAppsPath(root)) throw new IOException("Select the game in XboxGames, not WindowsApps.");
            var state=new State(); var timer=Stopwatch.StartNew();
            var linked=CancellationTokenSource.CreateLinkedTokenSource(cancellation); var token=linked.Token;
            var work=Task.Run(()=> {
                if(!Directory.Exists(root) || LinkedAncestor(root))throw new IOException("Select an existing folder without directory links.");
                var q0=new Queue<DirectoryItem>(); var q1=new Queue<DirectoryItem>(); var q2=new Queue<DirectoryItem>();
                q0.Enqueue(new DirectoryItem {Path=root});
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while((q0.Count>0 || q1.Count>0 || q2.Count>0) && !token.IsCancellationRequested && timer.ElapsedMilliseconds<10000) {
                    var item=q0.Count>0 ? q0.Dequeue() : (q1.Count>0 ? q1.Dequeue() : q2.Dequeue());
                    if(!seen.Add(item.Path) || Linked(item.Path))continue;
                    lock(state.Gate)state.Directories++;
                    try {
                        foreach(var exe in Directory.EnumerateFiles(item.Path,"*.exe")) {
                            if(token.IsCancellationRequested || timer.ElapsedMilliseconds>=10000)break;
                            if(Linked(exe))continue;
                            lock(state.Gate) { state.Executables++; if(state.Executables>256) {state.Limited=true;return;} }
                            var candidate=Inspect(exe,root,token,timer);
                            lock(state.Gate)state.Found.Add(candidate);
                            if(progress!=null)progress(state.Directories,state.Found.Count);
                        }
                        if(item.Depth>=8) {lock(state.Gate)state.Limited=true;continue;}
                        foreach(var dir in Directory.EnumerateDirectories(item.Path)) {
                            if(token.IsCancellationRequested || timer.ElapsedMilliseconds>=10000)break;
                            var name=System.IO.Path.GetFileName(dir).ToLowerInvariant();
                            // Xbox installs put their actual executables under Content. Keep
                            // the root Content folder and identified Xbox packages searchable.
                            if(name=="content" && item.Depth>0 && !File.Exists(System.IO.Path.Combine(dir,"MicrosoftGame.Config")))continue;
                            if(name.StartsWith("backup-amd-presr",StringComparison.Ordinal) || new[] {"windowsapps","paks","shadercache",".git","node_modules","optiscaler","optiscaler-compat-backup","otterrr","openrr-amd","opennr-rr","opensr-amd","person-model","dlssnr-amd","dlssnr-amd-backup","lmxxf-modules","vk-override","reshade-shaders","model-tools","updates","redist","_commonredist","__installer"}.Contains(name))continue;
                            if(q0.Count+q1.Count+q2.Count+seen.Count>=10000) {lock(state.Gate)state.Limited=true;break;}
                            if(!Linked(dir)) {
                                int p=Priority(dir);
                                var nextItem=new DirectoryItem {Path=dir,Depth=item.Depth+1,Priority=p};
                                if(p==0)q0.Enqueue(nextItem); else if(p==1)q1.Enqueue(nextItem); else q2.Enqueue(nextItem);
                            }
                        }
                    } catch(IOException) {lock(state.Gate)state.Limited=true;} catch(UnauthorizedAccessException) {lock(state.Gate)state.Limited=true;}
                }
                if(q0.Count+q1.Count+q2.Count>0)lock(state.Gate)state.Limited=true;
            });
            var winner=await Task.WhenAny(work,Task.Delay(10000,cancellation)).ConfigureAwait(false);
            if(winner==work) {try {await work.ConfigureAwait(false);}finally{linked.Dispose();} return state.Snapshot(false);}
            linked.Cancel(); ReleaseWhenDone(work,linked);
            return state.Snapshot(true);
        }
        static void ReleaseWhenDone(Task work,CancellationTokenSource source)
        {work.ContinueWith(t=> {var ignored=t.Exception;source.Dispose();},TaskScheduler.Default);}

        // 13-engine anti-cheat name/directory detector (depth-4 BFS, zero file reads).
        // Adapted from OpenNR-Installer (Copyright (c) 2026 cLohan, MIT License).
        sealed class AntiCheatRule
        {
            public readonly string Name;
            public readonly Regex Folder;
            public readonly Regex File;
            public AntiCheatRule(string name, Regex folder, Regex file)
            {
                Name = name;
                Folder = folder;
                File = file;
            }
        }

        static Regex WholeNameRegex(string pattern)
        {
            return new Regex("^(?:" + pattern + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        }

        static readonly AntiCheatRule[] AntiCheatRules = new[]
        {
            new AntiCheatRule("Easy Anti-Cheat", WholeNameRegex("easyanticheat(_eos)?"),
                WholeNameRegex(@"easyanticheat.*|eac(_?launcher)?\.exe|.*_eac(_eos)?\.exe|start_protected_game\.exe")),
            new AntiCheatRule("BattlEye", WholeNameRegex("battleye"),
                WholeNameRegex(@"beservice(_x64)?\.exe|beclient(_x64)?\.dll|bedaisy\.sys|.*_be\.exe")),
            new AntiCheatRule("Riot Vanguard", WholeNameRegex("riot vanguard"),
                WholeNameRegex(@"vgk\.sys|vgc\.exe|valorant(-win64-shipping)?\.exe|league of legends\.exe")),
            new AntiCheatRule("nProtect GameGuard", WholeNameRegex("gameguard"),
                WholeNameRegex(@"gamemon(64)?\.des|gameguard\.des|npgg.*\.erl|npggnt\.des")),
            new AntiCheatRule("XIGNCODE3", WholeNameRegex("xigncode3?"),
                WholeNameRegex(@"x3\.xem|xhunter1\.sys|xxd-0\.xem")),
            new AntiCheatRule("Ricochet", null, WholeNameRegex(@"(atvi-)?randgrid.*\.sys")),
            new AntiCheatRule("ACE", WholeNameRegex("anticheatexpert"),
                WholeNameRegex(@"ace-(base|tray|guard|safe).*|sguard(svc)?(64)?\.exe")),
            new AntiCheatRule("mhyprot", null, WholeNameRegex(@"mhyprot\d*\.sys|hoyokprotect\.sys")),
            new AntiCheatRule("FACEIT", WholeNameRegex("faceit( ac)?"),
                WholeNameRegex(@"faceit(ac|client)?\.(exe|sys)")),
            new AntiCheatRule("EA Javelin", WholeNameRegex("eaanticheat"), WholeNameRegex(@"eaanticheat\..*")),
            new AntiCheatRule("PunkBuster", null, WholeNameRegex(@"pnkbstr[ab]\.exe|pbsvc\.exe")),
            new AntiCheatRule("NetEase Anti-Cheat", null, WholeNameRegex(@"neacsafe.*\.sys|neac(client)?\.exe")),
            new AntiCheatRule("EQU8", WholeNameRegex("equ8"), WholeNameRegex(@"equ8.*\.(exe|dll|sys)"))
        };

        const int AntiCheatMaxDepth = 4;
        const int AntiCheatMaxEntries = 20000;

        static string NormalizeDirKey(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                var full = System.IO.Path.GetFullPath(path);
                return string.Equals(full, System.IO.Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase)
                    ? full
                    : full.TrimEnd('\\', '/');
            }
            catch { return null; }
        }

        static bool IsSameOrInsideDir(string parentKey, string childKey)
        {
            if (string.IsNullOrEmpty(parentKey) || string.IsNullOrEmpty(childKey)) return false;
            if (string.Equals(parentKey, childKey, StringComparison.OrdinalIgnoreCase)) return true;
            var prefix = parentKey.EndsWith("\\", StringComparison.Ordinal) ? parentKey : parentKey + "\\";
            return childKey.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        static void WalkAntiCheat(string root, HashSet<string> found, ref int seen)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root) || Linked(root)) return;
            var queue = new Queue<Tuple<string, int>>();
            queue.Enqueue(Tuple.Create(root, 0));
            while (queue.Count > 0 && seen < AntiCheatMaxEntries)
            {
                var item = queue.Dequeue();
                var dir = item.Item1;
                var depth = item.Item2;
                FileSystemInfo[] entries;
                try { entries = new DirectoryInfo(dir).GetFileSystemInfos(); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                catch (System.Security.SecurityException) { continue; }
                catch (ArgumentException) { continue; }

                for (int i = 0; i < entries.Length; i++)
                {
                    if (++seen > AntiCheatMaxEntries) return;
                    var entry = entries[i];
                    var isDir = entry is DirectoryInfo;
                    var name = entry.Name;
                    for (int r = 0; r < AntiCheatRules.Length; r++)
                    {
                        var rule = AntiCheatRules[r];
                        if (isDir ? (rule.Folder != null && rule.Folder.IsMatch(name)) : rule.File.IsMatch(name))
                            found.Add(rule.Name);
                    }
                    if (isDir && depth + 1 < AntiCheatMaxDepth && (entry.Attributes & FileAttributes.ReparsePoint) == 0)
                        queue.Enqueue(Tuple.Create(entry.FullName, depth + 1));
                }
            }
        }

        public static string[] DetectAntiCheats(string folder, string executable = null)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            var seen = 0;
            var rootKey = NormalizeDirKey(folder);
            if (!string.IsNullOrEmpty(rootKey))
                WalkAntiCheat(rootKey, found, ref seen);
            if (!string.IsNullOrWhiteSpace(executable))
            {
                string beside = null;
                try { beside = Directory.Exists(executable) ? executable : System.IO.Path.GetDirectoryName(executable); }
                catch { beside = null; }
                var besideKey = NormalizeDirKey(beside);
                if (!string.IsNullOrEmpty(besideKey) && !IsSameOrInsideDir(rootKey, besideKey))
                    WalkAntiCheat(besideKey, found, ref seen);
            }
            if (found.Count == 0) return new string[0];
            var ordered = new List<string>(found.Count);
            for (int r = 0; r < AntiCheatRules.Length; r++)
                if (found.Contains(AntiCheatRules[r].Name))
                    ordered.Add(AntiCheatRules[r].Name);
            return ordered.ToArray();
        }
    }
}
