using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.Serialization;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OptScalerNR.Launcher
{
    [DataContract]
    public sealed class UpdateManifestDocument
    {
        [DataMember(Name = "schema")] public int Schema;
        [DataMember(Name = "generated", EmitDefaultValue = false)] public string Generated;
        [DataMember(Name = "launcher", EmitDefaultValue = false)] public UpdateManifestLauncher Launcher;
        [DataMember(Name = "dlssnr", EmitDefaultValue = false)] public UpdateManifestDlssnrItem Dlssnr;
        [DataMember(Name = "openrr", EmitDefaultValue = false)] public UpdateManifestBinaryItem OpenRr;
        [DataMember(Name = "opensr", EmitDefaultValue = false)] public UpdateManifestBinaryItem OpenSr;
        [DataMember(Name = "cameraFilters", EmitDefaultValue = false)] public UpdateManifestBinaryItem CameraFilters;
        [DataMember(Name = "rtxRemixMc", EmitDefaultValue = false)] public UpdateManifestBinaryItem RtxRemixMc;
        [DataMember(Name = "optipatcher", EmitDefaultValue = false)] public UpdateManifestBinaryItem OptiPatcher;
        [DataMember(Name = "launcherOverrides", EmitDefaultValue = false)] public UpdateManifestDataItem LauncherOverrides;
        [DataMember(Name = "presetsOverlay", EmitDefaultValue = false)] public UpdateManifestDataItem PresetsOverlay;
    }

    [DataContract]
    public sealed class UpdateManifestLauncher
    {
        [DataMember(Name = "stable", EmitDefaultValue = false)] public UpdateManifestRelease Stable;
        [DataMember(Name = "prerelease", EmitDefaultValue = false)] public UpdateManifestRelease Prerelease;
    }

    [DataContract]
    public sealed class UpdateManifestRelease
    {
        [DataMember(Name = "version", EmitDefaultValue = false)] public string Version;
        [DataMember(Name = "tag", EmitDefaultValue = false)] public string Tag;
        [DataMember(Name = "url", EmitDefaultValue = false)] public string Url;
        [DataMember(Name = "summaryZh", EmitDefaultValue = false)] public string SummaryZh;
        [DataMember(Name = "summaryEn", EmitDefaultValue = false)] public string SummaryEn;
        [DataMember(Name = "winUpdateUrl", EmitDefaultValue = false)] public string WinUpdateUrl;
        [DataMember(Name = "winUpdateSha256", EmitDefaultValue = false)] public string WinUpdateSha256;
    }

    [DataContract]
    public sealed class UpdateManifestDlssnrItem
    {
        [DataMember(Name = "version", EmitDefaultValue = false)] public string Version;
        [DataMember(Name = "layoutSchema", EmitDefaultValue = false)] public int LayoutSchema;
        [DataMember(Name = "updated", EmitDefaultValue = false)] public string Updated;
        [DataMember(Name = "win64Url", EmitDefaultValue = false)] public string Win64Url;
        [DataMember(Name = "win64Sha256", EmitDefaultValue = false)] public string Win64Sha256;
        [DataMember(Name = "win32Url", EmitDefaultValue = false)] public string Win32Url;
        [DataMember(Name = "win32Sha256", EmitDefaultValue = false)] public string Win32Sha256;
        [DataMember(Name = "releaseUrl", EmitDefaultValue = false)] public string ReleaseUrl;
        [DataMember(Name = "minLauncherVersion", EmitDefaultValue = false)] public string MinLauncherVersion;
    }

    [DataContract]
    public sealed class UpdateManifestBinaryItem
    {
        [DataMember(Name = "version", EmitDefaultValue = false)] public string Version;
        [DataMember(Name = "layoutSchema", EmitDefaultValue = false)] public int LayoutSchema;
        [DataMember(Name = "updated", EmitDefaultValue = false)] public string Updated;
        [DataMember(Name = "url", EmitDefaultValue = false)] public string Url;
        [DataMember(Name = "sha256", EmitDefaultValue = false)] public string Sha256;
        [DataMember(Name = "minLauncherVersion", EmitDefaultValue = false)] public string MinLauncherVersion;
    }

    [DataContract]
    public sealed class BundledVersionsDoc
    {
        [DataMember(Name = "dlssnr", EmitDefaultValue = false)] public string Dlssnr;
        [DataMember(Name = "openrr", EmitDefaultValue = false)] public string OpenRr;
        [DataMember(Name = "opensr", EmitDefaultValue = false)] public string OpenSr;
        [DataMember(Name = "cameraFilters", EmitDefaultValue = false)] public string CameraFilters;
        [DataMember(Name = "rtxRemixMc", EmitDefaultValue = false)] public string RtxRemixMc;
    }

    [DataContract]
    public sealed class ComponentCompatMeta
    {
        [DataMember(Name = "component", EmitDefaultValue = false)] public string Component;
        [DataMember(Name = "layoutSchema", EmitDefaultValue = false)] public int LayoutSchema;
        [DataMember(Name = "minLauncherVersion", EmitDefaultValue = false)] public string MinLauncherVersion;
    }

    [DataContract]
    public sealed class UpdateManifestDataItem
    {
        [DataMember(Name = "revision", EmitDefaultValue = false)] public long Revision;
        [DataMember(Name = "extraCount", EmitDefaultValue = false)] public int ExtraCount;
        [DataMember(Name = "updated", EmitDefaultValue = false)] public string Updated;
        [DataMember(Name = "url", EmitDefaultValue = false)] public string Url;
        [DataMember(Name = "sha256", EmitDefaultValue = false)] public string Sha256;
        [DataMember(Name = "minLauncherVersion", EmitDefaultValue = false)] public string MinLauncherVersion;
    }

    [DataContract]
    sealed class UpdatesStateCache
    {
        [DataMember(Name = "checkedAt", EmitDefaultValue = false)] public long CheckedAt;
        [DataMember(Name = "lastStatus", EmitDefaultValue = false)] public string LastStatus;
        [DataMember(Name = "lastError", EmitDefaultValue = false)] public string LastError;
        [DataMember(Name = "manifestEtag", EmitDefaultValue = false)] public string ManifestEtag;
        [DataMember(Name = "fallbackStableTag", EmitDefaultValue = false)] public string FallbackStableTag;
        [DataMember(Name = "manifest", EmitDefaultValue = false)] public UpdateManifestDocument Manifest;
    }

    [DataContract]
    sealed class CachedBinaryMeta
    {
        [DataMember(Name = "version", EmitDefaultValue = false)] public string Version;
        [DataMember(Name = "updated", EmitDefaultValue = false)] public string Updated;
        [DataMember(Name = "sha256", EmitDefaultValue = false)] public string Sha256;
        [DataMember(Name = "downloadedAt", EmitDefaultValue = false)] public long DownloadedAt;
    }

    [DataContract]
    public sealed class ActiveComponentPointer
    {
        [DataMember(Name = "dir", EmitDefaultValue = false)] public string Dir;
        [DataMember(Name = "version", EmitDefaultValue = false)] public string Version;
        [DataMember(Name = "sha256", EmitDefaultValue = false)] public string Sha256;
        [DataMember(Name = "updated", EmitDefaultValue = false)] public string Updated;
        [DataMember(Name = "installedAt", EmitDefaultValue = false)] public long InstalledAt;
    }

    public sealed class UpdateProxyConfig
    {
        public string Mode; // system, direct, http, https, socks4, socks5
        public string Host;
        public int Port;
    }

    public sealed class UpdateStatusSnapshot
    {
        public string CurrentVersion;
        public long CheckedAt;
        public string State; // idle, ok, offline, error
        public string Error;

        public bool LauncherUpdateAvailable;
        public bool LauncherIsPrerelease;
        public bool LauncherCanSelfUpdate;
        public string LauncherLatestVersion;
        public string LauncherLatestTag;
        public string LauncherDownloadUrl;
        public string LauncherSummaryZh;
        public string LauncherSummaryEn;

        public bool DlssnrHasOverride;
        public bool DlssnrUpdateAvailable;
        public bool DlssnrCompatible;
        public string DlssnrBundledVersion;
        public string DlssnrActiveVersion;
        public string DlssnrRemoteVersion;

        public bool OpenRrHasOverride;
        public bool OpenRrUpdateAvailable;
        public bool OpenRrCompatible;
        public string OpenRrBundledVersion;
        public string OpenRrActiveVersion;
        public string OpenRrRemoteVersion;

        public bool OpenSrHasOverride;
        public bool OpenSrUpdateAvailable;
        public bool OpenSrCompatible;
        public string OpenSrBundledVersion;
        public string OpenSrActiveVersion;
        public string OpenSrRemoteVersion;

        public bool CameraFiltersHasOverride;
        public bool CameraFiltersUpdateAvailable;
        public bool CameraFiltersCompatible;
        public string CameraFiltersBundledVersion;
        public string CameraFiltersActiveVersion;
        public string CameraFiltersRemoteVersion;

        public bool RtxMcHasOverride;
        public bool RtxMcUpdateAvailable;
        public bool RtxMcCompatible;
        public string RtxMcBundledVersion;
        public string RtxMcActiveVersion;
        public string RtxMcRemoteVersion;

        public bool OptiPatcherHasOverride;
        public bool OptiPatcherUpdateAvailable;
        public bool OptiPatcherCompatible;
        public string OptiPatcherLocalSha;
        public string OptiPatcherRemoteVersion;
        public string OptiPatcherRemoteUpdated;
        public string OptiPatcherOverrideUpdated;

        public bool PresetsHasOverride;
        public bool PresetsUpdateAvailable;
        public bool PresetsCompatible;
        public int PresetsActiveRevision;
        public long PresetsRemoteRevision;
        public int PresetsTotalCount;

        public bool OverridesHasOverride;
        public bool OverridesUpdateAvailable;
        public bool OverridesCompatible;
        public long OverridesActiveRevision;
        public long OverridesRemoteRevision;
        public int OverridesCount;
    }

    // Online update & hot-update manager. Atomic EXE swap + startup .old sweep inspired by OpenNR-Installer (MIT).
    public sealed class LauncherUpdateManager : IDisposable
    {
        public const string RepoOwner = "TheAutomatic";
        public const string RepoName = "dlss-5-amd-project";
        public const string ManifestBranch = "v2.0";
        public const string ManifestUrl = "https://raw.githubusercontent.com/" + RepoOwner + "/" + RepoName + "/" + ManifestBranch + "/assets/updates/manifest.json";
        public const string ReleasesLatestUrl = "https://github.com/" + RepoOwner + "/" + RepoName + "/releases/latest";
        public const string ReleasesPageUrl = "https://github.com/" + RepoOwner + "/" + RepoName + "/releases";

        const long CooldownSeconds = 6 * 3600;
        const int MaxRedirects = 5;
        const int MaxHeaderBytes = 32 * 1024;
        const int MaxJsonBytes = 512 * 1024;
        const int MaxBinaryBytes = 8 * 1024 * 1024;
        const int MaxLauncherArchiveBytes = 25 * 1024 * 1024;
        const int MaxComponentArchiveBytes = 192 * 1024 * 1024;
        const long MaxComponentExtractedBytes = 512L * 1024 * 1024;
        const int MaxComponentEntries = 5000;
        const int MaxDlssnrArchiveBytes = 512 * 1024 * 1024;
        const long MaxDlssnrExtractedBytes = 1024L * 1024 * 1024;
        const int MaxDlssnrEntries = 8000;
        const int MinPeBytes = 4096;

        static readonly Regex SemVerRegex = new Regex(@"^v?(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:-([0-9A-Za-z._-]+))?(?:\+.*)?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex PreTokenRegex = new Regex(@"\d+|[A-Za-z]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex SafeTagRegex = new Regex(@"^[A-Za-z0-9._-]{1,64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex Sha256Regex = new Regex(@"^[0-9a-f]{64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex Sha12Regex = new Regex(@"^[0-9a-f]{12}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex ForbiddenFileRegex = new Regex(
            @"^(nvngx.*\.dll|dlssnr_amd_pass.*\.dll|dlssnr_on_amd_weights\.bin|dlssnr(?:-int4|-small)?\.bin|" +
            @"CC_(?:SMALL_FP8|SMALL_FP8_EXPERIMENTAL|SMALL_FP8_OPTIMIZED|SMALL_FP8_OPTIMIZED_INT4|SMALL_FP8_OPTIMIZED_INT4_SINK|" +
            @"SILVER_AARDWOLD|SILVER_AARDWOLD_OPTIMIZED|SILVER_AARDWOLD_OPTIMIZED_INT4)\.bin|pipeline\.cache|version\.dll|dlssnr_on_amd_setup\.exe)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

        static readonly HashSet<string> LauncherUpdateAllowlist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "OptiScalerNRLauncher.exe",
            "Setup.ps1",
            "Uninstall_OptiScaler_NR.ps1",
            "launcher-worker.ps1",
            "install-capabilities.ps1",
            "library-scan.ps1",
            "proxy-probe.ps1",
            "xess-compat.ps1",
            "proxy-profiles.json",
            "launcher-overrides.json",
            "VERSION"
        };

        static readonly Dictionary<string, int> PreStageRanks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "dev", 0 }, { "a", 1 }, { "alpha", 1 }, { "b", 2 }, { "beta", 2 }, { "pre", 3 }, { "rc", 4 }
        };

        static readonly HashSet<string> GitHubOriginHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "github.com",
            "raw.githubusercontent.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com",
            "github-releases.githubusercontent.com",
            "codeload.github.com"
        };

        static readonly string[] BlockedHostSuffixes = new[] { ".local", ".internal", ".lan", ".home", ".arpa", ".localhost" };
        static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        static LauncherUpdateManager()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; }
            catch { }
        }

        readonly object _gate = new object();
        readonly object _checkGate = new object();
        readonly string _updatesDir;
        readonly string _statePath;
        readonly string _optiPatcherPath;
        readonly string _optiPatcherMetaPath;
        readonly string _presetsOverlayPath;
        readonly string _openRrRoot;
        readonly string _openSrRoot;
        readonly string _cameraFiltersRoot;
        readonly string _dlssnrRoot;
        readonly string _rtxMcRoot;
        readonly string _currentVersion;
        UpdatesStateCache _state;
        string _packageRoot;
        string _bundledCachePath;
        DateTime _bundledCacheWriteUtc;
        BundledVersionsDoc _bundledCacheDoc;
        HttpWebRequest _activeRequest;
        bool _disposed;

        public LauncherUpdateManager(string settingsDir, string currentVersion)
        {
            _updatesDir = Path.Combine(settingsDir, "updates");
            _statePath = Path.Combine(_updatesDir, "updates-state.json");
            _optiPatcherPath = Path.Combine(_updatesDir, "OptiPatcher.asi");
            _optiPatcherMetaPath = Path.Combine(_updatesDir, "OptiPatcher.meta.json");
            _presetsOverlayPath = Path.Combine(_updatesDir, "presets-overlay.json");
            _openRrRoot = Path.Combine(_updatesDir, "openrr");
            _openSrRoot = Path.Combine(_updatesDir, "opensr");
            _cameraFiltersRoot = Path.Combine(_updatesDir, "camera-filters");
            _dlssnrRoot = Path.Combine(_updatesDir, "dlssnr");
            _rtxMcRoot = Path.Combine(_updatesDir, "rtx-remix-mc");
            _currentVersion = (currentVersion ?? "").Trim().TrimStart('v', 'V');
            _state = LoadState();
        }

        public string OptiPatcherCachePath { get { return _optiPatcherPath; } }
        public string PresetsOverlayCachePath { get { return _presetsOverlayPath; } }

        public void SetPackageRoot(string packageRoot)
        {
            var next = string.IsNullOrWhiteSpace(packageRoot) ? null : packageRoot.Trim();
            lock (_gate)
            {
                if (string.Equals(_packageRoot, next, StringComparison.OrdinalIgnoreCase)) return;
                _packageRoot = next;
                _bundledCachePath = null;
                _bundledCacheWriteUtc = DateTime.MinValue;
                _bundledCacheDoc = null;
            }
        }

        BundledVersionsDoc ReadBundledVersionsDoc(string packageRoot)
        {
            string root;
            if (!string.IsNullOrWhiteSpace(packageRoot))
                root = packageRoot.Trim();
            else
                lock (_gate) root = _packageRoot;
            if (string.IsNullOrWhiteSpace(root)) return null;

            try
            {
                var path = Path.Combine(root, "bundled-versions.json");
                if (!File.Exists(path))
                {
                    var relPath = Path.Combine(root, "release", "bundled-versions.json");
                    if (File.Exists(relPath)) path = relPath;
                    else return null;
                }
                if (IsReparsePoint(path)) return null;
                var fi = new FileInfo(path);
                if (fi.Length <= 0 || fi.Length > 16384) return null;
                var writeUtc = fi.LastWriteTimeUtc;
                lock (_gate)
                {
                    if (string.Equals(_bundledCachePath, path, StringComparison.OrdinalIgnoreCase) && _bundledCacheWriteUtc == writeUtc)
                        return _bundledCacheDoc;
                }
                var text = File.ReadAllText(path, Encoding.UTF8);
                var doc = JsonUtil.Read<BundledVersionsDoc>(text);
                lock (_gate)
                {
                    _bundledCachePath = path;
                    _bundledCacheWriteUtc = writeUtc;
                    _bundledCacheDoc = doc;
                }
                return doc;
            }
            catch
            {
                return null;
            }
        }

        public string GetBundledVersion(string component)
        {
            return GetBundledVersion(component, null);
        }

        public string GetBundledVersion(string component, string packageRoot)
        {
            var doc = ReadBundledVersionsDoc(packageRoot);
            if (string.Equals(component, "dlssnr", StringComparison.OrdinalIgnoreCase))
                return doc != null && !string.IsNullOrWhiteSpace(doc.Dlssnr) ? doc.Dlssnr.Trim() : BundledVersions.Dlssnr;
            if (string.Equals(component, "openrr", StringComparison.OrdinalIgnoreCase))
                return doc != null && !string.IsNullOrWhiteSpace(doc.OpenRr) ? doc.OpenRr.Trim() : BundledVersions.OpenRr;
            if (string.Equals(component, "opensr", StringComparison.OrdinalIgnoreCase))
                return doc != null && !string.IsNullOrWhiteSpace(doc.OpenSr) ? doc.OpenSr.Trim() : BundledVersions.OpenSr;
            if (string.Equals(component, "cameraFilters", StringComparison.OrdinalIgnoreCase))
                return doc != null && !string.IsNullOrWhiteSpace(doc.CameraFilters) ? doc.CameraFilters.Trim() : BundledVersions.CameraFilters;
            if (string.Equals(component, "rtxRemixMc", StringComparison.OrdinalIgnoreCase))
                return doc != null && !string.IsNullOrWhiteSpace(doc.RtxRemixMc) ? doc.RtxRemixMc.Trim() : BundledVersions.RtxRemixMc;
            return "";
        }

        public static bool IsNetworkDisabled()
        {
            return IsTruthyEnv("OPTISCALER_NO_NETWORK") || IsTruthyEnv("OPTSCALER_NO_NETWORK");
        }

        static bool IsTruthyEnv(string name)
        {
            var v = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(v)) return false;
            v = v.Trim();
            return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase);
        }

        // Remove ONLY currentExe + ".old" left behind after a launcher self-update swap.
        public static void SweepOldExe()
        {
            try
            {
                var exe = Process.GetCurrentProcess().MainModule.FileName;
                if (string.IsNullOrEmpty(exe)) return;
                var oldPath = exe + ".old";
                if (!File.Exists(oldPath)) return;
                for (var i = 0; i < 10; i++)
                {
                    try
                    {
                        File.Delete(oldPath);
                        return;
                    }
                    catch
                    {
                        Thread.Sleep(200);
                    }
                }
            }
            catch { }
        }

        // --- SemVer + Component Version Ordering ---

        struct ParsedVersion
        {
            public int Major, Minor, Patch, Revision;
            public string Prerelease;
        }

        static bool TryParseVersion(string raw, out ParsedVersion parsed)
        {
            parsed = default(ParsedVersion);
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var m = SemVerRegex.Match(raw.Trim());
            if (!m.Success) return false;
            int maj, min, pat = 0, rev = 0;
            if (!int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out maj)) return false;
            if (!int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out min)) return false;
            if (m.Groups[3].Success && !int.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out pat)) return false;
            if (m.Groups[4].Success && !int.TryParse(m.Groups[4].Value, NumberStyles.None, CultureInfo.InvariantCulture, out rev)) return false;
            parsed.Major = maj;
            parsed.Minor = min;
            parsed.Patch = pat;
            parsed.Revision = rev;
            parsed.Prerelease = m.Groups[5].Success ? m.Groups[5].Value : "";
            return true;
        }

        public static bool IsPrerelease(string raw)
        {
            ParsedVersion p;
            return TryParseVersion(raw, out p) && !string.IsNullOrEmpty(p.Prerelease);
        }

        public static int? CompareVersions(string a, string b)
        {
            ParsedVersion pa, pb;
            if (!TryParseVersion(a, out pa) || !TryParseVersion(b, out pb)) return null;
            int c;
            if ((c = pa.Major.CompareTo(pb.Major)) != 0) return c < 0 ? -1 : 1;
            if ((c = pa.Minor.CompareTo(pb.Minor)) != 0) return c < 0 ? -1 : 1;
            if ((c = pa.Patch.CompareTo(pb.Patch)) != 0) return c < 0 ? -1 : 1;
            if ((c = pa.Revision.CompareTo(pb.Revision)) != 0) return c < 0 ? -1 : 1;
            var aPre = !string.IsNullOrEmpty(pa.Prerelease);
            var bPre = !string.IsNullOrEmpty(pb.Prerelease);
            if (!aPre && !bPre) return 0;
            if (!aPre) return 1;
            if (!bPre) return -1;
            var ta = TokenizePrerelease(pa.Prerelease);
            var tb = TokenizePrerelease(pb.Prerelease);
            var n = Math.Min(ta.Count, tb.Count);
            for (var i = 0; i < n; i++)
            {
                c = CompareToken(ta[i], tb[i], true);
                if (c != 0) return c < 0 ? -1 : 1;
            }
            if (ta.Count != tb.Count) return ta.Count < tb.Count ? -1 : 1;
            return 0;
        }

        // Compares upstream component versions like "0.1.0m7" vs "0.1.0m10" and "0.1.7.1plus5" vs "0.1.7.1plus6".
        public static int? CompareComponentVersions(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return null;
            var sa = a.Trim().TrimStart('v', 'V');
            var sb = b.Trim().TrimStart('v', 'V');
            if (sa.Length == 0 || sb.Length == 0) return null;
            var sem = CompareVersions(sa, sb);
            if (sem.HasValue) return sem.Value;
            var ta = TokenizePrerelease(sa);
            var tb = TokenizePrerelease(sb);
            if (ta.Count == 0 || tb.Count == 0) return null;
            var n = Math.Min(ta.Count, tb.Count);
            for (var i = 0; i < n; i++)
            {
                var c = CompareToken(ta[i], tb[i], false);
                if (c != 0) return c < 0 ? -1 : 1;
            }
            if (ta.Count != tb.Count) return ta.Count < tb.Count ? -1 : 1;
            return 0;
        }

        struct PreToken
        {
            public bool IsNum;
            public long Num;
            public int StageRank;
            public string Text;
        }

        static List<PreToken> TokenizePrerelease(string pre)
        {
            var list = new List<PreToken>();
            foreach (Match m in PreTokenRegex.Matches(pre ?? ""))
            {
                var s = m.Value;
                long num;
                if (s.Length > 0 && char.IsDigit(s[0]) && long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out num))
                {
                    list.Add(new PreToken { IsNum = true, Num = num, StageRank = 0, Text = "" });
                }
                else
                {
                    int rank;
                    if (!PreStageRanks.TryGetValue(s, out rank)) rank = 10;
                    list.Add(new PreToken { IsNum = false, Num = 0, StageRank = rank, Text = s.ToLowerInvariant() });
                }
            }
            return list;
        }

        static int CompareToken(PreToken a, PreToken b, bool useStageRank)
        {
            if (a.IsNum && b.IsNum) return a.Num.CompareTo(b.Num);
            if (a.IsNum != b.IsNum) return a.IsNum ? -1 : 1;
            if (useStageRank && a.StageRank != b.StageRank) return a.StageRank.CompareTo(b.StageRank);
            return string.CompareOrdinal(a.Text, b.Text);
        }

        public static string CanonicalReleaseUrl(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return ReleasesPageUrl;
            var t = tag.Trim();
            if (!SafeTagRegex.IsMatch(t)) return ReleasesPageUrl;
            if (!t.StartsWith("v", StringComparison.OrdinalIgnoreCase)) t = "v" + t;
            return ReleasesPageUrl + "/tag/" + t;
        }

        // --- Proxy & Mirror Sanitization ---

        public static UpdateProxyConfig SanitizeProxy(string mode, string host, int port)
        {
            var m = string.IsNullOrWhiteSpace(mode) ? "system" : mode.Trim().ToLowerInvariant();
            if (m != "system" && m != "direct" && m != "http" && m != "https" && m != "socks4" && m != "socks5")
                throw new ArgumentException("Unsupported proxy protocol: " + mode);
            if (m == "system" || m == "direct")
                return new UpdateProxyConfig { Mode = m, Host = "", Port = 0 };
            var h = (host ?? "").Trim();
            if (h.StartsWith("[", StringComparison.Ordinal) && h.EndsWith("]", StringComparison.Ordinal) && h.Length > 2)
                h = h.Substring(1, h.Length - 2).Trim();
            if (h.Length == 0 || h.Length > 255)
                throw new ArgumentException("Proxy host is required.");
            for (var i = 0; i < h.Length; i++)
            {
                var ch = h[i];
                if (ch <= 0x20 || ch == 0x7F || ch == '@' || ch == '/' || ch == '?' || ch == '#' || ch == '\\')
                    throw new ArgumentException("Proxy host contains invalid characters.");
            }
            if (port < 1 || port > 65535)
                throw new ArgumentException("Proxy port must be between 1 and 65535.");
            return new UpdateProxyConfig { Mode = m, Host = h, Port = port };
        }

        public static string SanitizeMirror(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var s = raw.Trim();
            if (s.Length > 128) throw new ArgumentException("Mirror prefix is too long (max 128 chars).");
            for (var i = 0; i < s.Length; i++)
            {
                var ch = s[i];
                if (ch <= 0x20 || ch == 0x7F || ch == '?' || ch == '#' || ch == '@' || ch == '\\')
                    throw new ArgumentException("Mirror prefix contains invalid characters.");
            }
            Uri uri;
            if (!Uri.TryCreate(s, UriKind.Absolute, out uri))
                throw new ArgumentException("Mirror prefix is not a valid URL.");
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Mirror prefix must use https://.");
            if (!string.IsNullOrEmpty(uri.UserInfo))
                throw new ArgumentException("Mirror prefix must not contain credentials.");
            if (IsBlockedHost(uri.Host, false))
                throw new ArgumentException("Mirror host cannot be localhost or a private/internal IP.");
            if (uri.AbsolutePath.IndexOf("/..", StringComparison.Ordinal) >= 0 || uri.AbsolutePath.IndexOf("../", StringComparison.Ordinal) >= 0)
                throw new ArgumentException("Mirror path cannot contain '..'.");
            var normalized = uri.GetLeftPart(UriPartial.Path);
            if (!normalized.EndsWith("/", StringComparison.Ordinal)) normalized += "/";
            return normalized;
        }

        static bool IsBlockedHost(string host, bool resolveDns)
        {
            if (string.IsNullOrWhiteSpace(host)) return true;
            var h = host.Trim().TrimEnd('.').ToLowerInvariant();
            if (h == "localhost") return true;
            for (var i = 0; i < BlockedHostSuffixes.Length; i++)
                if (h.EndsWith(BlockedHostSuffixes[i], StringComparison.Ordinal)) return true;
            IPAddress ip;
            if (IPAddress.TryParse(h, out ip)) return IsBlockedIp(ip);
            if (resolveDns)
            {
                IPAddress[] addrs;
                try { addrs = Dns.GetHostAddresses(h); }
                catch { return true; }
                if (addrs == null || addrs.Length == 0) return true;
                for (var i = 0; i < addrs.Length; i++)
                    if (IsBlockedIp(addrs[i])) return true;
            }
            return false;
        }

        static bool IsBlockedIp(IPAddress ip)
        {
            if (ip == null) return true;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var b = ip.GetAddressBytes();
                if (b[0] == 0 || b[0] == 10 || b[0] == 127) return true;
                if (b[0] == 169 && b[1] == 254) return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                if (b[0] == 192 && b[1] == 168) return true;
                if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;
                if (b[0] >= 224) return true;
                return false;
            }
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || ip.IsIPv6SiteLocal || ip.Equals(IPAddress.IPv6None) || ip.Equals(IPAddress.IPv6Any)) return true;
                var b = ip.GetAddressBytes();
                if ((b[0] & 0xFE) == 0xFC) return true;
                return false;
            }
            return true;
        }

        static bool IsAllowedManifestTargetUrl(string kind, string url)
        {
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
            if (kind == "optipatcher")
            {
                return url.StartsWith("https://github.com/optiscaler/OptiPatcher/releases/", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("https://github.com/" + RepoOwner + "/" + RepoName + "/releases/", StringComparison.OrdinalIgnoreCase);
            }
            if (kind == "openrr")
            {
                return url.StartsWith("https://github.com/" + RepoOwner + "/OpenRR-ASI/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("https://github.com/" + RepoOwner + "/" + RepoName + "/releases/download/", StringComparison.OrdinalIgnoreCase);
            }
            if (kind == "opensr")
            {
                return url.StartsWith("https://github.com/" + RepoOwner + "/OpenSR/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("https://github.com/" + RepoOwner + "/" + RepoName + "/releases/download/", StringComparison.OrdinalIgnoreCase);
            }
            if (kind == "cameraFilters")
            {
                return url.StartsWith("https://github.com/" + RepoOwner + "/CameraFilters/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("https://github.com/D-PhoebeFOX/CameraFilters/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("https://github.com/" + RepoOwner + "/" + RepoName + "/releases/download/", StringComparison.OrdinalIgnoreCase);
            }
            if (kind == "dlssnr")
            {
                return url.StartsWith("https://github.com/" + RepoOwner + "/DLSSNR-AMD/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("https://github.com/" + RepoOwner + "/" + RepoName + "/releases/download/", StringComparison.OrdinalIgnoreCase);
            }
            if (kind == "rtxRemixMc")
            {
                return url.StartsWith("https://github.com/" + RepoOwner + "/rtx-remix-minecraft-amd-patch/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("https://github.com/" + RepoOwner + "/" + RepoName + "/releases/download/", StringComparison.OrdinalIgnoreCase);
            }
            if (kind == "launcherArchive")
            {
                return url.StartsWith("https://github.com/" + RepoOwner + "/" + RepoName + "/releases/download/", StringComparison.OrdinalIgnoreCase)
                    && url.EndsWith("/OptiScalerNR-Launcher-Update-Windows.zip", StringComparison.OrdinalIgnoreCase);
            }
            if (kind == "launcherOverrides" || kind == "presetsOverlay")
            {
                return url.StartsWith("https://raw.githubusercontent.com/" + RepoOwner + "/" + RepoName + "/", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("https://github.com/" + RepoOwner + "/" + RepoName + "/releases/", StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        static string RewriteWithMirror(string url, string cleanMirror)
        {
            if (string.IsNullOrEmpty(cleanMirror)) return url;
            Uri u;
            if (Uri.TryCreate(url, UriKind.Absolute, out u) && GitHubOriginHosts.Contains(u.Host))
                return cleanMirror + url;
            return url;
        }

        // --- PE Validation (PE64 DLL, PE32 DLL, PE64 EXE) ---

        public static bool IsValidPe(byte[] data, bool expect64, bool expectDll, int maxBytes)
        {
            if (data == null || data.Length < MinPeBytes || data.Length > maxBytes) return false;
            if (data[0] != 0x4D || data[1] != 0x5A) return false;
            var eLfanew = BitConverter.ToInt32(data, 0x3C);
            if (eLfanew < 0x40 || eLfanew > data.Length - 26) return false;
            if (data[eLfanew] != 0x50 || data[eLfanew + 1] != 0x45 || data[eLfanew + 2] != 0 || data[eLfanew + 3] != 0) return false;
            var machine = BitConverter.ToUInt16(data, eLfanew + 4);
            var optSize = BitConverter.ToUInt16(data, eLfanew + 20);
            var chars = BitConverter.ToUInt16(data, eLfanew + 22);
            if (optSize < 2 || eLfanew + 26 > data.Length) return false;
            var optMagic = BitConverter.ToUInt16(data, eLfanew + 24);
            if (expect64)
            {
                if (machine != 0x8664 || optMagic != 0x020B) return false;
            }
            else
            {
                if (machine != 0x014C || optMagic != 0x010B) return false;
            }
            if (expectDll) return (chars & 0x2000) != 0;
            return (chars & 0x0002) != 0 && (chars & 0x2000) == 0;
        }

        public static bool IsValidAsiPe64(byte[] data)
        {
            return IsValidPe(data, true, true, MaxBinaryBytes);
        }

        static bool IsValidPeFile(string path, bool expect64, bool expectDll, int maxBytes)
        {
            try
            {
                if (!File.Exists(path) || IsReparsePoint(path)) return false;
                var fi = new FileInfo(path);
                if (fi.Length < MinPeBytes || fi.Length > maxBytes) return false;
                return IsValidPe(File.ReadAllBytes(path), expect64, expectDll, maxBytes);
            }
            catch { return false; }
        }

        static bool IsReparsePoint(string path)
        {
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path)) return false;
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch { return true; }
        }

        public static string Sha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(data);
                var sb = new StringBuilder(hash.Length * 2);
                for (var i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        static string Sha256File(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path) || IsReparsePoint(path)) return "";
                using (var fs = File.OpenRead(path))
                using (var sha = SHA256.Create())
                {
                    var hash = sha.ComputeHash(fs);
                    var sb = new StringBuilder(hash.Length * 2);
                    for (var i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                    return sb.ToString();
                }
            }
            catch { return ""; }
        }

        static void AtomicWriteBytes(string destPath, byte[] bytes)
        {
            if (IsReparsePoint(destPath)) throw new IOException("Refusing to write through a symlink/reparse point.");
            var dir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = destPath + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(tmp, bytes);
                File.Copy(tmp, destPath, true);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        static long NowUnix()
        {
            return (long)(DateTime.UtcNow - UnixEpoch).TotalSeconds;
        }

        static long ParseIsoDateUnix(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return 0;
            DateTime dt;
            if (DateTime.TryParseExact(raw.Trim(), new[] { "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out dt))
                return (long)(dt - UnixEpoch).TotalSeconds;
            return 0;
        }

        // --- Safe Zip Extraction (compatible with .NET 4.5+, no ExternalAttributes) ---

        static string CleanZipRelPath(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            if (raw.IndexOf('\0') >= 0) throw new InvalidDataException("Archive entry contains NUL.");
            var norm = raw.Replace('\\', '/');
            while (norm.StartsWith("./", StringComparison.Ordinal)) norm = norm.Substring(2);
            if (norm.StartsWith("/", StringComparison.Ordinal) || norm.IndexOf(':') >= 0)
                throw new InvalidDataException("Unsafe archive path: " + raw);
            var segs = norm.Split('/');
            var parts = new List<string>();
            for (var i = 0; i < segs.Length; i++)
            {
                var p = segs[i];
                if (p.Length == 0 || p == ".") continue;
                if (p == "..") throw new InvalidDataException("Path traversal in archive: " + raw);
                for (var j = 0; j < p.Length; j++)
                    if (p[j] < 0x20 || p[j] == 0x7F) throw new InvalidDataException("Control character in archive path.");
                parts.Add(p);
            }
            if (parts.Count == 0) return null;
            if (ForbiddenFileRegex.IsMatch(parts[parts.Count - 1]))
                throw new InvalidDataException("Forbidden file in archive: " + raw);
            return string.Join("/", parts.ToArray());
        }

        static List<string> SafeExtractZip(
            byte[] zipBytes,
            string destDir,
            HashSet<string> allowlist,
            bool skipExisting,
            long maxExtractedBytes,
            int maxEntries)
        {
            Directory.CreateDirectory(destDir);
            var fullDest = Path.GetFullPath(destDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            var written = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long totalRead = 0;

            using (var ms = new MemoryStream(zipBytes, false))
            using (var za = new ZipArchive(ms, ZipArchiveMode.Read, false))
            {
                if (za.Entries.Count > maxEntries)
                    throw new InvalidDataException("Archive contains too many entries.");
                // Strip single top-level root folder when allowlist is null (component zips)
                string stripPrefix = "";
                if (allowlist == null)
                {
                    string onlyRoot = null;
                    bool allUnderRoot = true;
                    foreach (var entry in za.Entries)
                    {
                        var rel = CleanZipRelPath(entry.FullName);
                        if (rel == null) continue;
                        var slash = rel.IndexOf('/');
                        var top = slash >= 0 ? rel.Substring(0, slash) : rel;
                        if (onlyRoot == null) onlyRoot = top;
                        else if (!string.Equals(onlyRoot, top, StringComparison.OrdinalIgnoreCase)) { allUnderRoot = false; break; }
                        if (slash < 0 && !entry.FullName.EndsWith("/", StringComparison.Ordinal) && !entry.FullName.EndsWith("\\", StringComparison.Ordinal))
                        {
                            allUnderRoot = false;
                            break;
                        }
                    }
                    if (allUnderRoot && !string.IsNullOrEmpty(onlyRoot) &&
                        !string.Equals(onlyRoot, "OptiScaler", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(onlyRoot, "openrr-amd", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(onlyRoot, "opensr-amd", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(onlyRoot, "dlssnr-amd", StringComparison.OrdinalIgnoreCase))
                    {
                        stripPrefix = onlyRoot + "/";
                    }
                }

                var buf = new byte[65536];
                foreach (var entry in za.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var rel = CleanZipRelPath(entry.FullName);
                    if (string.IsNullOrEmpty(rel)) continue;
                    if (stripPrefix.Length > 0 && rel.StartsWith(stripPrefix, StringComparison.OrdinalIgnoreCase))
                        rel = rel.Substring(stripPrefix.Length);
                    if (string.IsNullOrEmpty(rel)) continue;
                    if (allowlist != null && !allowlist.Contains(rel))
                        throw new InvalidDataException("Archive entry not in allowlist: " + rel);
                    if (!seen.Add(rel))
                        throw new InvalidDataException("Duplicate entry in archive: " + rel);

                    var outPath = Path.GetFullPath(Path.Combine(destDir, rel.Replace('/', Path.DirectorySeparatorChar)));
                    if (!outPath.StartsWith(fullDest, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Escaped destination path: " + rel);
                    if (skipExisting && File.Exists(outPath)) continue;

                    var parent = Path.GetDirectoryName(outPath);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                    using (var src = entry.Open())
                    using (var dst = new FileStream(outPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            totalRead += n;
                            if (totalRead > maxExtractedBytes)
                                throw new InvalidDataException("Archive expanded size exceeded safety limit.");
                            dst.Write(buf, 0, n);
                        }
                    }
                    written.Add(rel);
                }
            }
            return written;
        }

        // --- Persistent State & Active Cache Resolution ---

        UpdatesStateCache LoadState()
        {
            try
            {
                if (File.Exists(_statePath) && !IsReparsePoint(_statePath))
                {
                    var text = File.ReadAllText(_statePath, Encoding.UTF8);
                    var cache = JsonUtil.Read<UpdatesStateCache>(text);
                    if (cache != null) return cache;
                }
            }
            catch { }
            return new UpdatesStateCache();
        }

        void SaveState()
        {
            try
            {
                var json = JsonUtil.Write(_state);
                AtomicWriteBytes(_statePath, Encoding.UTF8.GetBytes(json));
            }
            catch { }
        }

        ActiveComponentPointer ReadActivePointer(string compRoot)
        {
            try
            {
                var ptrPath = Path.Combine(compRoot, "active.json");
                if (!File.Exists(ptrPath) || IsReparsePoint(ptrPath)) return null;
                var ptr = JsonUtil.Read<ActiveComponentPointer>(File.ReadAllText(ptrPath, Encoding.UTF8));
                if (ptr == null || string.IsNullOrEmpty(ptr.Dir) || string.IsNullOrEmpty(ptr.Version) || string.IsNullOrEmpty(ptr.Sha256)) return null;
                if (!Sha12Regex.IsMatch(ptr.Dir) || !Sha256Regex.IsMatch(ptr.Sha256.ToLowerInvariant())) return null;
                var dir = Path.Combine(compRoot, ptr.Dir);
                if (!Directory.Exists(dir) || IsReparsePoint(dir)) return null;
                return ptr;
            }
            catch { return null; }
        }

        public ActiveComponentPointer ResolveActiveOpenRr()
        {
            var ptr = ReadActivePointer(_openRrRoot);
            if (ptr == null) return null;
            var cmp = CompareComponentVersions(ptr.Version, GetBundledVersion("openrr"));
            if (cmp.HasValue && cmp.Value <= 0) return null;
            var root = Path.Combine(_openRrRoot, ptr.Dir);
            var asi = Path.Combine(root, "OptiScaler", "plugins", "openrr-amd.asi");
            if (!File.Exists(asi)) asi = Path.Combine(root, "openrr-amd.asi");
            if (!IsValidPeFile(asi, true, true, 32 * 1024 * 1024)) return null;
            if (!Directory.Exists(Path.Combine(root, "openrr-amd", "shaders"))) return null;
            return ptr;
        }

        public ActiveComponentPointer ResolveActiveOpenSr()
        {
            var ptr = ReadActivePointer(_openSrRoot);
            if (ptr == null) return null;
            var cmp = CompareComponentVersions(ptr.Version, GetBundledVersion("opensr"));
            if (cmp.HasValue && cmp.Value <= 0) return null;
            var root = Path.Combine(_openSrRoot, ptr.Dir);
            var asi = Path.Combine(root, "OptiScaler", "plugins", "opensr-amd.asi");
            if (!File.Exists(asi)) asi = Path.Combine(root, "opensr-amd.asi");
            if (!IsValidPeFile(asi, true, true, 32 * 1024 * 1024)) return null;
            if (!Directory.Exists(Path.Combine(root, "opensr-amd", "shaders"))) return null;
            return ptr;
        }

        public ActiveComponentPointer ResolveActiveCameraFilters()
        {
            var ptr = ReadActivePointer(_cameraFiltersRoot);
            if (ptr == null) return null;
            var cmp = CompareComponentVersions(ptr.Version, GetBundledVersion("cameraFilters"));
            if (cmp.HasValue && cmp.Value <= 0) return null;
            var root = Path.Combine(_cameraFiltersRoot, ptr.Dir);
            var asi = Path.Combine(root, "OptiScaler", "plugins", "CameraFilters.asi");
            if (!File.Exists(asi)) asi = Path.Combine(root, "CameraFilters.asi");
            if (!IsValidPeFile(asi, true, true, 32 * 1024 * 1024)) return null;
            return ptr;
        }

        public ActiveComponentPointer ResolveActiveDlssnr()
        {
            var ptr = ReadActivePointer(_dlssnrRoot);
            if (ptr == null) return null;
            var cmp = CompareComponentVersions(ptr.Version, GetBundledVersion("dlssnr"));
            if (cmp.HasValue && cmp.Value <= 0) return null;
            var root = Path.Combine(_dlssnrRoot, ptr.Dir);
            var asi = Path.Combine(root, "OptiScaler", "plugins", "dlssnr-amd.asi");
            if (!File.Exists(asi)) asi = Path.Combine(root, "dlssnr-amd.asi");
            if (!IsValidPeFile(asi, true, true, 64 * 1024 * 1024)) return null;
            if (!Directory.Exists(Path.Combine(root, "dlssnr-amd", "shaders")) ||
                !Directory.Exists(Path.Combine(root, "dlssnr-amd", "aco")))
                return null;
            return ptr;
        }

        public ActiveComponentPointer ResolveActiveRtxRemixMc()
        {
            var ptr = ReadActivePointer(_rtxMcRoot);
            if (ptr == null) return null;
            var cmp = CompareComponentVersions(ptr.Version, GetBundledVersion("rtxRemixMc"));
            if (cmp.HasValue && cmp.Value <= 0) return null;
            var root = Path.Combine(_rtxMcRoot, ptr.Dir);
            var dll = Path.Combine(root, "remixbridge.dll");
            if (!File.Exists(dll)) dll = Path.Combine(root, "rtx-remix-mc", "remixbridge.dll");
            if (!IsValidPeFile(dll, true, true, 32 * 1024 * 1024)) return null;
            return ptr;
        }

        public string ResolveActiveBinaryPath(string component)
        {
            try
            {
                if (string.Equals(component, "dlssnr", StringComparison.OrdinalIgnoreCase))
                {
                    var ptr = ResolveActiveDlssnr();
                    if (ptr == null) return null;
                    var root = Path.Combine(_dlssnrRoot, ptr.Dir);
                    var asi = Path.Combine(root, "OptiScaler", "plugins", "dlssnr-amd.asi");
                    return File.Exists(asi) ? asi : Path.Combine(root, "dlssnr-amd.asi");
                }
                if (string.Equals(component, "openrr", StringComparison.OrdinalIgnoreCase))
                {
                    var ptr = ResolveActiveOpenRr();
                    if (ptr == null) return null;
                    var root = Path.Combine(_openRrRoot, ptr.Dir);
                    var asi = Path.Combine(root, "OptiScaler", "plugins", "openrr-amd.asi");
                    return File.Exists(asi) ? asi : Path.Combine(root, "openrr-amd.asi");
                }
                if (string.Equals(component, "opensr", StringComparison.OrdinalIgnoreCase))
                {
                    var ptr = ResolveActiveOpenSr();
                    if (ptr == null) return null;
                    var root = Path.Combine(_openSrRoot, ptr.Dir);
                    var asi = Path.Combine(root, "OptiScaler", "plugins", "opensr-amd.asi");
                    return File.Exists(asi) ? asi : Path.Combine(root, "opensr-amd.asi");
                }
                if (string.Equals(component, "cameraFilters", StringComparison.OrdinalIgnoreCase))
                {
                    var ptr = ResolveActiveCameraFilters();
                    if (ptr == null) return null;
                    var root = Path.Combine(_cameraFiltersRoot, ptr.Dir);
                    var asi = Path.Combine(root, "OptiScaler", "plugins", "CameraFilters.asi");
                    return File.Exists(asi) ? asi : Path.Combine(root, "CameraFilters.asi");
                }
                if (string.Equals(component, "rtxRemixMc", StringComparison.OrdinalIgnoreCase))
                {
                    var ptr = ResolveActiveRtxRemixMc();
                    if (ptr == null) return null;
                    var root = Path.Combine(_rtxMcRoot, ptr.Dir);
                    var dll = Path.Combine(root, "remixbridge.dll");
                    return File.Exists(dll) ? dll : Path.Combine(root, "rtx-remix-mc", "remixbridge.dll");
                }
            }
            catch { }
            return null;
        }

        public string ResolveBundledOptiPatcherPath(string packageRoot)
        {
            if (string.IsNullOrEmpty(packageRoot)) return null;
            var candidates = new[]
            {
                Path.Combine(packageRoot, "OptiScaler", "plugins", "OptiPatcher.asi"),
                Path.Combine(packageRoot, "plugins", "OptiPatcher.asi"),
                Path.Combine(packageRoot, "release", "OptiScaler", "plugins", "OptiPatcher.asi")
            };
            for (var i = 0; i < candidates.Length; i++)
                if (File.Exists(candidates[i]) && !IsReparsePoint(candidates[i])) return candidates[i];
            return null;
        }

        public string ResolveActiveOptiPatcherPath(string packageRoot)
        {
            if (!File.Exists(_optiPatcherPath) || IsReparsePoint(_optiPatcherPath)) return null;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(_optiPatcherPath); }
            catch { return null; }
            if (!IsValidAsiPe64(bytes)) return null;
            var bundled = ResolveBundledOptiPatcherPath(packageRoot);
            if (!string.IsNullOrEmpty(bundled))
            {
                try
                {
                    var bundledUnix = (long)(File.GetLastWriteTimeUtc(bundled) - UnixEpoch).TotalSeconds;
                    var cachedUnix = (long)(File.GetLastWriteTimeUtc(_optiPatcherPath) - UnixEpoch).TotalSeconds;
                    if (File.Exists(_optiPatcherMetaPath) && !IsReparsePoint(_optiPatcherMetaPath))
                    {
                        var meta = JsonUtil.Read<CachedBinaryMeta>(File.ReadAllText(_optiPatcherMetaPath, Encoding.UTF8));
                        if (meta != null)
                            cachedUnix = Math.Max(cachedUnix, Math.Max(meta.DownloadedAt, ParseIsoDateUnix(meta.Updated)));
                    }
                    if (cachedUnix + 60 < bundledUnix) return null;
                }
                catch { }
            }
            return _optiPatcherPath;
        }

        public string ResolveActivePresetsOverlayPath()
        {
            if (!File.Exists(_presetsOverlayPath) || IsReparsePoint(_presetsOverlayPath)) return null;
            try
            {
                var fi = new FileInfo(_presetsOverlayPath);
                if (fi.Length <= 0 || fi.Length > MaxJsonBytes) return null;
                var raw = File.ReadAllBytes(_presetsOverlayPath);
                if (BuiltInAsiPresets.ValidateOverlayBytes(raw) != null)
                    return _presetsOverlayPath;
            }
            catch { }
            return null;
        }

        bool MeetsMinVersion(string minVersion)
        {
            if (string.IsNullOrWhiteSpace(minVersion)) return true;
            var cmp = CompareVersions(_currentVersion, minVersion);
            return !cmp.HasValue || cmp.Value >= 0;
        }

        // --- Pure C# 5 HTTPS Transport (System / Direct / HTTP / HTTPS / SOCKS4a / SOCKS5) ---

        struct HttpFetchResult
        {
            public int StatusCode;
            public byte[] Body;
            public string ETag;
            public string Location;
        }

        static string FormatHostHeader(string host, int port)
        {
            var h = host.IndexOf(':') >= 0 && !host.StartsWith("[", StringComparison.Ordinal) ? "[" + host + "]" : host;
            return port == 443 ? h : h + ":" + port.ToString(CultureInfo.InvariantCulture);
        }

        public static byte[] BuildSocks4aRequest(string targetHost, int targetPort)
        {
            var hb = Encoding.ASCII.GetBytes(targetHost);
            if (hb.Length > 255) throw new ArgumentException("Target hostname too long for SOCKS4a.");
            var req = new byte[9 + hb.Length + 1];
            req[0] = 0x04;
            req[1] = 0x01;
            req[2] = (byte)((targetPort >> 8) & 0xFF);
            req[3] = (byte)(targetPort & 0xFF);
            req[4] = 0x00; req[5] = 0x00; req[6] = 0x00; req[7] = 0x01;
            req[8] = 0x00;
            Buffer.BlockCopy(hb, 0, req, 9, hb.Length);
            req[9 + hb.Length] = 0x00;
            return req;
        }

        public static byte[] BuildSocks5ConnectRequest(string targetHost, int targetPort)
        {
            var hb = Encoding.ASCII.GetBytes(targetHost);
            if (hb.Length > 255) throw new ArgumentException("Target hostname too long for SOCKS5.");
            var req = new byte[5 + hb.Length + 2];
            req[0] = 0x05;
            req[1] = 0x01;
            req[2] = 0x00;
            req[3] = 0x03;
            req[4] = (byte)hb.Length;
            Buffer.BlockCopy(hb, 0, req, 5, hb.Length);
            req[5 + hb.Length] = (byte)((targetPort >> 8) & 0xFF);
            req[6 + hb.Length] = (byte)(targetPort & 0xFF);
            return req;
        }

        static void ReadExact(Stream s, byte[] buf, int offset, int count)
        {
            var total = 0;
            while (total < count)
            {
                var n = s.Read(buf, offset + total, count - total);
                if (n <= 0) throw new IOException("Unexpected EOF from proxy.");
                total += n;
            }
        }

        static void AuthenticateTls12(SslStream ssl, string host)
        {
            ssl.AuthenticateAsClient(host, null, (SslProtocols)3072, false);
        }

        static void SendHttpConnect(Stream s, string targetHost, int targetPort)
        {
            var auth = (targetHost.IndexOf(':') >= 0 ? "[" + targetHost + "]" : targetHost) + ":" + targetPort.ToString(CultureInfo.InvariantCulture);
            var req = Encoding.ASCII.GetBytes("CONNECT " + auth + " HTTP/1.1\r\nHost: " + auth + "\r\nProxy-Connection: keep-alive\r\n\r\n");
            s.Write(req, 0, req.Length);
            s.Flush();
            byte[] leftover;
            int status;
            Dictionary<string, string> headers;
            ReadHttpHeaders(s, out status, out headers, out leftover);
            if (status == 407) throw new IOException("Proxy requires authentication (HTTP 407).");
            if (status != 200) throw new IOException("Proxy CONNECT failed (HTTP " + status.ToString(CultureInfo.InvariantCulture) + ").");
        }

        static void ReadHttpHeaders(Stream s, out int statusCode, out Dictionary<string, string> headers, out byte[] leftover)
        {
            var ms = new MemoryStream();
            var chunk = new byte[4096];
            int sep = -1;
            while (sep < 0)
            {
                var n = s.Read(chunk, 0, chunk.Length);
                if (n <= 0) throw new IOException("Connection closed before HTTP headers completed.");
                ms.Write(chunk, 0, n);
                if (ms.Length > MaxHeaderBytes) throw new InvalidDataException("HTTP headers too large.");
                var arr = ms.GetBuffer();
                var len = (int)ms.Length;
                for (var i = Math.Max(0, len - n - 3); i <= len - 4; i++)
                {
                    if (arr[i] == 13 && arr[i + 1] == 10 && arr[i + 2] == 13 && arr[i + 3] == 10)
                    {
                        sep = i;
                        break;
                    }
                }
            }
            var full = ms.ToArray();
            var headText = Encoding.ASCII.GetString(full, 0, sep);
            var remLen = full.Length - (sep + 4);
            leftover = new byte[remLen];
            if (remLen > 0) Buffer.BlockCopy(full, sep + 4, leftover, 0, remLen);

            var lines = headText.Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0) throw new InvalidDataException("Empty HTTP response.");
            var parts = lines[0].Split(' ');
            if (parts.Length < 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out statusCode))
                throw new InvalidDataException("Invalid HTTP status line: " + lines[0]);

            headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 1; i < lines.Length; i++)
            {
                var colon = lines[i].IndexOf(':');
                if (colon <= 0) continue;
                headers[lines[i].Substring(0, colon).Trim()] = lines[i].Substring(colon + 1).Trim();
            }
        }

        static byte[] ReadHttpBody(Stream s, Dictionary<string, string> headers, byte[] leftover, int maxBytes)
        {
            string te;
            if (headers.TryGetValue("Transfer-Encoding", out te) && te.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var buf = new List<byte>(leftover);
                var output = new MemoryStream();
                var tmp = new byte[16384];
                while (true)
                {
                    var crlf = FindCrlf(buf);
                    while (crlf < 0)
                    {
                        if (buf.Count > 4096) throw new InvalidDataException("Chunk size line too long.");
                        var n = s.Read(tmp, 0, tmp.Length);
                        if (n <= 0) throw new IOException("Truncated chunked HTTP response.");
                        for (var i = 0; i < n; i++) buf.Add(tmp[i]);
                        crlf = FindCrlf(buf);
                    }
                    if (crlf > 4096) throw new InvalidDataException("Chunk size line too long.");
                    var sizeLine = Encoding.ASCII.GetString(buf.GetRange(0, crlf).ToArray());
                    buf.RemoveRange(0, crlf + 2);
                    var semi = sizeLine.IndexOf(';');
                    if (semi >= 0) sizeLine = sizeLine.Substring(0, semi);
                    int chunkLen;
                    if (!int.TryParse(sizeLine.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out chunkLen) || chunkLen < 0)
                        throw new InvalidDataException("Invalid chunk size.");
                    if (output.Length + chunkLen > maxBytes)
                        throw new InvalidDataException("Response stream exceeded maximum allowed size.");
                    if (chunkLen == 0) break;
                    while (buf.Count < chunkLen + 2)
                    {
                        var n = s.Read(tmp, 0, tmp.Length);
                        if (n <= 0) throw new IOException("Truncated chunk payload.");
                        for (var i = 0; i < n; i++) buf.Add(tmp[i]);
                    }
                    output.Write(buf.GetRange(0, chunkLen).ToArray(), 0, chunkLen);
                    if (buf[chunkLen] != 13 || buf[chunkLen + 1] != 10)
                        throw new InvalidDataException("Missing CRLF after HTTP chunk.");
                    buf.RemoveRange(0, chunkLen + 2);
                }
                return output.ToArray();
            }

            string clStr;
            if (headers.TryGetValue("Content-Length", out clStr))
            {
                long cl;
                if (long.TryParse(clStr.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out cl))
                {
                    if (cl > maxBytes) throw new InvalidDataException("Response exceeds maximum allowed size.");
                    var outArr = new byte[cl];
                    var have = Math.Min((int)cl, leftover.Length);
                    if (have > 0) Buffer.BlockCopy(leftover, 0, outArr, 0, have);
                    if (have < outArr.Length) ReadExact(s, outArr, have, outArr.Length - have);
                    return outArr;
                }
            }

            using (var ms = new MemoryStream())
            {
                if (leftover.Length > maxBytes) throw new InvalidDataException("Response exceeds maximum allowed size.");
                if (leftover.Length > 0) ms.Write(leftover, 0, leftover.Length);
                var tmp = new byte[16384];
                int n;
                while ((n = s.Read(tmp, 0, tmp.Length)) > 0)
                {
                    if (ms.Length + n > maxBytes) throw new InvalidDataException("Response stream exceeded maximum allowed size.");
                    ms.Write(tmp, 0, n);
                }
                return ms.ToArray();
            }
        }

        static int FindCrlf(List<byte> buf)
        {
            for (var i = 0; i <= buf.Count - 2; i++)
                if (buf[i] == 13 && buf[i + 1] == 10) return i;
            return -1;
        }

        HttpFetchResult ExecuteTunnelHttpOnce(Uri targetUri, string method, int maxBytes, int timeoutMs, string ifNoneMatch, UpdateProxyConfig proxy)
        {
            var targetHost = targetUri.Host;
            var targetPort = targetUri.Port > 0 ? targetUri.Port : 443;
            var pathQ = targetUri.PathAndQuery;
            if (targetHost.IndexOf('\r') >= 0 || targetHost.IndexOf('\n') >= 0 || pathQ.IndexOf('\r') >= 0 || pathQ.IndexOf('\n') >= 0)
                throw new InvalidDataException("Invalid characters in request URL.");

            using (var tcp = new TcpClient())
            {
                tcp.ReceiveTimeout = timeoutMs;
                tcp.SendTimeout = timeoutMs;
                var ar = tcp.BeginConnect(proxy.Host, proxy.Port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs))
                {
                    try { tcp.Close(); } catch { }
                    throw new TimeoutException("Proxy connection timed out.");
                }
                tcp.EndConnect(ar);

                Stream baseStream = tcp.GetStream();
                SslStream outerSsl = null;
                SslStream innerSsl = null;
                try
                {
                    if (proxy.Mode == "https")
                    {
                        outerSsl = new SslStream(baseStream, false);
                        AuthenticateTls12(outerSsl, proxy.Host);
                        SendHttpConnect(outerSsl, targetHost, targetPort);
                        innerSsl = new SslStream(outerSsl, false);
                        AuthenticateTls12(innerSsl, targetHost);
                    }
                    else if (proxy.Mode == "socks4")
                    {
                        var req = BuildSocks4aRequest(targetHost, targetPort);
                        baseStream.Write(req, 0, req.Length);
                        baseStream.Flush();
                        var rep = new byte[8];
                        ReadExact(baseStream, rep, 0, 8);
                        if (rep[1] != 0x5A) throw new IOException("SOCKS4a proxy rejected connection.");
                        innerSsl = new SslStream(baseStream, false);
                        AuthenticateTls12(innerSsl, targetHost);
                    }
                    else if (proxy.Mode == "socks5")
                    {
                        var greet = new byte[] { 0x05, 0x01, 0x00 };
                        baseStream.Write(greet, 0, greet.Length);
                        baseStream.Flush();
                        var gRep = new byte[2];
                        ReadExact(baseStream, gRep, 0, 2);
                        if (gRep[0] != 0x05 || gRep[1] == 0xFF) throw new IOException("SOCKS5 proxy requires authentication or rejected handshake.");
                        if (gRep[1] != 0x00) throw new IOException("Unsupported SOCKS5 auth method.");
                        var creq = BuildSocks5ConnectRequest(targetHost, targetPort);
                        baseStream.Write(creq, 0, creq.Length);
                        baseStream.Flush();
                        var head = new byte[4];
                        ReadExact(baseStream, head, 0, 4);
                        if (head[0] != 0x05 || head[1] != 0x00) throw new IOException("SOCKS5 CONNECT failed.");
                        if (head[3] == 0x01) ReadExact(baseStream, new byte[6], 0, 6);
                        else if (head[3] == 0x03)
                        {
                            var lb = new byte[1];
                            ReadExact(baseStream, lb, 0, 1);
                            ReadExact(baseStream, new byte[lb[0] + 2], 0, lb[0] + 2);
                        }
                        else if (head[3] == 0x04) ReadExact(baseStream, new byte[18], 0, 18);
                        else throw new IOException("Unknown SOCKS5 address type.");
                        innerSsl = new SslStream(baseStream, false);
                        AuthenticateTls12(innerSsl, targetHost);
                    }
                    else
                    {
                        throw new InvalidOperationException("Unsupported tunnel proxy mode: " + proxy.Mode);
                    }

                    var sb = new StringBuilder();
                    sb.Append(method).Append(' ').Append(pathQ).Append(" HTTP/1.1\r\n");
                    sb.Append("Host: ").Append(FormatHostHeader(targetHost, targetPort)).Append("\r\n");
                    sb.Append("User-Agent: OptiScalerNR-Launcher-Windows\r\n");
                    sb.Append("Accept-Encoding: identity\r\n");
                    sb.Append("Connection: close\r\n");
                    if (!string.IsNullOrEmpty(ifNoneMatch))
                        sb.Append("If-None-Match: ").Append(ifNoneMatch.Replace("\r", "").Replace("\n", "")).Append("\r\n");
                    sb.Append("\r\n");
                    var reqBytes = Encoding.ASCII.GetBytes(sb.ToString());
                    innerSsl.Write(reqBytes, 0, reqBytes.Length);
                    innerSsl.Flush();

                    int status;
                    Dictionary<string, string> headers;
                    byte[] leftover;
                    ReadHttpHeaders(innerSsl, out status, out headers, out leftover);
                    string loc;
                    headers.TryGetValue("Location", out loc);
                    string etag;
                    headers.TryGetValue("ETag", out etag);
                    byte[] body = null;
                    if (!string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase) && status == 200)
                        body = ReadHttpBody(innerSsl, headers, leftover, maxBytes);
                    return new HttpFetchResult { StatusCode = status, Body = body, ETag = etag ?? "", Location = loc ?? "" };
                }
                finally
                {
                    if (innerSsl != null) try { innerSsl.Dispose(); } catch { }
                    if (outerSsl != null) try { outerSsl.Dispose(); } catch { }
                }
            }
        }

        HttpFetchResult FetchHttps(string url, string method, int maxBytes, int timeoutMs, string cleanMirror, string ifNoneMatch, UpdateProxyConfig proxy)
        {
            if (_disposed) throw new ObjectDisposedException("LauncherUpdateManager");
            var cleanProxy = proxy != null ? SanitizeProxy(proxy.Mode, proxy.Host, proxy.Port) : new UpdateProxyConfig { Mode = "system", Host = "", Port = 0 };
            string mirrorHost = "";
            if (!string.IsNullOrEmpty(cleanMirror))
            {
                Uri mu;
                if (Uri.TryCreate(cleanMirror, UriKind.Absolute, out mu)) mirrorHost = mu.Host;
            }
            var curUrl = RewriteWithMirror(url, cleanMirror);
            var etag = ifNoneMatch;

            for (var hop = 0; hop <= MaxRedirects; hop++)
            {
                Uri uri;
                if (!Uri.TryCreate(curUrl, UriKind.Absolute, out uri))
                    throw new InvalidOperationException("Invalid URL.");
                if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Refusing non-HTTPS URL.");
                var allowed = GitHubOriginHosts.Contains(uri.Host) || (!string.IsNullOrEmpty(mirrorHost) && string.Equals(uri.Host, mirrorHost, StringComparison.OrdinalIgnoreCase));
                if (!allowed)
                    throw new InvalidOperationException("Host not allowlisted: " + uri.Host);

                var isGitHubOrigin = GitHubOriginHosts.Contains(uri.Host);
                var useTunnel = cleanProxy.Mode == "https" || cleanProxy.Mode == "socks4" || cleanProxy.Mode == "socks5";
                var hasSystemProxy = false;
                if (cleanProxy.Mode == "system")
                {
                    try
                    {
                        var sp = WebRequest.DefaultWebProxy;
                        hasSystemProxy = sp != null && !sp.IsBypassed(uri);
                    }
                    catch { hasSystemProxy = false; }
                }
                var resolveDns = !isGitHubOrigin && !useTunnel && cleanProxy.Mode != "http" && !hasSystemProxy;
                if (IsBlockedHost(uri.Host, resolveDns))
                    throw new InvalidOperationException("Refusing private/internal host: " + uri.Host);

                HttpFetchResult step;
                if (useTunnel)
                {
                    step = ExecuteTunnelHttpOnce(uri, method, maxBytes, timeoutMs, etag, cleanProxy);
                }
                else
                {
                    var req = (HttpWebRequest)WebRequest.Create(uri);
                    req.Method = method;
                    req.UserAgent = "OptiScalerNR-Launcher-Windows";
                    req.AllowAutoRedirect = false;
                    req.Timeout = timeoutMs;
                    req.ReadWriteTimeout = timeoutMs;
                    req.AutomaticDecompression = DecompressionMethods.None;
                    if (cleanProxy.Mode == "direct") req.Proxy = null;
                    else if (cleanProxy.Mode == "http")
                    {
                        var hp = cleanProxy.Host.IndexOf(':') >= 0 ? ("[" + cleanProxy.Host + "]") : cleanProxy.Host;
                        req.Proxy = new WebProxy("http://" + hp + ":" + cleanProxy.Port.ToString(CultureInfo.InvariantCulture));
                    }
                    if (!string.IsNullOrEmpty(etag)) req.Headers["If-None-Match"] = etag;

                    lock (_gate) _activeRequest = req;
                    HttpWebResponse resp = null;
                    try
                    {
                        try { resp = (HttpWebResponse)req.GetResponse(); }
                        catch (WebException wex)
                        {
                            resp = wex.Response as HttpWebResponse;
                            if (resp == null) throw;
                        }
                        var code = (int)resp.StatusCode;
                        var loc = resp.Headers["Location"] ?? "";
                        var retEtag = resp.Headers["ETag"] ?? "";
                        byte[] body = null;
                        if (!string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase) && code == 200)
                        {
                            if (resp.ContentLength > maxBytes) throw new InvalidDataException("Response exceeds maximum allowed size.");
                            using (var stream = resp.GetResponseStream())
                            using (var ms = new MemoryStream())
                            {
                                var buf = new byte[65536];
                                int read;
                                long total = 0;
                                while (stream != null && (read = stream.Read(buf, 0, buf.Length)) > 0)
                                {
                                    total += read;
                                    if (total > maxBytes) throw new InvalidDataException("Response stream exceeded maximum allowed size.");
                                    ms.Write(buf, 0, read);
                                }
                                body = ms.ToArray();
                            }
                        }
                        step = new HttpFetchResult { StatusCode = code, Body = body, ETag = retEtag, Location = loc };
                    }
                    finally
                    {
                        if (resp != null) try { resp.Close(); } catch { }
                        lock (_gate) { if (ReferenceEquals(_activeRequest, req)) _activeRequest = null; }
                    }
                }

                if (step.StatusCode == 301 || step.StatusCode == 302 || step.StatusCode == 303 || step.StatusCode == 307 || step.StatusCode == 308)
                {
                    if (string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase)) return step;
                    if (string.IsNullOrEmpty(step.Location)) throw new InvalidOperationException("Redirect missing Location header.");
                    curUrl = new Uri(uri, step.Location).AbsoluteUri;
                    etag = "";
                    continue;
                }
                if (step.StatusCode == 304) return step;
                if (step.StatusCode != 200) throw new InvalidOperationException("HTTP " + step.StatusCode.ToString(CultureInfo.InvariantCulture));
                return step;
            }
            throw new InvalidOperationException("Too many redirects.");
        }

        string FetchReleasesLatestTag(string cleanMirror, int timeoutMs, UpdateProxyConfig proxy)
        {
            var res = FetchHttps(ReleasesLatestUrl, "HEAD", 0, timeoutMs, cleanMirror, "", proxy);
            if (string.IsNullOrEmpty(res.Location)) return null;
            var marker = "/" + RepoOwner + "/" + RepoName + "/releases/tag/";
            var idx = res.Location.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            var tail = res.Location.Substring(idx + marker.Length);
            var q = tail.IndexOfAny(new[] { '?', '#', '/' });
            if (q >= 0) tail = tail.Substring(0, q);
            return SafeTagRegex.IsMatch(tail) ? tail : null;
        }

        UpdateManifestDocument ValidateManifest(UpdateManifestDocument doc)
        {
            if (doc == null || doc.Schema != 1) throw new InvalidDataException("Unsupported manifest schema.");
            var clean = new UpdateManifestDocument
            {
                Schema = 1,
                Generated = doc.Generated ?? "",
                Launcher = new UpdateManifestLauncher()
            };
            if (doc.Launcher != null)
            {
                clean.Launcher.Stable = ValidateRelease(doc.Launcher.Stable);
                clean.Launcher.Prerelease = ValidateRelease(doc.Launcher.Prerelease);
            }
            if (doc.Dlssnr != null && !string.IsNullOrWhiteSpace(doc.Dlssnr.Version) &&
                IsAllowedManifestTargetUrl("dlssnr", doc.Dlssnr.Win64Url) &&
                !string.IsNullOrEmpty(doc.Dlssnr.Win64Sha256) &&
                Sha256Regex.IsMatch(doc.Dlssnr.Win64Sha256.ToLowerInvariant()))
            {
                var d = new UpdateManifestDlssnrItem
                {
                    Version = doc.Dlssnr.Version.Trim(),
                    LayoutSchema = doc.Dlssnr.LayoutSchema > 0 ? doc.Dlssnr.LayoutSchema : 1,
                    Updated = doc.Dlssnr.Updated ?? "",
                    Win64Url = doc.Dlssnr.Win64Url,
                    Win64Sha256 = doc.Dlssnr.Win64Sha256.ToLowerInvariant(),
                    MinLauncherVersion = doc.Dlssnr.MinLauncherVersion ?? ""
                };
                if (IsAllowedManifestTargetUrl("dlssnr", doc.Dlssnr.Win32Url) &&
                    !string.IsNullOrEmpty(doc.Dlssnr.Win32Sha256) &&
                    Sha256Regex.IsMatch(doc.Dlssnr.Win32Sha256.ToLowerInvariant()))
                {
                    d.Win32Url = doc.Dlssnr.Win32Url;
                    d.Win32Sha256 = doc.Dlssnr.Win32Sha256.ToLowerInvariant();
                }
                clean.Dlssnr = d;
            }
            if (doc.OpenRr != null && !string.IsNullOrWhiteSpace(doc.OpenRr.Version) &&
                IsAllowedManifestTargetUrl("openrr", doc.OpenRr.Url) &&
                !string.IsNullOrEmpty(doc.OpenRr.Sha256) &&
                Sha256Regex.IsMatch(doc.OpenRr.Sha256.ToLowerInvariant()))
            {
                clean.OpenRr = new UpdateManifestBinaryItem
                {
                    Version = doc.OpenRr.Version.Trim(),
                    LayoutSchema = doc.OpenRr.LayoutSchema > 0 ? doc.OpenRr.LayoutSchema : 1,
                    Updated = doc.OpenRr.Updated ?? "",
                    Url = doc.OpenRr.Url,
                    Sha256 = doc.OpenRr.Sha256.ToLowerInvariant(),
                    MinLauncherVersion = doc.OpenRr.MinLauncherVersion ?? ""
                };
            }
            if (doc.OpenSr != null && !string.IsNullOrWhiteSpace(doc.OpenSr.Version) &&
                IsAllowedManifestTargetUrl("opensr", doc.OpenSr.Url) &&
                !string.IsNullOrEmpty(doc.OpenSr.Sha256) &&
                Sha256Regex.IsMatch(doc.OpenSr.Sha256.ToLowerInvariant()))
            {
                clean.OpenSr = new UpdateManifestBinaryItem
                {
                    Version = doc.OpenSr.Version.Trim(),
                    LayoutSchema = doc.OpenSr.LayoutSchema > 0 ? doc.OpenSr.LayoutSchema : 1,
                    Updated = doc.OpenSr.Updated ?? "",
                    Url = doc.OpenSr.Url,
                    Sha256 = doc.OpenSr.Sha256.ToLowerInvariant(),
                    MinLauncherVersion = doc.OpenSr.MinLauncherVersion ?? ""
                };
            }
            if (doc.CameraFilters != null && !string.IsNullOrWhiteSpace(doc.CameraFilters.Version) &&
                IsAllowedManifestTargetUrl("cameraFilters", doc.CameraFilters.Url) &&
                !string.IsNullOrEmpty(doc.CameraFilters.Sha256) &&
                Sha256Regex.IsMatch(doc.CameraFilters.Sha256.ToLowerInvariant()))
            {
                clean.CameraFilters = new UpdateManifestBinaryItem
                {
                    Version = doc.CameraFilters.Version.Trim(),
                    LayoutSchema = doc.CameraFilters.LayoutSchema > 0 ? doc.CameraFilters.LayoutSchema : 1,
                    Updated = doc.CameraFilters.Updated ?? "",
                    Url = doc.CameraFilters.Url,
                    Sha256 = doc.CameraFilters.Sha256.ToLowerInvariant(),
                    MinLauncherVersion = doc.CameraFilters.MinLauncherVersion ?? ""
                };
            }
            if (doc.RtxRemixMc != null && !string.IsNullOrWhiteSpace(doc.RtxRemixMc.Version) &&
                IsAllowedManifestTargetUrl("rtxRemixMc", doc.RtxRemixMc.Url) &&
                !string.IsNullOrEmpty(doc.RtxRemixMc.Sha256) &&
                Sha256Regex.IsMatch(doc.RtxRemixMc.Sha256.ToLowerInvariant()))
            {
                clean.RtxRemixMc = new UpdateManifestBinaryItem
                {
                    Version = doc.RtxRemixMc.Version.Trim(),
                    LayoutSchema = doc.RtxRemixMc.LayoutSchema > 0 ? doc.RtxRemixMc.LayoutSchema : 1,
                    Updated = doc.RtxRemixMc.Updated ?? "",
                    Url = doc.RtxRemixMc.Url,
                    Sha256 = doc.RtxRemixMc.Sha256.ToLowerInvariant(),
                    MinLauncherVersion = doc.RtxRemixMc.MinLauncherVersion ?? ""
                };
            }
            if (doc.OptiPatcher != null && IsAllowedManifestTargetUrl("optipatcher", doc.OptiPatcher.Url) &&
                !string.IsNullOrEmpty(doc.OptiPatcher.Sha256) && Sha256Regex.IsMatch(doc.OptiPatcher.Sha256.ToLowerInvariant()))
            {
                clean.OptiPatcher = new UpdateManifestBinaryItem
                {
                    Version = doc.OptiPatcher.Version ?? "",
                    Updated = doc.OptiPatcher.Updated ?? "",
                    Url = doc.OptiPatcher.Url,
                    Sha256 = doc.OptiPatcher.Sha256.ToLowerInvariant(),
                    MinLauncherVersion = doc.OptiPatcher.MinLauncherVersion ?? ""
                };
            }
            if (doc.LauncherOverrides != null && IsAllowedManifestTargetUrl("launcherOverrides", doc.LauncherOverrides.Url) &&
                !string.IsNullOrEmpty(doc.LauncherOverrides.Sha256) && Sha256Regex.IsMatch(doc.LauncherOverrides.Sha256.ToLowerInvariant()))
            {
                clean.LauncherOverrides = new UpdateManifestDataItem
                {
                    Revision = doc.LauncherOverrides.Revision,
                    Updated = doc.LauncherOverrides.Updated ?? "",
                    Url = doc.LauncherOverrides.Url,
                    Sha256 = doc.LauncherOverrides.Sha256.ToLowerInvariant(),
                    MinLauncherVersion = doc.LauncherOverrides.MinLauncherVersion ?? ""
                };
            }
            if (doc.PresetsOverlay != null && IsAllowedManifestTargetUrl("presetsOverlay", doc.PresetsOverlay.Url) &&
                !string.IsNullOrEmpty(doc.PresetsOverlay.Sha256) && Sha256Regex.IsMatch(doc.PresetsOverlay.Sha256.ToLowerInvariant()))
            {
                clean.PresetsOverlay = new UpdateManifestDataItem
                {
                    Revision = doc.PresetsOverlay.Revision,
                    ExtraCount = doc.PresetsOverlay.ExtraCount,
                    Updated = doc.PresetsOverlay.Updated ?? "",
                    Url = doc.PresetsOverlay.Url,
                    Sha256 = doc.PresetsOverlay.Sha256.ToLowerInvariant(),
                    MinLauncherVersion = doc.PresetsOverlay.MinLauncherVersion ?? ""
                };
            }
            return clean;
        }

        static UpdateManifestRelease ValidateRelease(UpdateManifestRelease r)
        {
            if (r == null) return null;
            ParsedVersion pv;
            if (!TryParseVersion(r.Version, out pv)) return null;
            var ver = r.Version.Trim().TrimStart('v', 'V');
            var tag = string.IsNullOrWhiteSpace(r.Tag) ? ("v" + ver) : r.Tag.Trim();
            var outRel = new UpdateManifestRelease
            {
                Version = ver,
                Tag = tag,
                Url = CanonicalReleaseUrl(tag),
                SummaryZh = TrimCap(r.SummaryZh, 240),
                SummaryEn = TrimCap(r.SummaryEn, 240)
            };
            if (IsAllowedManifestTargetUrl("launcherArchive", r.WinUpdateUrl) &&
                !string.IsNullOrEmpty(r.WinUpdateSha256) &&
                Sha256Regex.IsMatch(r.WinUpdateSha256.ToLowerInvariant()))
            {
                outRel.WinUpdateUrl = r.WinUpdateUrl;
                outRel.WinUpdateSha256 = r.WinUpdateSha256.ToLowerInvariant();
            }
            return outRel;
        }

        static string TrimCap(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Trim();
            return s.Length <= max ? s : s.Substring(0, max);
        }

        UpdateManifestRelease ResolveBestLauncherRelease(UpdateManifestDocument manifest, string fallbackTag, bool includePrerelease)
        {
            UpdateManifestRelease stable = manifest != null && manifest.Launcher != null ? manifest.Launcher.Stable : null;
            if (!string.IsNullOrEmpty(fallbackTag))
            {
                var fbVer = fallbackTag.Trim().TrimStart('v', 'V');
                var cmpFb = stable == null ? 1 : (CompareVersions(fbVer, stable.Version) ?? 0);
                if (cmpFb > 0)
                {
                    stable = new UpdateManifestRelease
                    {
                        Version = fbVer,
                        Tag = fallbackTag.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? fallbackTag : "v" + fbVer,
                        Url = CanonicalReleaseUrl(fallbackTag),
                        SummaryZh = "",
                        SummaryEn = ""
                    };
                }
            }
            UpdateManifestRelease pre = manifest != null && manifest.Launcher != null ? manifest.Launcher.Prerelease : null;
            var best = stable;
            if (includePrerelease && pre != null)
            {
                var cmpPre = best == null ? 1 : (CompareVersions(pre.Version, best.Version) ?? 0);
                if (cmpPre > 0) best = pre;
            }
            return best;
        }

        // --- Snapshot ---

        public UpdateStatusSnapshot GetSnapshot(bool includePrerelease, string packageRoot, ProxyRecommendations recommendations)
        {
            if (!string.IsNullOrWhiteSpace(packageRoot)) SetPackageRoot(packageRoot);
            lock (_gate)
            {
                var manifest = _state != null ? _state.Manifest : null;
                var snap = new UpdateStatusSnapshot
                {
                    CurrentVersion = _currentVersion,
                    CheckedAt = _state != null ? _state.CheckedAt : 0,
                    State = _state != null && !string.IsNullOrEmpty(_state.LastStatus) ? _state.LastStatus : "idle",
                    Error = _state != null ? (_state.LastError ?? "") : ""
                };

                var best = ResolveBestLauncherRelease(manifest, _state != null ? _state.FallbackStableTag : null, includePrerelease);
                if (best != null)
                {
                    var cmp = CompareVersions(best.Version, _currentVersion);
                    snap.LauncherUpdateAvailable = cmp.HasValue && cmp.Value > 0;
                    snap.LauncherIsPrerelease = IsPrerelease(best.Version);
                    snap.LauncherLatestVersion = best.Version;
                    snap.LauncherLatestTag = best.Tag;
                    snap.LauncherDownloadUrl = CanonicalReleaseUrl(best.Tag);
                    snap.LauncherSummaryZh = best.SummaryZh ?? "";
                    snap.LauncherSummaryEn = best.SummaryEn ?? "";
                    snap.LauncherCanSelfUpdate = snap.LauncherUpdateAvailable &&
                        !string.IsNullOrEmpty(best.WinUpdateUrl) &&
                        !string.IsNullOrEmpty(best.WinUpdateSha256);
                }

                // DLSSNR-AMD (mochizuki)
                var dnrBundled = GetBundledVersion("dlssnr", packageRoot);
                snap.DlssnrBundledVersion = dnrBundled;
                var dnrOv = ResolveActiveDlssnr();
                snap.DlssnrHasOverride = dnrOv != null;
                snap.DlssnrActiveVersion = dnrOv != null ? dnrOv.Version : dnrBundled;
                var remoteDnr = manifest != null ? manifest.Dlssnr : null;
                snap.DlssnrCompatible = remoteDnr == null || (MeetsMinVersion(remoteDnr.MinLauncherVersion) && IsLayoutSchemaSupported("dlssnr", remoteDnr.LayoutSchema));
                if (remoteDnr != null)
                {
                    snap.DlssnrRemoteVersion = remoteDnr.Version ?? "";
                    var cmpD = CompareComponentVersions(remoteDnr.Version, snap.DlssnrActiveVersion);
                    snap.DlssnrUpdateAvailable = snap.DlssnrCompatible && cmpD.HasValue && cmpD.Value > 0;
                }

                // OpenRR-ASI
                var orrBundled = GetBundledVersion("openrr", packageRoot);
                snap.OpenRrBundledVersion = orrBundled;
                var orrOv = ResolveActiveOpenRr();
                snap.OpenRrHasOverride = orrOv != null;
                snap.OpenRrActiveVersion = orrOv != null ? orrOv.Version : orrBundled;
                var remoteOrr = manifest != null ? manifest.OpenRr : null;
                snap.OpenRrCompatible = remoteOrr == null || (MeetsMinVersion(remoteOrr.MinLauncherVersion) && IsLayoutSchemaSupported("openrr", remoteOrr.LayoutSchema));
                if (remoteOrr != null)
                {
                    snap.OpenRrRemoteVersion = remoteOrr.Version ?? "";
                    var cmpO = CompareComponentVersions(remoteOrr.Version, snap.OpenRrActiveVersion);
                    snap.OpenRrUpdateAvailable = snap.OpenRrCompatible && cmpO.HasValue && cmpO.Value > 0;
                }

                // OpenSR-ASI
                var osrBundled = GetBundledVersion("opensr", packageRoot);
                snap.OpenSrBundledVersion = osrBundled;
                var osrOv = ResolveActiveOpenSr();
                snap.OpenSrHasOverride = osrOv != null;
                snap.OpenSrActiveVersion = osrOv != null ? osrOv.Version : osrBundled;
                var remoteOsr = manifest != null ? manifest.OpenSr : null;
                snap.OpenSrCompatible = remoteOsr == null || (MeetsMinVersion(remoteOsr.MinLauncherVersion) && IsLayoutSchemaSupported("opensr", remoteOsr.LayoutSchema));
                if (remoteOsr != null)
                {
                    snap.OpenSrRemoteVersion = remoteOsr.Version ?? "";
                    var cmpOs = CompareComponentVersions(remoteOsr.Version, snap.OpenSrActiveVersion);
                    snap.OpenSrUpdateAvailable = snap.OpenSrCompatible && cmpOs.HasValue && cmpOs.Value > 0;
                }

                // CameraFilters-ASI
                var cfBundled = GetBundledVersion("cameraFilters", packageRoot);
                snap.CameraFiltersBundledVersion = cfBundled;
                var cfOv = ResolveActiveCameraFilters();
                snap.CameraFiltersHasOverride = cfOv != null;
                snap.CameraFiltersActiveVersion = cfOv != null ? cfOv.Version : cfBundled;
                var remoteCf = manifest != null ? manifest.CameraFilters : null;
                snap.CameraFiltersCompatible = remoteCf == null || (MeetsMinVersion(remoteCf.MinLauncherVersion) && IsLayoutSchemaSupported("cameraFilters", remoteCf.LayoutSchema));
                if (remoteCf != null)
                {
                    snap.CameraFiltersRemoteVersion = remoteCf.Version ?? "";
                    var cmpCf = CompareComponentVersions(remoteCf.Version, snap.CameraFiltersActiveVersion);
                    snap.CameraFiltersUpdateAvailable = snap.CameraFiltersCompatible && cmpCf.HasValue && cmpCf.Value > 0;
                }

                // RTX Remix Minecraft AMD Patch
                var rtxBundled = GetBundledVersion("rtxRemixMc", packageRoot);
                snap.RtxMcBundledVersion = rtxBundled;
                var rtxOv = ResolveActiveRtxRemixMc();
                snap.RtxMcHasOverride = rtxOv != null;
                snap.RtxMcActiveVersion = rtxOv != null ? rtxOv.Version : rtxBundled;
                var remoteRtx = manifest != null ? manifest.RtxRemixMc : null;
                snap.RtxMcCompatible = remoteRtx == null || (MeetsMinVersion(remoteRtx.MinLauncherVersion) && IsLayoutSchemaSupported("rtxRemixMc", remoteRtx.LayoutSchema));
                if (remoteRtx != null)
                {
                    snap.RtxMcRemoteVersion = remoteRtx.Version ?? "";
                    var cmpR = CompareComponentVersions(remoteRtx.Version, snap.RtxMcActiveVersion);
                    snap.RtxMcUpdateAvailable = snap.RtxMcCompatible && cmpR.HasValue && cmpR.Value > 0;
                }

                // OptiPatcher
                var cachedOp = ResolveActiveOptiPatcherPath(packageRoot);
                var activeOp = cachedOp ?? ResolveBundledOptiPatcherPath(packageRoot);
                var activeOpSha = Sha256File(activeOp);
                var remoteOp = manifest != null ? manifest.OptiPatcher : null;
                snap.OptiPatcherHasOverride = !string.IsNullOrEmpty(cachedOp);
                snap.OptiPatcherLocalSha = activeOpSha.Length >= 12 ? activeOpSha.Substring(0, 12) : activeOpSha;
                snap.OptiPatcherCompatible = remoteOp == null || MeetsMinVersion(remoteOp.MinLauncherVersion);
                if (remoteOp != null)
                {
                    snap.OptiPatcherRemoteVersion = remoteOp.Version ?? "";
                    snap.OptiPatcherRemoteUpdated = remoteOp.Updated ?? "";
                    snap.OptiPatcherUpdateAvailable = snap.OptiPatcherCompatible &&
                        !string.IsNullOrEmpty(remoteOp.Sha256) &&
                        !string.IsNullOrEmpty(activeOpSha) &&
                        !string.Equals(activeOpSha, remoteOp.Sha256, StringComparison.OrdinalIgnoreCase);
                }
                if (snap.OptiPatcherHasOverride && File.Exists(_optiPatcherMetaPath))
                {
                    try
                    {
                        var meta = JsonUtil.Read<CachedBinaryMeta>(File.ReadAllText(_optiPatcherMetaPath, Encoding.UTF8));
                        if (meta != null) snap.OptiPatcherOverrideUpdated = meta.Updated ?? "";
                    }
                    catch { }
                }

                // Presets overlay
                var ovPath = ResolveActivePresetsOverlayPath();
                snap.PresetsHasOverride = !string.IsNullOrEmpty(ovPath);
                snap.PresetsActiveRevision = BuiltInAsiPresets.ActiveRevision;
                snap.PresetsTotalCount = BuiltInAsiPresets.GetAll().Length;
                var remotePr = manifest != null ? manifest.PresetsOverlay : null;
                snap.PresetsCompatible = remotePr == null || MeetsMinVersion(remotePr.MinLauncherVersion);
                if (remotePr != null)
                {
                    snap.PresetsRemoteRevision = remotePr.Revision;
                    snap.PresetsUpdateAvailable = snap.PresetsCompatible && remotePr.Revision > snap.PresetsActiveRevision;
                }

                // Launcher overrides
                if (recommendations != null)
                {
                    snap.OverridesHasOverride = recommendations.HasOverridesCache;
                    snap.OverridesActiveRevision = recommendations.OverrideRevision;
                    snap.OverridesCount = recommendations.ActiveOverrideCount;
                }
                var remoteOv = manifest != null ? manifest.LauncherOverrides : null;
                snap.OverridesCompatible = remoteOv == null || MeetsMinVersion(remoteOv.MinLauncherVersion);
                if (remoteOv != null)
                {
                    snap.OverridesRemoteRevision = remoteOv.Revision;
                    snap.OverridesUpdateAvailable = snap.OverridesCompatible && remoteOv.Revision > snap.OverridesActiveRevision;
                }

                return snap;
            }
        }

        // --- Async Check & Hot-Updates ---

        public Task<UpdateStatusSnapshot> CheckAsync(bool force, bool includePrerelease, string mirror, string packageRoot, ProxyRecommendations recommendations, UpdateProxyConfig proxy)
        {
            return Task.Run(delegate
            {
                var cleanMirror = SanitizeMirror(mirror);
                var cleanProxy = proxy != null ? SanitizeProxy(proxy.Mode, proxy.Host, proxy.Port) : new UpdateProxyConfig { Mode = "system", Host = "", Port = 0 };
                lock (_checkGate)
                {
                    lock (_gate)
                    {
                        var now = NowUnix();
                        if (!force && _state.CheckedAt > 0 && (now - _state.CheckedAt) < CooldownSeconds && _state.LastStatus == "ok")
                            return GetSnapshot(includePrerelease, packageRoot, recommendations);
                    }
                    if (IsNetworkDisabled())
                    {
                        lock (_gate)
                        {
                            _state.LastStatus = "offline";
                            _state.LastError = "network disabled";
                            return GetSnapshot(includePrerelease, packageRoot, recommendations);
                        }
                    }

                    UpdateManifestDocument manifest = null;
                    string newEtag = _state.ManifestEtag ?? "";
                    string err = "";
                    var attempts = string.IsNullOrEmpty(cleanMirror)
                        ? new[] { Tuple.Create("", 12000) }
                        : new[] { Tuple.Create("", 4500), Tuple.Create(cleanMirror, 12000) };

                    for (var i = 0; i < attempts.Length; i++)
                    {
                        var useMirror = attempts[i].Item1;
                        var tout = attempts[i].Item2;
                        try
                        {
                            var res = FetchHttps(ManifestUrl, "GET", MaxJsonBytes, tout, useMirror, string.IsNullOrEmpty(useMirror) ? (_state.ManifestEtag ?? "") : "", cleanProxy);
                            if (res.StatusCode == 304 && _state.Manifest != null)
                            {
                                manifest = _state.Manifest;
                                err = "";
                                break;
                            }
                            if (res.StatusCode == 200 && res.Body != null)
                            {
                                var json = Encoding.UTF8.GetString(res.Body);
                                manifest = ValidateManifest(JsonUtil.Read<UpdateManifestDocument>(json));
                                if (!string.IsNullOrEmpty(res.ETag)) newEtag = res.ETag;
                                err = "";
                                break;
                            }
                        }
                        catch (Exception ex) { err = ex.Message; }
                    }

                    string fbTag = null;
                    for (var i = 0; i < attempts.Length; i++)
                    {
                        try
                        {
                            fbTag = FetchReleasesLatestTag(attempts[i].Item1, attempts[i].Item2, cleanProxy);
                            if (!string.IsNullOrEmpty(fbTag)) break;
                        }
                        catch { }
                    }

                    lock (_gate)
                    {
                        if (manifest != null || !string.IsNullOrEmpty(fbTag))
                        {
                            if (manifest != null)
                            {
                                _state.Manifest = manifest;
                                _state.ManifestEtag = newEtag;
                            }
                            if (!string.IsNullOrEmpty(fbTag)) _state.FallbackStableTag = fbTag;
                            _state.CheckedAt = NowUnix();
                            _state.LastStatus = "ok";
                            _state.LastError = "";
                        }
                        else
                        {
                            _state.LastStatus = "offline";
                            _state.LastError = string.IsNullOrEmpty(err) ? "Unable to reach GitHub." : err;
                        }
                        SaveState();
                        return GetSnapshot(includePrerelease, packageRoot, recommendations);
                    }
                }
            });
        }

        byte[] DownloadWithFallback(string url, int maxBytes, int timeoutMs, string cleanMirror, UpdateProxyConfig cleanProxy)
        {
            try
            {
                var r = FetchHttps(url, "GET", maxBytes, timeoutMs, cleanMirror, "", cleanProxy);
                if (r.StatusCode == 200 && r.Body != null) return r.Body;
                throw new InvalidOperationException("HTTP " + r.StatusCode.ToString(CultureInfo.InvariantCulture));
            }
            catch
            {
                if (string.IsNullOrEmpty(cleanMirror)) throw;
                var r2 = FetchHttps(url, "GET", maxBytes, timeoutMs, "", "", cleanProxy);
                if (r2.StatusCode == 200 && r2.Body != null) return r2.Body;
                throw;
            }
        }

        static void PruneOldComponentDirs(string compRoot, string keepDir)
        {
            try
            {
                if (!Directory.Exists(compRoot)) return;
                foreach (var dir in Directory.GetDirectories(compRoot))
                {
                    var name = Path.GetFileName(dir);
                    if (string.Equals(name, keepDir, StringComparison.OrdinalIgnoreCase)) continue;
                    try { Directory.Delete(dir, true); } catch { }
                }
            }
            catch { }
        }

        static void CopyDirMissingOnly(string srcDir, string dstDir)
        {
            if (string.IsNullOrEmpty(srcDir) || !Directory.Exists(srcDir) || IsReparsePoint(srcDir)) return;
            Directory.CreateDirectory(dstDir);
            foreach (var file in Directory.GetFiles(srcDir))
            {
                if (IsReparsePoint(file)) continue;
                var dst = Path.Combine(dstDir, Path.GetFileName(file));
                if (!File.Exists(dst)) File.Copy(file, dst, false);
            }
            foreach (var sub in Directory.GetDirectories(srcDir))
            {
                if (IsReparsePoint(sub)) continue;
                CopyDirMissingOnly(sub, Path.Combine(dstDir, Path.GetFileName(sub)));
            }
        }

        public Task<bool> ApplyTargetAsync(string target, string mirror, string packageRoot, ProxyRecommendations recommendations, UpdateProxyConfig proxy)
        {
            return Task.Run(delegate
            {
                if (IsNetworkDisabled()) throw new InvalidOperationException("Network is disabled.");
                if (!string.IsNullOrWhiteSpace(packageRoot)) SetPackageRoot(packageRoot);
                var cleanMirror = SanitizeMirror(mirror);
                var cleanProxy = proxy != null ? SanitizeProxy(proxy.Mode, proxy.Host, proxy.Port) : new UpdateProxyConfig { Mode = "system", Host = "", Port = 0 };
                UpdateManifestDocument manifest;
                lock (_gate) manifest = _state != null ? _state.Manifest : null;
                if (manifest == null) throw new InvalidOperationException("Check for updates first.");

                if (target == "optipatcher")
                {
                    var spec = manifest.OptiPatcher;
                    if (spec == null) throw new InvalidOperationException("No OptiPatcher entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsAllowedManifestTargetUrl("optipatcher", spec.Url) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid OptiPatcher manifest entry.");
                    var data = DownloadWithFallback(spec.Url, MaxBinaryBytes, 25000, cleanMirror, cleanProxy);
                    var actual = Sha256Hex(data);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("OptiPatcher.asi SHA-256 mismatch (rolling build may have updated).");
                    if (!IsValidAsiPe64(data))
                        throw new InvalidDataException("Downloaded OptiPatcher.asi failed 64-bit DLL PE validation.");
                    AtomicWriteBytes(_optiPatcherPath, data);
                    var meta = new CachedBinaryMeta { Version = spec.Version ?? "", Updated = spec.Updated ?? "", Sha256 = actual, DownloadedAt = NowUnix() };
                    AtomicWriteBytes(_optiPatcherMetaPath, Encoding.UTF8.GetBytes(JsonUtil.Write(meta)));
                    return true;
                }

                if (target == "presetsOverlay")
                {
                    var spec = manifest.PresetsOverlay;
                    if (spec == null) throw new InvalidOperationException("No presetsOverlay entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsAllowedManifestTargetUrl("presetsOverlay", spec.Url) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid presetsOverlay manifest entry.");
                    var data = DownloadWithFallback(spec.Url, MaxJsonBytes, 15000, cleanMirror, cleanProxy);
                    var actual = Sha256Hex(data);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Presets overlay SHA-256 mismatch.");
                    if (BuiltInAsiPresets.ValidateOverlayBytes(data) == null)
                        throw new InvalidDataException("Presets overlay failed schema validation.");
                    AtomicWriteBytes(_presetsOverlayPath, data);
                    BuiltInAsiPresets.LoadOverlay(_presetsOverlayPath);
                    return true;
                }

                if (target == "launcherOverrides")
                {
                    var spec = manifest.LauncherOverrides;
                    if (spec == null) throw new InvalidOperationException("No launcherOverrides entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsAllowedManifestTargetUrl("launcherOverrides", spec.Url) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid launcherOverrides manifest entry.");
                    if (recommendations == null) throw new InvalidOperationException("Recommendation catalog unavailable.");
                    var data = DownloadWithFallback(spec.Url, MaxJsonBytes, 15000, cleanMirror, cleanProxy);
                    var actual = Sha256Hex(data);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Launcher overrides SHA-256 mismatch.");
                    recommendations.ApplyOverridesPayload(data);
                    return true;
                }

                if (target == "openrr")
                {
                    var spec = manifest.OpenRr;
                    if (spec == null) throw new InvalidOperationException("No OpenRR entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsLayoutSchemaSupported("openrr", spec.LayoutSchema)) throw new InvalidOperationException("OpenRR layoutSchema " + spec.LayoutSchema.ToString(CultureInfo.InvariantCulture) + " is not supported by this launcher.");
                    if (!IsAllowedManifestTargetUrl("openrr", spec.Url) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid OpenRR manifest entry.");
                    var cur = ResolveActiveOpenRr();
                    var curVer = cur != null ? cur.Version : GetBundledVersion("openrr", packageRoot);
                    var cmp = CompareComponentVersions(spec.Version, curVer);
                    if (cmp.HasValue && cmp.Value <= 0) return false;
                    var zip = DownloadWithFallback(spec.Url, MaxComponentArchiveBytes, 90000, cleanMirror, cleanProxy);
                    var actual = Sha256Hex(zip);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("OpenRR archive SHA-256 mismatch.");
                    return StageOpenRrZip(zip, spec.Version, actual, spec.Updated ?? "");
                }

                if (target == "opensr")
                {
                    var spec = manifest.OpenSr;
                    if (spec == null) throw new InvalidOperationException("No OpenSR entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsLayoutSchemaSupported("opensr", spec.LayoutSchema)) throw new InvalidOperationException("OpenSR layoutSchema " + spec.LayoutSchema.ToString(CultureInfo.InvariantCulture) + " is not supported by this launcher.");
                    if (!IsAllowedManifestTargetUrl("opensr", spec.Url) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid OpenSR manifest entry.");
                    var cur = ResolveActiveOpenSr();
                    var curVer = cur != null ? cur.Version : GetBundledVersion("opensr", packageRoot);
                    var cmp = CompareComponentVersions(spec.Version, curVer);
                    if (cmp.HasValue && cmp.Value <= 0) return false;
                    var zip = DownloadWithFallback(spec.Url, MaxComponentArchiveBytes, 90000, cleanMirror, cleanProxy);
                    var actual = Sha256Hex(zip);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("OpenSR archive SHA-256 mismatch.");
                    return StageOpenSrZip(zip, spec.Version, actual, spec.Updated ?? "");
                }

                if (target == "cameraFilters")
                {
                    var spec = manifest.CameraFilters;
                    if (spec == null) throw new InvalidOperationException("No CameraFilters entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsLayoutSchemaSupported("cameraFilters", spec.LayoutSchema)) throw new InvalidOperationException("CameraFilters layoutSchema " + spec.LayoutSchema.ToString(CultureInfo.InvariantCulture) + " is not supported by this launcher.");
                    if (!IsAllowedManifestTargetUrl("cameraFilters", spec.Url) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid CameraFilters manifest entry.");
                    var cur = ResolveActiveCameraFilters();
                    var curVer = cur != null ? cur.Version : GetBundledVersion("cameraFilters", packageRoot);
                    var cmp = CompareComponentVersions(spec.Version, curVer);
                    if (cmp.HasValue && cmp.Value <= 0) return false;
                    var zip = DownloadWithFallback(spec.Url, MaxComponentArchiveBytes, 60000, cleanMirror, cleanProxy);
                    var actual = Sha256Hex(zip);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("CameraFilters archive SHA-256 mismatch.");
                    return StageCameraFiltersZip(zip, spec.Version, actual, spec.Updated ?? "");
                }

                if (target == "dlssnr")
                {
                    var spec = manifest.Dlssnr;
                    if (spec == null) throw new InvalidOperationException("No DLSSNR-AMD entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsLayoutSchemaSupported("dlssnr", spec.LayoutSchema)) throw new InvalidOperationException("DLSSNR-AMD layoutSchema " + spec.LayoutSchema.ToString(CultureInfo.InvariantCulture) + " is not supported by this launcher.");
                    if (!IsAllowedManifestTargetUrl("dlssnr", spec.Win64Url) || !Sha256Regex.IsMatch(spec.Win64Sha256))
                        throw new InvalidOperationException("Invalid DLSSNR-AMD manifest entry.");
                    var cur = ResolveActiveDlssnr();
                    var curVer = cur != null ? cur.Version : GetBundledVersion("dlssnr", packageRoot);
                    var cmp = CompareComponentVersions(spec.Version, curVer);
                    if (cmp.HasValue && cmp.Value <= 0) return false;
                    var zip64 = DownloadWithFallback(spec.Win64Url, MaxDlssnrArchiveBytes, 300000, cleanMirror, cleanProxy);
                    var sha64 = Sha256Hex(zip64);
                    if (!string.Equals(sha64, spec.Win64Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("DLSSNR-AMD x86_64 archive SHA-256 mismatch.");
                    byte[] zip32 = null;
                    if (!string.IsNullOrEmpty(spec.Win32Url) && !string.IsNullOrEmpty(spec.Win32Sha256))
                    {
                        zip32 = DownloadWithFallback(spec.Win32Url, MaxDlssnrArchiveBytes, 300000, cleanMirror, cleanProxy);
                        var sha32 = Sha256Hex(zip32);
                        if (!string.Equals(sha32, spec.Win32Sha256, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("DLSSNR-AMD i686 archive SHA-256 mismatch.");
                    }
                    return StageDlssnrZips(zip64, zip32, spec.Version, sha64, spec.Updated ?? "", packageRoot);
                }

                if (target == "rtxRemixMc")
                {
                    var spec = manifest.RtxRemixMc;
                    if (spec == null) throw new InvalidOperationException("No RTX Remix Minecraft entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsLayoutSchemaSupported("rtxRemixMc", spec.LayoutSchema)) throw new InvalidOperationException("RTX Remix Minecraft layoutSchema " + spec.LayoutSchema.ToString(CultureInfo.InvariantCulture) + " is not supported by this launcher.");
                    if (!IsAllowedManifestTargetUrl("rtxRemixMc", spec.Url) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid RTX Remix Minecraft manifest entry.");
                    var cur = ResolveActiveRtxRemixMc();
                    var curVer = cur != null ? cur.Version : GetBundledVersion("rtxRemixMc", packageRoot);
                    var cmp = CompareComponentVersions(spec.Version, curVer);
                    if (cmp.HasValue && cmp.Value <= 0) return false;
                    var zip = DownloadWithFallback(spec.Url, MaxComponentArchiveBytes, 60000, cleanMirror, cleanProxy);
                    var actual = Sha256Hex(zip);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("RTX Remix Minecraft archive SHA-256 mismatch.");
                    return StageRtxRemixMcZip(zip, spec.Version, actual, spec.Updated ?? "");
                }

                throw new ArgumentException("Unknown update target: " + target);
            });
        }

        public static bool IsLayoutSchemaSupported(string component, int layoutSchema)
        {
            var eff = layoutSchema <= 0 ? 1 : layoutSchema;
            if (string.Equals(component, "dlssnr", StringComparison.OrdinalIgnoreCase)) return eff == 1;
            if (string.Equals(component, "openrr", StringComparison.OrdinalIgnoreCase)) return eff == 1;
            if (string.Equals(component, "opensr", StringComparison.OrdinalIgnoreCase)) return eff == 1;
            if (string.Equals(component, "cameraFilters", StringComparison.OrdinalIgnoreCase)) return eff == 1;
            if (string.Equals(component, "rtxRemixMc", StringComparison.OrdinalIgnoreCase)) return eff == 1;
            return true;
        }

        void VerifyArchiveCompatJson(string stageDir, string component)
        {
            var path = Path.Combine(stageDir, "compat.json");
            if (!File.Exists(path)) return;
            if (IsReparsePoint(path)) throw new InvalidDataException(component + " archive contains symlinked compat.json.");
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > 16384)
                throw new InvalidDataException(component + " archive compat.json size invalid.");
            var raw = File.ReadAllText(path, Encoding.UTF8);
            ComponentCompatMeta meta;
            try { meta = JsonUtil.Read<ComponentCompatMeta>(raw); }
            catch (Exception ex) { throw new InvalidDataException(component + " archive compat.json invalid: " + ex.Message); }
            if (meta == null) throw new InvalidDataException(component + " archive compat.json empty.");
            if (!string.IsNullOrWhiteSpace(meta.Component) && !string.Equals(meta.Component.Trim(), component, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Archive compat.json component mismatch: expected " + component + ", got " + meta.Component + ".");
            if (meta.LayoutSchema > 0 && !IsLayoutSchemaSupported(component, meta.LayoutSchema))
                throw new InvalidDataException(component + " archive layoutSchema " + meta.LayoutSchema.ToString(CultureInfo.InvariantCulture) + " is not supported by this launcher.");
            if (!string.IsNullOrWhiteSpace(meta.MinLauncherVersion) && !MeetsMinVersion(meta.MinLauncherVersion))
                throw new InvalidDataException(component + " archive requires launcher >= " + meta.MinLauncherVersion + ".");
        }

        public bool StageOpenRrZip(byte[] zipBytes, string version, string sha256Hex, string updated)
        {
            var sha12 = sha256Hex.Substring(0, 12).ToLowerInvariant();
            Directory.CreateDirectory(_openRrRoot);
            var stage = Path.Combine(_openRrRoot, ".stage-" + sha12 + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var finalDir = Path.Combine(_openRrRoot, sha12);
            try
            {
                SafeExtractZip(zipBytes, stage, null, false, MaxComponentExtractedBytes, MaxComponentEntries);
                VerifyArchiveCompatJson(stage, "openrr");
                var asi = Path.Combine(stage, "OptiScaler", "plugins", "openrr-amd.asi");
                if (!File.Exists(asi)) asi = Path.Combine(stage, "openrr-amd.asi");
                if (!IsValidPeFile(asi, true, true, 32 * 1024 * 1024))
                    throw new InvalidDataException("OpenRR archive missing valid 64-bit openrr-amd.asi.");
                if (!Directory.Exists(Path.Combine(stage, "openrr-amd", "shaders")))
                    throw new InvalidDataException("OpenRR archive missing openrr-amd/shaders.");
                lock (_gate)
                {
                    if (Directory.Exists(finalDir)) Directory.Delete(finalDir, true);
                    Directory.Move(stage, finalDir);
                    var ptr = new ActiveComponentPointer
                    {
                        Dir = sha12,
                        Version = version,
                        Sha256 = sha256Hex.ToLowerInvariant(),
                        Updated = updated ?? "",
                        InstalledAt = NowUnix()
                    };
                    AtomicWriteBytes(Path.Combine(_openRrRoot, "active.json"), Encoding.UTF8.GetBytes(JsonUtil.Write(ptr)));
                    PruneOldComponentDirs(_openRrRoot, sha12);
                }
                return true;
            }
            catch
            {
                try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
                throw;
            }
        }

        public bool StageOpenSrZip(byte[] zipBytes, string version, string sha256Hex, string updated)
        {
            var sha12 = sha256Hex.Substring(0, 12).ToLowerInvariant();
            Directory.CreateDirectory(_openSrRoot);
            var stage = Path.Combine(_openSrRoot, ".stage-" + sha12 + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var finalDir = Path.Combine(_openSrRoot, sha12);
            try
            {
                SafeExtractZip(zipBytes, stage, null, false, MaxComponentExtractedBytes, MaxComponentEntries);
                VerifyArchiveCompatJson(stage, "opensr");
                var asi = Path.Combine(stage, "OptiScaler", "plugins", "opensr-amd.asi");
                if (!File.Exists(asi)) asi = Path.Combine(stage, "opensr-amd.asi");
                if (!IsValidPeFile(asi, true, true, 32 * 1024 * 1024))
                    throw new InvalidDataException("OpenSR archive missing valid 64-bit opensr-amd.asi.");
                if (!Directory.Exists(Path.Combine(stage, "opensr-amd", "shaders")))
                    throw new InvalidDataException("OpenSR archive missing opensr-amd/shaders.");
                lock (_gate)
                {
                    if (Directory.Exists(finalDir)) Directory.Delete(finalDir, true);
                    Directory.Move(stage, finalDir);
                    var ptr = new ActiveComponentPointer
                    {
                        Dir = sha12,
                        Version = version,
                        Sha256 = sha256Hex.ToLowerInvariant(),
                        Updated = updated ?? "",
                        InstalledAt = NowUnix()
                    };
                    AtomicWriteBytes(Path.Combine(_openSrRoot, "active.json"), Encoding.UTF8.GetBytes(JsonUtil.Write(ptr)));
                    PruneOldComponentDirs(_openSrRoot, sha12);
                }
                return true;
            }
            catch
            {
                try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
                throw;
            }
        }

        public bool StageCameraFiltersZip(byte[] zipBytes, string version, string sha256Hex, string updated)
        {
            var sha12 = sha256Hex.Substring(0, 12).ToLowerInvariant();
            Directory.CreateDirectory(_cameraFiltersRoot);
            var stage = Path.Combine(_cameraFiltersRoot, ".stage-" + sha12 + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var finalDir = Path.Combine(_cameraFiltersRoot, sha12);
            try
            {
                SafeExtractZip(zipBytes, stage, null, false, MaxComponentExtractedBytes, MaxComponentEntries);
                VerifyArchiveCompatJson(stage, "cameraFilters");
                var asi = Path.Combine(stage, "OptiScaler", "plugins", "CameraFilters.asi");
                if (!File.Exists(asi)) asi = Path.Combine(stage, "CameraFilters.asi");
                if (!IsValidPeFile(asi, true, true, 32 * 1024 * 1024))
                    throw new InvalidDataException("CameraFilters archive missing valid 64-bit CameraFilters.asi.");
                lock (_gate)
                {
                    if (Directory.Exists(finalDir)) Directory.Delete(finalDir, true);
                    Directory.Move(stage, finalDir);
                    var ptr = new ActiveComponentPointer
                    {
                        Dir = sha12,
                        Version = version,
                        Sha256 = sha256Hex.ToLowerInvariant(),
                        Updated = updated ?? "",
                        InstalledAt = NowUnix()
                    };
                    AtomicWriteBytes(Path.Combine(_cameraFiltersRoot, "active.json"), Encoding.UTF8.GetBytes(JsonUtil.Write(ptr)));
                    PruneOldComponentDirs(_cameraFiltersRoot, sha12);
                }
                return true;
            }
            catch
            {
                try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
                throw;
            }
        }

        static void CopyNormalizedFirst(string srcRoot, string dstRoot, string[] srcCandidates, string dstRel, bool overwrite)
        {
            var dstPath = Path.Combine(dstRoot, dstRel.Replace('/', Path.DirectorySeparatorChar));
            if (!overwrite && File.Exists(dstPath)) return;
            if (File.Exists(dstPath) && IsReparsePoint(dstPath))
                throw new InvalidDataException("Refusing to overwrite symlink/reparse point: " + dstPath);
            for (var i = 0; i < srcCandidates.Length; i++)
            {
                var srcPath = Path.Combine(srcRoot, srcCandidates[i].Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(srcPath) || IsReparsePoint(srcPath)) continue;
                var parent = Path.GetDirectoryName(dstPath);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                File.Copy(srcPath, dstPath, true);
                return;
            }
        }

        public bool StageDlssnrZips(byte[] zip64Bytes, byte[] zip32Bytes, string version, string sha256Hex, string updated, string packageRoot)
        {
            var sha12 = sha256Hex.Substring(0, 12).ToLowerInvariant();
            Directory.CreateDirectory(_dlssnrRoot);
            var stage = Path.Combine(_dlssnrRoot, ".stage-" + sha12 + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var stage32 = Path.Combine(_dlssnrRoot, ".stage32-" + sha12 + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var finalDir = Path.Combine(_dlssnrRoot, sha12);
            try
            {
                SafeExtractZip(zip64Bytes, stage, null, false, MaxDlssnrExtractedBytes, MaxDlssnrEntries);
                VerifyArchiveCompatJson(stage, "dlssnr");

                // Map upstream DLSSNR-AMD Windows archive paths to the launcher's expected runtime layout.
                CopyNormalizedFirst(stage, stage, new[] { "optiscaler/asi/dlssnr-amd.asi" }, "OptiScaler/plugins/dlssnr-amd.asi", false);
                CopyNormalizedFirst(stage, stage, new[] { "optiscaler/asi/nr_present_probe.exe", "nr_present_probe.exe" }, "dlssnr-amd/nr_present_probe.exe", false);
                CopyNormalizedFirst(stage, stage, new[] { "optiscaler/asi/DearImGui-LICENSE.txt" }, "Licenses/DearImGui-LICENSE.txt", false);
                CopyNormalizedFirst(stage, stage, new[] { "optiscaler/asi/Inter-LICENSE.txt" }, "Licenses/Inter-LICENSE.txt", false);

                if (zip32Bytes != null)
                {
                    try
                    {
                        SafeExtractZip(zip32Bytes, stage32, null, false, MaxDlssnrExtractedBytes, MaxDlssnrEntries);
                        VerifyArchiveCompatJson(stage32, "dlssnr");
                        CopyNormalizedFirst(stage32, stage, new[] { "reshade/ReShade32.dll" }, "reshade/ReShade32.dll", true);
                        CopyNormalizedFirst(stage32, stage, new[] { "reshade/dlssnr_amd.addon32" }, "reshade/dlssnr_amd.addon32", true);
                        CopyNormalizedFirst(stage32, stage, new[] { "reshade/vk-override/implicit_layer/ReShade32.json" }, "reshade/vk-override/implicit_layer/ReShade32.json", true);
                        CopyNormalizedFirst(stage32, stage, new[] { "dxvk/d3d9.dll", "dxvk/x86/d3d9.dll" }, "dxvk/x86/d3d9.dll", true);
                        CopyNormalizedFirst(stage32, stage, new[] { "dxvk/dxgi.dll", "dxvk/x86/dxgi.dll" }, "dxvk/x86/dxgi.dll", true);
                        CopyNormalizedFirst(stage32, stage, new[] { "vulkan/vulkan-1.dll", "vulkan/x86/vulkan-1.dll" }, "vulkan/x86/vulkan-1.dll", true);
                        CopyNormalizedFirst(stage32, stage, new[] { "vulkan/Vulkan-Loader-LICENSE.txt", "vulkan/x86/Vulkan-Loader-LICENSE.txt" }, "vulkan/x86/Vulkan-Loader-LICENSE.txt", true);
                        CopyNormalizedFirst(stage32, stage, new[] { "vulkan/Vulkan-Loader-PATCHES.diff", "vulkan/x86/Vulkan-Loader-PATCHES.diff" }, "vulkan/x86/Vulkan-Loader-PATCHES.diff", true);
                    }
                    finally
                    {
                        try { if (Directory.Exists(stage32)) Directory.Delete(stage32, true); } catch { }
                    }
                }

                var asi = Path.Combine(stage, "OptiScaler", "plugins", "dlssnr-amd.asi");
                if (!File.Exists(asi)) asi = Path.Combine(stage, "dlssnr-amd.asi");
                if (!IsValidPeFile(asi, true, true, 64 * 1024 * 1024))
                    throw new InvalidDataException("DLSSNR-AMD archive missing valid 64-bit dlssnr-amd.asi.");
                if (!Directory.Exists(Path.Combine(stage, "dlssnr-amd", "shaders")) ||
                    !Directory.Exists(Path.Combine(stage, "dlssnr-amd", "aco")))
                    throw new InvalidDataException("DLSSNR-AMD archive missing shaders or aco directory.");

                // Preserve bundled CJK translations & NotoSansCJKsc font if absent in upstream archive
                if (!string.IsNullOrEmpty(packageRoot))
                    CopyDirMissingOnly(Path.Combine(packageRoot, "dlssnr-amd", "lang"), Path.Combine(stage, "dlssnr-amd", "lang"));

                lock (_gate)
                {
                    if (Directory.Exists(finalDir)) Directory.Delete(finalDir, true);
                    Directory.Move(stage, finalDir);
                    var ptr = new ActiveComponentPointer
                    {
                        Dir = sha12,
                        Version = version,
                        Sha256 = sha256Hex.ToLowerInvariant(),
                        Updated = updated ?? "",
                        InstalledAt = NowUnix()
                    };
                    AtomicWriteBytes(Path.Combine(_dlssnrRoot, "active.json"), Encoding.UTF8.GetBytes(JsonUtil.Write(ptr)));
                    PruneOldComponentDirs(_dlssnrRoot, sha12);
                }
                return true;
            }
            catch
            {
                try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
                throw;
            }
        }

        public bool StageRtxRemixMcZip(byte[] zipBytes, string version, string sha256Hex, string updated)
        {
            var sha12 = sha256Hex.Substring(0, 12).ToLowerInvariant();
            Directory.CreateDirectory(_rtxMcRoot);
            var stage = Path.Combine(_rtxMcRoot, ".stage-" + sha12 + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var finalDir = Path.Combine(_rtxMcRoot, sha12);
            try
            {
                SafeExtractZip(zipBytes, stage, null, false, MaxComponentExtractedBytes, MaxComponentEntries);
                VerifyArchiveCompatJson(stage, "rtxRemixMc");
                var dll = Path.Combine(stage, "remixbridge.dll");
                if (!File.Exists(dll)) dll = Path.Combine(stage, "rtx-remix-mc", "remixbridge.dll");
                if (!IsValidPeFile(dll, true, true, 32 * 1024 * 1024))
                    throw new InvalidDataException("RTX Remix Minecraft archive missing valid 64-bit remixbridge.dll.");
                lock (_gate)
                {
                    if (Directory.Exists(finalDir)) Directory.Delete(finalDir, true);
                    Directory.Move(stage, finalDir);
                    var ptr = new ActiveComponentPointer
                    {
                        Dir = sha12,
                        Version = version,
                        Sha256 = sha256Hex.ToLowerInvariant(),
                        Updated = updated ?? "",
                        InstalledAt = NowUnix()
                    };
                    AtomicWriteBytes(Path.Combine(_rtxMcRoot, "active.json"), Encoding.UTF8.GetBytes(JsonUtil.Write(ptr)));
                    PruneOldComponentDirs(_rtxMcRoot, sha12);
                }
                return true;
            }
            catch
            {
                try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
                throw;
            }
        }

        // --- In-App Launcher Self-Update (AppUpdater.Swap pattern, MIT inspired by OpenNR-Installer) ---

        static bool IsDirWritable(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            var probe = Path.Combine(dir, ".upd-probe-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                File.WriteAllBytes(probe, new byte[] { 0x6F, 0x6B });
                File.Delete(probe);
                return true;
            }
            catch
            {
                try { if (File.Exists(probe)) File.Delete(probe); } catch { }
                return false;
            }
        }

        static void RetryFileMove(string src, string dst)
        {
            for (var i = 0; i < 5; i++)
            {
                try
                {
                    File.Move(src, dst);
                    return;
                }
                catch (IOException)
                {
                    if (i == 4) throw;
                    Thread.Sleep(150);
                }
                catch (UnauthorizedAccessException)
                {
                    if (i == 4) throw;
                    Thread.Sleep(150);
                }
            }
        }

        public Task<string> SelfUpdateLauncherAsync(bool includePrerelease, string mirror, UpdateProxyConfig proxy, Action beforeSwap)
        {
            return Task.Run(delegate
            {
                if (IsNetworkDisabled()) throw new InvalidOperationException("Network is disabled.");
                var currentExe = Process.GetCurrentProcess().MainModule.FileName;
                var installDir = Path.GetDirectoryName(currentExe);
                if (!IsDirWritable(installDir))
                    throw new UnauthorizedAccessException("Install directory is read-only.");

                var cleanMirror = SanitizeMirror(mirror);
                var cleanProxy = proxy != null ? SanitizeProxy(proxy.Mode, proxy.Host, proxy.Port) : new UpdateProxyConfig { Mode = "system", Host = "", Port = 0 };
                UpdateManifestRelease best;
                lock (_gate)
                    best = ResolveBestLauncherRelease(_state != null ? _state.Manifest : null, _state != null ? _state.FallbackStableTag : null, includePrerelease);
                if (best == null || string.IsNullOrEmpty(best.WinUpdateUrl) || string.IsNullOrEmpty(best.WinUpdateSha256))
                    throw new InvalidOperationException("No in-app launcher update archive is published for this version.");
                if (!IsAllowedManifestTargetUrl("launcherArchive", best.WinUpdateUrl) || !Sha256Regex.IsMatch(best.WinUpdateSha256))
                    throw new InvalidOperationException("Invalid launcher self-update manifest entry.");

                var zipBytes = DownloadWithFallback(best.WinUpdateUrl, MaxLauncherArchiveBytes, 60000, cleanMirror, cleanProxy);
                var actual = Sha256Hex(zipBytes);
                if (!string.Equals(actual, best.WinUpdateSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Launcher update archive SHA-256 mismatch.");

                ApplyLauncherUpdateZip(zipBytes, installDir, currentExe, beforeSwap, true);
                return best.Version;
            });
        }

        public static void ApplyLauncherUpdateZip(byte[] zipBytes, string installDir, string currentExe, Action beforeSwap, bool startNewProcess)
        {
            var dirHash = Sha256Hex(Encoding.UTF8.GetBytes(Path.GetFullPath(installDir).ToLowerInvariant())).Substring(0, 8);
            bool createdNew;
            using (var mutex = new Mutex(true, @"Local\OptiScalerNRLauncher_Update_" + dirHash, out createdNew))
            {
                if (!createdNew) throw new InvalidOperationException("Another launcher update is already running.");
                var tok = Guid.NewGuid().ToString("N").Substring(0, 8);
                var stageDir = Path.Combine(installDir, ".update-stage-" + tok);
                var backupDir = Path.Combine(installDir, ".update-backup-" + tok);
                var movedExeToOld = false;
                var movedNewExeIn = false;
                var backedUpFiles = new List<string>();
                var oldExe = currentExe + ".old";

                try
                {
                    var written = SafeExtractZip(zipBytes, stageDir, LauncherUpdateAllowlist, false, MaxLauncherArchiveBytes, 64);
                    var stagedExe = Path.Combine(stageDir, "OptiScalerNRLauncher.exe");
                    if (!IsValidPeFile(stagedExe, true, false, MaxLauncherArchiveBytes))
                        throw new InvalidDataException("Staged OptiScalerNRLauncher.exe failed PE64 EXE validation.");

                    // Ensure every staged .ps1 has PowerShell 5.1 UTF-8 BOM
                    for (var i = 0; i < written.Count; i++)
                    {
                        var rel = written[i];
                        if (!rel.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) continue;
                        var p = Path.Combine(stageDir, rel);
                        var raw = File.ReadAllBytes(p);
                        if (raw.Length < 3 || raw[0] != 0xEF || raw[1] != 0xBB || raw[2] != 0xBF)
                        {
                            var text = Encoding.UTF8.GetString(raw);
                            File.WriteAllText(p, text, new UTF8Encoding(true));
                        }
                    }

                    if (beforeSwap != null) beforeSwap();

                    Directory.CreateDirectory(backupDir);
                    for (var i = 0; i < written.Count; i++)
                    {
                        var rel = written[i];
                        if (string.Equals(rel, "OptiScalerNRLauncher.exe", StringComparison.OrdinalIgnoreCase)) continue;
                        var dst = Path.Combine(installDir, rel);
                        if (File.Exists(dst))
                        {
                            File.Copy(dst, Path.Combine(backupDir, rel), true);
                            backedUpFiles.Add(rel);
                        }
                        File.Copy(Path.Combine(stageDir, rel), dst, true);
                    }

                    if (File.Exists(oldExe)) File.Delete(oldExe);
                    RetryFileMove(currentExe, oldExe);
                    movedExeToOld = true;
                    RetryFileMove(stagedExe, currentExe);
                    movedNewExeIn = true;

                    if (startNewProcess)
                    {
                        Exception startErr = null;
                        for (var i = 0; i < 5; i++)
                        {
                            try
                            {
                                Process.Start(new ProcessStartInfo(currentExe) { WorkingDirectory = installDir, UseShellExecute = true });
                                startErr = null;
                                break;
                            }
                            catch (Exception ex)
                            {
                                startErr = ex;
                                Thread.Sleep(150);
                            }
                        }
                        if (startErr != null) throw startErr;
                    }
                }
                catch
                {
                    if (movedNewExeIn && File.Exists(currentExe))
                    {
                        var removed = false;
                        for (var tries = 0; tries < 6; tries++)
                        {
                            try { File.Delete(currentExe); removed = true; break; }
                            catch { Thread.Sleep(120); }
                        }
                        if (!removed)
                        {
                            try { RetryFileMove(currentExe, currentExe + ".failed-" + tok); } catch { }
                        }
                    }
                    if (movedExeToOld && File.Exists(oldExe))
                    {
                        try { RetryFileMove(oldExe, currentExe); } catch { }
                    }
                    for (var i = 0; i < backedUpFiles.Count; i++)
                    {
                        var rel = backedUpFiles[i];
                        try
                        {
                            var bak = Path.Combine(backupDir, rel);
                            if (File.Exists(bak)) File.Copy(bak, Path.Combine(installDir, rel), true);
                        }
                        catch { }
                    }
                    throw;
                }
                finally
                {
                    try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true); } catch { }
                    try { if (Directory.Exists(backupDir)) Directory.Delete(backupDir, true); } catch { }
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }

        public void ResetTarget(string target, ProxyRecommendations recommendations)
        {
            if (target == "optipatcher")
            {
                try { if (File.Exists(_optiPatcherPath)) File.Delete(_optiPatcherPath); } catch { }
                try { if (File.Exists(_optiPatcherMetaPath)) File.Delete(_optiPatcherMetaPath); } catch { }
            }
            else if (target == "presetsOverlay")
            {
                try { if (File.Exists(_presetsOverlayPath)) File.Delete(_presetsOverlayPath); } catch { }
                BuiltInAsiPresets.ResetOverlay();
            }
            else if (target == "launcherOverrides")
            {
                if (recommendations != null) recommendations.ResetOverrides();
            }
            else if (target == "openrr")
            {
                try { if (Directory.Exists(_openRrRoot)) Directory.Delete(_openRrRoot, true); } catch { }
            }
            else if (target == "opensr")
            {
                try { if (Directory.Exists(_openSrRoot)) Directory.Delete(_openSrRoot, true); } catch { }
            }
            else if (target == "cameraFilters")
            {
                try { if (Directory.Exists(_cameraFiltersRoot)) Directory.Delete(_cameraFiltersRoot, true); } catch { }
            }
            else if (target == "dlssnr")
            {
                try { if (Directory.Exists(_dlssnrRoot)) Directory.Delete(_dlssnrRoot, true); } catch { }
            }
            else if (target == "rtxRemixMc")
            {
                try { if (Directory.Exists(_rtxMcRoot)) Directory.Delete(_rtxMcRoot, true); } catch { }
            }
        }

        // Offline preview helper used exclusively by launcher-smoke.exe.
        public void SeedPreviewStateForSmoke(string fakeLatestVersion, string summaryZh, string summaryEn, bool isPrerelease)
        {
            lock (_gate)
            {
                var rel = new UpdateManifestRelease
                {
                    Version = fakeLatestVersion,
                    Tag = "v" + fakeLatestVersion,
                    Url = CanonicalReleaseUrl("v" + fakeLatestVersion),
                    SummaryZh = summaryZh,
                    SummaryEn = summaryEn,
                    WinUpdateUrl = "https://github.com/" + RepoOwner + "/" + RepoName + "/releases/download/v" + fakeLatestVersion + "/OptiScalerNR-Launcher-Update-Windows.zip",
                    WinUpdateSha256 = new string('a', 64)
                };
                _state = new UpdatesStateCache
                {
                    CheckedAt = NowUnix() - 180,
                    LastStatus = "ok",
                    LastError = "",
                    Manifest = new UpdateManifestDocument
                    {
                        Schema = 1,
                        Generated = "2026-12-02",
                        Launcher = new UpdateManifestLauncher
                        {
                            Stable = isPrerelease ? null : rel,
                            Prerelease = isPrerelease ? rel : null
                        },
                        Dlssnr = new UpdateManifestDlssnrItem
                        {
                            Version = "0.1.0m10",
                            LayoutSchema = 1,
                            Updated = "2026-12-04",
                            Win64Url = "https://github.com/" + RepoOwner + "/DLSSNR-AMD/releases/download/v0.1.0m10/DLSSNR-AMD-Vulkan-Windows-0.1.0m10-preview-x86_64.zip",
                            Win64Sha256 = new string('b', 64),
                            MinLauncherVersion = "2.2.0-alpha2"
                        },
                        OpenRr = new UpdateManifestBinaryItem
                        {
                            Version = "0.1.7.1plus7",
                            LayoutSchema = 1,
                            Updated = "2026-12-02",
                            Url = "https://github.com/" + RepoOwner + "/OpenRR-ASI/releases/download/v0.1.7.1plus7/OpenRR-v0.1.7.1plus7-OptiScaler.zip",
                            Sha256 = new string('c', 64),
                            MinLauncherVersion = "2.1.1-alpha5"
                        },
                        OpenSr = new UpdateManifestBinaryItem
                        {
                            Version = "0.1.0plus2",
                            LayoutSchema = 1,
                            Updated = "2026-12-02",
                            Url = "https://github.com/" + RepoOwner + "/OpenSR/releases/download/v0.1.0plus2/OpenSR-v0.1.0plus2-OptiScaler.zip",
                            Sha256 = new string('7', 64),
                            MinLauncherVersion = "2.1.1-alpha6"
                        },
                        CameraFilters = new UpdateManifestBinaryItem
                        {
                            Version = "2.0.1",
                            LayoutSchema = 1,
                            Updated = "2026-12-04",
                            Url = "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v2.0.1/CameraFilters-v2.0.1-win64.zip",
                            Sha256 = new string('8', 64),
                            MinLauncherVersion = "2.2.0-alpha"
                        },
                        RtxRemixMc = new UpdateManifestBinaryItem
                        {
                            Version = "0.1.1-amd.4",
                            LayoutSchema = 1,
                            Updated = "2026-12-02",
                            Url = "https://github.com/" + RepoOwner + "/rtx-remix-minecraft-amd-patch/releases/download/v0.1.1-amd.4/rtx-remix-minecraft-0.1.1-amd-patch.zip",
                            Sha256 = new string('9', 64),
                            MinLauncherVersion = "2.1.1-alpha5"
                        },
                        OptiPatcher = new UpdateManifestBinaryItem
                        {
                            Version = "v0.43-rolling",
                            Updated = "2026-12-02",
                            Url = "https://github.com/optiscaler/OptiPatcher/releases/download/rolling/OptiPatcher.asi",
                            Sha256 = new string('d', 64),
                            MinLauncherVersion = "2.1.1-alpha4"
                        },
                        PresetsOverlay = new UpdateManifestDataItem
                        {
                            Revision = BuiltInAsiPresets.BaseRevision + 1,
                            ExtraCount = 2,
                            Updated = "2026-12-02",
                            Url = "https://raw.githubusercontent.com/" + RepoOwner + "/" + RepoName + "/" + ManifestBranch + "/assets/updates/presets-overlay.json",
                            Sha256 = new string('e', 64),
                            MinLauncherVersion = "2.1.1-alpha4"
                        },
                        LauncherOverrides = new UpdateManifestDataItem
                        {
                            Revision = 2026120201,
                            Updated = "2026-12-02",
                            Url = "https://raw.githubusercontent.com/" + RepoOwner + "/" + RepoName + "/" + ManifestBranch + "/assets/compatibility/launcher-overrides.json",
                            Sha256 = new string('f', 64),
                            MinLauncherVersion = "2.1.1-alpha4"
                        }
                    }
                };
            }
        }

        public void Dispose()
        {
            _disposed = true;
            HttpWebRequest req;
            lock (_gate)
            {
                req = _activeRequest;
                _activeRequest = null;
            }
            if (req != null) { try { req.Abort(); } catch { } }
        }
    }
}
