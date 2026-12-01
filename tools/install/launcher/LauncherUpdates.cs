using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization;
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
    }

    [DataContract]
    public sealed class UpdateManifestBinaryItem
    {
        [DataMember(Name = "version", EmitDefaultValue = false)] public string Version;
        [DataMember(Name = "updated", EmitDefaultValue = false)] public string Updated;
        [DataMember(Name = "url", EmitDefaultValue = false)] public string Url;
        [DataMember(Name = "sha256", EmitDefaultValue = false)] public string Sha256;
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

    public sealed class UpdateStatusSnapshot
    {
        public string CurrentVersion;
        public long CheckedAt;
        public string State; // idle, ok, offline, error
        public string Error;

        public bool LauncherUpdateAvailable;
        public bool LauncherIsPrerelease;
        public string LauncherLatestVersion;
        public string LauncherLatestTag;
        public string LauncherDownloadUrl;
        public string LauncherSummaryZh;
        public string LauncherSummaryEn;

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
        const int MaxJsonBytes = 512 * 1024;
        const int MaxBinaryBytes = 8 * 1024 * 1024;
        const int MinAsiBytes = 4096;

        static readonly Regex SemVerRegex = new Regex(@"^v?(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:-([0-9A-Za-z._-]+))?(?:\+.*)?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex PreTokenRegex = new Regex(@"\d+|[A-Za-z]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex SafeTagRegex = new Regex(@"^[A-Za-z0-9._-]{1,64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex Sha256Regex = new Regex(@"^[0-9a-f]{64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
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
        readonly string _currentVersion;
        UpdatesStateCache _state;
        HttpWebRequest _activeRequest;
        bool _disposed;

        public LauncherUpdateManager(string settingsDir, string currentVersion)
        {
            _updatesDir = Path.Combine(settingsDir, "updates");
            _statePath = Path.Combine(_updatesDir, "state.json");
            _optiPatcherPath = Path.Combine(_updatesDir, "OptiPatcher.asi");
            _optiPatcherMetaPath = Path.Combine(_updatesDir, "OptiPatcher.meta.json");
            _presetsOverlayPath = Path.Combine(_updatesDir, "presets-overlay.json");
            _currentVersion = (currentVersion ?? "").Trim().TrimStart('v', 'V');
            _state = LoadState();
            TryLoadPersistedPresetsOverlay();
        }

        public string UpdatesDirectory { get { return _updatesDir; } }
        public string CachedOptiPatcherPath { get { return _optiPatcherPath; } }
        public string CachedPresetsOverlayPath { get { return _presetsOverlayPath; } }
        public string CurrentVersion { get { return _currentVersion; } }

        public void TryLoadPersistedPresetsOverlay()
        {
            try
            {
                if (File.Exists(_presetsOverlayPath))
                {
                    if (!BuiltInAsiPresets.LoadOverlay(_presetsOverlayPath))
                        BuiltInAsiPresets.ResetOverlay();
                }
            }
            catch { }
        }

        static long NowUnix()
        {
            return (long)(DateTime.UtcNow - UnixEpoch).TotalSeconds;
        }

        public static bool IsNetworkDisabled()
        {
            var a = (Environment.GetEnvironmentVariable("OPTISCALER_NO_NETWORK") ?? "").Trim();
            var b = (Environment.GetEnvironmentVariable("OPTSCALER_NO_NETWORK") ?? "").Trim();
            return string.Equals(a, "1", StringComparison.Ordinal) || string.Equals(b, "1", StringComparison.Ordinal);
        }

        // ---------------------------------------------------------------------
        // SemVer + natural prerelease comparison
        // ---------------------------------------------------------------------

        sealed class ParsedSemVer
        {
            public int Major;
            public int Minor;
            public int Patch;
            public int Rev;
            public string Prerelease;
        }

        static ParsedSemVer ParseVersion(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var m = SemVerRegex.Match(text.Trim());
            if (!m.Success) return null;
            int maj, min, pat = 0, rev = 0;
            if (!int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out maj)) return null;
            if (!int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out min)) return null;
            if (m.Groups[3].Success && !int.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out pat)) return null;
            if (m.Groups[4].Success && !int.TryParse(m.Groups[4].Value, NumberStyles.None, CultureInfo.InvariantCulture, out rev)) return null;
            var pre = m.Groups[5].Success ? m.Groups[5].Value : "";
            return new ParsedSemVer { Major = maj, Minor = min, Patch = pat, Rev = rev, Prerelease = pre };
        }

        public static bool IsPrerelease(string version)
        {
            var p = ParseVersion(version);
            return p != null && !string.IsNullOrEmpty(p.Prerelease);
        }

        static int ComparePrerelease(string a, string b)
        {
            var aEmpty = string.IsNullOrEmpty(a);
            var bEmpty = string.IsNullOrEmpty(b);
            if (aEmpty && bEmpty) return 0;
            if (aEmpty) return 1;  // stable > prerelease
            if (bEmpty) return -1;
            var ta = PreTokenRegex.Matches(a.ToLowerInvariant());
            var tb = PreTokenRegex.Matches(b.ToLowerInvariant());
            var n = Math.Min(ta.Count, tb.Count);
            for (var i = 0; i < n; i++)
            {
                var sa = ta[i].Value;
                var sb = tb[i].Value;
                if (sa == sb) continue;
                int na, nb;
                var isNumA = int.TryParse(sa, NumberStyles.None, CultureInfo.InvariantCulture, out na);
                var isNumB = int.TryParse(sb, NumberStyles.None, CultureInfo.InvariantCulture, out nb);
                if (isNumA && isNumB) return na.CompareTo(nb);
                if (isNumA != isNumB) return isNumA ? -1 : 1;
                int ra, rb;
                if (PreStageRanks.TryGetValue(sa, out ra) && PreStageRanks.TryGetValue(sb, out rb) && ra != rb)
                    return ra.CompareTo(rb);
                return string.CompareOrdinal(sa, sb);
            }
            return ta.Count.CompareTo(tb.Count);
        }

        public static int? CompareVersions(string a, string b)
        {
            var pa = ParseVersion(a);
            var pb = ParseVersion(b);
            if (pa == null || pb == null) return null;
            if (pa.Major != pb.Major) return pa.Major.CompareTo(pb.Major);
            if (pa.Minor != pb.Minor) return pa.Minor.CompareTo(pb.Minor);
            if (pa.Patch != pb.Patch) return pa.Patch.CompareTo(pb.Patch);
            if (pa.Rev != pb.Rev) return pa.Rev.CompareTo(pb.Rev);
            return ComparePrerelease(pa.Prerelease, pb.Prerelease);
        }

        public static string CanonicalReleaseUrl(string tag)
        {
            var clean = (tag ?? "").Trim();
            if (SafeTagRegex.IsMatch(clean))
                return ReleasesPageUrl + "/tag/" + clean;
            return ReleasesPageUrl;
        }

        // ---------------------------------------------------------------------
        // Mirror validation + SSRF defense
        // ---------------------------------------------------------------------

        static bool IsPrivateOrInternalIp(IPAddress ip)
        {
            if (ip == null) return true;
            if (IPAddress.IsLoopback(ip) || IPAddress.Any.Equals(ip) || IPAddress.IPv6Any.Equals(ip) || IPAddress.Broadcast.Equals(ip))
                return true;
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6Teredo)
                    return true;
                var b6 = ip.GetAddressBytes();
                // ULA fc00::/7
                if ((b6[0] & 0xFE) == 0xFC) return true;
                // IPv4-mapped ::ffff:a.b.c.d
                bool mapped = true;
                for (var i = 0; i < 10; i++) if (b6[i] != 0) { mapped = false; break; }
                if (mapped && b6[10] == 0xFF && b6[11] == 0xFF)
                {
                    var v4 = new IPAddress(new byte[] { b6[12], b6[13], b6[14], b6[15] });
                    return IsPrivateOrInternalIp(v4);
                }
                return false;
            }
            var b = ip.GetAddressBytes();
            if (b.Length != 4) return true;
            if (b[0] == 0 || b[0] == 10 || b[0] == 127) return true;
            if (b[0] == 169 && b[1] == 254) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true; // CGNAT 100.64.0.0/10
            if (b[0] >= 224) return true; // multicast / reserved
            return false;
        }

        static bool HostIsPrivateOrInternal(string host, bool resolveDns)
        {
            if (string.IsNullOrWhiteSpace(host)) return true;
            var h = host.Trim().TrimEnd('.').ToLowerInvariant();
            if (h == "localhost" || h.IndexOf('.') < 0) return true;
            for (var i = 0; i < BlockedHostSuffixes.Length; i++)
                if (h.EndsWith(BlockedHostSuffixes[i], StringComparison.Ordinal)) return true;
            IPAddress literal;
            if (IPAddress.TryParse(h, out literal))
                return true; // Reject raw IP literals for mirrors and redirects
            if (!resolveDns) return false;
            try
            {
                var addrs = Dns.GetHostAddresses(h);
                if (addrs == null || addrs.Length == 0) return true;
                for (var i = 0; i < addrs.Length; i++)
                    if (IsPrivateOrInternalIp(addrs[i])) return true;
            }
            catch
            {
                return true;
            }
            return false;
        }

        public static string SanitizeMirror(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var trimmed = raw.Trim();
            if (trimmed.Length > 128) throw new ArgumentException("Mirror URL is too long.");
            for (var i = 0; i < trimmed.Length; i++)
                if (trimmed[i] < 0x21 || trimmed[i] == 0x7F || trimmed[i] == '\\')
                    throw new ArgumentException("Mirror URL contains invalid characters.");
            if (trimmed.IndexOf("..", StringComparison.Ordinal) >= 0)
                throw new ArgumentException("Mirror URL must not contain path traversal.");
            Uri uri;
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out uri))
                throw new ArgumentException("Invalid mirror URL.");
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Mirror URL must use https://.");
            if (!string.IsNullOrEmpty(uri.UserInfo))
                throw new ArgumentException("Mirror URL must not include credentials.");
            if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
                throw new ArgumentException("Mirror URL must not include query or fragment.");
            var host = (uri.Host ?? "").ToLowerInvariant();
            if (HostIsPrivateOrInternal(host, false))
                throw new ArgumentException("Mirror host is not allowed.");
            var portPart = uri.IsDefaultPort ? "" : ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
            var pathPart = string.IsNullOrEmpty(uri.AbsolutePath) ? "/" : uri.AbsolutePath;
            if (!pathPart.EndsWith("/", StringComparison.Ordinal)) pathPart += "/";
            return "https://" + host + portPart + pathPart;
        }

        static string RewriteGitHubUrl(string url, string cleanMirror)
        {
            if (string.IsNullOrEmpty(cleanMirror)) return url;
            Uri uri;
            if (Uri.TryCreate(url, UriKind.Absolute, out uri)
                && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && GitHubOriginHosts.Contains(uri.Host))
            {
                return cleanMirror + url;
            }
            return url;
        }

        static bool IsAllowedManifestTargetUrl(string kind, string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            if (kind == "optipatcher")
                return url.StartsWith("https://github.com/optiscaler/OptiPatcher/releases/", StringComparison.Ordinal)
                    || url.StartsWith("https://github.com/" + RepoOwner + "/" + RepoName + "/releases/", StringComparison.Ordinal);
            if (kind == "presetsOverlay" || kind == "launcherOverrides")
                return url.StartsWith("https://raw.githubusercontent.com/" + RepoOwner + "/" + RepoName + "/", StringComparison.Ordinal)
                    || url.StartsWith("https://github.com/" + RepoOwner + "/" + RepoName + "/releases/", StringComparison.Ordinal);
            return false;
        }

        // ---------------------------------------------------------------------
        // PE64 + IMAGE_FILE_DLL validator & SHA-256
        // ---------------------------------------------------------------------

        public static bool IsValidAsiPe64(byte[] data)
        {
            if (data == null || data.Length < MinAsiBytes || data.Length > MaxBinaryBytes) return false;
            if (data[0] != (byte)'M' || data[1] != (byte)'Z') return false;
            if (data.Length < 0x40) return false;
            var peOffset = BitConverter.ToUInt32(data, 0x3C);
            if (peOffset < 0x40 || peOffset > (uint)(data.Length - 26)) return false;
            var off = (int)peOffset;
            if (data[off] != (byte)'P' || data[off + 1] != (byte)'E' || data[off + 2] != 0 || data[off + 3] != 0)
                return false;
            var machine = BitConverter.ToUInt16(data, off + 4);
            var optSize = BitConverter.ToUInt16(data, off + 20);
            var characteristics = BitConverter.ToUInt16(data, off + 22);
            if (machine != 0x8664) return false;             // IMAGE_FILE_MACHINE_AMD64
            if ((characteristics & 0x2000) == 0) return false; // IMAGE_FILE_DLL
            if (optSize < 2 || off + 24 + 2 > data.Length) return false;
            var magic = BitConverter.ToUInt16(data, off + 24);
            return magic == 0x020B;                          // PE32+
        }

        public static string Sha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(data);
                var sb = new StringBuilder(64);
                for (var i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        static string FileSha256Full(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "";
                var fi = new FileInfo(path);
                if ((fi.Attributes & FileAttributes.ReparsePoint) != 0 || fi.Length <= 0 || fi.Length > MaxBinaryBytes)
                    return "";
                return Sha256Hex(File.ReadAllBytes(path));
            }
            catch { return ""; }
        }

        // ---------------------------------------------------------------------
        // Atomic file writes & state persistence
        // ---------------------------------------------------------------------

        static void AtomicWriteBytes(string targetPath, byte[] bytes)
        {
            var dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(targetPath) && (File.GetAttributes(targetPath) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Refusing to write through a symlink/reparse point.");
            string mutexName;
            using (var sha = SHA256.Create())
                mutexName = "Local\\OptScalerNR.Upd." + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(targetPath).ToLowerInvariant()))).Replace("-", "");
            using (var mutex = new Mutex(false, mutexName))
            {
                bool acquired;
                try { acquired = mutex.WaitOne(5000); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) throw new IOException("Busy writing update file.");
                try
                {
                    var tmp = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllBytes(tmp, bytes);
                        if (File.Exists(targetPath)) File.Replace(tmp, targetPath, null);
                        else File.Move(tmp, targetPath);
                    }
                    finally
                    {
                        if (File.Exists(tmp)) try { File.Delete(tmp); } catch { }
                    }
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        UpdatesStateCache LoadState()
        {
            try
            {
                if (File.Exists(_statePath) && new FileInfo(_statePath).Length <= MaxJsonBytes)
                {
                    var s = JsonUtil.Read<UpdatesStateCache>(File.ReadAllText(_statePath, Encoding.UTF8));
                    if (s != null) return s;
                }
            }
            catch { }
            return new UpdatesStateCache();
        }

        void SaveStateUnlocked()
        {
            try
            {
                var json = JsonUtil.Write(_state);
                AtomicWriteBytes(_statePath, new UTF8Encoding(false).GetBytes(json));
            }
            catch { }
        }

        // ---------------------------------------------------------------------
        // HTTP client with manual redirect validation
        // ---------------------------------------------------------------------

        sealed class HttpFetchResult
        {
            public int StatusCode;
            public byte[] Body;
            public string ETag;
            public string Location;
        }

        HttpFetchResult FetchHttps(string url, string method, int maxBytes, int timeoutMs, string cleanMirror, string etag, bool followRedirects)
        {
            string mirrorHost = "";
            if (!string.IsNullOrEmpty(cleanMirror))
            {
                Uri mu;
                if (Uri.TryCreate(cleanMirror, UriKind.Absolute, out mu)) mirrorHost = (mu.Host ?? "").ToLowerInvariant();
            }
            var curUrl = RewriteGitHubUrl(url, cleanMirror);
            var curEtag = etag;
            var sw = Stopwatch.StartNew();

            for (var hop = 0; hop <= MaxRedirects; hop++)
            {
                if (_disposed) throw new OperationCanceledException();
                Uri uri;
                if (!Uri.TryCreate(curUrl, UriKind.Absolute, out uri) || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Refusing non-HTTPS URL.");
                var host = (uri.Host ?? "").ToLowerInvariant();
                if (!GitHubOriginHosts.Contains(host) && !string.Equals(host, mirrorHost, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Host not allowlisted: " + host);
                if (HostIsPrivateOrInternal(host, true))
                    throw new InvalidOperationException("Refusing private/internal host: " + host);

                var remaining = Math.Max(1500, timeoutMs - (int)sw.ElapsedMilliseconds);
                var req = WebRequest.Create(uri) as HttpWebRequest;
                if (req == null) throw new InvalidOperationException("Not an HTTP request.");
                req.Method = method;
                req.UserAgent = "OptiScalerNR-Launcher-Win";
                req.Timeout = remaining;
                req.ReadWriteTimeout = remaining;
                req.AllowAutoRedirect = false;
                if (!string.IsNullOrEmpty(curEtag) && string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                    req.Headers[HttpRequestHeader.IfNoneMatch] = curEtag;

                lock (_gate)
                {
                    if (_disposed) throw new OperationCanceledException();
                    _activeRequest = req;
                }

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
                    var loc = resp.Headers[HttpResponseHeader.Location] ?? "";
                    var respEtag = resp.Headers[HttpResponseHeader.ETag] ?? "";

                    if (!followRedirects && (code == 301 || code == 302 || code == 303 || code == 307 || code == 308))
                        return new HttpFetchResult { StatusCode = code, Location = loc, ETag = respEtag };

                    if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                    {
                        if (string.IsNullOrEmpty(loc)) throw new InvalidDataException("Redirect missing Location.");
                        Uri nextUri;
                        if (!Uri.TryCreate(uri, loc, out nextUri)) throw new InvalidDataException("Invalid redirect Location.");
                        curUrl = nextUri.AbsoluteUri;
                        curEtag = "";
                        continue;
                    }
                    if (code == 304)
                        return new HttpFetchResult { StatusCode = 304, ETag = respEtag };
                    if (code != 200)
                        throw new InvalidDataException("HTTP " + code.ToString(CultureInfo.InvariantCulture));
                    if (string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase))
                        return new HttpFetchResult { StatusCode = 200, ETag = respEtag, Location = loc };
                    if (resp.ContentLength > maxBytes)
                        throw new InvalidDataException("Response exceeds maximum size.");
                    using (var stream = resp.GetResponseStream())
                    using (var ms = new MemoryStream())
                    {
                        var buf = new byte[16384];
                        int read;
                        while ((read = stream.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (_disposed) throw new OperationCanceledException();
                            if (ms.Length + read > maxBytes) throw new InvalidDataException("Response stream exceeded maximum size.");
                            ms.Write(buf, 0, read);
                        }
                        return new HttpFetchResult { StatusCode = 200, Body = ms.ToArray(), ETag = respEtag };
                    }
                }
                finally
                {
                    if (resp != null) try { resp.Dispose(); } catch { }
                    lock (_gate) { if (_activeRequest == req) _activeRequest = null; }
                }
            }
            throw new InvalidDataException("Too many redirects.");
        }

        string HeadReleasesLatestTag(string cleanMirror, int timeoutMs)
        {
            var r = FetchHttps(ReleasesLatestUrl, "HEAD", 0, timeoutMs, cleanMirror, "", false);
            if (r.StatusCode >= 300 && r.StatusCode < 400 && !string.IsNullOrEmpty(r.Location))
            {
                var marker = "/" + RepoOwner + "/" + RepoName + "/releases/tag/";
                var idx = r.Location.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    var tail = r.Location.Substring(idx + marker.Length);
                    var cut = tail.IndexOfAny(new[] { '/', '?', '#' });
                    if (cut >= 0) tail = tail.Substring(0, cut);
                    if (SafeTagRegex.IsMatch(tail) && ParseVersion(tail) != null)
                        return tail;
                }
            }
            return null;
        }

        // ---------------------------------------------------------------------
        // Manifest validation & OptiPatcher resolution
        // ---------------------------------------------------------------------

        static UpdateManifestDocument ValidateManifest(byte[] rawBytes)
        {
            var text = new UTF8Encoding(false, true).GetString(rawBytes);
            var doc = JsonUtil.Read<UpdateManifestDocument>(text);
            if (doc == null || doc.Schema != 1) throw new InvalidDataException("Unsupported manifest schema.");
            var clean = new UpdateManifestDocument
            {
                Schema = 1,
                Generated = doc.Generated ?? "",
                Launcher = new UpdateManifestLauncher()
            };
            if (doc.Launcher != null)
            {
                if (doc.Launcher.Stable != null && ParseVersion(doc.Launcher.Stable.Version) != null)
                    clean.Launcher.Stable = SanitizeRelease(doc.Launcher.Stable);
                if (doc.Launcher.Prerelease != null && ParseVersion(doc.Launcher.Prerelease.Version) != null)
                    clean.Launcher.Prerelease = SanitizeRelease(doc.Launcher.Prerelease);
            }
            if (doc.OptiPatcher != null
                && IsAllowedManifestTargetUrl("optipatcher", doc.OptiPatcher.Url)
                && !string.IsNullOrEmpty(doc.OptiPatcher.Sha256)
                && Sha256Regex.IsMatch(doc.OptiPatcher.Sha256.ToLowerInvariant()))
            {
                clean.OptiPatcher = new UpdateManifestBinaryItem
                {
                    Version = (doc.OptiPatcher.Version ?? "").Trim(),
                    Updated = (doc.OptiPatcher.Updated ?? "").Trim(),
                    Url = doc.OptiPatcher.Url.Trim(),
                    Sha256 = doc.OptiPatcher.Sha256.Trim().ToLowerInvariant(),
                    MinLauncherVersion = (doc.OptiPatcher.MinLauncherVersion ?? "").Trim()
                };
            }
            if (doc.PresetsOverlay != null
                && IsAllowedManifestTargetUrl("presetsOverlay", doc.PresetsOverlay.Url)
                && !string.IsNullOrEmpty(doc.PresetsOverlay.Sha256)
                && Sha256Regex.IsMatch(doc.PresetsOverlay.Sha256.ToLowerInvariant()))
            {
                clean.PresetsOverlay = new UpdateManifestDataItem
                {
                    Revision = doc.PresetsOverlay.Revision,
                    ExtraCount = doc.PresetsOverlay.ExtraCount,
                    Updated = (doc.PresetsOverlay.Updated ?? "").Trim(),
                    Url = doc.PresetsOverlay.Url.Trim(),
                    Sha256 = doc.PresetsOverlay.Sha256.Trim().ToLowerInvariant(),
                    MinLauncherVersion = (doc.PresetsOverlay.MinLauncherVersion ?? "").Trim()
                };
            }
            if (doc.LauncherOverrides != null
                && IsAllowedManifestTargetUrl("launcherOverrides", doc.LauncherOverrides.Url)
                && !string.IsNullOrEmpty(doc.LauncherOverrides.Sha256)
                && Sha256Regex.IsMatch(doc.LauncherOverrides.Sha256.ToLowerInvariant()))
            {
                clean.LauncherOverrides = new UpdateManifestDataItem
                {
                    Revision = doc.LauncherOverrides.Revision,
                    Updated = (doc.LauncherOverrides.Updated ?? "").Trim(),
                    Url = doc.LauncherOverrides.Url.Trim(),
                    Sha256 = doc.LauncherOverrides.Sha256.Trim().ToLowerInvariant(),
                    MinLauncherVersion = (doc.LauncherOverrides.MinLauncherVersion ?? "").Trim()
                };
            }
            return clean;
        }

        static UpdateManifestRelease SanitizeRelease(UpdateManifestRelease src)
        {
            var ver = (src.Version ?? "").Trim().TrimStart('v', 'V');
            var tag = string.IsNullOrWhiteSpace(src.Tag) ? ("v" + ver) : src.Tag.Trim();
            return new UpdateManifestRelease
            {
                Version = ver,
                Tag = tag,
                Url = CanonicalReleaseUrl(tag),
                SummaryZh = Truncate(src.SummaryZh, 240),
                SummaryEn = Truncate(src.SummaryEn, 240)
            };
        }

        static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var t = s.Trim();
            return t.Length <= max ? t : t.Substring(0, max);
        }

        bool MinVersionOk(string minVer)
        {
            if (string.IsNullOrWhiteSpace(minVer)) return true;
            var cmp = CompareVersions(_currentVersion, minVer);
            if (!cmp.HasValue) return true;
            return cmp.Value >= 0;
        }

        static string FindBundledOptiPatcherPath(string packageRoot)
        {
            if (string.IsNullOrEmpty(packageRoot)) return null;
            var cands = new[]
            {
                Path.Combine(packageRoot, "OptiScaler", "plugins", "OptiPatcher.asi"),
                Path.Combine(packageRoot, "cache", "upstream", "optipatcher", "OptiScaler", "plugins", "OptiPatcher.asi")
            };
            for (var i = 0; i < cands.Length; i++)
            {
                try
                {
                    if (File.Exists(cands[i]) && (File.GetAttributes(cands[i]) & FileAttributes.ReparsePoint) == 0)
                        return cands[i];
                }
                catch { }
            }
            return null;
        }

        static long ParseIsoDateUnix(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            DateTime dt;
            if (DateTime.TryParseExact(text.Trim(), new[] { "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ssZ" }, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out dt))
                return (long)(dt - UnixEpoch).TotalSeconds;
            return 0;
        }

        public string ResolveActiveOptiPatcherPath(string packageRoot)
        {
            try
            {
                if (!File.Exists(_optiPatcherPath)) return null;
                var fi = new FileInfo(_optiPatcherPath);
                if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) return null;
                var data = File.ReadAllBytes(_optiPatcherPath);
                if (!IsValidAsiPe64(data)) return null;
                var bundled = FindBundledOptiPatcherPath(packageRoot);
                if (!string.IsNullOrEmpty(bundled))
                {
                    var bundledTs = (long)(File.GetLastWriteTimeUtc(bundled) - UnixEpoch).TotalSeconds;
                    var cachedTs = (long)(fi.LastWriteTimeUtc - UnixEpoch).TotalSeconds;
                    if (File.Exists(_optiPatcherMetaPath))
                    {
                        try
                        {
                            var meta = JsonUtil.Read<CachedBinaryMeta>(File.ReadAllText(_optiPatcherMetaPath, Encoding.UTF8));
                            if (meta != null)
                            {
                                var updTs = ParseIsoDateUnix(meta.Updated);
                                if (updTs > cachedTs) cachedTs = updTs;
                                if (meta.DownloadedAt > cachedTs) cachedTs = meta.DownloadedAt;
                            }
                        }
                        catch { }
                    }
                    // Prevent stale cache from silently downgrading a newer package build.
                    if (cachedTs + 60 < bundledTs) return null;
                }
                return _optiPatcherPath;
            }
            catch { return null; }
        }

        // ---------------------------------------------------------------------
        // Status snapshot
        // ---------------------------------------------------------------------

        public UpdateStatusSnapshot GetSnapshot(bool includePrerelease, string packageRoot, ProxyRecommendations recommendations)
        {
            lock (_gate)
            {
                var snap = new UpdateStatusSnapshot
                {
                    CurrentVersion = _currentVersion,
                    CheckedAt = _state.CheckedAt,
                    State = string.IsNullOrEmpty(_state.LastStatus) ? "idle" : _state.LastStatus,
                    Error = _state.LastError ?? ""
                };

                var manifest = _state.Manifest;
                UpdateManifestRelease stable = manifest != null && manifest.Launcher != null ? manifest.Launcher.Stable : null;
                UpdateManifestRelease pre = manifest != null && manifest.Launcher != null ? manifest.Launcher.Prerelease : null;

                if (!string.IsNullOrEmpty(_state.FallbackStableTag))
                {
                    var fbVer = _state.FallbackStableTag.TrimStart('v', 'V');
                    if (stable == null || (CompareVersions(fbVer, stable.Version) ?? 0) > 0)
                    {
                        stable = new UpdateManifestRelease
                        {
                            Version = fbVer,
                            Tag = _state.FallbackStableTag,
                            Url = CanonicalReleaseUrl(_state.FallbackStableTag),
                            SummaryZh = "",
                            SummaryEn = ""
                        };
                    }
                }

                UpdateManifestRelease best = null;
                if (stable != null) best = stable;
                if (includePrerelease && pre != null)
                {
                    if (best == null || (CompareVersions(pre.Version, best.Version) ?? 0) > 0)
                        best = pre;
                }
                if (best != null)
                {
                    var cmp = CompareVersions(best.Version, _currentVersion);
                    snap.LauncherLatestVersion = best.Version;
                    snap.LauncherLatestTag = best.Tag;
                    snap.LauncherDownloadUrl = CanonicalReleaseUrl(best.Tag);
                    snap.LauncherSummaryZh = best.SummaryZh ?? "";
                    snap.LauncherSummaryEn = best.SummaryEn ?? "";
                    snap.LauncherIsPrerelease = IsPrerelease(best.Version);
                    snap.LauncherUpdateAvailable = cmp.HasValue && cmp.Value > 0;
                }

                // OptiPatcher
                var cachedOp = ResolveActiveOptiPatcherPath(packageRoot);
                var bundledOp = FindBundledOptiPatcherPath(packageRoot);
                var activeOpPath = cachedOp ?? bundledOp;
                var activeOpFullSha = FileSha256Full(activeOpPath);
                snap.OptiPatcherHasOverride = !string.IsNullOrEmpty(cachedOp);
                snap.OptiPatcherLocalSha = activeOpFullSha.Length >= 12 ? activeOpFullSha.Substring(0, 12) : activeOpFullSha;
                if (snap.OptiPatcherHasOverride && File.Exists(_optiPatcherMetaPath))
                {
                    try
                    {
                        var meta = JsonUtil.Read<CachedBinaryMeta>(File.ReadAllText(_optiPatcherMetaPath, Encoding.UTF8));
                        if (meta != null) snap.OptiPatcherOverrideUpdated = meta.Updated ?? "";
                    }
                    catch { }
                }
                var remoteOp = manifest != null ? manifest.OptiPatcher : null;
                snap.OptiPatcherCompatible = remoteOp == null || MinVersionOk(remoteOp.MinLauncherVersion);
                if (remoteOp != null)
                {
                    snap.OptiPatcherRemoteVersion = remoteOp.Version ?? "";
                    snap.OptiPatcherRemoteUpdated = remoteOp.Updated ?? "";
                    snap.OptiPatcherUpdateAvailable = snap.OptiPatcherCompatible
                        && !string.IsNullOrEmpty(remoteOp.Sha256)
                        && !string.Equals(remoteOp.Sha256, activeOpFullSha, StringComparison.OrdinalIgnoreCase);
                }

                // Presets overlay
                snap.PresetsHasOverride = BuiltInAsiPresets.HasOverlay;
                snap.PresetsActiveRevision = BuiltInAsiPresets.ActiveRevision;
                snap.PresetsTotalCount = BuiltInAsiPresets.GetAll().Length;
                var remotePr = manifest != null ? manifest.PresetsOverlay : null;
                snap.PresetsCompatible = remotePr == null || MinVersionOk(remotePr.MinLauncherVersion);
                if (remotePr != null)
                {
                    snap.PresetsRemoteRevision = remotePr.Revision;
                    snap.PresetsUpdateAvailable = snap.PresetsCompatible && remotePr.Revision > snap.PresetsActiveRevision;
                }

                // Proxy recommendations overrides
                snap.OverridesHasOverride = recommendations != null && recommendations.HasOverridesCache;
                snap.OverridesActiveRevision = recommendations != null ? recommendations.OverrideRevision : ProxyRecommendations.EmbeddedOverrideRevision;
                snap.OverridesCount = recommendations != null ? recommendations.ActiveOverrideCount : ProxyRecommendations.OverrideCount;
                var remoteOv = manifest != null ? manifest.LauncherOverrides : null;
                snap.OverridesCompatible = remoteOv == null || MinVersionOk(remoteOv.MinLauncherVersion);
                if (remoteOv != null)
                {
                    snap.OverridesRemoteRevision = remoteOv.Revision;
                    snap.OverridesUpdateAvailable = snap.OverridesCompatible && remoteOv.Revision > snap.OverridesActiveRevision;
                }

                return snap;
            }
        }

        // ---------------------------------------------------------------------
        // Check / Apply / Reset operations
        // ---------------------------------------------------------------------

        public Task<UpdateStatusSnapshot> CheckAsync(bool force, bool includePrerelease, string mirror, string packageRoot, ProxyRecommendations recommendations)
        {
            return Task.Run(() => CheckSync(force, includePrerelease, mirror, packageRoot, recommendations));
        }

        UpdateStatusSnapshot CheckSync(bool force, bool includePrerelease, string mirror, string packageRoot, ProxyRecommendations recommendations)
        {
            lock (_checkGate)
            {
                string cleanMirror = "";
                try { cleanMirror = SanitizeMirror(mirror); }
                catch { cleanMirror = ""; }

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
                    }
                    return GetSnapshot(includePrerelease, packageRoot, recommendations);
                }

                string etagUsed;
                lock (_gate) { etagUsed = _state.ManifestEtag ?? ""; }
                UpdateManifestDocument manifest = null;
                string newEtag = etagUsed;
                string lastErr = "";

                // Try direct raw.githubusercontent.com first so manifest trust stays pinned even when a mirror is set.
                var attempts = string.IsNullOrEmpty(cleanMirror)
                    ? new[] { new KeyValuePair<string, int>("", 12000) }
                    : new[] { new KeyValuePair<string, int>("", 4500), new KeyValuePair<string, int>(cleanMirror, 12000) };

                for (var i = 0; i < attempts.Length; i++)
                {
                    try
                    {
                        var useMirror = attempts[i].Key;
                        var r = FetchHttps(ManifestUrl, "GET", MaxJsonBytes, attempts[i].Value, useMirror, string.IsNullOrEmpty(useMirror) ? etagUsed : "", true);
                        if (r.StatusCode == 304)
                        {
                            lock (_gate) { manifest = _state.Manifest; }
                            lastErr = "";
                            break;
                        }
                        if (r.StatusCode == 200 && r.Body != null)
                        {
                            manifest = ValidateManifest(r.Body);
                            if (!string.IsNullOrEmpty(r.ETag) && r.ETag.Length < 256) newEtag = r.ETag;
                            lastErr = "";
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        lastErr = ex.Message;
                    }
                }

                // Always probe HEAD /releases/latest (best-effort) so a newly published stable GitHub Release
                // is detected immediately even if manifest.json hasn't been bumped yet.
                string fallbackTag = null;
                for (var i = 0; i < attempts.Length; i++)
                {
                    try
                    {
                        fallbackTag = HeadReleasesLatestTag(attempts[i].Key, attempts[i].Value);
                        if (!string.IsNullOrEmpty(fallbackTag)) { if (manifest == null) lastErr = ""; break; }
                    }
                    catch (Exception ex)
                    {
                        if (manifest == null) lastErr = ex.Message;
                    }
                }

                lock (_gate)
                {
                    if (manifest != null || !string.IsNullOrEmpty(fallbackTag))
                    {
                        _state.CheckedAt = NowUnix();
                        _state.LastStatus = "ok";
                        _state.LastError = "";
                        if (manifest != null) _state.Manifest = manifest;
                        if (!string.IsNullOrEmpty(newEtag)) _state.ManifestEtag = newEtag;
                        if (!string.IsNullOrEmpty(fallbackTag)) _state.FallbackStableTag = fallbackTag;
                        SaveStateUnlocked();
                    }
                    else
                    {
                        _state.LastStatus = "offline";
                        _state.LastError = Truncate(lastErr, 200);
                    }
                }
                return GetSnapshot(includePrerelease, packageRoot, recommendations);
            }
        }

        public Task<string> ApplyTargetAsync(string target, string mirror, string packageRoot, ProxyRecommendations recommendations)
        {
            return Task.Run(() => ApplyTargetSync(target, mirror, packageRoot, recommendations));
        }

        string ApplyTargetSync(string target, string mirror, string packageRoot, ProxyRecommendations recommendations)
        {
            if (IsNetworkDisabled()) throw new InvalidOperationException("Offline mode is active.");
            var cleanMirror = SanitizeMirror(mirror);
            UpdateManifestDocument manifest;
            lock (_gate) { manifest = _state.Manifest; }
            if (manifest == null)
            {
                CheckSync(true, false, cleanMirror, packageRoot, recommendations);
                lock (_gate) { manifest = _state.Manifest; }
            }
            if (manifest == null) throw new InvalidOperationException("Update manifest unavailable.");

            if (target == "optipatcher")
            {
                var item = manifest.OptiPatcher;
                if (item == null) throw new InvalidOperationException("No OptiPatcher entry in manifest.");
                if (!MinVersionOk(item.MinLauncherVersion)) throw new InvalidOperationException("Please update the launcher first.");
                var bytes = DownloadVerified(item.Url, item.Sha256, MaxBinaryBytes, 30000, cleanMirror);
                if (!IsValidAsiPe64(bytes)) throw new InvalidDataException("Downloaded OptiPatcher.asi failed PE64 DLL validation.");
                AtomicWriteBytes(_optiPatcherPath, bytes);
                var meta = new CachedBinaryMeta
                {
                    Version = item.Version ?? "",
                    Updated = item.Updated ?? "",
                    Sha256 = item.Sha256,
                    DownloadedAt = NowUnix()
                };
                AtomicWriteBytes(_optiPatcherMetaPath, new UTF8Encoding(false).GetBytes(JsonUtil.Write(meta)));
                return "updated:" + (string.IsNullOrEmpty(item.Version) ? item.Sha256.Substring(0, 8) : item.Version);
            }

            if (target == "presetsOverlay")
            {
                var item = manifest.PresetsOverlay;
                if (item == null) throw new InvalidOperationException("No presets overlay entry in manifest.");
                if (!MinVersionOk(item.MinLauncherVersion)) throw new InvalidOperationException("Please update the launcher first.");
                var bytes = DownloadVerified(item.Url, item.Sha256, MaxJsonBytes, 15000, cleanMirror);
                var doc = BuiltInAsiPresets.ValidateOverlayBytes(bytes);
                if (doc == null) throw new InvalidDataException("Preset overlay failed schema or INI validation.");
                AtomicWriteBytes(_presetsOverlayPath, bytes);
                if (!BuiltInAsiPresets.LoadOverlay(_presetsOverlayPath))
                    throw new InvalidDataException("Failed to activate preset overlay.");
                return "updated:" + BuiltInAsiPresets.GetAll().Length.ToString(CultureInfo.InvariantCulture);
            }

            if (target == "launcherOverrides")
            {
                if (recommendations == null) throw new InvalidOperationException("Recommendations service unavailable.");
                var item = manifest.LauncherOverrides;
                if (item == null) throw new InvalidOperationException("No proxy overrides entry in manifest.");
                if (!MinVersionOk(item.MinLauncherVersion)) throw new InvalidOperationException("Please update the launcher first.");
                var bytes = DownloadVerified(item.Url, item.Sha256, MaxJsonBytes, 15000, cleanMirror);
                return recommendations.ApplyOverridesPayload(bytes);
            }

            throw new ArgumentException("Unknown update target: " + target);
        }

        byte[] DownloadVerified(string url, string expectedSha256, int maxBytes, int timeoutMs, string cleanMirror)
        {
            if (string.IsNullOrEmpty(expectedSha256) || !Sha256Regex.IsMatch(expectedSha256))
                throw new InvalidDataException("Missing SHA-256 digest in manifest.");
            HttpFetchResult res;
            try
            {
                res = FetchHttps(url, "GET", maxBytes, timeoutMs, cleanMirror, "", true);
            }
            catch
            {
                if (string.IsNullOrEmpty(cleanMirror)) throw;
                // Fall back to direct GitHub if user's mirror fails.
                res = FetchHttps(url, "GET", maxBytes, timeoutMs, "", "", true);
            }
            if (res == null || res.StatusCode != 200 || res.Body == null)
                throw new InvalidDataException("Download failed.");
            var actual = Sha256Hex(res.Body);
            if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 verification failed.");
            return res.Body;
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
        }

        // Used exclusively by launcher-smoke.exe offline screenshot verification.
        internal void SeedPreviewStateForSmoke(string latestVersion, string summaryZh, string summaryEn, bool isPrerelease)
        {
            lock (_gate)
            {
                var rel = new UpdateManifestRelease
                {
                    Version = latestVersion,
                    Tag = "v" + latestVersion,
                    Url = CanonicalReleaseUrl("v" + latestVersion),
                    SummaryZh = summaryZh,
                    SummaryEn = summaryEn
                };
                _state = new UpdatesStateCache
                {
                    CheckedAt = NowUnix() - 180,
                    LastStatus = "ok",
                    LastError = "",
                    Manifest = new UpdateManifestDocument
                    {
                        Schema = 1,
                        Generated = "2026-12-01T19:00:00Z",
                        Launcher = new UpdateManifestLauncher
                        {
                            Stable = isPrerelease ? null : rel,
                            Prerelease = isPrerelease ? rel : null
                        },
                        OptiPatcher = new UpdateManifestBinaryItem
                        {
                            Version = "0.2.14",
                            Updated = "2026-12-02",
                            Url = "https://github.com/optiscaler/OptiPatcher/releases/download/v0.2.14/OptiPatcher.asi",
                            Sha256 = new string('a', 64),
                            MinLauncherVersion = "2.1.1-alpha4"
                        },
                        PresetsOverlay = new UpdateManifestDataItem
                        {
                            Revision = BuiltInAsiPresets.BaseRevision + 1,
                            ExtraCount = 2,
                            Updated = "2026-12-02",
                            Url = "https://raw.githubusercontent.com/" + RepoOwner + "/" + RepoName + "/" + ManifestBranch + "/assets/updates/presets-overlay.json",
                            Sha256 = new string('b', 64),
                            MinLauncherVersion = "2.1.1-alpha4"
                        },
                        LauncherOverrides = new UpdateManifestDataItem
                        {
                            Revision = ProxyRecommendations.EmbeddedOverrideRevision + 1,
                            Updated = "2026-12-02",
                            Url = "https://raw.githubusercontent.com/" + RepoOwner + "/" + RepoName + "/" + ManifestBranch + "/assets/compatibility/launcher-overrides.json",
                            Sha256 = new string('c', 64),
                            MinLauncherVersion = "2.1.1-alpha4"
                        }
                    }
                };
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _disposed = true;
                if (_activeRequest != null)
                {
                    try { _activeRequest.Abort(); } catch { }
                    _activeRequest = null;
                }
            }
        }
    }
}
