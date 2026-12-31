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
        [DataMember(Name = "redrt", EmitDefaultValue = false)] public UpdateManifestBinaryItem RedRt;
        [DataMember(Name = "optipatcher", EmitDefaultValue = false)] public UpdateManifestBinaryItem OptiPatcher;
        [DataMember(Name = "launcherOverrides", EmitDefaultValue = false)] public UpdateManifestDataItem LauncherOverrides;
        [DataMember(Name = "presetsOverlay", EmitDefaultValue = false)] public UpdateManifestDataItem PresetsOverlay;
        [DataMember(Name = "communityPresets", EmitDefaultValue = false)] internal CommunityPresetManifest CommunityPresets;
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
        [DataMember(Name = "win64FallbackUrl", EmitDefaultValue = false)] public string Win64FallbackUrl;
        [DataMember(Name = "win64FallbackSha256", EmitDefaultValue = false)] public string Win64FallbackSha256;
        [DataMember(Name = "win32Url", EmitDefaultValue = false)] public string Win32Url;
        [DataMember(Name = "win32Sha256", EmitDefaultValue = false)] public string Win32Sha256;
        [DataMember(Name = "releaseUrl", EmitDefaultValue = false)] public string ReleaseUrl;
        [DataMember(Name = "minLauncherVersion", EmitDefaultValue = false)] public string MinLauncherVersion;
        [DataMember(Name = "source", EmitDefaultValue = false)] public string Source;
    }

    [DataContract]
    public sealed class UpdateManifestBinaryItem
    {
        [DataMember(Name = "version", EmitDefaultValue = false)] public string Version;
        [DataMember(Name = "layoutSchema", EmitDefaultValue = false)] public int LayoutSchema;
        [DataMember(Name = "updated", EmitDefaultValue = false)] public string Updated;
        [DataMember(Name = "url", EmitDefaultValue = false)] public string Url;
        [DataMember(Name = "sha256", EmitDefaultValue = false)] public string Sha256;
        [DataMember(Name = "url7z", EmitDefaultValue = false)] public string Url7z;
        [DataMember(Name = "sha256_7z", EmitDefaultValue = false)] public string Sha256_7z;
        [DataMember(Name = "minLauncherVersion", EmitDefaultValue = false)] public string MinLauncherVersion;
        [DataMember(Name = "source", EmitDefaultValue = false)] public string Source;
    }

    [DataContract]
    sealed class GitHubReleaseDto
    {
        [DataMember(Name = "tag_name")] public string TagName = null;
        [DataMember(Name = "draft")] public bool Draft = false;
        [DataMember(Name = "prerelease")] public bool Prerelease = false;
        [DataMember(Name = "published_at")] public string PublishedAt = null;
        [DataMember(Name = "updated_at")] public string UpdatedAt = null;
        [DataMember(Name = "assets")] public GitHubAssetDto[] Assets = null;
    }

    [DataContract]
    sealed class GitHubAssetDto
    {
        [DataMember(Name = "name")] public string Name = null;
        [DataMember(Name = "browser_download_url")] public string BrowserDownloadUrl = null;
        [DataMember(Name = "digest")] public string Digest = null;
        [DataMember(Name = "updated_at")] public string UpdatedAt = null;
    }

    [DataContract]
    sealed class GitLabReleaseDto
    {
        [DataMember(Name = "tag_name")] public string TagName = null;
        [DataMember(Name = "released_at")] public string ReleasedAt = null;
        [DataMember(Name = "assets")] public GitLabAssetsDto Assets = null;
    }

    [DataContract]
    sealed class GitLabAssetsDto
    {
        [DataMember(Name = "links")] public GitLabLinkDto[] Links = null;
    }

    [DataContract]
    sealed class GitLabLinkDto
    {
        [DataMember(Name = "name")] public string Name = null;
        [DataMember(Name = "url")] public string Url = null;
        [DataMember(Name = "direct_asset_url")] public string DirectAssetUrl = null;
    }

    public sealed class DirectAssetCandidate
    {
        public string Name;
        public string Url;
        public string Sha256;
    }

    public sealed class SelectedDlssnrWinAssets
    {
        public string Url64;
        public string Sha64;
        public DirectAssetCandidate Fallback64;
        public string Url32;
        public string Sha32;
        public bool IsSlim;
    }

    [DataContract]
    public sealed class BundledVersionsDoc
    {
        [DataMember(Name = "dlssnr", EmitDefaultValue = false)] public string Dlssnr;
        [DataMember(Name = "openrr", EmitDefaultValue = false)] public string OpenRr;
        [DataMember(Name = "opensr", EmitDefaultValue = false)] public string OpenSr;
        [DataMember(Name = "cameraFilters", EmitDefaultValue = false)] public string CameraFilters;
        [DataMember(Name = "rtxRemixMc", EmitDefaultValue = false)] public string RtxRemixMc;
        [DataMember(Name = "redrt", EmitDefaultValue = false)] public string RedRt;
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
        [DataMember(Name = "manifestLauncherVersion", EmitDefaultValue = false)] public string ManifestLauncherVersion;
        [DataMember(Name = "optiPatcherEtag", EmitDefaultValue = false)] public string OptiPatcherEtag;
        [DataMember(Name = "optiPatcherLive", EmitDefaultValue = false)] public UpdateManifestBinaryItem OptiPatcherLive;
        [DataMember(Name = "directMetadata", EmitDefaultValue = false)] public bool DirectMetadata;
        [DataMember(Name = "fallbackStableTag", EmitDefaultValue = false)] public string FallbackStableTag;
        [DataMember(Name = "sourceManifestUrl", EmitDefaultValue = false)] public string SourceManifestUrl;
        [DataMember(Name = "sourceDlssnr", EmitDefaultValue = false)] public string SourceDlssnr;
        [DataMember(Name = "sourceCameraFilters", EmitDefaultValue = false)] public string SourceCameraFilters;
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
    sealed class PackageSignaturesDocument
    {
        [DataMember(Name = "binaries")] public PackageSignatureEntry[] Binaries = null;
    }

    [DataContract]
    sealed class PackageSignatureEntry
    {
        [DataMember(Name = "file")] public string File = null;
        [DataMember(Name = "inputSha256")] public string InputSha256 = null;
        [DataMember(Name = "signedSha256")] public string SignedSha256 = null;
    }

    [DataContract]
    public sealed class ActiveComponentPointer
    {
        [DataMember(Name = "dir", EmitDefaultValue = false)] public string Dir;
        [DataMember(Name = "version", EmitDefaultValue = false)] public string Version;
        [DataMember(Name = "sha256", EmitDefaultValue = false)] public string Sha256;
        [DataMember(Name = "updated", EmitDefaultValue = false)] public string Updated;
        [DataMember(Name = "installedAt", EmitDefaultValue = false)] public long InstalledAt;
        [DataMember(Name = "layoutSchema", EmitDefaultValue = false)] public int LayoutSchema;
        [DataMember(Name = "source", EmitDefaultValue = false)] public string Source;
        [DataMember(Name = "bundledAtInstall", EmitDefaultValue = false)] public string BundledAtInstall;
    }

    public sealed class UpdateProxyConfig
    {
        public string Mode; // system, direct, http, https, socks4, socks5
        public string Host;
        public int Port;
    }

    public sealed class UpdateStatusSnapshot
    {
        internal CommunityPresetManifest CommunityPresets;
        public string CurrentVersion;
        public long CheckedAt;
        public string State; // idle, ok, offline, error
        public string Error;
        public string ConfiguredManifestUrl;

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
        public string DlssnrConfiguredSource;
        public string DlssnrActiveSource;
        public string DlssnrSourceError;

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
        public string CameraFiltersConfiguredSource;
        public string CameraFiltersActiveSource;
        public string CameraFiltersSourceError;

        public bool RtxMcHasOverride;
        public bool RtxMcUpdateAvailable;
        public bool RtxMcCompatible;
        public string RtxMcBundledVersion;
        public string RtxMcActiveVersion;
        public string RtxMcRemoteVersion;

        public bool RedRtPresent;
        public bool RedRtHasOverride;
        public bool RedRtUpdateAvailable;
        public bool RedRtCompatible;
        public string RedRtBundledVersion;
        public string RedRtActiveVersion;
        public string RedRtRemoteVersion;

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
        public const string FutureRepoName = "RedOtter";
        public const string ManifestBranch = "v2.0";
        public const string ManifestUrl = "https://raw.githubusercontent.com/" + RepoOwner + "/" + RepoName + "/" + ManifestBranch + "/assets/updates/manifest.json";
        public const string AltManifestUrl = "https://raw.githubusercontent.com/" + RepoOwner + "/" + FutureRepoName + "/" + ManifestBranch + "/assets/updates/manifest.json";
        public const string ReleasesLatestUrl = "https://github.com/" + RepoOwner + "/" + RepoName + "/releases/latest";
        public const string ReleasesPageUrl = "https://github.com/" + RepoOwner + "/" + RepoName + "/releases";
        static readonly string[] AllowedLauncherRepoNames = new[] { RepoName, FutureRepoName };
        static readonly string[] AllowedLauncherArchiveSuffixes = new[]
        {
            "/OptiScalerNR-Launcher-Update-Windows.zip",
            "/RedOtter-Launcher-Update-Windows.zip"
        };
        public const string DlssnrGitLabPresetUrl = "https://gitlab.com/mochizuki0323/DLSSNR-AMD";
        public const string CameraFiltersUpstreamUrl = "https://github.com/D-PhoebeFOX/CameraFilters";
        public const string CameraFiltersForkUrl = "https://github.com/TheAutomatic/CameraFilters";
        public const string OptiPatcherRollingUrl = "https://github.com/optiscaler/OptiPatcher/releases/download/rolling/OptiPatcher.asi";
        public const string OptiPatcherRollingApiUrl = "https://api.github.com/repos/optiscaler/OptiPatcher/releases/tags/rolling";
        public const string OptiPatcherLiveSourceTag = "github-rolling";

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
            @"CC_(?:SMALL_FP8|SMALL_FP8_EXPERIMENTAL|SMALL_FP8_OPTIMIZED|SMALL_FP8_OPTIMIZED_RDNA4|SMALL_FP8_OPTIMIZED_INT4|SMALL_FP8_OPTIMIZED_INT4_SINK|" +
            @"SILVER_AARDWOLD|SILVER_AARDWOLD_OPTIMIZED|SILVER_AARDWOLD_OPTIMIZED_RDNA4|SILVER_AARDWOLD_OPTIMIZED_INT4)\.bin|pipeline\.cache|version\.dll|dlssnr_on_amd_setup\.exe)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

        const string PrimaryLauncherExeName = "RedOtter.exe";
        const string LegacyLauncherExeName = "OptiScalerNRLauncher.exe";
        const string MigratedFromLegacyVariable = "REDOTTER_MIGRATED_FROM_LEGACY";
        const string LegacyExeCleanupVariable = "REDOTTER_CLEANUP_LEGACY_EXE";
        const string LegacyPidCleanupVariable = "REDOTTER_CLEANUP_LEGACY_PID";
        const string LegacyShaCleanupVariable = "REDOTTER_CLEANUP_LEGACY_SHA";

        static readonly HashSet<string> LauncherUpdateAllowlist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            PrimaryLauncherExeName,
            LegacyLauncherExeName,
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

        static readonly HashSet<string> TrustedForgeHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "github.com",
            "api.github.com",
            "raw.githubusercontent.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com",
            "github-releases.githubusercontent.com",
            "codeload.github.com",
            "gitlab.com",
            "codeberg.org"
        };

        static readonly Regex ForgeRepoUrlRegex = new Regex(
            @"^https://(github\.com|gitlab\.com)/([A-Za-z0-9._-]+(?:/[A-Za-z0-9._-]+)+?)(?:\.git)?/?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

        static readonly string[] BlockedHostSuffixes = new[] { ".local", ".internal", ".lan", ".home", ".arpa", ".localhost" };
        static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        static LauncherUpdateManager()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; }
            catch { }
            try
            {
                AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
                AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            }
            catch { }
        }

        readonly object _gate = new object();
        readonly object _checkGate = new object();
        readonly string _updatesDir;
        readonly string _legacyUpdatesDir;
        readonly string _statePath;
        readonly string _optiPatcherPath;
        readonly string _optiPatcherMetaPath;
        readonly string _presetsOverlayPath;
        readonly string _openRrRoot;
        readonly string _openSrRoot;
        readonly string _cameraFiltersRoot;
        readonly string _dlssnrRoot;
        readonly string _rtxMcRoot;
        readonly string _redRtRoot;
        readonly string _currentVersion;
        UpdatesStateCache _state;
        string _packageRoot;
        string _bundledCachePath;
        DateTime _bundledCacheWriteUtc;
        BundledVersionsDoc _bundledCacheDoc;
        string _customManifestUrl = "";
        string _dlssnrSource = "";
        string _cameraFiltersSource = "";
        string _dlssnrSourceError = "";
        string _cameraFiltersSourceError = "";
        HttpWebRequest _activeRequest;
        readonly HashSet<TcpClient> _activeTunnels = new HashSet<TcpClient>();
        bool _disposed;

        public LauncherUpdateManager(string settingsDir, string currentVersion)
            : this(settingsDir, currentVersion, null)
        {
        }

        public LauncherUpdateManager(string updatesBaseDir, string currentVersion, string legacyUpdatesDir)
        {
            _updatesDir = Path.Combine(updatesBaseDir, "updates");
            _legacyUpdatesDir = string.IsNullOrWhiteSpace(legacyUpdatesDir) ? null : legacyUpdatesDir.Trim();
            _statePath = Path.Combine(_updatesDir, "updates-state.json");
            _optiPatcherPath = Path.Combine(_updatesDir, "OptiPatcher.asi");
            _optiPatcherMetaPath = Path.Combine(_updatesDir, "OptiPatcher.meta.json");
            _presetsOverlayPath = Path.Combine(_updatesDir, "presets-overlay.json");
            _openRrRoot = Path.Combine(_updatesDir, "openrr");
            _openSrRoot = Path.Combine(_updatesDir, "opensr");
            _cameraFiltersRoot = Path.Combine(_updatesDir, "camera-filters");
            _dlssnrRoot = Path.Combine(_updatesDir, "dlssnr");
            _rtxMcRoot = Path.Combine(_updatesDir, "rtx-remix-mc");
            _redRtRoot = Path.Combine(_updatesDir, "redrt");
            _currentVersion = (currentVersion ?? "").Trim().TrimStart('v', 'V');
            _state = LoadState();
        }

        public string UpdatesDir { get { return _updatesDir; } }
        public string LegacyUpdatesDir { get { return _legacyUpdatesDir; } }
        public string OptiPatcherCachePath { get { return _optiPatcherPath; } }
        public string PresetsOverlayCachePath { get { return _presetsOverlayPath; } }

        public bool IsUpdatesDirWritable()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(_updatesDir)) return false;
                if (Directory.Exists(_updatesDir))
                    return !IsReparsePoint(_updatesDir) && IsDirWritable(_updatesDir);
                var parent = Path.GetDirectoryName(_updatesDir);
                return !string.IsNullOrEmpty(parent) && Directory.Exists(parent) && !IsReparsePoint(parent) && IsDirWritable(parent);
            }
            catch { return false; }
        }

        void EnsureUpdatesDirWritable()
        {
            if (!IsUpdatesDirWritable())
                throw new UnauthorizedAccessException("UPDATES_DIR_READONLY");
        }

        public void SetUpdateSources(string manifestUrl, string dlssnrSource, string cameraFiltersSource)
        {
            var nextManifest = SanitizeManifestUrl(manifestUrl);
            var nextDlssnr = SanitizeComponentSource("dlssnr", dlssnrSource);
            var nextCf = SanitizeComponentSource("cameraFilters", cameraFiltersSource);
            lock (_gate)
            {
                if (_state == null) _state = new UpdatesStateCache();
                var prevManifest = _state.SourceManifestUrl ?? "";
                var prevDnr = _state.SourceDlssnr ?? "";
                var prevCf = _state.SourceCameraFilters ?? "";
                var manifestChanged = !string.Equals(prevManifest, nextManifest, StringComparison.OrdinalIgnoreCase);
                var dnrChanged = !string.Equals(prevDnr, nextDlssnr, StringComparison.OrdinalIgnoreCase);
                var cfChanged = !string.Equals(prevCf, nextCf, StringComparison.OrdinalIgnoreCase);
                _customManifestUrl = nextManifest;
                _dlssnrSource = nextDlssnr;
                _cameraFiltersSource = nextCf;
                if (manifestChanged)
                {
                    _state.Manifest = null;
                    _state.FallbackStableTag = "";
                    _state.OptiPatcherEtag = "";
                    _state.OptiPatcherLive = null;
                    _dlssnrSourceError = "";
                    _cameraFiltersSourceError = "";
                }
                if (dnrChanged) _dlssnrSourceError = "";
                if (cfChanged) _cameraFiltersSourceError = "";
                if (manifestChanged || dnrChanged || cfChanged)
                {
                    _state.ManifestEtag = "";
                    _state.CheckedAt = 0;
                    _state.SourceManifestUrl = nextManifest;
                    _state.SourceDlssnr = nextDlssnr;
                    _state.SourceCameraFilters = nextCf;
                    SaveState();
                }
            }
        }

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
            if (string.Equals(component, "redrt", StringComparison.OrdinalIgnoreCase))
                return doc != null && !string.IsNullOrWhiteSpace(doc.RedRt) ? doc.RedRt.Trim() : BundledVersions.RedRt;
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

        const string StartupEventVariable = "OPTISCALER_NR_UPDATE_STARTUP_EVENT";

        static string QuoteWindowsArg(string arg)
        {
            if (arg == null) return "\"\"";
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0) return arg;
            var sb = new StringBuilder();
            sb.Append('"');
            var backslashes = 0;
            for (var i = 0; i < arg.Length; i++)
            {
                var c = arg[i];
                if (c == '\\')
                {
                    backslashes++;
                }
                else if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0) { sb.Append('\\', backslashes); backslashes = 0; }
                    sb.Append(c);
                }
            }
            if (backslashes > 0) sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        static string JoinWindowsArgs(string[] args)
        {
            if (args == null || args.Length == 0) return "";
            var parts = new string[args.Length];
            for (var i = 0; i < args.Length; i++) parts[i] = QuoteWindowsArg(args[i]);
            return string.Join(" ", parts);
        }

        static bool TryDeleteFileWithRetries(string path, int attempts, int delayMs)
        {
            if (string.IsNullOrEmpty(path)) return true;
            for (var i = 0; i < attempts; i++)
            {
                try
                {
                    if (!File.Exists(path)) return true;
                    if (IsReparsePoint(path)) return false;
                    File.Delete(path);
                    return true;
                }
                catch { }
                if (i + 1 < attempts) Thread.Sleep(delayMs);
            }
            return !File.Exists(path);
        }

        static string ReadExeVersion(string path)
        {
            try
            {
                var vi = FileVersionInfo.GetVersionInfo(path);
                if (!string.IsNullOrEmpty(vi.ProductVersion)) return vi.ProductVersion.Trim();
                if (!string.IsNullOrEmpty(vi.FileVersion)) return vi.FileVersion.Trim();
            }
            catch { }
            return "";
        }

        internal static bool ShouldOverwriteTargetExe(string currentExe, string targetExe, out string currentSha)
        {
            currentSha = Sha256Hex(File.ReadAllBytes(currentExe));
            if (!File.Exists(targetExe)) return true;
            if (!IsValidPeFile(targetExe, true, false, MaxLauncherArchiveBytes)) return true;
            try
            {
                var dstSha = Sha256Hex(File.ReadAllBytes(targetExe));
                if (string.Equals(currentSha, dstSha, StringComparison.OrdinalIgnoreCase)) return false;
            }
            catch { return false; }

            var curVer = ReadExeVersion(currentExe);
            var dstVer = ReadExeVersion(targetExe);
            var cmp = CompareVersions(curVer, dstVer);
            // Only overwrite an existing valid RedOtter.exe when the migrating binary is strictly newer;
            // otherwise preserve the existing target and hand off execution to it.
            return cmp.HasValue && cmp.Value > 0;
        }

        public static bool TryMigrateLegacyExeName(string[] args)
        {
            try
            {
                if (string.Equals(Environment.GetEnvironmentVariable(MigratedFromLegacyVariable), "1", StringComparison.Ordinal))
                    return false;
                var currentExe = Process.GetCurrentProcess().MainModule.FileName;
                if (string.IsNullOrEmpty(currentExe) || !File.Exists(currentExe) || IsReparsePoint(currentExe))
                    return false;
                if (!string.Equals(Path.GetFileName(currentExe), LegacyLauncherExeName, StringComparison.OrdinalIgnoreCase))
                    return false;
                var installDir = Path.GetDirectoryName(currentExe);
                if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir) || IsReparsePoint(installDir))
                    return false;

                var targetExe = Path.Combine(installDir, PrimaryLauncherExeName);
                if (File.Exists(targetExe) && IsReparsePoint(targetExe)) return false;

                var targetExistedBefore = File.Exists(targetExe);
                string currentSha;
                var needWrite = ShouldOverwriteTargetExe(currentExe, targetExe, out currentSha);
                var wroteTarget = false;

                if (needWrite)
                {
                    var tok = Guid.NewGuid().ToString("N").Substring(0, 8);
                    var tempExe = Path.Combine(installDir, ".redotter-migrate-" + tok + ".exe");
                    var targetBackup = Path.Combine(installDir, ".redotter-migrate-bak-" + tok + ".exe");
                    try
                    {
                        File.Copy(currentExe, tempExe, true);
                        if (File.Exists(targetExe))
                        {
                            File.Replace(tempExe, targetExe, targetBackup);
                            TryDeleteFileWithRetries(targetBackup, 3, 100);
                        }
                        else
                        {
                            RetryFileMove(tempExe, targetExe);
                        }
                        wroteTarget = true;
                    }
                    catch
                    {
                        try { if (File.Exists(tempExe)) File.Delete(tempExe); } catch { }
                        return false;
                    }
                }

                var startupEvent = Environment.GetEnvironmentVariable(StartupEventVariable);
                var info = new ProcessStartInfo(targetExe)
                {
                    Arguments = JoinWindowsArgs(args),
                    WorkingDirectory = installDir,
                    UseShellExecute = false
                };
                info.EnvironmentVariables[MigratedFromLegacyVariable] = "1";
                info.EnvironmentVariables[LegacyExeCleanupVariable] = currentExe;
                info.EnvironmentVariables[LegacyPidCleanupVariable] = Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture);
                info.EnvironmentVariables[LegacyShaCleanupVariable] = currentSha;

                using (var child = Process.Start(info))
                {
                    if (child == null)
                    {
                        if (!targetExistedBefore && wroteTarget) TryDeleteFileWithRetries(targetExe, 5, 100);
                        return false;
                    }
                    if (!string.IsNullOrEmpty(startupEvent))
                    {
                        try
                        {
                            using (var started = EventWaitHandle.OpenExisting(startupEvent))
                            {
                                var sw = Stopwatch.StartNew();
                                while (!started.WaitOne(100))
                                {
                                    if (child.HasExited || sw.Elapsed.TotalSeconds >= 25)
                                    {
                                        try
                                        {
                                            if (!child.HasExited) child.Kill();
                                            child.WaitForExit(3000);
                                        }
                                        catch { }
                                        if (!targetExistedBefore && wroteTarget) TryDeleteFileWithRetries(targetExe, 5, 100);
                                        return false;
                                    }
                                }
                                return true;
                            }
                        }
                        catch
                        {
                            try
                            {
                                if (!child.HasExited) child.Kill();
                                child.WaitForExit(3000);
                            }
                            catch { }
                            if (!targetExistedBefore && wroteTarget) TryDeleteFileWithRetries(targetExe, 5, 100);
                            return false;
                        }
                    }
                    // Plain launch (no self-update handshake): give child a brief moment to fail fast.
                    if (child.WaitForExit(150) && child.ExitCode != 0)
                    {
                        if (!targetExistedBefore && wroteTarget) TryDeleteFileWithRetries(targetExe, 5, 100);
                        return false;
                    }
                    return true;
                }
            }
            catch { return false; }
        }

        internal static void CleanupLauncherUpdateArtifacts(string currentExe, string legacyExe, int legacyPid, string expectedLegacySha, bool waitForMutex)
        {
            try
            {
                if (legacyPid > 0)
                {
                    try
                    {
                        using (var p = Process.GetProcessById(legacyPid))
                        {
                            if (!p.HasExited) p.WaitForExit(10000);
                        }
                    }
                    catch { }
                }

                if (string.IsNullOrEmpty(currentExe)) return;
                var installDir = Path.GetDirectoryName(currentExe);
                if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir) || IsReparsePoint(installDir)) return;

                var dirHash = Sha256Hex(Encoding.UTF8.GetBytes(Path.GetFullPath(installDir).ToLowerInvariant())).Substring(0, 8);
                bool createdNew;
                using (var mutex = new Mutex(false, @"Local\OptiScalerNRLauncher_Update_" + dirHash, out createdNew))
                {
                    var acquired = false;
                    try
                    {
                        acquired = mutex.WaitOne(waitForMutex ? 10000 : 0);
                    }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) return;
                    try
                    {
                        if (Directory.GetDirectories(installDir, ".update-backup-*").Length == 0)
                        {
                            if (!string.IsNullOrEmpty(legacyExe) && !string.IsNullOrEmpty(expectedLegacySha))
                            {
                                try
                                {
                                    var fullInstall = Path.GetFullPath(installDir).TrimEnd('\\', '/');
                                    var fullLegacyDir = Path.GetFullPath(Path.GetDirectoryName(legacyExe) ?? "").TrimEnd('\\', '/');
                                    if (string.Equals(fullInstall, fullLegacyDir, StringComparison.OrdinalIgnoreCase) &&
                                        string.Equals(Path.GetFileName(legacyExe), LegacyLauncherExeName, StringComparison.OrdinalIgnoreCase) &&
                                        !string.Equals(Path.GetFullPath(legacyExe), Path.GetFullPath(currentExe), StringComparison.OrdinalIgnoreCase) &&
                                        File.Exists(legacyExe) && !IsReparsePoint(legacyExe))
                                    {
                                        var actualSha = Sha256Hex(File.ReadAllBytes(legacyExe));
                                        if (string.Equals(actualSha, expectedLegacySha, StringComparison.OrdinalIgnoreCase))
                                            TryDeleteFileWithRetries(legacyExe, 25, 150);
                                    }
                                }
                                catch { }
                            }

                            var retries = waitForMutex ? 25 : 2;
                            TryDeleteFileWithRetries(currentExe + ".old", retries, 200);
                            TryDeleteFileWithRetries(Path.Combine(installDir, LegacyLauncherExeName + ".old"), retries, 200);
                            TryDeleteFileWithRetries(Path.Combine(installDir, PrimaryLauncherExeName + ".old"), retries, 200);
                        }
                        foreach (var leftover in Directory.GetFiles(installDir, ".redotter-migrate-*.exe"))
                        {
                            TryDeleteFileWithRetries(leftover, 2, 100);
                        }
                        foreach (var sub in Directory.GetDirectories(installDir, ".update-stage-*"))
                        {
                            string unusedErr;
                            SafeDeleteDirectory(sub, out unusedErr);
                        }
                    }
                    finally
                    {
                        try { mutex.ReleaseMutex(); } catch { }
                    }
                }
            }
            catch { }
        }

        public static void ConfirmLauncherStarted()
        {
            var eventName = Environment.GetEnvironmentVariable(StartupEventVariable);
            var legacyExe = Environment.GetEnvironmentVariable(LegacyExeCleanupVariable);
            var legacyPidRaw = Environment.GetEnvironmentVariable(LegacyPidCleanupVariable);
            var legacySha = Environment.GetEnvironmentVariable(LegacyShaCleanupVariable);
            Environment.SetEnvironmentVariable(StartupEventVariable, null);
            Environment.SetEnvironmentVariable(LegacyExeCleanupVariable, null);
            Environment.SetEnvironmentVariable(LegacyPidCleanupVariable, null);
            Environment.SetEnvironmentVariable(LegacyShaCleanupVariable, null);
            Environment.SetEnvironmentVariable(MigratedFromLegacyVariable, null);

            if (!string.IsNullOrEmpty(eventName))
            {
                try { using (var started = EventWaitHandle.OpenExisting(eventName)) started.Set(); }
                catch (WaitHandleCannotBeOpenedException) { }
            }

            string exe = null;
            try { exe = Process.GetCurrentProcess().MainModule.FileName; } catch { }
            int legacyPid = 0;
            if (!string.IsNullOrEmpty(legacyPidRaw))
                int.TryParse(legacyPidRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out legacyPid);

            var fromHandoff = !string.IsNullOrEmpty(eventName) || !string.IsNullOrEmpty(legacyExe);
            if (fromHandoff)
            {
                var bg = new Thread((ThreadStart)delegate { CleanupLauncherUpdateArtifacts(exe, legacyExe, legacyPid, legacySha, true); });
                bg.IsBackground = true;
                bg.Name = "RedOtter.LegacyExeCleanup";
                bg.Start();
            }
            else
            {
                CleanupLauncherUpdateArtifacts(exe, null, 0, null, false);
            }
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

        static bool HasDotDotPathSegment(string rawUrl)
        {
            if (string.IsNullOrEmpty(rawUrl)) return false;
            var schemeEnd = rawUrl.IndexOf("://", StringComparison.Ordinal);
            var start = schemeEnd >= 0 ? rawUrl.IndexOf('/', schemeEnd + 3) : 0;
            if (start < 0) return false;
            var end = rawUrl.IndexOfAny(new[] { '?', '#' }, start);
            var path = end >= 0 ? rawUrl.Substring(start, end - start) : rawUrl.Substring(start);
            var segs = path.Split('/');
            for (var i = 0; i < segs.Length; i++)
                if (segs[i] == "..") return true;
            return false;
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
            if (HasDotDotPathSegment(s) || uri.AbsolutePath.IndexOf("/..", StringComparison.Ordinal) >= 0 || uri.AbsolutePath.IndexOf("../", StringComparison.Ordinal) >= 0)
                throw new ArgumentException("Mirror path cannot contain '..'.");
            var normalized = uri.GetLeftPart(UriPartial.Path);
            if (!normalized.EndsWith("/", StringComparison.Ordinal)) normalized += "/";
            return normalized;
        }

        public static string SanitizeManifestUrl(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var s = raw.Trim();
            if (s.Length > 512) throw new ArgumentException("Manifest URL is too long (max 512 chars).");
            for (var i = 0; i < s.Length; i++)
            {
                var ch = s[i];
                if (ch <= 0x20 || ch == 0x7F || ch == '\\')
                    throw new ArgumentException("Manifest URL contains invalid characters.");
            }
            Uri uri;
            if (!Uri.TryCreate(s, UriKind.Absolute, out uri))
                throw new ArgumentException("Manifest URL is not valid.");
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Manifest URL must use https://.");
            if (!string.IsNullOrEmpty(uri.UserInfo))
                throw new ArgumentException("Manifest URL must not contain credentials.");
            if (IsBlockedHost(uri.Host, false))
                throw new ArgumentException("Manifest host cannot be localhost or a private/internal IP.");
            if (HasDotDotPathSegment(s) || uri.AbsolutePath.IndexOf("/..", StringComparison.Ordinal) >= 0 || uri.AbsolutePath.IndexOf("../", StringComparison.Ordinal) >= 0)
                throw new ArgumentException("Manifest path cannot contain '..'.");
            return uri.AbsoluteUri;
        }

        public static string SanitizeComponentSource(string component, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var s = raw.Trim();
            if (string.Equals(s, "default", StringComparison.OrdinalIgnoreCase)) return "";
            if (string.Equals(component, "dlssnr", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(s, "gitlab", StringComparison.OrdinalIgnoreCase)) return "gitlab";
            }
            else if (string.Equals(component, "cameraFilters", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(s, "upstream", StringComparison.OrdinalIgnoreCase)) return "upstream";
                // Backward-compat: legacy saved preset "theautomatic" migrates cleanly to its custom URL.
                if (string.Equals(s, "theautomatic", StringComparison.OrdinalIgnoreCase)) return CameraFiltersForkUrl;
            }
            else
            {
                throw new ArgumentException("Component does not support custom update sources: " + component);
            }

            if (s.Length > 200) throw new ArgumentException("Repository URL is too long (max 200 chars).");
            for (var i = 0; i < s.Length; i++)
            {
                var ch = s[i];
                if (ch <= 0x20 || ch == 0x7F || ch == '?' || ch == '#' || ch == '@' || ch == '\\')
                    throw new ArgumentException("Repository URL contains invalid characters.");
            }
            var m = ForgeRepoUrlRegex.Match(s);
            if (!m.Success)
                throw new ArgumentException("Source must be a GitHub or GitLab repository https:// URL.");
            var host = m.Groups[1].Value.ToLowerInvariant();
            var repoPath = m.Groups[2].Value.Trim('/');
            if (repoPath.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                repoPath = repoPath.Substring(0, repoPath.Length - 4).Trim('/');
            if (repoPath.IndexOf("..", StringComparison.Ordinal) >= 0 || repoPath.IndexOf("//", StringComparison.Ordinal) >= 0)
                throw new ArgumentException("Repository path is invalid.");
            var segs = repoPath.Split('/');
            if (host == "github.com" && segs.Length != 2)
                throw new ArgumentException("GitHub source URL must be https://github.com/<owner>/<repo>.");
            if (segs.Length < 2)
                throw new ArgumentException("Repository URL must include owner and project.");
            for (var i = 0; i < segs.Length; i++)
            {
                if (segs[i].Length == 0 || segs[i][0] == '.' || segs[i] == "-")
                    throw new ArgumentException("Repository path segment is invalid.");
            }
            var canonical = "https://" + host + "/" + repoPath;
            if (string.Equals(component, "dlssnr", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(canonical, DlssnrGitLabPresetUrl, StringComparison.OrdinalIgnoreCase))
                return "gitlab";
            if (string.Equals(component, "cameraFilters", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(canonical, CameraFiltersUpstreamUrl, StringComparison.OrdinalIgnoreCase)) return "upstream";
            }
            return canonical;
        }

        public static string ResolveComponentRepoUrl(string component, string configuredSource)
        {
            if (string.IsNullOrWhiteSpace(configuredSource)) return "";
            if (string.Equals(component, "dlssnr", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(configuredSource, "gitlab", StringComparison.OrdinalIgnoreCase))
                return DlssnrGitLabPresetUrl;
            if (string.Equals(component, "cameraFilters", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(configuredSource, "upstream", StringComparison.OrdinalIgnoreCase)) return CameraFiltersUpstreamUrl;
                if (string.Equals(configuredSource, "theautomatic", StringComparison.OrdinalIgnoreCase)) return CameraFiltersForkUrl;
            }
            return configuredSource;
        }

        public static SelectedDlssnrWinAssets SelectDlssnrWinAssets(DirectAssetCandidate[] assets)
        {
            if (assets == null || assets.Length == 0) return null;
            DirectAssetCandidate redOtterSlim64 = null, legacySlim64 = null, full64 = null, fallback32 = null;
            for (var i = 0; i < assets.Length; i++)
            {
                var a = assets[i];
                if (a == null || string.IsNullOrWhiteSpace(a.Name) || string.IsNullOrWhiteSpace(a.Url)) continue;
                var n = a.Name.Trim().ToLowerInvariant();
                if (!n.EndsWith(".zip", StringComparison.Ordinal)) continue;
                if (n.IndexOf("lang-cjk", StringComparison.Ordinal) >= 0 || n.IndexOf("linux", StringComparison.Ordinal) >= 0 || n.IndexOf("optiscaler", StringComparison.Ordinal) >= 0) continue;

                var isRedOtterSlim = n.StartsWith("redotter-dlssnr-win64-", StringComparison.Ordinal);
                var has64 = isRedOtterSlim || n.IndexOf("x86_64", StringComparison.Ordinal) >= 0 || n.IndexOf("win64", StringComparison.Ordinal) >= 0 || n.IndexOf("amd64", StringComparison.Ordinal) >= 0;
                var has32 = n.IndexOf("i686", StringComparison.Ordinal) >= 0 || n.IndexOf("win32", StringComparison.Ordinal) >= 0;
                if (has64 && !has32)
                {
                    if (isRedOtterSlim)
                    {
                        if (redOtterSlim64 == null) redOtterSlim64 = a;
                    }
                    else if (n.IndexOf("launcher", StringComparison.Ordinal) >= 0)
                    {
                        if (legacySlim64 == null) legacySlim64 = a;
                    }
                    else if (n.IndexOf("windows", StringComparison.Ordinal) >= 0 || n.IndexOf("dlssnr", StringComparison.Ordinal) >= 0)
                    {
                        if (full64 == null) full64 = a;
                    }
                    else if (full64 == null)
                    {
                        full64 = a;
                    }
                }
                else if (has32 && !has64)
                {
                    if (fallback32 == null) fallback32 = a;
                }
            }
            var slim64 = redOtterSlim64 ?? legacySlim64;
            var chosen64 = slim64 ?? full64;
            if (chosen64 == null) return null;
            return new SelectedDlssnrWinAssets
            {
                Url64 = chosen64.Url,
                Sha64 = !string.IsNullOrEmpty(chosen64.Sha256) ? chosen64.Sha256.ToLowerInvariant() : "",
                Fallback64 = slim64 != null ? full64 : null,
                Url32 = fallback32 != null ? fallback32.Url : null,
                Sha32 = fallback32 != null && !string.IsNullOrEmpty(fallback32.Sha256) ? fallback32.Sha256.ToLowerInvariant() : "",
                IsSlim = slim64 != null
            };
        }

        public static DirectAssetCandidate SelectCameraFiltersWinAsset(DirectAssetCandidate[] assets)
        {
            return SelectCameraFiltersWinAssetByExt(assets, ".zip");
        }

        public static DirectAssetCandidate SelectCameraFiltersWin7zAsset(DirectAssetCandidate[] assets)
        {
            return SelectCameraFiltersWinAssetByExt(assets, ".7z");
        }

        static DirectAssetCandidate SelectCameraFiltersWinAssetByExt(DirectAssetCandidate[] assets, string ext)
        {
            if (assets == null || assets.Length == 0) return null;
            DirectAssetCandidate preferred = null, named = null, soleMatch = null;
            var matchCount = 0;
            for (var i = 0; i < assets.Length; i++)
            {
                var a = assets[i];
                if (a == null || string.IsNullOrWhiteSpace(a.Name) || string.IsNullOrWhiteSpace(a.Url)) continue;
                var n = a.Name.Trim().ToLowerInvariant();
                if (!n.EndsWith(ext, StringComparison.Ordinal)) continue;
                if (n.IndexOf("linux", StringComparison.Ordinal) >= 0 || n.IndexOf("source", StringComparison.Ordinal) >= 0) continue;
                matchCount++;
                soleMatch = a;
                if (n.IndexOf("camerafilters", StringComparison.Ordinal) >= 0)
                {
                    if (named == null) named = a;
                    if (n.IndexOf("win64", StringComparison.Ordinal) >= 0 || n.IndexOf("x64", StringComparison.Ordinal) >= 0 || n.IndexOf("optiscaler", StringComparison.Ordinal) >= 0)
                    {
                        if (preferred == null) preferred = a;
                    }
                }
            }
            if (preferred != null) return preferred;
            if (named != null) return named;
            return matchCount == 1 ? soleMatch : null;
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

        static bool HasAllowedLauncherRepoPrefix(string url, string hostPrefix, string suffix)
        {
            foreach (var repo in AllowedLauncherRepoNames)
            {
                if (url.StartsWith(hostPrefix + RepoOwner + "/" + repo + suffix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        static bool IsAllowedLauncherTagUrl(string url, string tag)
        {
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(tag)) return false;
            var t = tag.Trim();
            if (!SafeTagRegex.IsMatch(t)) return false;
            if (!t.StartsWith("v", StringComparison.OrdinalIgnoreCase)) t = "v" + t;
            foreach (var repo in AllowedLauncherRepoNames)
            {
                if (string.Equals(url, "https://github.com/" + RepoOwner + "/" + repo + "/releases/tag/" + t, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        static bool HasAllowedLauncherArchiveSuffix(string url)
        {
            foreach (var suffix in AllowedLauncherArchiveSuffixes)
            {
                if (url.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        static bool IsAllowedManifestTargetUrl(string kind, string url)
        {
            return IsAllowedManifestTargetUrl(kind, url, null);
        }

        static bool IsAllowedManifestTargetUrl(string kind, string url, string manifestSourceUrl)
        {
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrWhiteSpace(manifestSourceUrl))
            {
                Uri targetUri, mfUri;
                if (!Uri.TryCreate(url, UriKind.Absolute, out targetUri) || !Uri.TryCreate(manifestSourceUrl, UriKind.Absolute, out mfUri))
                    return false;
                if (!string.Equals(targetUri.Scheme, "https", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(targetUri.UserInfo))
                    return false;
                if (IsBlockedHost(targetUri.Host, false)) return false;
                if (HasDotDotPathSegment(url) || targetUri.AbsolutePath.IndexOf("/..", StringComparison.Ordinal) >= 0 || targetUri.AbsolutePath.IndexOf("../", StringComparison.Ordinal) >= 0)
                    return false;
                return TrustedForgeHosts.Contains(targetUri.Host) || string.Equals(targetUri.Host, mfUri.Host, StringComparison.OrdinalIgnoreCase);
            }
            if (kind == "launcher")
            {
                return HasAllowedLauncherRepoPrefix(url, "https://github.com/", "/releases/");
            }
            if (kind == "optipatcher")
            {
                return url.StartsWith("https://github.com/optiscaler/OptiPatcher/releases/", StringComparison.OrdinalIgnoreCase)
                    || HasAllowedLauncherRepoPrefix(url, "https://github.com/", "/releases/");
            }
            if (kind == "openrr")
            {
                return url.StartsWith("https://github.com/" + RepoOwner + "/OtterRR/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("https://github.com/" + RepoOwner + "/OpenRR-ASI/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || HasAllowedLauncherRepoPrefix(url, "https://github.com/", "/releases/download/");
            }
            if (kind == "opensr")
            {
                return url.StartsWith("https://github.com/" + RepoOwner + "/OpenSR-ACO/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("https://github.com/" + RepoOwner + "/OpenSR/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || HasAllowedLauncherRepoPrefix(url, "https://github.com/", "/releases/download/");
            }
            if (kind == "cameraFilters")
            {
                return url.StartsWith("https://github.com/" + RepoOwner + "/CameraFilters/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("https://github.com/D-PhoebeFOX/CameraFilters/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || HasAllowedLauncherRepoPrefix(url, "https://github.com/", "/releases/download/");
            }
            if (kind == "dlssnr")
            {
                return url.StartsWith("https://github.com/" + RepoOwner + "/DLSSNR-AMD/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || HasAllowedLauncherRepoPrefix(url, "https://github.com/", "/releases/download/");
            }
            if (kind == "rtxRemixMc")
            {
                return url.StartsWith("https://github.com/" + RepoOwner + "/rtx-remix-minecraft-amd-patch/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || HasAllowedLauncherRepoPrefix(url, "https://github.com/", "/releases/download/");
            }
            if (kind == "redrt")
            {
                return url.StartsWith("https://github.com/" + RepoOwner + "/rdna4-rt-layer/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("https://github.com/" + RepoOwner + "/RedRT/releases/download/", StringComparison.OrdinalIgnoreCase)
                    || HasAllowedLauncherRepoPrefix(url, "https://github.com/", "/releases/download/");
            }
            if (kind == "launcherArchive")
            {
                return HasAllowedLauncherRepoPrefix(url, "https://github.com/", "/releases/download/")
                    && HasAllowedLauncherArchiveSuffix(url);
            }
            if (kind == "launcherOverrides" || kind == "presetsOverlay")
            {
                return HasAllowedLauncherRepoPrefix(url, "https://raw.githubusercontent.com/", "/")
                    || HasAllowedLauncherRepoPrefix(url, "https://github.com/", "/releases/");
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

        static readonly bool IsWindows = Path.DirectorySeparatorChar == '\\';

        static string StripLongPathPrefix(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
                return @"\\" + path.Substring(8);
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
                return path.Substring(4);
            return path;
        }

        internal static string ToLongPath(string path)
        {
            if (!IsWindows || string.IsNullOrEmpty(path)) return path;
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
                return path;
            var full = Path.GetFullPath(path);
            return full.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + full.Substring(2)
                : @"\\?\" + full;
        }

        static void TryDeleteTree(string dir)
        {
            try
            {
                string unused;
                SafeDeleteDirectory(dir, out unused);
            }
            catch { }
        }

        static bool IsValidPeFile(string path, bool expect64, bool expectDll, int maxBytes)
        {
            try
            {
                var ioPath = ToLongPath(path);
                if (!File.Exists(ioPath) || IsReparsePoint(ioPath)) return false;
                var fi = new FileInfo(ioPath);
                if (fi.Length < MinPeBytes || fi.Length > maxBytes) return false;
                return IsValidPe(File.ReadAllBytes(ioPath), expect64, expectDll, maxBytes);
            }
            catch { return false; }
        }

        static bool IsReparsePoint(string path)
        {
            try
            {
                var ioPath = ToLongPath(path);
                if (!File.Exists(ioPath) && !Directory.Exists(ioPath)) return false;
                return (File.GetAttributes(ioPath) & FileAttributes.ReparsePoint) != 0;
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
                var ioPath = ToLongPath(path);
                if (string.IsNullOrEmpty(ioPath) || !File.Exists(ioPath) || IsReparsePoint(ioPath)) return "";
                using (var fs = File.OpenRead(ioPath))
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
            var ioDest = ToLongPath(destPath);
            if (IsReparsePoint(ioDest)) throw new IOException("Refusing to write through a symlink/reparse point.");
            var dir = Path.GetDirectoryName(ioDest);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = ioDest + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(tmp, bytes);
                if (File.Exists(ioDest)) File.Replace(tmp, ioDest, null);
                else File.Move(tmp, ioDest);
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

        static bool TryParseIsoDateUtc(string raw, out DateTime dtUtc, out bool hasTime)
        {
            dtUtc = DateTime.MinValue;
            hasTime = false;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var s = raw.Trim();
            if (DateTime.TryParseExact(s, new[] { "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss.fffZ" }, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out dtUtc))
            {
                hasTime = true;
                return true;
            }
            if (DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out dtUtc))
            {
                hasTime = false;
                return true;
            }
            return false;
        }

        static string ExtractIsoDatePrefix(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var s = raw.Trim();
            if (s.Length >= 10)
            {
                DateTime dt;
                var prefix = s.Substring(0, 10);
                if (DateTime.TryParseExact(prefix, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out dt))
                    return prefix;
            }
            return "";
        }

        public static bool IsDefaultOptiPatcherRollingUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            return string.Equals(url.Trim(), OptiPatcherRollingUrl, StringComparison.OrdinalIgnoreCase);
        }

        public static UpdateManifestBinaryItem ParseOptiPatcherRollingReleaseJson(string json, string minLauncherVersion = "")
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            GitHubReleaseDto rel;
            try { rel = JsonUtil.Read<GitHubReleaseDto>(json); }
            catch { return null; }
            if (rel == null || rel.Draft || rel.Assets == null || rel.Assets.Length == 0) return null;
            for (var i = 0; i < rel.Assets.Length; i++)
            {
                var a = rel.Assets[i];
                if (a == null) continue;
                if (!string.Equals((a.Name ?? "").Trim(), "OptiPatcher.asi", StringComparison.OrdinalIgnoreCase)) continue;
                var url = (a.BrowserDownloadUrl ?? "").Trim();
                if (!IsAllowedManifestTargetUrl("optipatcher", url, null)) return null;
                var digest = (a.Digest ?? "").Trim();
                if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return null;
                var sha = digest.Substring(7).Trim().ToLowerInvariant();
                if (!Sha256Regex.IsMatch(sha)) return null;
                var updated = ExtractIsoDatePrefix(a.UpdatedAt);
                if (string.IsNullOrEmpty(updated)) updated = ExtractIsoDatePrefix(rel.UpdatedAt);
                if (string.IsNullOrEmpty(updated)) updated = ExtractIsoDatePrefix(rel.PublishedAt);
                return new UpdateManifestBinaryItem
                {
                    Version = !string.IsNullOrEmpty(updated) ? ("rolling-" + updated) : "rolling",
                    Updated = updated,
                    Url = url,
                    Sha256 = sha,
                    MinLauncherVersion = minLauncherVersion ?? "",
                    Source = OptiPatcherLiveSourceTag
                };
            }
            return null;
        }

        public static bool IsOptiPatcherStaticFallbackStale(UpdateManifestBinaryItem remoteOp, string activePath, string cachedMetaUpdated)
        {
            if (remoteOp == null) return false;
            if (string.Equals(remoteOp.Source ?? "", OptiPatcherLiveSourceTag, StringComparison.OrdinalIgnoreCase)) return false;
            if (string.IsNullOrWhiteSpace(remoteOp.Updated) || string.IsNullOrWhiteSpace(activePath)) return false;
            DateTime remoteDt;
            bool remoteHasTime;
            if (!TryParseIsoDateUtc(remoteOp.Updated, out remoteDt, out remoteHasTime)) return false;
            try
            {
                if (!File.Exists(activePath) || IsReparsePoint(activePath)) return false;
                var localUtc = File.GetLastWriteTimeUtc(activePath);
                DateTime metaDt;
                bool metaHasTime;
                if (TryParseIsoDateUtc(cachedMetaUpdated, out metaDt, out metaHasTime))
                {
                    if (remoteHasTime)
                    {
                        var cmpMeta = metaHasTime ? metaDt : metaDt.Date;
                        if (cmpMeta > localUtc) localUtc = cmpMeta;
                    }
                    else
                    {
                        if (metaDt.Date > localUtc.Date) localUtc = metaDt.Date;
                    }
                }
                return remoteHasTime ? (remoteDt < localUtc) : (remoteDt.Date < localUtc.Date);
            }
            catch { return false; }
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
                if (p.EndsWith(".", StringComparison.Ordinal) || p.EndsWith(" ", StringComparison.Ordinal))
                    throw new InvalidDataException("Archive path segment ends in a dot or space: " + raw);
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
            Directory.CreateDirectory(ToLongPath(destDir));
            var fullDest = StripLongPathPrefix(Path.GetFullPath(StripLongPathPrefix(destDir))).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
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
                        !string.Equals(onlyRoot, "OtterRR", StringComparison.OrdinalIgnoreCase) &&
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

                    var outPath = StripLongPathPrefix(Path.GetFullPath(Path.Combine(StripLongPathPrefix(destDir), rel.Replace('/', Path.DirectorySeparatorChar))));
                    if (!outPath.StartsWith(fullDest, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Escaped destination path: " + rel);
                    var ioOut = ToLongPath(outPath);
                    if (skipExisting && File.Exists(ioOut)) continue;

                    var parent = Path.GetDirectoryName(ioOut);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                    using (var src = entry.Open())
                    using (var dst = new FileStream(ioOut, FileMode.CreateNew, FileAccess.Write, FileShare.None))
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

        // --- Safe 7z Extraction (7z.exe preferred, Win11 bsdtar >= 3.7 with liblzma fallback) ---

        static readonly object SevenZipProbeGate = new object();
        static bool _sevenZipProbed;
        static string _sevenZipExe;
        static bool _sevenZipIsTar;

        static bool TryFind7zExtractor(out string exe, out bool isTar)
        {
            lock (SevenZipProbeGate)
            {
                if (_sevenZipProbed)
                {
                    exe = _sevenZipExe;
                    isTar = _sevenZipIsTar;
                    return !string.IsNullOrEmpty(exe);
                }
                _sevenZipProbed = true;
                var candidates = new List<string>();
                var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (!string.IsNullOrEmpty(pf)) candidates.Add(Path.Combine(pf, "7-Zip", "7z.exe"));
                var pfx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                if (!string.IsNullOrEmpty(pfx86)) candidates.Add(Path.Combine(pfx86, "7-Zip", "7z.exe"));
                var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (var dir in pathEnv.Split(Path.PathSeparator))
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    try { candidates.Add(Path.Combine(dir.Trim(), "7z.exe")); } catch { }
                }
                for (var i = 0; i < candidates.Count; i++)
                {
                    var cand = candidates[i];
                    if (File.Exists(cand) && !IsReparsePoint(cand))
                    {
                        _sevenZipExe = cand;
                        _sevenZipIsTar = false;
                        exe = cand;
                        isTar = false;
                        return true;
                    }
                }
                var tar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
                if (File.Exists(tar) && !IsReparsePoint(tar))
                {
                    try
                    {
                        var psi = new ProcessStartInfo
                        {
                            FileName = tar,
                            Arguments = "--version",
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true
                        };
                        using (var p = Process.Start(psi))
                        {
                            var outTask = p.StandardOutput.ReadToEndAsync();
                            var errTask = p.StandardError.ReadToEndAsync();
                            if (p.WaitForExit(5000) && p.ExitCode == 0)
                            {
                                var verText = (outTask.Result ?? "") + " " + (errTask.Result ?? "");
                                var m = Regex.Match(verText, @"libarchive\s+(\d+)\.(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                                if (verText.IndexOf("liblzma", StringComparison.OrdinalIgnoreCase) >= 0 && m.Success)
                                {
                                    int maj = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                                    int min = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                                    if (maj > 3 || (maj == 3 && min >= 7))
                                    {
                                        _sevenZipExe = tar;
                                        _sevenZipIsTar = true;
                                        exe = tar;
                                        isTar = true;
                                        return true;
                                    }
                                }
                            }
                            else
                            {
                                try { if (!p.HasExited) p.Kill(); } catch { }
                            }
                        }
                    }
                    catch { }
                }
                exe = null;
                isTar = false;
                return false;
            }
        }

        public static bool CanExtract7z()
        {
            string exe;
            bool isTar;
            return TryFind7zExtractor(out exe, out isTar);
        }

        static List<string> SafeExtract7z(
            byte[] archiveBytes,
            string destDir,
            bool stripSingleRoot,
            long maxExtractedBytes,
            int maxEntries)
        {
            string exe;
            bool isTar;
            if (!TryFind7zExtractor(out exe, out isTar))
                throw new InvalidOperationException("No 7z extractor available on this system.");
            var tempRoot = Path.Combine(Path.GetTempPath(), "redotter-7z-" + Guid.NewGuid().ToString("N"));
            var archivePath = Path.Combine(tempRoot, "archive.7z");
            var extractDir = Path.Combine(tempRoot, "extract");
            var ioExtract = ToLongPath(extractDir);
            Directory.CreateDirectory(ioExtract);
            try
            {
                File.WriteAllBytes(ToLongPath(archivePath), archiveBytes);
                var args = isTar
                    ? "-xf \"" + archivePath + "\" -C \"" + extractDir + "\""
                    : "x -y -bd -o\"" + extractDir + "\" -- \"" + archivePath + "\"";
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var proc = Process.Start(psi))
                {
                    if (proc == null)
                        throw new InvalidOperationException("Failed to start 7z extractor.");
                    var outTask = proc.StandardOutput.ReadToEndAsync();
                    var errTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(120000))
                    {
                        try { proc.Kill(); } catch { }
                        throw new TimeoutException("7z extraction timed out.");
                    }
                    var exit = proc.ExitCode;
                    var errText = (errTask.Result ?? "").Trim();
                    var _out = outTask.Result;
                    if (exit != 0)
                        throw new InvalidDataException("7z extraction failed (exit " + exit.ToString(CultureInfo.InvariantCulture) + ")" + (errText.Length > 0 ? ": " + errText : "."));
                }

                // Walk extracted tree, reject reparse points/forbidden files, and enforce bounds.
                var entries = 0;
                long totalBytes = 0;
                var files = new List<string>();
                var stack = new Stack<string>();
                stack.Push(ioExtract);
                var fullExtract = StripLongPathPrefix(Path.GetFullPath(StripLongPathPrefix(extractDir))).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                while (stack.Count > 0)
                {
                    var cur = stack.Pop();
                    foreach (var sub in Directory.GetDirectories(cur))
                    {
                        if (IsReparsePoint(sub))
                            throw new InvalidDataException("Refusing symlink/reparse directory inside 7z archive.");
                        entries++;
                        if (entries > maxEntries)
                            throw new InvalidDataException("7z archive contains too many entries.");
                        stack.Push(sub);
                    }
                    foreach (var f in Directory.GetFiles(cur))
                    {
                        if (IsReparsePoint(f))
                            throw new InvalidDataException("Refusing symlink/reparse file inside 7z archive.");
                        entries++;
                        if (entries > maxEntries)
                            throw new InvalidDataException("7z archive contains too many entries.");
                        var relRaw = StripLongPathPrefix(Path.GetFullPath(StripLongPathPrefix(f))).Substring(fullExtract.Length);
                        var rel = CleanZipRelPath(relRaw);
                        if (string.IsNullOrEmpty(rel)) continue;
                        var len = new FileInfo(f).Length;
                        totalBytes += len;
                        if (totalBytes > maxExtractedBytes)
                            throw new InvalidDataException("7z archive expanded size exceeded safety limit.");
                        files.Add(rel);
                    }
                }

                string stripPrefix = "";
                if (stripSingleRoot && files.Count > 0)
                {
                    string onlyRoot = null;
                    bool allUnderRoot = true;
                    for (var i = 0; i < files.Count; i++)
                    {
                        var slash = files[i].IndexOf('/');
                        if (slash < 0) { allUnderRoot = false; break; }
                        var top = files[i].Substring(0, slash);
                        if (onlyRoot == null) onlyRoot = top;
                        else if (!string.Equals(onlyRoot, top, StringComparison.OrdinalIgnoreCase)) { allUnderRoot = false; break; }
                    }
                    if (allUnderRoot && !string.IsNullOrEmpty(onlyRoot) &&
                        !string.Equals(onlyRoot, "OptiScaler", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(onlyRoot, "OtterRR", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(onlyRoot, "openrr-amd", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(onlyRoot, "opensr-amd", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(onlyRoot, "dlssnr-amd", StringComparison.OrdinalIgnoreCase))
                    {
                        stripPrefix = onlyRoot + "/";
                    }
                }

                Directory.CreateDirectory(ToLongPath(destDir));
                var fullDest = StripLongPathPrefix(Path.GetFullPath(StripLongPathPrefix(destDir))).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                var written = new List<string>(files.Count);
                for (var i = 0; i < files.Count; i++)
                {
                    var rel = files[i];
                    var srcPath = Path.Combine(ioExtract, rel.Replace('/', Path.DirectorySeparatorChar));
                    var dstRel = (stripPrefix.Length > 0 && rel.StartsWith(stripPrefix, StringComparison.OrdinalIgnoreCase))
                        ? rel.Substring(stripPrefix.Length)
                        : rel;
                    if (string.IsNullOrEmpty(dstRel)) continue;
                    var outPath = StripLongPathPrefix(Path.GetFullPath(Path.Combine(StripLongPathPrefix(destDir), dstRel.Replace('/', Path.DirectorySeparatorChar))));
                    if (!outPath.StartsWith(fullDest, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Escaped destination path: " + dstRel);
                    var ioOut = ToLongPath(outPath);
                    var parent = Path.GetDirectoryName(ioOut);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    if (File.Exists(ioOut))
                        throw new InvalidDataException("Duplicate entry in 7z archive: " + dstRel);
                    File.Move(srcPath, ioOut);
                    written.Add(dstRel);
                }
                return written;
            }
            finally
            {
                TryDeleteTree(tempRoot);
            }
        }

        UpdatesStateCache LoadState()
        {
            try
            {
                if (File.Exists(_statePath) && !IsReparsePoint(_statePath))
                {
                    var text = File.ReadAllText(_statePath, Encoding.UTF8);
                    var cache = JsonUtil.Read<UpdatesStateCache>(text);
                    if (cache != null && cache.DirectMetadata) return cache;
                }
            }
            catch { }
            return new UpdatesStateCache();
        }

        void SaveState()
        {
            try
            {
                _state.DirectMetadata = true;
                var json = JsonUtil.Write(_state);
                AtomicWriteBytes(_statePath, Encoding.UTF8.GetBytes(json));
            }
            catch { }
        }

        ActiveComponentPointer ReadActivePointer(string compRoot)
        {
            try
            {
                var ptrPath = ToLongPath(Path.Combine(compRoot, "active.json"));
                if (!File.Exists(ptrPath) || IsReparsePoint(ptrPath)) return null;
                var ptr = JsonUtil.Read<ActiveComponentPointer>(File.ReadAllText(ptrPath, Encoding.UTF8));
                if (ptr == null || string.IsNullOrEmpty(ptr.Dir) || string.IsNullOrEmpty(ptr.Version) || string.IsNullOrEmpty(ptr.Sha256)) return null;
                if (!Sha12Regex.IsMatch(ptr.Dir) || !Sha256Regex.IsMatch(ptr.Sha256.ToLowerInvariant())) return null;
                var dir = ToLongPath(Path.Combine(compRoot, ptr.Dir));
                if (!Directory.Exists(dir) || IsReparsePoint(dir)) return null;
                return ptr;
            }
            catch { return null; }
        }

        static bool TryFindStagedOpenRrPayload(string root, out string asiPath, out string shadersDir, out int detectedSchema)
        {
            asiPath = null;
            shadersDir = null;
            detectedSchema = 0;
            var v2Asi = Path.Combine(root, "OptiScaler", "plugins", "OtterRR.asi");
            if (!File.Exists(ToLongPath(v2Asi))) v2Asi = Path.Combine(root, "OtterRR.asi");
            var v2Shaders = Path.Combine(root, "OtterRR", "shaders");
            if (IsValidPeFile(v2Asi, true, true, 32 * 1024 * 1024) && Directory.Exists(ToLongPath(v2Shaders)))
            {
                asiPath = v2Asi;
                shadersDir = v2Shaders;
                detectedSchema = 2;
                return true;
            }
            var v1Asi = Path.Combine(root, "OptiScaler", "plugins", "openrr-amd.asi");
            if (!File.Exists(ToLongPath(v1Asi))) v1Asi = Path.Combine(root, "openrr-amd.asi");
            var v1Shaders = Path.Combine(root, "openrr-amd", "shaders");
            if (IsValidPeFile(v1Asi, true, true, 32 * 1024 * 1024) && Directory.Exists(ToLongPath(v1Shaders)))
            {
                asiPath = v1Asi;
                shadersDir = v1Shaders;
                detectedSchema = 1;
                return true;
            }
            return false;
        }

        public ActiveComponentPointer ResolveActiveOpenRr()
        {
            var ptr = ReadActivePointer(_openRrRoot);
            if (ptr == null) return null;
            var cmp = CompareComponentVersions(ptr.Version, GetBundledVersion("openrr"));
            if (cmp.HasValue && cmp.Value <= 0) return null;
            var root = Path.Combine(_openRrRoot, ptr.Dir);
            string asi, shadersDir;
            int schema;
            if (!TryFindStagedOpenRrPayload(root, out asi, out shadersDir, out schema)) return null;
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
            if (!File.Exists(ToLongPath(asi))) asi = Path.Combine(root, "opensr-amd.asi");
            if (!IsValidPeFile(asi, true, true, 32 * 1024 * 1024)) return null;
            if (!Directory.Exists(ToLongPath(Path.Combine(root, "opensr-amd", "shaders")))) return null;
            return ptr;
        }

        public ActiveComponentPointer ResolveActiveCameraFilters()
        {
            var ptr = ReadActivePointer(_cameraFiltersRoot);
            if (ptr == null) return null;
            if (IsSupersededByBundled("cameraFilters", ptr, null)) return null;
            var root = Path.Combine(_cameraFiltersRoot, ptr.Dir);
            var asi = Path.Combine(root, "OptiScaler", "plugins", "CameraFilters.asi");
            if (!File.Exists(ToLongPath(asi))) asi = Path.Combine(root, "CameraFilters.asi");
            if (!IsValidPeFile(asi, true, true, 32 * 1024 * 1024)) return null;
            try
            {
                if (VerifyArchiveCompatJson(root, "cameraFilters", ptr.LayoutSchema) >= 2 &&
                    string.IsNullOrEmpty(FindStagedCameraFiltersDataDir(root)))
                    return null;
            }
            catch { return null; }
            return ptr;
        }

        public ActiveComponentPointer ResolveActiveDlssnr()
        {
            var ptr = ReadActivePointer(_dlssnrRoot);
            if (ptr == null) return null;
            if (IsSupersededByBundled("dlssnr", ptr, null)) return null;
            var root = Path.Combine(_dlssnrRoot, ptr.Dir);
            var asi = Path.Combine(root, "OptiScaler", "plugins", "dlssnr-amd.asi");
            if (!File.Exists(ToLongPath(asi))) asi = Path.Combine(root, "dlssnr-amd.asi");
            if (!IsValidPeFile(asi, true, true, 64 * 1024 * 1024)) return null;
            if (!Directory.Exists(ToLongPath(Path.Combine(root, "dlssnr-amd", "shaders"))) ||
                !Directory.Exists(ToLongPath(Path.Combine(root, "dlssnr-amd", "aco"))))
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
            if (!File.Exists(ToLongPath(dll))) dll = Path.Combine(root, "rtx-remix-mc", "remixbridge.dll");
            if (!IsValidPeFile(dll, true, true, 32 * 1024 * 1024)) return null;
            return ptr;
        }

        static string FindStagedRedRtPayloadDir(string root)
        {
            if (string.IsNullOrWhiteSpace(root)) return "";
            var ioRoot = ToLongPath(root);
            if (RedRtDiagnostics.HasLayerSourceFiles(ioRoot)) return StripLongPathPrefix(ioRoot);
            var dist = Path.Combine(ioRoot, "dist-win64");
            if (RedRtDiagnostics.HasLayerSourceFiles(dist)) return StripLongPathPrefix(dist);
            var sub = Path.Combine(ioRoot, "redrt");
            if (RedRtDiagnostics.HasLayerSourceFiles(sub)) return StripLongPathPrefix(sub);
            return "";
        }

        public ActiveComponentPointer ResolveActiveRedRt()
        {
            var ptr = ReadActivePointer(_redRtRoot);
            if (ptr == null) return null;
            var bundled = GetBundledVersion("redrt");
            if (!string.IsNullOrWhiteSpace(bundled))
            {
                var cmp = CompareComponentVersions(ptr.Version, bundled);
                if (cmp.HasValue && cmp.Value <= 0) return null;
            }
            var root = Path.Combine(_redRtRoot, ptr.Dir);
            var payload = FindStagedRedRtPayloadDir(root);
            if (string.IsNullOrEmpty(payload)) return null;
            var dll = Path.Combine(payload, RedRtDiagnostics.LayerDllFileName);
            if (!IsValidPeFile(dll, true, true, 32 * 1024 * 1024)) return null;
            return ptr;
        }

        public string ResolveActiveRedRtDir()
        {
            try
            {
                var ptr = ResolveActiveRedRt();
                if (ptr == null) return null;
                var dir = FindStagedRedRtPayloadDir(Path.Combine(_redRtRoot, ptr.Dir));
                return string.IsNullOrEmpty(dir) ? null : dir;
            }
            catch { return null; }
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
                    return File.Exists(ToLongPath(asi)) ? asi : Path.Combine(root, "dlssnr-amd.asi");
                }
                if (string.Equals(component, "openrr", StringComparison.OrdinalIgnoreCase))
                {
                    var ptr = ResolveActiveOpenRr();
                    if (ptr == null) return null;
                    var root = Path.Combine(_openRrRoot, ptr.Dir);
                    string asi, shadersDir;
                    int schema;
                    return TryFindStagedOpenRrPayload(root, out asi, out shadersDir, out schema) ? asi : null;
                }
                if (string.Equals(component, "opensr", StringComparison.OrdinalIgnoreCase))
                {
                    var ptr = ResolveActiveOpenSr();
                    if (ptr == null) return null;
                    var root = Path.Combine(_openSrRoot, ptr.Dir);
                    var asi = Path.Combine(root, "OptiScaler", "plugins", "opensr-amd.asi");
                    return File.Exists(ToLongPath(asi)) ? asi : Path.Combine(root, "opensr-amd.asi");
                }
                if (string.Equals(component, "cameraFilters", StringComparison.OrdinalIgnoreCase))
                {
                    var ptr = ResolveActiveCameraFilters();
                    if (ptr == null) return null;
                    var root = Path.Combine(_cameraFiltersRoot, ptr.Dir);
                    var asi = Path.Combine(root, "OptiScaler", "plugins", "CameraFilters.asi");
                    return File.Exists(ToLongPath(asi)) ? asi : Path.Combine(root, "CameraFilters.asi");
                }
                if (string.Equals(component, "rtxRemixMc", StringComparison.OrdinalIgnoreCase))
                {
                    var ptr = ResolveActiveRtxRemixMc();
                    if (ptr == null) return null;
                    var root = Path.Combine(_rtxMcRoot, ptr.Dir);
                    var dll = Path.Combine(root, "remixbridge.dll");
                    return File.Exists(ToLongPath(dll)) ? dll : Path.Combine(root, "rtx-remix-mc", "remixbridge.dll");
                }
                if (string.Equals(component, "redrt", StringComparison.OrdinalIgnoreCase))
                {
                    var dir = ResolveActiveRedRtDir();
                    return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, RedRtDiagnostics.LayerDllFileName);
                }
            }
            catch { }
            return null;
        }

        static readonly string[] LegacyMigratableModelFiles = new[]
        {
            "CC_SMALL_FP8.bin",
            "CC_SILVER_AARDWOLD.bin",
            "CC_SMALL_FP8_OPTIMIZED.bin",
            "CC_SMALL_FP8_OPTIMIZED_RDNA4.bin",
            "CC_SMALL_FP8_OPTIMIZED_INT4.bin",
            "CC_SMALL_FP8_OPTIMIZED_INT4_SINK.bin",
            "CC_SILVER_AARDWOLD_OPTIMIZED.bin",
            "CC_SILVER_AARDWOLD_OPTIMIZED_RDNA4.bin",
            "CC_SILVER_AARDWOLD_OPTIMIZED_INT4.bin"
        };

        public static string NormalizeDlssnrRelPath(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return null;
            var norm = relativePath.Trim().Replace('\\', '/');
            while (norm.StartsWith("./", StringComparison.Ordinal)) norm = norm.Substring(2);
            if (norm.StartsWith("components/dlssnr/", StringComparison.OrdinalIgnoreCase))
                norm = norm.Substring("components/dlssnr/".Length);
            norm = norm.TrimStart('/');
            return string.IsNullOrEmpty(norm) ? null : norm;
        }

        public static int MigrateLegacyRootModels(string packageRoot)
        {
            if (string.IsNullOrWhiteSpace(packageRoot)) return 0;
            int moved = 0;
            try
            {
                var compDir = Path.Combine(packageRoot, "components", "dlssnr");
                if (!Directory.Exists(compDir) || IsReparsePoint(compDir)) return 0;
                var legacyDir = Path.Combine(packageRoot, "dlssnr-amd");
                if (!Directory.Exists(legacyDir) || IsReparsePoint(legacyDir)) return 0;
                var destDir = Path.Combine(compDir, "dlssnr-amd");
                for (var i = 0; i < LegacyMigratableModelFiles.Length; i++)
                {
                    var name = LegacyMigratableModelFiles[i];
                    var src = Path.Combine(legacyDir, name);
                    if (!File.Exists(src) || IsReparsePoint(src)) continue;
                    FileInfo fi;
                    try { fi = new FileInfo(src); }
                    catch { continue; }
                    if (fi.Length <= 0) continue;
                    var dst = Path.Combine(destDir, name);
                    if (File.Exists(dst) || IsReparsePoint(dst)) continue;
                    try
                    {
                        Directory.CreateDirectory(destDir);
                        try
                        {
                            File.Move(src, dst);
                            moved++;
                        }
                        catch (IOException)
                        {
                            if (!File.Exists(dst))
                            {
                                var tmp = dst + ".mig." + Guid.NewGuid().ToString("N").Substring(0, 8);
                                try
                                {
                                    File.Copy(src, tmp, false);
                                    File.Move(tmp, dst);
                                    SafeDeleteFile(src);
                                    moved++;
                                }
                                finally
                                {
                                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return moved;
        }

        public string GetActiveDlssnrDir()
        {
            try
            {
                var ptr = ResolveActiveDlssnr();
                if (ptr == null) return null;
                var dir = Path.Combine(_dlssnrRoot, ptr.Dir);
                var ioDir = ToLongPath(dir);
                return Directory.Exists(ioDir) && !IsReparsePoint(ioDir) ? dir : null;
            }
            catch { return null; }
        }

        public string ResolveActiveDlssnrFile(string relativePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(relativePath)) return null;
                if (Path.IsPathRooted(relativePath.Trim())) return null;
                var cleaned = NormalizeDlssnrRelPath(relativePath);
                if (string.IsNullOrEmpty(cleaned)) return null;
                var norm = cleaned.Replace('/', Path.DirectorySeparatorChar);
                var segs = norm.Split(new[] { Path.DirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
                if (segs.Length == 0) return null;
                for (var i = 0; i < segs.Length; i++)
                    if (segs[i] == "." || segs[i] == "..") return null;

                var ptr = ResolveActiveDlssnr();
                if (ptr == null) return null;
                var baseDir = StripLongPathPrefix(Path.GetFullPath(StripLongPathPrefix(Path.Combine(_dlssnrRoot, ptr.Dir)))).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                var full = StripLongPathPrefix(Path.GetFullPath(Path.Combine(baseDir, string.Join(Path.DirectorySeparatorChar.ToString(), segs))));
                if (!full.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase)) return null;
                var ioFull = ToLongPath(full);
                return File.Exists(ioFull) && !IsReparsePoint(ioFull) ? full : null;
            }
            catch { return null; }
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

        // Bundled OptiPatcher.asi may be Authenticode self-signed during packaging, which changes its on-disk
        // SHA-256 relative to the upstream unsigned rolling file. Consult SIGNATURES.json only when the file
        // is the bundled copy (never a cached override) and its on-disk digest matches signedSha256.
        static string ResolveEffectiveOptiPatcherSha256(string packageRoot, string activeOpPath, bool isCachedOverride)
        {
            var diskSha = Sha256File(activeOpPath);
            if (isCachedOverride || string.IsNullOrEmpty(diskSha) || string.IsNullOrEmpty(packageRoot))
                return diskSha;
            try
            {
                var sigPath = Path.Combine(packageRoot, "SIGNATURES.json");
                if (!File.Exists(sigPath) || IsReparsePoint(sigPath)) return diskSha;
                var fi = new FileInfo(sigPath);
                if (fi.Length <= 0 || fi.Length > MaxJsonBytes) return diskSha;
                var rootFull = Path.GetFullPath(packageRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var opFull = Path.GetFullPath(activeOpPath);
                if (!opFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return diskSha;
                var relPath = opFull.Substring(rootFull.Length).Replace('\\', '/');
                var doc = JsonUtil.Read<PackageSignaturesDocument>(File.ReadAllText(sigPath, Encoding.UTF8));
                if (doc != null && doc.Binaries != null)
                {
                    for (var i = 0; i < doc.Binaries.Length; i++)
                    {
                        var entry = doc.Binaries[i];
                        if (entry == null || string.IsNullOrWhiteSpace(entry.File)) continue;
                        var entryRel = entry.File.Trim().Replace('\\', '/').TrimStart('/');
                        if (!string.Equals(entryRel, relPath, StringComparison.OrdinalIgnoreCase)) continue;
                        var signedSha = (entry.SignedSha256 ?? "").Trim().ToLowerInvariant();
                        var inputSha = (entry.InputSha256 ?? "").Trim().ToLowerInvariant();
                        if (Sha256Regex.IsMatch(signedSha) &&
                            Sha256Regex.IsMatch(inputSha) &&
                            string.Equals(signedSha, diskSha, StringComparison.OrdinalIgnoreCase))
                        {
                            return inputSha;
                        }
                    }
                }
            }
            catch { }
            return diskSha;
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
            return cmp.HasValue && cmp.Value >= 0;
        }

        // --- Pure C# 5 HTTPS Transport (System / Direct / HTTP / HTTPS / SOCKS4a / SOCKS5) ---

        internal struct HttpFetchResult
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

        internal sealed class DownloadWatchdog
        {
            readonly int _totalTimeoutMs;
            const int StallWindowMs = 420000;
            const long MinBytesPerSecond = 16L * 1024;
            readonly Stopwatch _sw = Stopwatch.StartNew();
            readonly Queue<KeyValuePair<long, long>> _samples = new Queue<KeyValuePair<long, long>>();
            readonly object _lock = new object();
            readonly CancellationToken _cancellation;
            long _windowBytes;
            TimeoutException _error;

            public DownloadWatchdog(int totalTimeoutMs, CancellationToken cancellation)
            {
                _totalTimeoutMs = totalTimeoutMs;
                _cancellation = cancellation;
            }

            public bool HasDeadline { get { return _totalTimeoutMs > 0; } }
            public long ElapsedMs { get { return _sw.ElapsedMilliseconds; } }

            public int RemainingMs()
            {
                var elapsed = ElapsedMs;
                CheckElapsed(elapsed, 0);
                return HasDeadline ? _totalTimeoutMs - (int)elapsed : int.MaxValue;
            }

            public void Record(long deltaBytes)
            {
                lock (_lock) CheckElapsedCore(ElapsedMs, deltaBytes);
            }

            public void CheckElapsed(long elapsedMs, long deltaBytes)
            {
                lock (_lock) CheckElapsedCore(elapsedMs, deltaBytes);
            }

            void CheckElapsedCore(long elapsedMs, long deltaBytes)
            {
                _cancellation.ThrowIfCancellationRequested();
                if (_error != null) throw _error;
                if (HasDeadline)
                {
                    if (elapsedMs >= _totalTimeoutMs)
                        _error = new TimeoutException("Download timed out after " + (_totalTimeoutMs / 1000).ToString(CultureInfo.InvariantCulture) + "s; check proxy or GitHub mirror.");
                }
                else
                {
                    if (deltaBytes > 0)
                    {
                        _samples.Enqueue(new KeyValuePair<long, long>(elapsedMs, deltaBytes));
                        _windowBytes += deltaBytes;
                    }
                    var cutoff = elapsedMs - StallWindowMs;
                    while (_samples.Count > 0 && _samples.Peek().Key <= cutoff)
                        _windowBytes -= _samples.Dequeue().Value;
                    if (cutoff >= 0 && _windowBytes * 1000 < MinBytesPerSecond * StallWindowMs)
                        _error = new TimeoutException("Download stalled (< 16 KB/s for 420s); check proxy or GitHub mirror.");
                }
                if (_error != null) throw _error;
            }

            public Timer Monitor(Action abort)
            {
                var due = HasDeadline ? RemainingMs() : 1000;
                return new Timer(delegate
                {
                    try { Record(0); }
                    catch (TimeoutException) { abort(); }
                    catch (OperationCanceledException) { }
                }, null, due, HasDeadline ? Timeout.Infinite : 1000);
            }
        }

        static void ReportDownloadProgress(Action<long, long> onProgress, long received, long total, ref long lastReportMs, DownloadWatchdog watchdog, bool force)
        {
            if (onProgress == null) return;
            var now = watchdog != null ? watchdog.ElapsedMs : 0;
            if (!force && lastReportMs >= 0 && (now - lastReportMs) < 150 && !(total > 0 && received >= total))
                return;
            lastReportMs = now;
            try { onProgress(received, total); } catch { }
        }

        static byte[] ReadHttpBody(Stream s, Dictionary<string, string> headers, byte[] leftover, int maxBytes, DownloadWatchdog watchdog, Action<long, long> onProgress)
        {
            long lastReportMs = -1;
            string te;
            if (headers.TryGetValue("Transfer-Encoding", out te) && te.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var buffer = new byte[16384];
                Buffer.BlockCopy(leftover, 0, buffer, 0, leftover.Length);
                int offset = 0, count = leftover.Length;
                Action fill = delegate
                {
                    if (offset < count) return;
                    count = s.Read(buffer, 0, buffer.Length);
                    offset = 0;
                    if (count == 0) throw new IOException("Truncated chunked HTTP response.");
                };
                Func<int> readByte = delegate { fill(); return buffer[offset++]; };
                using (var output = new MemoryStream())
                {
                    while (true)
                    {
                        var sizeLine = new StringBuilder();
                        int ch;
                        while ((ch = readByte()) != 13)
                        {
                            if (sizeLine.Length >= 4096) throw new InvalidDataException("Chunk size line too long.");
                            sizeLine.Append((char)ch);
                        }
                        if (readByte() != 10) throw new InvalidDataException("Missing CRLF after chunk size.");
                        var size = sizeLine.ToString();
                        var semi = size.IndexOf(';');
                        if (semi >= 0) size = size.Substring(0, semi);
                        int remaining;
                        if (!int.TryParse(size.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out remaining) || remaining < 0)
                            throw new InvalidDataException("Invalid chunk size.");
                        if (output.Length + remaining > maxBytes)
                            throw new InvalidDataException("Response stream exceeded maximum allowed size.");
                        if (remaining == 0)
                        {
                            ReportDownloadProgress(onProgress, output.Length, output.Length, ref lastReportMs, watchdog, true);
                            return output.ToArray();
                        }
                        while (remaining > 0)
                        {
                            fill();
                            int n = Math.Min(remaining, count - offset);
                            output.Write(buffer, offset, n);
                            if (watchdog != null) watchdog.Record(n);
                            offset += n;
                            remaining -= n;
                            ReportDownloadProgress(onProgress, output.Length, -1, ref lastReportMs, watchdog, false);
                        }
                        if (readByte() != 13 || readByte() != 10)
                            throw new InvalidDataException("Missing CRLF after HTTP chunk.");
                    }
                }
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
                    if (have > 0)
                    {
                        Buffer.BlockCopy(leftover, 0, outArr, 0, have);
                        if (watchdog != null) watchdog.Record(have);
                        ReportDownloadProgress(onProgress, have, cl, ref lastReportMs, watchdog, false);
                    }
                    var pos = have;
                    while (pos < outArr.Length)
                    {
                        var toRead = Math.Min(65536, outArr.Length - pos);
                        var n = s.Read(outArr, pos, toRead);
                        if (n <= 0) throw new IOException("Unexpected EOF while reading HTTP response body.");
                        pos += n;
                        if (watchdog != null) watchdog.Record(n);
                        ReportDownloadProgress(onProgress, pos, cl, ref lastReportMs, watchdog, false);
                    }
                    ReportDownloadProgress(onProgress, pos, cl, ref lastReportMs, watchdog, true);
                    return outArr;
                }
            }

            using (var ms = new MemoryStream())
            {
                if (leftover.Length > maxBytes) throw new InvalidDataException("Response exceeds maximum allowed size.");
                if (leftover.Length > 0)
                {
                    ms.Write(leftover, 0, leftover.Length);
                    if (watchdog != null) watchdog.Record(leftover.Length);
                    ReportDownloadProgress(onProgress, ms.Length, -1, ref lastReportMs, watchdog, false);
                }
                var tmp = new byte[16384];
                int n;
                while ((n = s.Read(tmp, 0, tmp.Length)) > 0)
                {
                    if (ms.Length + n > maxBytes) throw new InvalidDataException("Response stream exceeded maximum allowed size.");
                    ms.Write(tmp, 0, n);
                    if (watchdog != null) watchdog.Record(n);
                    ReportDownloadProgress(onProgress, ms.Length, -1, ref lastReportMs, watchdog, false);
                }
                ReportDownloadProgress(onProgress, ms.Length, ms.Length, ref lastReportMs, watchdog, true);
                return ms.ToArray();
            }
        }

        HttpFetchResult ExecuteTunnelHttpOnce(Uri targetUri, string method, int maxBytes, int socketTimeoutMs, string ifNoneMatch, UpdateProxyConfig proxy, DownloadWatchdog watchdog, Action<long, long> onProgress, CancellationToken cancellation, byte[] requestBody = null, string contentType = null, string accept = null, string userAgent = null, bool readErrorBody = false, int errorMaxBytes = 4096)
        {
            var targetHost = targetUri.Host;
            var targetPort = targetUri.Port > 0 ? targetUri.Port : 443;
            var pathQ = targetUri.PathAndQuery;
            if (targetHost.IndexOf('\r') >= 0 || targetHost.IndexOf('\n') >= 0 || pathQ.IndexOf('\r') >= 0 || pathQ.IndexOf('\n') >= 0)
                throw new InvalidDataException("Invalid characters in request URL.");

            var remMs = watchdog.RemainingMs();
            var hopSockMs = Math.Min(socketTimeoutMs, remMs);
            var tcp = new TcpClient();
            Timer hardTimer = null;
            CancellationTokenRegistration registration = default(CancellationTokenRegistration);
            try
            {
                lock (_gate)
                {
                    if (_disposed) throw new ObjectDisposedException("LauncherUpdateManager");
                    _activeTunnels.Add(tcp);
                }
                tcp.ReceiveTimeout = hopSockMs;
                tcp.SendTimeout = hopSockMs;
                Action abort = delegate { try { tcp.Close(); } catch { } };
                registration = cancellation.Register(abort);
                hardTimer = watchdog.Monitor(abort);

                var ar = tcp.BeginConnect(proxy.Host, proxy.Port, null, null);
                using (var connected = ar.AsyncWaitHandle)
                {
                    if (!connected.WaitOne(hopSockMs)) throw new TimeoutException("Proxy connection timed out.");
                    tcp.EndConnect(ar);
                }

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
                    var ua = !string.IsNullOrEmpty(userAgent) ? userAgent.Replace("\r", "").Replace("\n", "") : "OptiScalerNR-Launcher-Windows";
                    sb.Append(method).Append(' ').Append(pathQ).Append(" HTTP/1.1\r\n");
                    sb.Append("Host: ").Append(FormatHostHeader(targetHost, targetPort)).Append("\r\n");
                    sb.Append("User-Agent: ").Append(ua).Append("\r\n");
                    if (!string.IsNullOrEmpty(accept))
                        sb.Append("Accept: ").Append(accept.Replace("\r", "").Replace("\n", "")).Append("\r\n");
                    sb.Append("Accept-Encoding: identity\r\n");
                    sb.Append("Connection: close\r\n");
                    if (!string.IsNullOrEmpty(ifNoneMatch))
                        sb.Append("If-None-Match: ").Append(ifNoneMatch.Replace("\r", "").Replace("\n", "")).Append("\r\n");
                    if (requestBody != null)
                    {
                        var ct = !string.IsNullOrEmpty(contentType) ? contentType.Replace("\r", "").Replace("\n", "") : "application/json; charset=utf-8";
                        sb.Append("Content-Type: ").Append(ct).Append("\r\n");
                        sb.Append("Content-Length: ").Append(requestBody.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
                    }
                    sb.Append("\r\n");
                    var reqBytes = Encoding.ASCII.GetBytes(sb.ToString());
                    innerSsl.Write(reqBytes, 0, reqBytes.Length);
                    if (requestBody != null && requestBody.Length > 0)
                        innerSsl.Write(requestBody, 0, requestBody.Length);
                    innerSsl.Flush();

                    if (!watchdog.HasDeadline) tcp.ReceiveTimeout = 0;
                    int status;
                    Dictionary<string, string> headers;
                    byte[] leftover;
                    ReadHttpHeaders(innerSsl, out status, out headers, out leftover);
                    string loc;
                    headers.TryGetValue("Location", out loc);
                    string etag;
                    headers.TryGetValue("ETag", out etag);
                    byte[] body = null;
                    if (!string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase))
                    {
                        if (readErrorBody)
                        {
                            if (status >= 200 && status < 300)
                                body = ReadHttpBody(innerSsl, headers, leftover, maxBytes, watchdog, onProgress);
                            else
                            {
                                try { body = ReadHttpBody(innerSsl, headers, leftover, errorMaxBytes, watchdog, null); }
                                catch (IOException) { }
                                catch (InvalidDataException) { }
                            }
                        }
                        else if (status == 200)
                        {
                            body = ReadHttpBody(innerSsl, headers, leftover, maxBytes, watchdog, onProgress);
                        }
                    }
                    watchdog.Record(0);
                    return new HttpFetchResult { StatusCode = status, Body = body, ETag = etag ?? "", Location = loc ?? "" };
                }
                finally
                {
                    if (innerSsl != null) try { innerSsl.Dispose(); } catch { }
                    if (outerSsl != null) try { outerSsl.Dispose(); } catch { }
                }
            }
            catch
            {
                watchdog.Record(0);
                throw;
            }
            finally
            {
                if (hardTimer != null) try { hardTimer.Dispose(); } catch { }
                registration.Dispose();
                try { tcp.Close(); } catch { }
                lock (_gate) _activeTunnels.Remove(tcp);
            }
        }

        internal HttpFetchResult SendHttpsJsonOverTunnel(Uri targetUri, byte[] requestBody, int maxBytes, int errorMaxBytes, int timeoutMs, UpdateProxyConfig proxy, string userAgent, CancellationToken cancellation)
        {
            if (_disposed) throw new ObjectDisposedException("LauncherUpdateManager");
            if (targetUri == null || !string.Equals(targetUri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Refusing non-HTTPS URL.");
            var cleanProxy = proxy != null ? SanitizeProxy(proxy.Mode, proxy.Host, proxy.Port) : new UpdateProxyConfig { Mode = "system", Host = "", Port = 0 };
            var totalBudgetMs = Math.Max(1000, timeoutMs);
            var socketTimeoutMs = Math.Min(totalBudgetMs, 30000);
            var watchdog = new DownloadWatchdog(totalBudgetMs, cancellation);
            var method = requestBody == null ? "GET" : "POST";
            return ExecuteTunnelHttpOnce(targetUri, method, maxBytes, socketTimeoutMs, "", cleanProxy, watchdog, null, cancellation,
                requestBody, requestBody == null ? null : "application/json; charset=utf-8", "application/json", userAgent, true, errorMaxBytes);
        }

        internal HttpFetchResult FetchWikiText(string url, int maxBytes, int timeoutMs, string ifNoneMatch, UpdateProxyConfig proxy)
        {
            return FetchHttps(url, "GET", maxBytes, timeoutMs, "", ifNoneMatch ?? "", proxy, true, true, null);
        }

        HttpFetchResult FetchHttps(string url, string method, int maxBytes, int timeoutMs, string cleanMirror, string ifNoneMatch, UpdateProxyConfig proxy)
        {
            return FetchHttps(url, method, maxBytes, timeoutMs, cleanMirror, ifNoneMatch, proxy, false, false, null);
        }

        HttpFetchResult FetchHttps(string url, string method, int maxBytes, int timeoutMs, string cleanMirror, string ifNoneMatch, UpdateProxyConfig proxy, bool allowCustomOrigin, bool sameHostOnly = false, Action<long, long> onProgress = null, CancellationToken cancellation = default(CancellationToken))
        {
            if (_disposed) throw new ObjectDisposedException("LauncherUpdateManager");
            var cleanProxy = proxy != null ? SanitizeProxy(proxy.Mode, proxy.Host, proxy.Port) : new UpdateProxyConfig { Mode = "system", Host = "", Port = 0 };
            var totalBudgetMs = timeoutMs == 0 ? 0 : Math.Max(1000, timeoutMs);
            var socketTimeoutMs = totalBudgetMs == 0 ? 30000 : Math.Min(totalBudgetMs, 30000);
            var watchdog = new DownloadWatchdog(totalBudgetMs, cancellation);
            string mirrorHost = "";
            if (!string.IsNullOrEmpty(cleanMirror))
            {
                Uri mu;
                if (Uri.TryCreate(cleanMirror, UriKind.Absolute, out mu)) mirrorHost = mu.Host;
            }
            string initialHost = "";
            Uri iu;
            if (Uri.TryCreate(url, UriKind.Absolute, out iu)) initialHost = iu.Host;
            var curUrl = RewriteWithMirror(url, cleanMirror);
            var etag = ifNoneMatch;

            for (var hop = 0; hop <= MaxRedirects; hop++)
            {
                var remMs = watchdog.RemainingMs();
                Uri uri;
                if (!Uri.TryCreate(curUrl, UriKind.Absolute, out uri))
                    throw new InvalidOperationException("Invalid URL.");
                if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Refusing non-HTTPS URL.");
                if (sameHostOnly && !string.Equals(uri.Host, initialHost, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Refusing cross-host redirect.");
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

                var allowed = isGitHubOrigin
                    || (!string.IsNullOrEmpty(mirrorHost) && string.Equals(uri.Host, mirrorHost, StringComparison.OrdinalIgnoreCase))
                    || (allowCustomOrigin && (TrustedForgeHosts.Contains(uri.Host) || string.Equals(uri.Host, initialHost, StringComparison.OrdinalIgnoreCase) || hop > 0));
                if (!allowed)
                    throw new InvalidOperationException("Host not allowlisted: " + uri.Host);

                HttpFetchResult step;
                if (useTunnel)
                {
                    step = ExecuteTunnelHttpOnce(uri, method, maxBytes, socketTimeoutMs, etag, cleanProxy, watchdog, onProgress, cancellation);
                }
                else
                {
                    var hopSockMs = Math.Min(socketTimeoutMs, remMs);
                    var req = (HttpWebRequest)WebRequest.Create(uri);
                    req.Method = method;
                    req.UserAgent = "OptiScalerNR-Launcher-Windows";
                    req.AllowAutoRedirect = false;
                    req.Timeout = watchdog.HasDeadline ? hopSockMs : Timeout.Infinite;
                    req.ReadWriteTimeout = watchdog.HasDeadline ? hopSockMs : Timeout.Infinite;
                    req.AutomaticDecompression = DecompressionMethods.None;
                    if (cleanProxy.Mode == "direct") req.Proxy = null;
                    else if (cleanProxy.Mode == "http")
                    {
                        var hp = cleanProxy.Host.IndexOf(':') >= 0 ? ("[" + cleanProxy.Host + "]") : cleanProxy.Host;
                        req.Proxy = new WebProxy("http://" + hp + ":" + cleanProxy.Port.ToString(CultureInfo.InvariantCulture));
                    }
                    if (!string.IsNullOrEmpty(etag)) req.Headers["If-None-Match"] = etag;

                    lock (_gate) _activeRequest = req;
                    Timer hardTimer = null;
                    CancellationTokenRegistration registration = default(CancellationTokenRegistration);
                    HttpWebResponse resp = null;
                    try
                    {
                        Action abort = delegate { try { req.Abort(); } catch { } };
                        registration = cancellation.Register(abort);
                        hardTimer = watchdog.Monitor(abort);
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
                            var cl = resp.ContentLength;
                            if (cl > maxBytes) throw new InvalidDataException("Response exceeds maximum allowed size.");
                            long lastReportMs = -1;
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
                                    watchdog.Record(read);
                                    ReportDownloadProgress(onProgress, total, cl, ref lastReportMs, watchdog, false);
                                }
                                ReportDownloadProgress(onProgress, total, cl > 0 ? cl : total, ref lastReportMs, watchdog, true);
                                body = ms.ToArray();
                            }
                        }
                        watchdog.Record(0);
                        step = new HttpFetchResult { StatusCode = code, Body = body, ETag = retEtag, Location = loc };
                    }
                    catch
                    {
                        watchdog.Record(0);
                        throw;
                    }
                    finally
                    {
                        if (hardTimer != null) try { hardTimer.Dispose(); } catch { }
                        registration.Dispose();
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

        static string ExtractLauncherTagFromLocation(string location)
        {
            if (string.IsNullOrEmpty(location)) return null;
            foreach (var repo in AllowedLauncherRepoNames)
            {
                var marker = "/" + RepoOwner + "/" + repo + "/releases/tag/";
                var idx = location.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) continue;
                var tail = location.Substring(idx + marker.Length);
                var q = tail.IndexOfAny(new[] { '?', '#', '/' });
                if (q >= 0) tail = tail.Substring(0, q);
                return SafeTagRegex.IsMatch(tail) ? tail : null;
            }
            return null;
        }

        static bool IsAllowedLauncherLatestRedirect(string resolvedUrl)
        {
            if (string.IsNullOrEmpty(resolvedUrl)) return false;
            foreach (var repo in AllowedLauncherRepoNames)
            {
                if (string.Equals(resolvedUrl, "https://github.com/" + RepoOwner + "/" + repo + "/releases/latest", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        string FetchReleasesLatestTag(string cleanMirror, int timeoutMs, UpdateProxyConfig proxy)
        {
            var curUrl = ReleasesLatestUrl;
            for (var hop = 0; hop < 3; hop++)
            {
                var res = FetchHttps(curUrl, "HEAD", 0, timeoutMs, cleanMirror, "", proxy);
                if (string.IsNullOrEmpty(res.Location)) return null;
                var tag = ExtractLauncherTagFromLocation(res.Location);
                if (!string.IsNullOrEmpty(tag)) return tag;
                Uri nextUri;
                if (!Uri.TryCreate(new Uri(curUrl), res.Location, out nextUri)) return null;
                var nextUrl = nextUri.AbsoluteUri;
                if (IsAllowedLauncherLatestRedirect(nextUrl) && !string.Equals(nextUrl, curUrl, StringComparison.OrdinalIgnoreCase))
                {
                    curUrl = nextUrl;
                    continue;
                }
                return null;
            }
            return null;
        }

        UpdateManifestDocument ValidateManifest(UpdateManifestDocument doc)
        {
            return ValidateManifest(doc, null);
        }

        UpdateManifestDocument ValidateManifest(UpdateManifestDocument doc, string manifestSourceUrl)
        {
            if (doc == null || doc.Schema != 1) throw new InvalidDataException("Unsupported manifest schema.");
            var isCustom = !string.IsNullOrWhiteSpace(manifestSourceUrl);
            var clean = new UpdateManifestDocument
            {
                Schema = 1,
                Generated = doc.Generated ?? "",
                Launcher = new UpdateManifestLauncher(),
                CommunityPresets = doc.CommunityPresets
            };
            if (doc.Launcher != null)
            {
                clean.Launcher.Stable = ValidateRelease(doc.Launcher.Stable, manifestSourceUrl);
                clean.Launcher.Prerelease = ValidateRelease(doc.Launcher.Prerelease, manifestSourceUrl);
            }
            if (doc.Dlssnr != null && !string.IsNullOrWhiteSpace(doc.Dlssnr.Version) &&
                IsAllowedManifestTargetUrl("dlssnr", doc.Dlssnr.Win64Url, manifestSourceUrl) &&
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
                    MinLauncherVersion = doc.Dlssnr.MinLauncherVersion ?? "",
                    Source = ""
                };
                if (IsAllowedManifestTargetUrl("dlssnr", doc.Dlssnr.Win32Url, manifestSourceUrl) &&
                    !string.IsNullOrEmpty(doc.Dlssnr.Win32Sha256) &&
                    Sha256Regex.IsMatch(doc.Dlssnr.Win32Sha256.ToLowerInvariant()))
                {
                    d.Win32Url = doc.Dlssnr.Win32Url;
                    d.Win32Sha256 = doc.Dlssnr.Win32Sha256.ToLowerInvariant();
                }
                clean.Dlssnr = d;
            }
            if (doc.OpenRr != null && !string.IsNullOrWhiteSpace(doc.OpenRr.Version) &&
                IsAllowedManifestTargetUrl("openrr", doc.OpenRr.Url, manifestSourceUrl) &&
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
                IsAllowedManifestTargetUrl("opensr", doc.OpenSr.Url, manifestSourceUrl) &&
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
                IsAllowedManifestTargetUrl("cameraFilters", doc.CameraFilters.Url, manifestSourceUrl) &&
                !string.IsNullOrEmpty(doc.CameraFilters.Sha256) &&
                Sha256Regex.IsMatch(doc.CameraFilters.Sha256.ToLowerInvariant()))
            {
                var cfUrl7z = "";
                var cfSha7z = "";
                if (!string.IsNullOrEmpty(doc.CameraFilters.Url7z) && !string.IsNullOrEmpty(doc.CameraFilters.Sha256_7z) &&
                    IsAllowedManifestTargetUrl("cameraFilters", doc.CameraFilters.Url7z, manifestSourceUrl) &&
                    Sha256Regex.IsMatch(doc.CameraFilters.Sha256_7z.ToLowerInvariant()))
                {
                    cfUrl7z = doc.CameraFilters.Url7z;
                    cfSha7z = doc.CameraFilters.Sha256_7z.ToLowerInvariant();
                }
                clean.CameraFilters = new UpdateManifestBinaryItem
                {
                    Version = doc.CameraFilters.Version.Trim(),
                    LayoutSchema = doc.CameraFilters.LayoutSchema > 0 ? doc.CameraFilters.LayoutSchema : 1,
                    Updated = doc.CameraFilters.Updated ?? "",
                    Url = doc.CameraFilters.Url,
                    Sha256 = doc.CameraFilters.Sha256.ToLowerInvariant(),
                    Url7z = cfUrl7z,
                    Sha256_7z = cfSha7z,
                    MinLauncherVersion = doc.CameraFilters.MinLauncherVersion ?? ""
                };
            }
            if (doc.RtxRemixMc != null && !string.IsNullOrWhiteSpace(doc.RtxRemixMc.Version) &&
                IsAllowedManifestTargetUrl("rtxRemixMc", doc.RtxRemixMc.Url, manifestSourceUrl) &&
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
            if (doc.RedRt != null && !string.IsNullOrWhiteSpace(doc.RedRt.Version) &&
                IsAllowedManifestTargetUrl("redrt", doc.RedRt.Url, manifestSourceUrl) &&
                !string.IsNullOrEmpty(doc.RedRt.Sha256) &&
                Sha256Regex.IsMatch(doc.RedRt.Sha256.ToLowerInvariant()))
            {
                clean.RedRt = new UpdateManifestBinaryItem
                {
                    Version = doc.RedRt.Version.Trim(),
                    LayoutSchema = doc.RedRt.LayoutSchema > 0 ? doc.RedRt.LayoutSchema : 1,
                    Updated = doc.RedRt.Updated ?? "",
                    Url = doc.RedRt.Url,
                    Sha256 = doc.RedRt.Sha256.ToLowerInvariant(),
                    MinLauncherVersion = doc.RedRt.MinLauncherVersion ?? ""
                };
            }
            if (doc.OptiPatcher != null && IsAllowedManifestTargetUrl("optipatcher", doc.OptiPatcher.Url, manifestSourceUrl) &&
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
            if (doc.LauncherOverrides != null && IsAllowedManifestTargetUrl("launcherOverrides", doc.LauncherOverrides.Url, manifestSourceUrl) &&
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
            if (doc.PresetsOverlay != null && IsAllowedManifestTargetUrl("presetsOverlay", doc.PresetsOverlay.Url, manifestSourceUrl) &&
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

        static UpdateManifestRelease ValidateRelease(UpdateManifestRelease r, string manifestSourceUrl)
        {
            if (r == null) return null;
            ParsedVersion pv;
            if (!TryParseVersion(r.Version, out pv)) return null;
            var ver = r.Version.Trim().TrimStart('v', 'V');
            var tag = string.IsNullOrWhiteSpace(r.Tag) ? ("v" + ver) : r.Tag.Trim();
            var isCustom = !string.IsNullOrWhiteSpace(manifestSourceUrl);
            var url = CanonicalReleaseUrl(tag);
            if (!string.IsNullOrWhiteSpace(r.Url))
            {
                var trimmedUrl = r.Url.Trim();
                if (isCustom && IsAllowedManifestTargetUrl("launcher", trimmedUrl, manifestSourceUrl))
                    url = trimmedUrl;
                else if (!isCustom && IsAllowedLauncherTagUrl(trimmedUrl, tag))
                    url = trimmedUrl;
            }
            var outRel = new UpdateManifestRelease
            {
                Version = ver,
                Tag = tag,
                Url = url,
                SummaryZh = TrimCap(r.SummaryZh, 240),
                SummaryEn = TrimCap(r.SummaryEn, 240)
            };
            if (!isCustom &&
                IsAllowedManifestTargetUrl("launcherArchive", r.WinUpdateUrl) &&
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
            UpdateManifestRelease pre = manifest != null && manifest.Launcher != null ? manifest.Launcher.Prerelease : null;
            if (!string.IsNullOrEmpty(fallbackTag))
            {
                var fbVer = fallbackTag.Trim().TrimStart('v', 'V');
                var cmpFb = stable == null ? 1 : (CompareVersions(fbVer, stable.Version) ?? 0);
                if (cmpFb > 0)
                {
                    // A pre-release promoted to a full release on GitHub is still listed under
                    // launcher.prerelease in the manifest; that entry carries the update archive.
                    if (pre != null && CompareVersions(pre.Version, fbVer) == 0)
                        stable = pre;
                    else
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
                var isCustomManifest = !string.IsNullOrWhiteSpace(_customManifestUrl);
                var snap = new UpdateStatusSnapshot
                {
                    CurrentVersion = _currentVersion,
                    CheckedAt = _state != null ? _state.CheckedAt : 0,
                    State = _state != null && !string.IsNullOrEmpty(_state.LastStatus) ? _state.LastStatus : "idle",
                    Error = _state != null ? (_state.LastError ?? "") : "",
                    ConfiguredManifestUrl = _customManifestUrl ?? "",
                    CommunityPresets = manifest == null ? null : manifest.CommunityPresets
                };

                var best = ResolveBestLauncherRelease(manifest, _state != null ? _state.FallbackStableTag : null, includePrerelease);
                if (best != null)
                {
                    var cmp = CompareVersions(best.Version, _currentVersion);
                    snap.LauncherUpdateAvailable = cmp.HasValue && cmp.Value > 0;
                    snap.LauncherIsPrerelease = IsPrerelease(best.Version);
                    snap.LauncherLatestVersion = best.Version;
                    snap.LauncherLatestTag = best.Tag;
                    snap.LauncherDownloadUrl = !string.IsNullOrEmpty(best.Url) ? best.Url : CanonicalReleaseUrl(best.Tag);
                    snap.LauncherSummaryZh = best.SummaryZh ?? "";
                    snap.LauncherSummaryEn = best.SummaryEn ?? "";
                    snap.LauncherCanSelfUpdate = !isCustomManifest &&
                        snap.LauncherUpdateAvailable &&
                        !string.IsNullOrEmpty(best.WinUpdateUrl) &&
                        !string.IsNullOrEmpty(best.WinUpdateSha256);
                }

                // DLSSNR-AMD (mochizuki)
                var dnrBundled = GetBundledVersion("dlssnr", packageRoot);
                snap.DlssnrBundledVersion = dnrBundled;
                var dnrOv = ResolveActiveDlssnr();
                snap.DlssnrHasOverride = dnrOv != null;
                snap.DlssnrActiveVersion = dnrOv != null ? dnrOv.Version : dnrBundled;
                snap.DlssnrConfiguredSource = _dlssnrSource ?? "";
                snap.DlssnrActiveSource = dnrOv != null ? (dnrOv.Source ?? "") : "";
                snap.DlssnrSourceError = _dlssnrSourceError ?? "";
                var remoteDnr = manifest != null ? manifest.Dlssnr : null;
                if (remoteDnr != null && !string.Equals(remoteDnr.Source ?? "", snap.DlssnrConfiguredSource, StringComparison.OrdinalIgnoreCase))
                    remoteDnr = null;
                if (!string.IsNullOrEmpty(snap.DlssnrSourceError) && !string.IsNullOrEmpty(snap.DlssnrConfiguredSource))
                    snap.DlssnrCompatible = false;
                else
                    snap.DlssnrCompatible = remoteDnr == null || (MeetsMinVersion(remoteDnr.MinLauncherVersion) && IsLayoutSchemaSupported("dlssnr", remoteDnr.LayoutSchema));
                if (remoteDnr != null && string.IsNullOrEmpty(snap.DlssnrSourceError))
                {
                    snap.DlssnrRemoteVersion = remoteDnr.Version ?? "";
                    var srcChangedD = !string.Equals(snap.DlssnrConfiguredSource, snap.DlssnrActiveSource, StringComparison.OrdinalIgnoreCase);
                    var cmpD = CompareComponentVersions(remoteDnr.Version, snap.DlssnrActiveVersion);
                    snap.DlssnrUpdateAvailable = snap.DlssnrCompatible && (srcChangedD || (cmpD.HasValue && cmpD.Value > 0));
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
                snap.CameraFiltersConfiguredSource = _cameraFiltersSource ?? "";
                snap.CameraFiltersActiveSource = cfOv != null ? (cfOv.Source ?? "") : "";
                snap.CameraFiltersSourceError = _cameraFiltersSourceError ?? "";
                var remoteCf = manifest != null ? manifest.CameraFilters : null;
                if (remoteCf != null && !string.Equals(remoteCf.Source ?? "", snap.CameraFiltersConfiguredSource, StringComparison.OrdinalIgnoreCase))
                    remoteCf = null;
                if (!string.IsNullOrEmpty(snap.CameraFiltersSourceError) && !string.IsNullOrEmpty(snap.CameraFiltersConfiguredSource))
                    snap.CameraFiltersCompatible = false;
                else
                    snap.CameraFiltersCompatible = remoteCf == null || (MeetsMinVersion(remoteCf.MinLauncherVersion) && IsLayoutSchemaSupported("cameraFilters", remoteCf.LayoutSchema));
                if (remoteCf != null && string.IsNullOrEmpty(snap.CameraFiltersSourceError))
                {
                    snap.CameraFiltersRemoteVersion = remoteCf.Version ?? "";
                    var srcChangedCf = !string.Equals(snap.CameraFiltersConfiguredSource, snap.CameraFiltersActiveSource, StringComparison.OrdinalIgnoreCase);
                    var cmpCf = CompareComponentVersions(remoteCf.Version, snap.CameraFiltersActiveVersion);
                    snap.CameraFiltersUpdateAvailable = snap.CameraFiltersCompatible && (srcChangedCf || (cmpCf.HasValue && cmpCf.Value > 0));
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

                var redRtBundled = GetBundledVersion("redrt", packageRoot);
                snap.RedRtBundledVersion = redRtBundled ?? "";
                var redRtOv = ResolveActiveRedRt();
                snap.RedRtHasOverride = redRtOv != null;
                snap.RedRtActiveVersion = redRtOv != null ? redRtOv.Version : snap.RedRtBundledVersion;
                var remoteRedRt = manifest != null ? manifest.RedRt : null;
                snap.RedRtPresent = remoteRedRt != null || redRtOv != null || !string.IsNullOrEmpty(snap.RedRtBundledVersion);
                snap.RedRtCompatible = remoteRedRt == null || (MeetsMinVersion(remoteRedRt.MinLauncherVersion) && IsLayoutSchemaSupported("redrt", remoteRedRt.LayoutSchema));
                if (remoteRedRt != null)
                {
                    snap.RedRtRemoteVersion = remoteRedRt.Version ?? "";
                    if (string.IsNullOrWhiteSpace(snap.RedRtActiveVersion))
                        snap.RedRtUpdateAvailable = snap.RedRtCompatible && !string.IsNullOrWhiteSpace(remoteRedRt.Version);
                    else
                    {
                        var cmpRedRt = CompareComponentVersions(remoteRedRt.Version, snap.RedRtActiveVersion);
                        snap.RedRtUpdateAvailable = snap.RedRtCompatible && cmpRedRt.HasValue && cmpRedRt.Value > 0;
                    }
                }

                // OptiPatcher
                var cachedOp = ResolveActiveOptiPatcherPath(packageRoot);
                var activeOp = cachedOp ?? ResolveBundledOptiPatcherPath(packageRoot);
                var activeOpSha = ResolveEffectiveOptiPatcherSha256(packageRoot, activeOp, !string.IsNullOrEmpty(cachedOp));
                var remoteOp = manifest != null ? manifest.OptiPatcher : null;
                snap.OptiPatcherHasOverride = !string.IsNullOrEmpty(cachedOp);
                snap.OptiPatcherLocalSha = activeOpSha.Length >= 12 ? activeOpSha.Substring(0, 12) : activeOpSha;
                if (snap.OptiPatcherHasOverride && File.Exists(_optiPatcherMetaPath))
                {
                    try
                    {
                        var meta = JsonUtil.Read<CachedBinaryMeta>(File.ReadAllText(_optiPatcherMetaPath, Encoding.UTF8));
                        if (meta != null) snap.OptiPatcherOverrideUpdated = meta.Updated ?? "";
                    }
                    catch { }
                }
                snap.OptiPatcherCompatible = remoteOp == null || MeetsMinVersion(remoteOp.MinLauncherVersion);
                if (remoteOp != null)
                {
                    snap.OptiPatcherRemoteVersion = remoteOp.Version ?? "";
                    snap.OptiPatcherRemoteUpdated = remoteOp.Updated ?? "";
                    var staleStaticOp = (!isCustomManifest || IsDefaultOptiPatcherRollingUrl(remoteOp.Url)) &&
                        IsOptiPatcherStaticFallbackStale(remoteOp, activeOp, snap.OptiPatcherOverrideUpdated);
                    snap.OptiPatcherUpdateAvailable = snap.OptiPatcherCompatible &&
                        !staleStaticOp &&
                        !string.IsNullOrEmpty(remoteOp.Sha256) &&
                        !string.IsNullOrEmpty(activeOpSha) &&
                        !string.Equals(activeOpSha, remoteOp.Sha256, StringComparison.OrdinalIgnoreCase);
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

        void ResolveDirectComponentSource(
            string component,
            string configuredSource,
            bool includePrerelease,
            UpdateProxyConfig cleanProxy,
            out UpdateManifestDlssnrItem dnrOut,
            out UpdateManifestBinaryItem cfOut,
            out string errorOut)
        {
            dnrOut = null;
            cfOut = null;
            errorOut = "";
            try
            {
                var repoUrl = ResolveComponentRepoUrl(component, configuredSource);
                var m = ForgeRepoUrlRegex.Match(repoUrl ?? "");
                if (!m.Success)
                {
                    errorOut = "Invalid component source repository.";
                    return;
                }
                var host = m.Groups[1].Value.ToLowerInvariant();
                var repoPath = m.Groups[2].Value.Trim('/');
                if (repoPath.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                    repoPath = repoPath.Substring(0, repoPath.Length - 4).Trim('/');
                var isGitHub = host == "github.com";

                if (isGitHub)
                {
                    var apiUrl = "https://api.github.com/repos/" + repoPath + "/releases?per_page=8";
                    var body = DownloadWithFallback(apiUrl, MaxJsonBytes, 15000, "", cleanProxy, true);
                    var rels = JsonUtil.Read<GitHubReleaseDto[]>(Encoding.UTF8.GetString(body));
                    if (rels == null || rels.Length == 0)
                    {
                        errorOut = "No releases found on GitHub repository.";
                        return;
                    }
                    var passLimit = includePrerelease ? 1 : 2;
                    for (var pass = 0; pass < passLimit; pass++)
                    {
                        for (var i = 0; i < rels.Length; i++)
                        {
                            var rel = rels[i];
                            if (rel == null || rel.Draft) continue;
                            if (pass == 0 && !includePrerelease && rel.Prerelease) continue;
                            var tag = (rel.TagName ?? "").Trim();
                            if (tag.Length == 0 || tag.Length > 64 || tag.IndexOf('/') >= 0 || tag.IndexOf('\\') >= 0 || tag.IndexOf("..", StringComparison.Ordinal) >= 0) continue;
                            var ver = tag.TrimStart('v', 'V');
                            if (ver.Length == 0) continue;
                            var updated = !string.IsNullOrEmpty(rel.PublishedAt) && rel.PublishedAt.Length >= 10 ? rel.PublishedAt.Substring(0, 10) : "";
                            var rawAssets = rel.Assets ?? new GitHubAssetDto[0];
                            var cands = new DirectAssetCandidate[rawAssets.Length];
                            for (var j = 0; j < rawAssets.Length; j++)
                            {
                                var a = rawAssets[j];
                                if (a == null) continue;
                                var sha = "";
                                if (!string.IsNullOrEmpty(a.Digest) && a.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                                {
                                    var h = a.Digest.Substring(7).Trim().ToLowerInvariant();
                                    if (Sha256Regex.IsMatch(h)) sha = h;
                                }
                                cands[j] = new DirectAssetCandidate { Name = a.Name ?? "", Url = a.BrowserDownloadUrl ?? "", Sha256 = sha };
                            }
                            if (string.Equals(component, "dlssnr", StringComparison.OrdinalIgnoreCase))
                            {
                                var selD = SelectDlssnrWinAssets(cands);
                                if (selD != null && IsAllowedManifestTargetUrl("dlssnr", selD.Url64, repoUrl))
                                {
                                    var allow32 = !string.IsNullOrEmpty(selD.Url32) && IsAllowedManifestTargetUrl("dlssnr", selD.Url32, repoUrl);
                                    dnrOut = new UpdateManifestDlssnrItem
                                    {
                                        Version = ver,
                                        LayoutSchema = 1,
                                        Updated = updated,
                                        Win64Url = selD.Url64,
                                        Win64Sha256 = selD.Sha64 ?? "",
                                        Win64FallbackUrl = selD.Fallback64 != null ? selD.Fallback64.Url : null,
                                        Win64FallbackSha256 = selD.Fallback64 != null ? selD.Fallback64.Sha256 : null,
                                        Win32Url = allow32 ? selD.Url32 : "",
                                        Win32Sha256 = allow32 ? (selD.Sha32 ?? "") : "",
                                        Source = configuredSource
                                    };
                                    return;
                                }
                            }
                            else
                            {
                                var selC = SelectCameraFiltersWinAsset(cands);
                                if (selC != null && IsAllowedManifestTargetUrl("cameraFilters", selC.Url, repoUrl))
                                {
                                    var selC7z = SelectCameraFiltersWin7zAsset(cands);
                                    var allowC7z = selC7z != null && IsAllowedManifestTargetUrl("cameraFilters", selC7z.Url, repoUrl);
                                    cfOut = new UpdateManifestBinaryItem
                                    {
                                        Version = ver,
                                        LayoutSchema = 1,
                                        Updated = updated,
                                        Url = selC.Url,
                                        Sha256 = selC.Sha256 ?? "",
                                        Url7z = allowC7z ? selC7z.Url : "",
                                        Sha256_7z = allowC7z ? (selC7z.Sha256 ?? "") : "",
                                        Source = configuredSource
                                    };
                                    return;
                                }
                            }
                        }
                    }
                    errorOut = "No compatible Windows zip archive found in repository releases.";
                    return;
                }

                // GitLab releases API
                var glUrl = "https://gitlab.com/api/v4/projects/" + Uri.EscapeDataString(repoPath) + "/releases?per_page=8";
                var glBody = DownloadWithFallback(glUrl, MaxJsonBytes, 15000, "", cleanProxy, true);
                var glRels = JsonUtil.Read<GitLabReleaseDto[]>(Encoding.UTF8.GetString(glBody));
                if (glRels == null || glRels.Length == 0)
                {
                    errorOut = "No releases found on GitLab repository.";
                    return;
                }
                for (var i = 0; i < glRels.Length; i++)
                {
                    var rel = glRels[i];
                    if (rel == null) continue;
                    var tag = (rel.TagName ?? "").Trim();
                    if (tag.Length == 0 || tag.Length > 64 || tag.IndexOf('/') >= 0 || tag.IndexOf('\\') >= 0 || tag.IndexOf("..", StringComparison.Ordinal) >= 0) continue;
                    var ver = tag.TrimStart('v', 'V');
                    if (ver.Length == 0) continue;
                    var updated = !string.IsNullOrEmpty(rel.ReleasedAt) && rel.ReleasedAt.Length >= 10 ? rel.ReleasedAt.Substring(0, 10) : "";
                    var links = rel.Assets != null && rel.Assets.Links != null ? rel.Assets.Links : new GitLabLinkDto[0];
                    var cands = new DirectAssetCandidate[links.Length];
                    for (var j = 0; j < links.Length; j++)
                    {
                        var l = links[j];
                        if (l == null) continue;
                        var u = !string.IsNullOrEmpty(l.Url) ? l.Url : (l.DirectAssetUrl ?? "");
                        var nm = !string.IsNullOrEmpty(l.Name) ? l.Name : "";
                        if (string.IsNullOrEmpty(nm) && !string.IsNullOrEmpty(u))
                        {
                            Uri lu;
                            if (Uri.TryCreate(u, UriKind.Absolute, out lu)) nm = Path.GetFileName(lu.AbsolutePath);
                        }
                        cands[j] = new DirectAssetCandidate { Name = nm, Url = u, Sha256 = "" };
                    }
                    if (string.Equals(component, "dlssnr", StringComparison.OrdinalIgnoreCase))
                    {
                        var selD = SelectDlssnrWinAssets(cands);
                        if (selD != null && IsAllowedManifestTargetUrl("dlssnr", selD.Url64, repoUrl))
                        {
                            var allow32 = !string.IsNullOrEmpty(selD.Url32) && IsAllowedManifestTargetUrl("dlssnr", selD.Url32, repoUrl);
                            dnrOut = new UpdateManifestDlssnrItem
                            {
                                Version = ver,
                                LayoutSchema = 1,
                                Updated = updated,
                                Win64Url = selD.Url64,
                                Win64Sha256 = "",
                                Win64FallbackUrl = selD.Fallback64 != null ? selD.Fallback64.Url : null,
                                Win32Url = allow32 ? selD.Url32 : "",
                                Win32Sha256 = "",
                                Source = configuredSource
                            };
                            return;
                        }
                    }
                    else
                    {
                        var selC = SelectCameraFiltersWinAsset(cands);
                        if (selC != null && IsAllowedManifestTargetUrl("cameraFilters", selC.Url, repoUrl))
                        {
                            var selC7z = SelectCameraFiltersWin7zAsset(cands);
                            var allowC7z = selC7z != null && IsAllowedManifestTargetUrl("cameraFilters", selC7z.Url, repoUrl);
                            cfOut = new UpdateManifestBinaryItem
                            {
                                Version = ver,
                                LayoutSchema = 1,
                                Updated = updated,
                                Url = selC.Url,
                                Sha256 = "",
                                Url7z = allowC7z ? selC7z.Url : "",
                                Sha256_7z = "",
                                Source = configuredSource
                            };
                            return;
                        }
                    }
                }
                errorOut = "No compatible Windows zip archive found in GitLab releases.";
            }
            catch (Exception ex)
            {
                errorOut = ex.Message;
            }
        }

        void ResolveLiveOptiPatcherRolling(
            string prevEtag,
            UpdateManifestBinaryItem prevLive,
            UpdateProxyConfig cleanProxy,
            out UpdateManifestBinaryItem liveOut,
            out string newEtagOut)
        {
            liveOut = null;
            newEtagOut = prevEtag ?? "";
            try
            {
                var res = FetchHttps(OptiPatcherRollingApiUrl, "GET", MaxJsonBytes, 12000, "", prevEtag ?? "", cleanProxy, true, true);
                if (res.StatusCode == 304 && prevLive != null &&
                    !string.IsNullOrEmpty(prevLive.Sha256) && Sha256Regex.IsMatch(prevLive.Sha256.ToLowerInvariant()) &&
                    IsAllowedManifestTargetUrl("optipatcher", prevLive.Url, null))
                {
                    liveOut = new UpdateManifestBinaryItem
                    {
                        Version = prevLive.Version ?? "",
                        Updated = prevLive.Updated ?? "",
                        Url = prevLive.Url,
                        Sha256 = prevLive.Sha256.ToLowerInvariant(),
                        MinLauncherVersion = prevLive.MinLauncherVersion ?? "",
                        Source = OptiPatcherLiveSourceTag
                    };
                    return;
                }
                if (res.StatusCode == 200 && res.Body != null)
                {
                    var parsed = ParseOptiPatcherRollingReleaseJson(Encoding.UTF8.GetString(res.Body));
                    if (parsed != null)
                    {
                        liveOut = parsed;
                        newEtagOut = res.ETag ?? "";
                    }
                }
            }
            catch { }
        }

        static bool IsManifestNotFoundError(Exception ex)
        {
            if (ex == null || string.IsNullOrEmpty(ex.Message)) return false;
            return string.Equals(ex.Message, "HTTP 404", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ex.Message, "HTTP 410", StringComparison.OrdinalIgnoreCase);
        }

        HttpFetchResult FetchManifestResponse(string customManifest, string etag, UpdateProxyConfig proxy, CancellationToken cancellationToken)
        {
            var isCustom = !string.IsNullOrEmpty(customManifest);
            if (isCustom)
            {
                return FetchHttps(customManifest, "GET", MaxJsonBytes, 12000,
                    "", etag, proxy, true, true, null, cancellationToken);
            }
            try
            {
                return FetchHttps(ManifestUrl, "GET", MaxJsonBytes, 12000,
                    "", etag, proxy, false, true, null, cancellationToken);
            }
            catch (Exception ex)
            {
                if (!IsManifestNotFoundError(ex) || string.Equals(ManifestUrl, AltManifestUrl, StringComparison.OrdinalIgnoreCase))
                    throw;
                return FetchHttps(AltManifestUrl, "GET", MaxJsonBytes, 12000,
                    "", "", proxy, false, true, null, cancellationToken);
            }
        }

        internal Task<CommunityPresetManifest> ReadCommunityPresetManifestAsync(UpdateProxyConfig proxy, CancellationToken cancellationToken)
        {
            return Task.Run(delegate
            {
                if (IsNetworkDisabled()) throw new IOException("Network is disabled.");
                string customManifest;
                lock (_gate) customManifest = _customManifestUrl ?? "";
                var response = FetchManifestResponse(customManifest, "", proxy, cancellationToken);
                if (response.Body == null) throw new InvalidDataException("The update manifest returned no data.");
                UpdateManifestDocument doc;
                try { doc = JsonUtil.Read<UpdateManifestDocument>(Encoding.UTF8.GetString(response.Body)); }
                catch (SerializationException ex) { throw new InvalidDataException("The update manifest returned invalid JSON.", ex); }
                if (doc == null || doc.Schema != 1) throw new InvalidDataException("Unsupported manifest schema.");
                lock (_gate)
                {
                    if (!string.Equals(_customManifestUrl ?? "", customManifest, StringComparison.OrdinalIgnoreCase)) return null;
                    return doc.CommunityPresets;
                }
            }, cancellationToken);
        }

        public Task<UpdateStatusSnapshot> CheckAsync(bool force, bool includePrerelease, string mirror, string packageRoot, ProxyRecommendations recommendations, UpdateProxyConfig proxy)
        {
            return Task.Run(delegate
            {
                SanitizeMirror(mirror);
                var cleanProxy = proxy != null ? SanitizeProxy(proxy.Mode, proxy.Host, proxy.Port) : new UpdateProxyConfig { Mode = "system", Host = "", Port = 0 };
                lock (_checkGate)
                {
                    string customManifest;
                    string dnrSrc;
                    string cfSrc;
                    string prevOpEtag;
                    UpdateManifestBinaryItem prevOpLive;
                    lock (_gate)
                    {
                        customManifest = _customManifestUrl ?? "";
                        dnrSrc = _dlssnrSource ?? "";
                        cfSrc = _cameraFiltersSource ?? "";
                        prevOpEtag = _state.OptiPatcherEtag ?? "";
                        prevOpLive = _state.OptiPatcherLive;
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
                    var etagValidForVersion = string.Equals(_state.ManifestLauncherVersion ?? "", _currentVersion, StringComparison.OrdinalIgnoreCase);
                    string newEtag = etagValidForVersion ? (_state.ManifestEtag ?? "") : "";
                    string err = "";
                    var isCustomManifest = !string.IsNullOrEmpty(customManifest);
                    try
                    {
                        var res = FetchManifestResponse(customManifest, newEtag, cleanProxy, CancellationToken.None);
                        if (res.StatusCode == 304 && _state.Manifest != null)
                        {
                            manifest = _state.Manifest;
                        }
                        else if (res.StatusCode == 200 && res.Body != null)
                        {
                            var json = Encoding.UTF8.GetString(res.Body);
                            manifest = ValidateManifest(JsonUtil.Read<UpdateManifestDocument>(json), customManifest);
                            newEtag = res.ETag ?? "";
                        }
                    }
                    catch (Exception ex) { err = ex.Message; }

                    string fbTag = null;
                    if (!isCustomManifest)
                    {
                        try { fbTag = FetchReleasesLatestTag("", 12000, cleanProxy); }
                        catch { }
                    }

                    var baseOp = manifest != null ? manifest.OptiPatcher : null;
                    UpdateManifestBinaryItem liveOp = null;
                    var newOpEtag = prevOpEtag;
                    if (manifest != null && !isCustomManifest &&
                        (baseOp == null || string.IsNullOrWhiteSpace(baseOp.Url) || IsDefaultOptiPatcherRollingUrl(baseOp.Url)))
                    {
                        ResolveLiveOptiPatcherRolling(prevOpEtag, prevOpLive, cleanProxy, out liveOp, out newOpEtag);
                    }

                    var manifestFetched = manifest != null;
                    UpdateManifestDlssnrItem directDnr = null;
                    UpdateManifestBinaryItem directCf = null;
                    var dnrErr = "";
                    var cfErr = "";
                    if (!string.IsNullOrEmpty(dnrSrc))
                    {
                        UpdateManifestBinaryItem unusedCf;
                        ResolveDirectComponentSource("dlssnr", dnrSrc, includePrerelease, cleanProxy, out directDnr, out unusedCf, out dnrErr);
                    }
                    if (!string.IsNullOrEmpty(cfSrc))
                    {
                        UpdateManifestDlssnrItem unusedDnr;
                        ResolveDirectComponentSource("cameraFilters", cfSrc, includePrerelease, cleanProxy, out unusedDnr, out directCf, out cfErr);
                    }

                    lock (_gate)
                    {
                        if (!string.Equals(_customManifestUrl ?? "", customManifest, StringComparison.OrdinalIgnoreCase) ||
                            !string.Equals(_dlssnrSource ?? "", dnrSrc, StringComparison.OrdinalIgnoreCase) ||
                            !string.Equals(_cameraFiltersSource ?? "", cfSrc, StringComparison.OrdinalIgnoreCase))
                        {
                            return GetSnapshot(includePrerelease, packageRoot, recommendations);
                        }
                        _dlssnrSourceError = dnrErr;
                        _cameraFiltersSourceError = cfErr;
                        if (manifest == null && (directDnr != null || directCf != null || liveOp != null) && _state.Manifest != null)
                            manifest = _state.Manifest;
                        if (manifest == null && (directDnr != null || directCf != null || liveOp != null))
                            manifest = new UpdateManifestDocument { Schema = 1, Launcher = new UpdateManifestLauncher() };
                        if (liveOp != null)
                        {
                            var minVer = (manifest != null && manifest.OptiPatcher != null && !string.IsNullOrEmpty(manifest.OptiPatcher.MinLauncherVersion))
                                ? manifest.OptiPatcher.MinLauncherVersion
                                : (liveOp.MinLauncherVersion ?? "");
                            liveOp.MinLauncherVersion = minVer;
                            _state.OptiPatcherLive = liveOp;
                            _state.OptiPatcherEtag = newOpEtag;
                        }
                        if (manifest != null)
                        {
                            if (!string.IsNullOrEmpty(dnrSrc)) manifest.Dlssnr = directDnr;
                            if (!string.IsNullOrEmpty(cfSrc)) manifest.CameraFilters = directCf;
                            if (liveOp != null) manifest.OptiPatcher = liveOp;
                        }

                        if (manifest != null)
                        {
                            _state.Manifest = manifest;
                            _state.ManifestEtag = newEtag;
                            _state.ManifestLauncherVersion = _currentVersion;
                        }
                        if (!string.IsNullOrEmpty(fbTag)) _state.FallbackStableTag = fbTag;
                        if (manifestFetched)
                        {
                            _state.CheckedAt = NowUnix();
                            _state.LastStatus = "ok";
                            _state.LastError = "";
                        }
                        else
                        {
                            _state.LastStatus = "offline";
                            _state.LastError = string.IsNullOrEmpty(err) ? "Unable to reach GitHub." : err;
                        }
                        _state.SourceManifestUrl = customManifest;
                        _state.SourceDlssnr = dnrSrc;
                        _state.SourceCameraFilters = cfSrc;
                        SaveState();
                        return GetSnapshot(includePrerelease, packageRoot, recommendations);
                    }
                }
            });
        }

        byte[] DownloadWithFallback(string url, int maxBytes, int timeoutMs, string cleanMirror, UpdateProxyConfig cleanProxy)
        {
            return DownloadWithFallback(url, maxBytes, timeoutMs, cleanMirror, cleanProxy, false, false, null);
        }

        byte[] DownloadWithFallback(string url, int maxBytes, int timeoutMs, string cleanMirror, UpdateProxyConfig cleanProxy, bool allowCustomOrigin, bool sameHostOnly = false, Action<long, long> onProgress = null, CancellationToken cancellation = default(CancellationToken))
        {
            try
            {
                var r = FetchHttps(url, "GET", maxBytes, timeoutMs, cleanMirror, "", cleanProxy, allowCustomOrigin, sameHostOnly, onProgress, cancellation);
                if (r.StatusCode == 200 && r.Body != null) return r.Body;
                throw new InvalidOperationException("HTTP " + r.StatusCode.ToString(CultureInfo.InvariantCulture));
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                if (string.IsNullOrEmpty(cleanMirror)) throw;
                if (onProgress != null) { try { onProgress(0, -1); } catch { } }
                var r2 = FetchHttps(url, "GET", maxBytes, timeoutMs, "", "", cleanProxy, allowCustomOrigin, sameHostOnly, onProgress, cancellation);
                if (r2.StatusCode == 200 && r2.Body != null) return r2.Body;
                throw;
            }
        }

        static void ActivateComponentStage(string root, string stage, string dir, ActiveComponentPointer pointer)
        {
            var finalDir = Path.Combine(root, dir);
            if (Directory.Exists(ToLongPath(finalDir)))
            {
                dir = Guid.NewGuid().ToString("N").Substring(0, 12);
                finalDir = Path.Combine(root, dir);
            }
            Directory.Move(ToLongPath(stage), ToLongPath(finalDir));
            pointer.Dir = dir;
            AtomicWriteBytes(Path.Combine(root, "active.json"), Encoding.UTF8.GetBytes(JsonUtil.Write(pointer)));
            PruneOldComponentDirs(root, dir);
        }

        static void PruneOldComponentDirs(string compRoot, string keepDir)
        {
            try
            {
                var ioRoot = ToLongPath(compRoot);
                if (!Directory.Exists(ioRoot)) return;
                foreach (var dir in Directory.GetDirectories(ioRoot))
                {
                    var name = Path.GetFileName(dir);
                    if (!Sha12Regex.IsMatch(name)) continue;
                    if (string.Equals(name, keepDir, StringComparison.OrdinalIgnoreCase)) continue;
                    TryDeleteTree(dir);
                }
            }
            catch { }
        }

        static void CopyDirMissingOnly(string srcDir, string dstDir)
        {
            if (string.IsNullOrEmpty(srcDir)) return;
            var ioSrc = ToLongPath(srcDir);
            if (!Directory.Exists(ioSrc) || IsReparsePoint(ioSrc)) return;
            var ioDst = ToLongPath(dstDir);
            Directory.CreateDirectory(ioDst);
            foreach (var file in Directory.GetFiles(ioSrc))
            {
                if (IsReparsePoint(file)) continue;
                var dst = Path.Combine(ioDst, Path.GetFileName(file));
                if (!File.Exists(dst)) File.Copy(file, dst, false);
            }
            foreach (var sub in Directory.GetDirectories(ioSrc))
            {
                if (IsReparsePoint(sub)) continue;
                CopyDirMissingOnly(sub, Path.Combine(ioDst, Path.GetFileName(sub)));
            }
        }

        byte[] DownloadDlssnrAsset(string url, string sha, string urlRef, string mirror, UpdateProxyConfig proxy, bool direct, bool customOrigin, Action<long, long> onProgress, CancellationToken cancellation)
        {
            var hasSha = !string.IsNullOrEmpty(sha);
            if (!IsAllowedManifestTargetUrl("dlssnr", url, urlRef) || (hasSha ? !Sha256Regex.IsMatch(sha) : !direct))
                throw new InvalidOperationException("Invalid DLSSNR-AMD archive metadata.");
            var zip = DownloadWithFallback(url, MaxDlssnrArchiveBytes, 0, direct ? "" : mirror, proxy, customOrigin, !hasSha, onProgress, cancellation);
            if (hasSha && !string.Equals(Sha256Hex(zip), sha, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("DLSSNR-AMD archive SHA-256 mismatch.");
            cancellation.ThrowIfCancellationRequested();
            return zip;
        }

        public Task<bool> ApplyTargetAsync(string target, string mirror, string packageRoot, ProxyRecommendations recommendations, UpdateProxyConfig proxy)
        {
            return ApplyTargetAsync(target, mirror, packageRoot, recommendations, proxy, null);
        }

        public Task<bool> ApplyTargetAsync(string target, string mirror, string packageRoot, ProxyRecommendations recommendations, UpdateProxyConfig proxy, Action<long, long> onProgress, CancellationToken cancellation = default(CancellationToken), Action beforeCommit = null, Action<string, string> onStage = null)
        {
            return Task.Run(delegate
            {
                cancellation.ThrowIfCancellationRequested();
                if (IsNetworkDisabled()) throw new InvalidOperationException("Network is disabled.");
                if (!string.IsNullOrWhiteSpace(packageRoot)) SetPackageRoot(packageRoot);
                var cleanMirror = SanitizeMirror(mirror);
                var cleanProxy = proxy != null ? SanitizeProxy(proxy.Mode, proxy.Host, proxy.Port) : new UpdateProxyConfig { Mode = "system", Host = "", Port = 0 };
                UpdateManifestDocument manifest;
                string manifestUrl;
                string dnrConfiguredSource;
                string cfConfiguredSource;
                string dnrSourceError;
                string cfSourceError;
                lock (_gate)
                {
                    manifest = _state != null ? _state.Manifest : null;
                    manifestUrl = _customManifestUrl ?? "";
                    dnrConfiguredSource = _dlssnrSource ?? "";
                    cfConfiguredSource = _cameraFiltersSource ?? "";
                    dnrSourceError = _dlssnrSourceError ?? "";
                    cfSourceError = _cameraFiltersSourceError ?? "";
                }
                if (manifest == null) throw new InvalidOperationException("Check for updates first.");
                var isCustomManifest = !string.IsNullOrEmpty(manifestUrl);

                if (target == "optipatcher")
                {
                    var spec = manifest.OptiPatcher;
                    if (spec == null) throw new InvalidOperationException("No OptiPatcher entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsAllowedManifestTargetUrl("optipatcher", spec.Url, manifestUrl) || string.IsNullOrEmpty(spec.Sha256) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid OptiPatcher manifest entry.");
                    var cachedOp = ResolveActiveOptiPatcherPath(packageRoot);
                    var activeOp = cachedOp ?? ResolveBundledOptiPatcherPath(packageRoot);
                    var activeOpSha = ResolveEffectiveOptiPatcherSha256(packageRoot, activeOp, !string.IsNullOrEmpty(cachedOp));
                    if (!string.IsNullOrEmpty(activeOpSha) && string.Equals(activeOpSha, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        return false;
                    var cachedOpMetaUpdated = "";
                    if (!string.IsNullOrEmpty(cachedOp) && File.Exists(_optiPatcherMetaPath))
                    {
                        try
                        {
                            var opMeta = JsonUtil.Read<CachedBinaryMeta>(File.ReadAllText(_optiPatcherMetaPath, Encoding.UTF8));
                            if (opMeta != null) cachedOpMetaUpdated = opMeta.Updated ?? "";
                        }
                        catch { }
                    }
                    if ((!isCustomManifest || IsDefaultOptiPatcherRollingUrl(spec.Url)) &&
                        IsOptiPatcherStaticFallbackStale(spec, activeOp, cachedOpMetaUpdated))
                        return false;
                    EnsureUpdatesDirWritable();
                    var data = DownloadWithFallback(spec.Url, MaxBinaryBytes, 0, cleanMirror, cleanProxy, isCustomManifest, false, onProgress, cancellation);
                    var actual = Sha256Hex(data);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("OptiPatcher.asi SHA-256 mismatch (rolling build may have updated).");
                    if (!IsValidAsiPe64(data))
                        throw new InvalidDataException("Downloaded OptiPatcher.asi failed 64-bit DLL PE validation.");
                    cancellation.ThrowIfCancellationRequested();
                    if (beforeCommit != null) beforeCommit();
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
                    if (!IsAllowedManifestTargetUrl("presetsOverlay", spec.Url, manifestUrl) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid presetsOverlay manifest entry.");
                    if (spec.Revision <= BuiltInAsiPresets.ActiveRevision)
                        return false;
                    EnsureUpdatesDirWritable();
                    var data = DownloadWithFallback(spec.Url, MaxJsonBytes, 15000, cleanMirror, cleanProxy, isCustomManifest, false, onProgress, cancellation);
                    var actual = Sha256Hex(data);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Presets overlay SHA-256 mismatch.");
                    if (BuiltInAsiPresets.ValidateOverlayBytes(data) == null)
                        throw new InvalidDataException("Presets overlay failed schema validation.");
                    cancellation.ThrowIfCancellationRequested();
                    if (beforeCommit != null) beforeCommit();
                    AtomicWriteBytes(_presetsOverlayPath, data);
                    BuiltInAsiPresets.LoadOverlay(_presetsOverlayPath);
                    return true;
                }

                if (target == "launcherOverrides")
                {
                    var spec = manifest.LauncherOverrides;
                    if (spec == null) throw new InvalidOperationException("No launcherOverrides entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsAllowedManifestTargetUrl("launcherOverrides", spec.Url, manifestUrl) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid launcherOverrides manifest entry.");
                    if (recommendations == null) throw new InvalidOperationException("Recommendation catalog unavailable.");
                    if (spec.Revision <= recommendations.OverrideRevision)
                        return false;
                    var data = DownloadWithFallback(spec.Url, MaxJsonBytes, 15000, cleanMirror, cleanProxy, isCustomManifest, false, onProgress, cancellation);
                    var actual = Sha256Hex(data);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Launcher overrides SHA-256 mismatch.");
                    cancellation.ThrowIfCancellationRequested();
                    if (beforeCommit != null) beforeCommit();
                    if (recommendations.ApplyOverridesPayload(data) == "busy")
                        throw new InvalidOperationException("Another launcher is updating recommendations.");
                    return true;
                }

                if (target == "openrr")
                {
                    var spec = manifest.OpenRr;
                    if (spec == null) throw new InvalidOperationException("No OtterRR entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsLayoutSchemaSupported("openrr", spec.LayoutSchema)) throw new InvalidOperationException("OtterRR layoutSchema " + spec.LayoutSchema.ToString(CultureInfo.InvariantCulture) + " is not supported by this launcher.");
                    if (!IsAllowedManifestTargetUrl("openrr", spec.Url, manifestUrl) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid OtterRR manifest entry.");
                    var cur = ResolveActiveOpenRr();
                    var curVer = cur != null ? cur.Version : GetBundledVersion("openrr", packageRoot);
                    var cmp = CompareComponentVersions(spec.Version, curVer);
                    if (cmp.HasValue && cmp.Value <= 0) return false;
                    EnsureUpdatesDirWritable();
                    var zip = DownloadWithFallback(spec.Url, MaxComponentArchiveBytes, 0, cleanMirror, cleanProxy, isCustomManifest, false, onProgress, cancellation);
                    var actual = Sha256Hex(zip);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("OtterRR archive SHA-256 mismatch.");
                    cancellation.ThrowIfCancellationRequested();
                    return StageOpenRrZip(zip, spec.Version, actual, spec.Updated ?? "", beforeCommit);
                }

                if (target == "opensr")
                {
                    var spec = manifest.OpenSr;
                    if (spec == null) throw new InvalidOperationException("No OpenSR entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsLayoutSchemaSupported("opensr", spec.LayoutSchema)) throw new InvalidOperationException("OpenSR layoutSchema " + spec.LayoutSchema.ToString(CultureInfo.InvariantCulture) + " is not supported by this launcher.");
                    if (!IsAllowedManifestTargetUrl("opensr", spec.Url, manifestUrl) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid OpenSR manifest entry.");
                    var cur = ResolveActiveOpenSr();
                    var curVer = cur != null ? cur.Version : GetBundledVersion("opensr", packageRoot);
                    var cmp = CompareComponentVersions(spec.Version, curVer);
                    if (cmp.HasValue && cmp.Value <= 0) return false;
                    EnsureUpdatesDirWritable();
                    var zip = DownloadWithFallback(spec.Url, MaxComponentArchiveBytes, 0, cleanMirror, cleanProxy, isCustomManifest, false, onProgress, cancellation);
                    var actual = Sha256Hex(zip);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("OpenSR archive SHA-256 mismatch.");
                    cancellation.ThrowIfCancellationRequested();
                    return StageOpenSrZip(zip, spec.Version, actual, spec.Updated ?? "", beforeCommit);
                }

                if (target == "cameraFilters")
                {
                    if (!string.IsNullOrEmpty(cfSourceError) && !string.IsNullOrEmpty(cfConfiguredSource))
                        throw new InvalidOperationException(cfSourceError);
                    var spec = manifest.CameraFilters;
                    if (spec == null) throw new InvalidOperationException("No CameraFilters entry in manifest.");
                    if (!string.Equals(spec.Source ?? "", cfConfiguredSource, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("CameraFilters update source changed; check for updates first.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsLayoutSchemaSupported("cameraFilters", spec.LayoutSchema)) throw new InvalidOperationException("CameraFilters layoutSchema " + spec.LayoutSchema.ToString(CultureInfo.InvariantCulture) + " is not supported by this launcher.");
                    var isDirect = !string.IsNullOrEmpty(spec.Source);
                    var hasSha = !string.IsNullOrEmpty(spec.Sha256);
                    var urlRef = isDirect ? ResolveComponentRepoUrl("cameraFilters", spec.Source) : manifestUrl;
                    if (!IsAllowedManifestTargetUrl("cameraFilters", spec.Url, urlRef) || (hasSha ? !Sha256Regex.IsMatch(spec.Sha256) : !isDirect))
                        throw new InvalidOperationException("Invalid CameraFilters manifest entry.");
                    var cur = ResolveActiveCameraFilters();
                    var curVer = cur != null ? cur.Version : GetBundledVersion("cameraFilters", packageRoot);
                    var srcChanged = !string.Equals(spec.Source ?? "", cur != null ? (cur.Source ?? "") : "", StringComparison.OrdinalIgnoreCase);
                    var cmp = CompareComponentVersions(spec.Version, curVer);
                    if (!srcChanged && cmp.HasValue && cmp.Value <= 0) return false;
                    EnsureUpdatesDirWritable();
                    var has7zSha = !string.IsNullOrEmpty(spec.Sha256_7z);
                    var allow7z = CanExtract7z() && !string.IsNullOrEmpty(spec.Url7z) &&
                        IsAllowedManifestTargetUrl("cameraFilters", spec.Url7z, urlRef) &&
                        (has7zSha ? Sha256Regex.IsMatch(spec.Sha256_7z) : isDirect);
                    if (allow7z)
                    {
                        var activationStarted = false;
                        Action guardedCommit = delegate
                        {
                            activationStarted = true;
                            if (beforeCommit != null) beforeCommit();
                        };
                        try
                        {
                            var arc7z = DownloadWithFallback(spec.Url7z, MaxComponentArchiveBytes, 0, isDirect ? "" : cleanMirror, cleanProxy, isDirect || isCustomManifest, !has7zSha, onProgress, cancellation);
                            var actual7z = Sha256Hex(arc7z);
                            if (has7zSha && !string.Equals(actual7z, spec.Sha256_7z, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException("CameraFilters .7z archive SHA-256 mismatch.");
                            cancellation.ThrowIfCancellationRequested();
                            return StageCameraFiltersArchive(arc7z, true, spec.Version, actual7z, spec.Updated ?? "", spec.Source ?? "", guardedCommit, isDirect ? 0 : spec.LayoutSchema);
                        }
                        catch (Exception ex)
                        {
                            if (activationStarted ||
                                !(ex is InvalidDataException || ex is InvalidOperationException || ex is WebException || ex is IOException || ex is TimeoutException || ex is System.ComponentModel.Win32Exception))
                                throw;
                        }
                    }
                    var zip = DownloadWithFallback(spec.Url, MaxComponentArchiveBytes, 0, isDirect ? "" : cleanMirror, cleanProxy, isDirect || isCustomManifest, !hasSha, onProgress, cancellation);
                    var actual = Sha256Hex(zip);
                    if (hasSha && !string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("CameraFilters archive SHA-256 mismatch.");
                    cancellation.ThrowIfCancellationRequested();
                    return StageCameraFiltersZip(zip, spec.Version, actual, spec.Updated ?? "", spec.Source ?? "", beforeCommit, isDirect ? 0 : spec.LayoutSchema);
                }

                if (target == "dlssnr")
                {
                    if (!string.IsNullOrEmpty(dnrSourceError) && !string.IsNullOrEmpty(dnrConfiguredSource))
                        throw new InvalidOperationException(dnrSourceError);
                    var spec = manifest.Dlssnr;
                    if (spec == null) throw new InvalidOperationException("No DLSSNR-AMD entry in manifest.");
                    if (!string.Equals(spec.Source ?? "", dnrConfiguredSource, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("DLSSNR-AMD update source changed; check for updates first.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsLayoutSchemaSupported("dlssnr", spec.LayoutSchema)) throw new InvalidOperationException("DLSSNR-AMD layoutSchema " + spec.LayoutSchema.ToString(CultureInfo.InvariantCulture) + " is not supported by this launcher.");
                    var isDirect = !string.IsNullOrEmpty(spec.Source);
                    var urlRef = isDirect ? ResolveComponentRepoUrl("dlssnr", spec.Source) : manifestUrl;
                    var cur = ResolveActiveDlssnr();
                    var curVer = cur != null ? cur.Version : GetBundledVersion("dlssnr", packageRoot);
                    var srcChanged = !string.Equals(spec.Source ?? "", cur != null ? (cur.Source ?? "") : "", StringComparison.OrdinalIgnoreCase);
                    var cmp = CompareComponentVersions(spec.Version, curVer);
                    if (!srcChanged && cmp.HasValue && cmp.Value <= 0) return false;
                    EnsureUpdatesDirWritable();
                    var customOrigin = isDirect || isCustomManifest;
                    byte[] zip32 = null;
                    var hasWin32 = !string.IsNullOrEmpty(spec.Win32Url) && (isDirect || !string.IsNullOrEmpty(spec.Win32Sha256));
                    return ApplyDlssnrWithFallback(isDirect && !string.IsNullOrEmpty(spec.Win64FallbackUrl), beforeCommit, commit =>
                    {
                        if (hasWin32 && onStage != null) onStage("64 位主包", "64-bit main");
                        var zip64 = DownloadDlssnrAsset(spec.Win64Url, spec.Win64Sha256, urlRef, cleanMirror, cleanProxy, isDirect, customOrigin, onProgress, cancellation);
                        if (hasWin32 && zip32 == null && !HasBundledWin32Compat(zip64))
                        {
                            if (onStage != null) onStage("32 位兼容包", "32-bit compat");
                            zip32 = DownloadDlssnrAsset(spec.Win32Url, spec.Win32Sha256, urlRef, cleanMirror, cleanProxy, isDirect, customOrigin, onProgress, cancellation);
                        }
                        return StageDlssnrZips(zip64, zip32, spec.Version, spec.Win64Sha256 != null && spec.Win64Sha256.Length > 0 ? spec.Win64Sha256 : Sha256Hex(zip64), spec.Updated ?? "", packageRoot, spec.Source ?? "", commit);
                    }, () =>
                    {
                        if (onStage != null)
                            onStage("64 位完整包（兜底）", "64-bit full (fallback)");
                        var full = DownloadDlssnrAsset(spec.Win64FallbackUrl, spec.Win64FallbackSha256, urlRef, "", cleanProxy, true, true, onProgress, cancellation);
                        if (hasWin32 && zip32 == null && !HasBundledWin32Compat(full))
                        {
                            if (onStage != null) onStage("32 位兼容包", "32-bit compat");
                            zip32 = DownloadDlssnrAsset(spec.Win32Url, spec.Win32Sha256, urlRef, cleanMirror, cleanProxy, isDirect, customOrigin, onProgress, cancellation);
                        }
                        return StageDlssnrZips(full, zip32, spec.Version, string.IsNullOrEmpty(spec.Win64FallbackSha256) ? Sha256Hex(full) : spec.Win64FallbackSha256, spec.Updated ?? "", packageRoot, spec.Source ?? "", beforeCommit);
                    });
                }

                if (target == "rtxRemixMc")
                {
                    var spec = manifest.RtxRemixMc;
                    if (spec == null) throw new InvalidOperationException("No RTX Remix Minecraft entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsLayoutSchemaSupported("rtxRemixMc", spec.LayoutSchema)) throw new InvalidOperationException("RTX Remix Minecraft layoutSchema " + spec.LayoutSchema.ToString(CultureInfo.InvariantCulture) + " is not supported by this launcher.");
                    if (!IsAllowedManifestTargetUrl("rtxRemixMc", spec.Url, manifestUrl) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid RTX Remix Minecraft manifest entry.");
                    var cur = ResolveActiveRtxRemixMc();
                    var curVer = cur != null ? cur.Version : GetBundledVersion("rtxRemixMc", packageRoot);
                    var cmp = CompareComponentVersions(spec.Version, curVer);
                    if (cmp.HasValue && cmp.Value <= 0) return false;
                    EnsureUpdatesDirWritable();
                    var zip = DownloadWithFallback(spec.Url, MaxComponentArchiveBytes, 0, cleanMirror, cleanProxy, isCustomManifest, false, onProgress, cancellation);
                    var actual = Sha256Hex(zip);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("RTX Remix Minecraft archive SHA-256 mismatch.");
                    cancellation.ThrowIfCancellationRequested();
                    return StageRtxRemixMcZip(zip, spec.Version, actual, spec.Updated ?? "", beforeCommit, spec.LayoutSchema);
                }
                if (target == "redrt")
                {
                    var spec = manifest.RedRt;
                    if (spec == null) throw new InvalidOperationException("No RedRT entry in manifest.");
                    if (!MeetsMinVersion(spec.MinLauncherVersion)) throw new InvalidOperationException("Requires newer launcher: " + spec.MinLauncherVersion);
                    if (!IsLayoutSchemaSupported("redrt", spec.LayoutSchema)) throw new InvalidOperationException("RedRT layoutSchema " + spec.LayoutSchema.ToString(CultureInfo.InvariantCulture) + " is not supported by this launcher.");
                    if (!IsAllowedManifestTargetUrl("redrt", spec.Url, manifestUrl) || !Sha256Regex.IsMatch(spec.Sha256))
                        throw new InvalidOperationException("Invalid RedRT manifest entry.");
                    var cur = ResolveActiveRedRt();
                    var curVer = cur != null ? cur.Version : GetBundledVersion("redrt", packageRoot);
                    if (!string.IsNullOrWhiteSpace(curVer))
                    {
                        var cmp = CompareComponentVersions(spec.Version, curVer);
                        if (cmp.HasValue && cmp.Value <= 0) return false;
                    }
                    EnsureUpdatesDirWritable();
                    var zip = DownloadWithFallback(spec.Url, MaxComponentArchiveBytes, 0, cleanMirror, cleanProxy, isCustomManifest, false, onProgress, cancellation);
                    var actual = Sha256Hex(zip);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("RedRT archive SHA-256 mismatch.");
                    cancellation.ThrowIfCancellationRequested();
                    return StageRedRtZip(zip, spec.Version, actual, spec.Updated ?? "", beforeCommit);
                }

                throw new ArgumentException("Unknown update target: " + target);
            });
        }

        static bool ApplyDlssnrWithFallback(bool canFallback, Action beforeCommit, Func<Action, bool> applyPrimary, Func<bool> applyFallback)
        {
            var activationStarted = false;
            try
            {
                return applyPrimary(delegate
                {
                    activationStarted = true;
                    if (beforeCommit != null) beforeCommit();
                });
            }
            catch (Exception ex)
            {
                if (activationStarted || !canFallback ||
                    !(ex is InvalidDataException || ex is InvalidOperationException || ex is WebException || ex is IOException || ex is TimeoutException))
                    throw;
                return applyFallback();
            }
        }

        public static bool IsLayoutSchemaSupported(string component, int layoutSchema)
        {
            var eff = layoutSchema <= 0 ? 1 : layoutSchema;
            if (string.Equals(component, "dlssnr", StringComparison.OrdinalIgnoreCase)) return eff == 1 || eff == 2 || eff == 3;
            if (string.Equals(component, "openrr", StringComparison.OrdinalIgnoreCase)) return eff == 1 || eff == 2;
            if (string.Equals(component, "opensr", StringComparison.OrdinalIgnoreCase)) return eff == 1 || eff == 2;
            if (string.Equals(component, "cameraFilters", StringComparison.OrdinalIgnoreCase)) return eff == 1 || eff == 2;
            if (string.Equals(component, "rtxRemixMc", StringComparison.OrdinalIgnoreCase)) return eff == 1 || eff == 2;
            if (string.Equals(component, "redrt", StringComparison.OrdinalIgnoreCase)) return eff == 1;
            return true;
        }

        int VerifyArchiveCompatJson(string stageDir, string component, int expectedLayoutSchema = 0)
        {
            string path = null;
            if (string.Equals(component, "cameraFilters", StringComparison.OrdinalIgnoreCase))
            {
                var cfCandidates = new[]
                {
                    Path.Combine(stageDir, "compat.json"),
                    Path.Combine(stageDir, "OptiScaler", "plugins", "compat.json"),
                    Path.Combine(stageDir, "plugins", "compat.json"),
                    Path.Combine(stageDir, "CameraFilters", "compat.json"),
                    Path.Combine(stageDir, "OptiScaler", "plugins", "CameraFilters", "compat.json"),
                    Path.Combine(stageDir, "plugins", "CameraFilters", "compat.json")
                };
                for (var i = 0; i < cfCandidates.Length; i++)
                {
                    var ioCand = ToLongPath(cfCandidates[i]);
                    if (File.Exists(ioCand) || IsReparsePoint(ioCand))
                    {
                        path = ioCand;
                        break;
                    }
                }
            }
            else
            {
                var rootCompat = ToLongPath(Path.Combine(stageDir, "compat.json"));
                if (File.Exists(rootCompat) || IsReparsePoint(rootCompat))
                {
                    path = rootCompat;
                }
                else
                {
                    string subPath = null;
                    if (string.Equals(component, "opensr", StringComparison.OrdinalIgnoreCase))
                        subPath = Path.Combine(stageDir, "opensr-amd", "compat.json");
                    else if (string.Equals(component, "openrr", StringComparison.OrdinalIgnoreCase))
                        subPath = Path.Combine(stageDir, "OtterRR", "compat.json");
                    else if (string.Equals(component, "dlssnr", StringComparison.OrdinalIgnoreCase))
                        subPath = Path.Combine(stageDir, "components", "dlssnr", "compat.json");
                    if (subPath != null)
                    {
                        var ioSub = ToLongPath(subPath);
                        if (File.Exists(ioSub) || IsReparsePoint(ioSub))
                            path = ioSub;
                    }
                }
            }
            if (path == null)
            {
                if (string.Equals(component, "rtxRemixMc", StringComparison.OrdinalIgnoreCase) && expectedLayoutSchema >= 2)
                    throw new InvalidDataException("rtxRemixMc archive missing required compat.json for layoutSchema >= 2.");
                return expectedLayoutSchema > 0 ? Math.Max(1, expectedLayoutSchema) : 1;
            }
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
            var hasExplicitSchema = meta.LayoutSchema > 0;
            var compatSchema = hasExplicitSchema ? meta.LayoutSchema : 1;
            if (hasExplicitSchema && !IsLayoutSchemaSupported(component, meta.LayoutSchema))
                throw new InvalidDataException(component + " archive layoutSchema " + meta.LayoutSchema.ToString(CultureInfo.InvariantCulture) + " is not supported by this launcher.");
            if (hasExplicitSchema && expectedLayoutSchema > 0 && compatSchema != expectedLayoutSchema)
                throw new InvalidDataException(component + " archive layoutSchema " + compatSchema.ToString(CultureInfo.InvariantCulture) + " does not match manifest layoutSchema " + expectedLayoutSchema.ToString(CultureInfo.InvariantCulture) + ".");
            if (!string.IsNullOrWhiteSpace(meta.MinLauncherVersion) && !MeetsMinVersion(meta.MinLauncherVersion))
                throw new InvalidDataException(component + " archive requires launcher >= " + meta.MinLauncherVersion + ".");
            return expectedLayoutSchema > 0 ? Math.Max(compatSchema, expectedLayoutSchema) : compatSchema;
        }

        public bool StageOpenRrZip(byte[] zipBytes, string version, string sha256Hex, string updated)
        {
            return StageOpenRrZip(zipBytes, version, sha256Hex, updated, null);
        }

        bool StageOpenRrZip(byte[] zipBytes, string version, string sha256Hex, string updated, Action beforeCommit)
        {
            var sha12 = sha256Hex.Substring(0, 12).ToLowerInvariant();
            Directory.CreateDirectory(ToLongPath(_openRrRoot));
            var stage = Path.Combine(_openRrRoot, ".s-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                SafeExtractZip(zipBytes, stage, null, false, MaxComponentExtractedBytes, MaxComponentEntries);
                var compatSchema = VerifyArchiveCompatJson(stage, "openrr");
                string asi, shadersDir;
                int detectedSchema;
                if (!TryFindStagedOpenRrPayload(stage, out asi, out shadersDir, out detectedSchema))
                    throw new InvalidDataException("OtterRR / OpenRR archive missing valid 64-bit OtterRR.asi + OtterRR/shaders (or legacy openrr-amd.asi + openrr-amd/shaders).");
                if (compatSchema == 2 && detectedSchema != 2)
                    throw new InvalidDataException("OtterRR layoutSchema 2 archive missing OtterRR.asi + OtterRR/shaders.");
                lock (_gate)
                {
                    var ptr = new ActiveComponentPointer
                    {
                        Version = version,
                        Sha256 = sha256Hex.ToLowerInvariant(),
                        Updated = updated ?? "",
                        InstalledAt = NowUnix()
                    };
                    if (beforeCommit != null) beforeCommit();
                    ActivateComponentStage(_openRrRoot, stage, sha12, ptr);
                }
                return true;
            }
            catch
            {
                TryDeleteTree(stage);
                throw;
            }
        }

        public bool StageOpenSrZip(byte[] zipBytes, string version, string sha256Hex, string updated)
        {
            return StageOpenSrZip(zipBytes, version, sha256Hex, updated, null);
        }

        bool StageOpenSrZip(byte[] zipBytes, string version, string sha256Hex, string updated, Action beforeCommit)
        {
            var sha12 = sha256Hex.Substring(0, 12).ToLowerInvariant();
            Directory.CreateDirectory(ToLongPath(_openSrRoot));
            var stage = Path.Combine(_openSrRoot, ".s-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                SafeExtractZip(zipBytes, stage, null, false, MaxComponentExtractedBytes, MaxComponentEntries);
                var compatSchema = VerifyArchiveCompatJson(stage, "opensr");
                var asi = Path.Combine(stage, "OptiScaler", "plugins", "opensr-amd.asi");
                if (!File.Exists(ToLongPath(asi))) asi = Path.Combine(stage, "opensr-amd.asi");
                if (!IsValidPeFile(asi, true, true, 32 * 1024 * 1024))
                    throw new InvalidDataException("OpenSR archive missing valid 64-bit opensr-amd.asi.");
                if (!Directory.Exists(ToLongPath(Path.Combine(stage, "opensr-amd", "shaders"))))
                    throw new InvalidDataException("OpenSR archive missing opensr-amd/shaders.");
                if (compatSchema >= 2)
                {
                    var acoTargets = new[] { "gfx1200", "gfx1201" };
                    for (var i = 0; i < acoTargets.Length; i++)
                    {
                        var acoDir = ToLongPath(Path.Combine(stage, "opensr-amd", "aco", acoTargets[i]));
                        if (!Directory.Exists(acoDir) || Directory.GetFiles(acoDir, "*.osra").Length == 0)
                            throw new InvalidDataException("OpenSR layoutSchema 2 archive missing opensr-amd/aco/" + acoTargets[i] + "/*.osra.");
                    }
                }
                lock (_gate)
                {
                    var ptr = new ActiveComponentPointer
                    {
                        Version = version,
                        Sha256 = sha256Hex.ToLowerInvariant(),
                        Updated = updated ?? "",
                        InstalledAt = NowUnix()
                    };
                    if (beforeCommit != null) beforeCommit();
                    ActivateComponentStage(_openSrRoot, stage, sha12, ptr);
                }
                return true;
            }
            catch
            {
                TryDeleteTree(stage);
                throw;
            }
        }

        public bool StageCameraFiltersZip(byte[] zipBytes, string version, string sha256Hex, string updated)
        {
            return StageCameraFiltersZip(zipBytes, version, sha256Hex, updated, "");
        }

        public bool StageCameraFiltersZip(byte[] zipBytes, string version, string sha256Hex, string updated, string source)
        {
            return StageCameraFiltersZip(zipBytes, version, sha256Hex, updated, source, null);
        }

        static bool HasNonEmptyRegularFile(string dir)
        {
            var stack = new Stack<string>();
            stack.Push(ToLongPath(dir));
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                foreach (var f in Directory.GetFiles(cur))
                {
                    if (IsReparsePoint(f)) continue;
                    var leaf = Path.GetFileName(f);
                    if (!string.Equals(leaf, "compat.json", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                foreach (var sub in Directory.GetDirectories(cur))
                {
                    if (!IsReparsePoint(sub)) stack.Push(sub);
                }
            }
            return false;
        }

        static string FindStagedCameraFiltersDataDir(string root)
        {
            if (string.IsNullOrWhiteSpace(root)) return null;
            var candidates = new[]
            {
                Path.Combine(root, "OptiScaler", "plugins", "CameraFilters"),
                Path.Combine(root, "plugins", "CameraFilters"),
                Path.Combine(root, "CameraFilters")
            };
            for (var i = 0; i < candidates.Length; i++)
            {
                var dir = candidates[i];
                var ioDir = ToLongPath(dir);
                if (!Directory.Exists(ioDir) || IsReparsePoint(ioDir)) continue;
                try
                {
                    if (HasNonEmptyRegularFile(ioDir)) return dir;
                }
                catch { }
            }
            return null;
        }

        bool StageCameraFiltersZip(byte[] zipBytes, string version, string sha256Hex, string updated, string source, Action beforeCommit, int expectedLayoutSchema = 0)
        {
            return StageCameraFiltersArchive(zipBytes, false, version, sha256Hex, updated, source, beforeCommit, expectedLayoutSchema);
        }

        bool StageCameraFiltersArchive(byte[] archiveBytes, bool is7z, string version, string sha256Hex, string updated, string source, Action beforeCommit, int expectedLayoutSchema = 0)
        {
            var sha12 = sha256Hex.Substring(0, 12).ToLowerInvariant();
            Directory.CreateDirectory(ToLongPath(_cameraFiltersRoot));
            var stage = Path.Combine(_cameraFiltersRoot, ".s-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                if (is7z)
                    SafeExtract7z(archiveBytes, stage, true, MaxComponentExtractedBytes, MaxComponentEntries);
                else
                    SafeExtractZip(archiveBytes, stage, null, false, MaxComponentExtractedBytes, MaxComponentEntries);
                var effectiveSchema = VerifyArchiveCompatJson(stage, "cameraFilters", expectedLayoutSchema);
                CopyNormalizedFirst(stage, stage, new[] { "OptiScaler/plugins/CameraFilters.asi", "plugins/CameraFilters.asi", "CameraFilters.asi" }, "OptiScaler/plugins/CameraFilters.asi", false);
                var asi = Path.Combine(stage, "OptiScaler", "plugins", "CameraFilters.asi");
                if (!IsValidPeFile(asi, true, true, 32 * 1024 * 1024))
                    throw new InvalidDataException("CameraFilters archive missing valid 64-bit CameraFilters.asi.");
                var dataDir = FindStagedCameraFiltersDataDir(stage);
                if (effectiveSchema >= 2 && string.IsNullOrEmpty(dataDir))
                    throw new InvalidDataException("CameraFilters layoutSchema 2 archive missing CameraFilters/ data directory.");
                if (!string.IsNullOrEmpty(dataDir))
                {
                    var normalizedDataDir = Path.Combine(stage, "OptiScaler", "plugins", "CameraFilters");
                    if (!string.Equals(Path.GetFullPath(dataDir).TrimEnd('\\', '/'), Path.GetFullPath(normalizedDataDir).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                    {
                        var ioNormalized = ToLongPath(normalizedDataDir);
                        if (Directory.Exists(ioNormalized))
                        {
                            string delErr;
                            if (!SafeDeleteDirectory(normalizedDataDir, out delErr))
                                throw new IOException("Unable to replace CameraFilters data directory: " + delErr);
                        }
                        var parentDir = Path.GetDirectoryName(ioNormalized);
                        if (!string.IsNullOrEmpty(parentDir)) Directory.CreateDirectory(parentDir);
                        Directory.Move(ToLongPath(dataDir), ioNormalized);
                    }
                }
                lock (_gate)
                {
                    var ptr = new ActiveComponentPointer
                    {
                        Version = version,
                        Sha256 = sha256Hex.ToLowerInvariant(),
                        Updated = updated ?? "",
                        InstalledAt = NowUnix(),
                        LayoutSchema = effectiveSchema,
                        Source = source ?? "",
                        BundledAtInstall = !string.IsNullOrWhiteSpace(source) ? GetBundledVersion("cameraFilters") : null
                    };
                    if (beforeCommit != null) beforeCommit();
                    ActivateComponentStage(_cameraFiltersRoot, stage, sha12, ptr);
                }
                return true;
            }
            catch
            {
                TryDeleteTree(stage);
                throw;
            }
        }

        static void CopyNormalizedFirst(string srcRoot, string dstRoot, string[] srcCandidates, string dstRel, bool overwrite)
        {
            var dstPath = Path.Combine(dstRoot, dstRel.Replace('/', Path.DirectorySeparatorChar));
            var ioDst = ToLongPath(dstPath);
            if (!overwrite && File.Exists(ioDst)) return;
            if (File.Exists(ioDst) && IsReparsePoint(ioDst))
                throw new InvalidDataException("Refusing to overwrite symlink/reparse point: " + dstPath);
            for (var i = 0; i < srcCandidates.Length; i++)
            {
                var ioSrc = ToLongPath(Path.Combine(srcRoot, srcCandidates[i].Replace('/', Path.DirectorySeparatorChar)));
                if (!File.Exists(ioSrc) || IsReparsePoint(ioSrc)) continue;
                var parent = Path.GetDirectoryName(ioDst);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                File.Copy(ioSrc, ioDst, true);
                return;
            }
        }

        static readonly string[] DlssnrWin32CompatPaths = new[]
        {
            "reshade/ReShade32.dll",
            "reshade/dlssnr_amd.addon32",
            "reshade/vk-override/implicit_layer/ReShade32.json",
            "dxvk/x86/d3d9.dll",
            "dxvk/x86/dxgi.dll",
            "vulkan/x86/vulkan-1.dll",
            "vulkan/x86/Vulkan-Loader-LICENSE.txt",
            "vulkan/x86/Vulkan-Loader-PATCHES.diff",
        };

        static readonly HashSet<string> DlssnrWin32CompatPePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "reshade/ReShade32.dll",
            "reshade/dlssnr_amd.addon32",
            "dxvk/x86/d3d9.dll",
            "dxvk/x86/dxgi.dll",
            "vulkan/x86/vulkan-1.dll",
        };

        public static bool HasBundledWin32Compat(byte[] zipBytes)
        {
            if (zipBytes == null || zipBytes.Length == 0) return false;
            try
            {
                using (var ms = new MemoryStream(zipBytes, false))
                using (var za = new ZipArchive(ms, ZipArchiveMode.Read, false))
                {
                    if (za.Entries.Count > MaxDlssnrEntries) return false;
                    string stripPrefix = "";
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
                    if (allUnderRoot && !string.IsNullOrEmpty(onlyRoot))
                        stripPrefix = onlyRoot + "/";

                    var map = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in za.Entries)
                    {
                        if (entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName.EndsWith("\\", StringComparison.Ordinal))
                            continue;
                        var rel = CleanZipRelPath(entry.FullName);
                        if (rel == null) continue;
                        if (stripPrefix.Length > 0 && rel.StartsWith(stripPrefix, StringComparison.OrdinalIgnoreCase))
                            rel = rel.Substring(stripPrefix.Length);
                        map[rel] = entry;
                    }

                    const int maxCompatPeBytes = 32 * 1024 * 1024;
                    foreach (var req in DlssnrWin32CompatPaths)
                    {
                        ZipArchiveEntry entry;
                        if (!map.TryGetValue(req, out entry)) return false;
                        if (!DlssnrWin32CompatPePaths.Contains(req)) continue;
                        if (entry.Length < MinPeBytes || entry.Length > maxCompatPeBytes) return false;
                        var data = new byte[(int)entry.Length];
                        using (var s = entry.Open())
                        {
                            var off = 0;
                            while (off < data.Length)
                            {
                                var n = s.Read(data, off, data.Length - off);
                                if (n <= 0) break;
                                off += n;
                            }
                            if (off != data.Length) return false;
                        }
                        if (!IsValidPe(data, false, true, maxCompatPeBytes)) return false;
                    }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public bool StageDlssnrZips(byte[] zip64Bytes, byte[] zip32Bytes, string version, string sha256Hex, string updated, string packageRoot)
        {
            return StageDlssnrZips(zip64Bytes, zip32Bytes, version, sha256Hex, updated, packageRoot, "");
        }

        public bool StageDlssnrZips(byte[] zip64Bytes, byte[] zip32Bytes, string version, string sha256Hex, string updated, string packageRoot, string source)
        {
            return StageDlssnrZips(zip64Bytes, zip32Bytes, version, sha256Hex, updated, packageRoot, source, null);
        }

        bool StageDlssnrZips(byte[] zip64Bytes, byte[] zip32Bytes, string version, string sha256Hex, string updated, string packageRoot, string source, Action beforeCommit)
        {
            var sha12 = sha256Hex.Substring(0, 12).ToLowerInvariant();
            Directory.CreateDirectory(ToLongPath(_dlssnrRoot));
            var stage = Path.Combine(_dlssnrRoot, ".s-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var stage32 = Path.Combine(_dlssnrRoot, ".s32-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                SafeExtractZip(zip64Bytes, stage, null, false, MaxDlssnrExtractedBytes, MaxDlssnrEntries);
                var layoutSchema = VerifyArchiveCompatJson(stage, "dlssnr");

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
                        TryDeleteTree(stage32);
                    }
                }

                var asi = Path.Combine(stage, "OptiScaler", "plugins", "dlssnr-amd.asi");
                if (!File.Exists(ToLongPath(asi))) asi = Path.Combine(stage, "dlssnr-amd.asi");
                if (!IsValidPeFile(asi, true, true, 64 * 1024 * 1024))
                    throw new InvalidDataException("DLSSNR-AMD archive missing valid 64-bit dlssnr-amd.asi.");
                var shadersDir = Path.Combine(stage, "dlssnr-amd", "shaders");
                var acoDir = Path.Combine(stage, "dlssnr-amd", "aco");
                if (!Directory.Exists(ToLongPath(shadersDir)) || !Directory.Exists(ToLongPath(acoDir)))
                    throw new InvalidDataException("DLSSNR-AMD archive missing shaders or aco directory.");
                var hasRdna4V2 = File.Exists(ToLongPath(Path.Combine(acoDir, "rdna4", "d3d12_outer.nra")));
                var hasRdna4V1 = File.Exists(ToLongPath(Path.Combine(acoDir, "d3d12_outer.nra")));
                if (layoutSchema >= 2)
                {
                    if (!hasRdna4V2 || !File.Exists(ToLongPath(Path.Combine(acoDir, "rdna3", "d3d12_outer.nra"))))
                        throw new InvalidDataException("DLSSNR-AMD layoutSchema " + layoutSchema.ToString(CultureInfo.InvariantCulture) + " archive missing aco/rdna4 or aco/rdna3 d3d12_outer.nra.");
                    if (hasRdna4V1)
                        throw new InvalidDataException("DLSSNR-AMD layoutSchema " + layoutSchema.ToString(CultureInfo.InvariantCulture) + " archive contains legacy aco/d3d12_outer.nra alongside aco/rdna4.");
                }
                else if (hasRdna4V2 && hasRdna4V1)
                {
                    throw new InvalidDataException("DLSSNR-AMD archive mixes layoutSchema 1 (aco/d3d12_outer.nra) and layoutSchema 2 (aco/rdna4/d3d12_outer.nra).");
                }
                if (layoutSchema >= 3)
                {
                    var gpuIdsPath = ToLongPath(Path.Combine(stage, "model-tools", "gpu-ids.txt"));
                    if (!File.Exists(gpuIdsPath) || new FileInfo(gpuIdsPath).Length <= 0)
                        throw new InvalidDataException("DLSSNR-AMD layoutSchema 3 archive missing model-tools/gpu-ids.txt.");
                    var reqSchema3 = new[]
                    {
                        "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta",
                        "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.bin.sha256",
                        "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.delta",
                        "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.bin.sha256",
                        "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.delta",
                        "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256",
                        "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.delta",
                        "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256"
                    };
                    for (var i = 0; i < reqSchema3.Length; i++)
                    {
                        var rp = ToLongPath(Path.Combine(stage, reqSchema3[i].Replace('/', Path.DirectorySeparatorChar)));
                        if (!File.Exists(rp))
                            throw new InvalidDataException("DLSSNR-AMD layoutSchema 3 archive missing " + reqSchema3[i] + ".");
                    }
                    var retiredRdna4Int4 = ToLongPath(Path.Combine(acoDir, "rdna4", "int4"));
                    if (Directory.Exists(retiredRdna4Int4) || File.Exists(retiredRdna4Int4))
                        throw new InvalidDataException("DLSSNR-AMD layoutSchema 3 archive must not contain retired dlssnr-amd/aco/rdna4/int4.");
                    var retiredSmallPerf = ToLongPath(Path.Combine(stage, "dlssnr-amd", "CC_SMALL_FP8_OPTIMIZED-performance"));
                    if (Directory.Exists(retiredSmallPerf) || File.Exists(retiredSmallPerf))
                        throw new InvalidDataException("DLSSNR-AMD layoutSchema 3 archive must not contain retired dlssnr-amd/CC_SMALL_FP8_OPTIMIZED-performance.");
                }

                // Preserve bundled CJK translations & NotoSansCJKsc font if absent in upstream archive
                if (!string.IsNullOrEmpty(packageRoot))
                {
                    var schemeALang = Path.Combine(packageRoot, "components", "dlssnr", "dlssnr-amd", "lang");
                    var legacyLang = Path.Combine(packageRoot, "dlssnr-amd", "lang");
                    var dstLang = Path.Combine(stage, "dlssnr-amd", "lang");
                    CopyDirMissingOnly(schemeALang, dstLang);
                    CopyDirMissingOnly(legacyLang, dstLang);
                }

                lock (_gate)
                {
                    var ptr = new ActiveComponentPointer
                    {
                        Version = version,
                        Sha256 = sha256Hex.ToLowerInvariant(),
                        Updated = updated ?? "",
                        InstalledAt = NowUnix(),
                        Source = source ?? "",
                        BundledAtInstall = !string.IsNullOrWhiteSpace(source) ? GetBundledVersion("dlssnr", packageRoot) : null
                    };
                    if (beforeCommit != null) beforeCommit();
                    ActivateComponentStage(_dlssnrRoot, stage, sha12, ptr);
                }
                return true;
            }
            catch
            {
                TryDeleteTree(stage);
                throw;
            }
        }

        public bool StageRtxRemixMcZip(byte[] zipBytes, string version, string sha256Hex, string updated)
        {
            return StageRtxRemixMcZip(zipBytes, version, sha256Hex, updated, null);
        }

        bool StageRtxRemixMcZip(byte[] zipBytes, string version, string sha256Hex, string updated, Action beforeCommit, int expectedLayoutSchema = 0)
        {
            var sha12 = sha256Hex.Substring(0, 12).ToLowerInvariant();
            Directory.CreateDirectory(ToLongPath(_rtxMcRoot));
            var stage = Path.Combine(_rtxMcRoot, ".s-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                SafeExtractZip(zipBytes, stage, null, false, MaxComponentExtractedBytes, MaxComponentEntries);
                VerifyArchiveCompatJson(stage, "rtxRemixMc", expectedLayoutSchema);
                var dll = Path.Combine(stage, "remixbridge.dll");
                if (!File.Exists(ToLongPath(dll))) dll = Path.Combine(stage, "rtx-remix-mc", "remixbridge.dll");
                if (!IsValidPeFile(dll, true, true, 32 * 1024 * 1024))
                    throw new InvalidDataException("RTX Remix Minecraft archive missing valid 64-bit remixbridge.dll.");
                lock (_gate)
                {
                    var ptr = new ActiveComponentPointer
                    {
                        Version = version,
                        Sha256 = sha256Hex.ToLowerInvariant(),
                        Updated = updated ?? "",
                        InstalledAt = NowUnix()
                    };
                    if (beforeCommit != null) beforeCommit();
                    ActivateComponentStage(_rtxMcRoot, stage, sha12, ptr);
                }
                return true;
            }
            catch
            {
                TryDeleteTree(stage);
                throw;
            }
        }

        public bool StageRedRtZip(byte[] zipBytes, string version, string sha256Hex, string updated)
        {
            return StageRedRtZip(zipBytes, version, sha256Hex, updated, null);
        }

        bool StageRedRtZip(byte[] zipBytes, string version, string sha256Hex, string updated, Action beforeCommit)
        {
            var sha12 = sha256Hex.Substring(0, 12).ToLowerInvariant();
            Directory.CreateDirectory(ToLongPath(_redRtRoot));
            var stage = StripLongPathPrefix(Path.GetFullPath(StripLongPathPrefix(Path.Combine(_redRtRoot, ".s-" + Guid.NewGuid().ToString("N").Substring(0, 8)))));
            var outer = "";
            try
            {
                SafeExtractZip(zipBytes, stage, null, false, MaxComponentExtractedBytes, MaxComponentEntries);
                var payloadRoot = FindStagedRedRtPayloadDir(stage);
                if (string.IsNullOrEmpty(payloadRoot))
                {
                    var topDirs = Directory.GetDirectories(ToLongPath(stage));
                    for (int i = 0; i < topDirs.Length; i++)
                    {
                        if (RedRtDiagnostics.HasLayerSourceFiles(topDirs[i]))
                        {
                            payloadRoot = StripLongPathPrefix(topDirs[i]);
                            break;
                        }
                    }
                }
                if (string.IsNullOrEmpty(payloadRoot))
                    throw new InvalidDataException("RedRT archive missing redrt_layer.dll and Vulkan layer JSON.");

                if (File.Exists(ToLongPath(Path.Combine(stage, "compat.json"))))
                    VerifyArchiveCompatJson(stage, "redrt");
                if (!string.Equals(payloadRoot, stage, StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(ToLongPath(Path.Combine(payloadRoot, "compat.json"))))
                        VerifyArchiveCompatJson(payloadRoot, "redrt");
                    var auxNames = new[] { "compat.json", "LICENSE", "NOTICE", "VERSION", "redrt_triage.py" };
                    for (int i = 0; i < auxNames.Length; i++)
                    {
                        var ioSrcAux = ToLongPath(Path.Combine(stage, auxNames[i]));
                        var ioDstAux = ToLongPath(Path.Combine(payloadRoot, auxNames[i]));
                        if (File.Exists(ioSrcAux) && !File.Exists(ioDstAux) && !IsReparsePoint(ioSrcAux))
                            File.Copy(ioSrcAux, ioDstAux, false);
                    }
                }

                var dll = Path.Combine(payloadRoot, RedRtDiagnostics.LayerDllFileName);
                if (!IsValidPeFile(dll, true, true, 32 * 1024 * 1024))
                    throw new InvalidDataException("RedRT archive missing valid 64-bit redrt_layer.dll.");
                var ioJsonAuto = ToLongPath(Path.Combine(payloadRoot, RedRtDiagnostics.LayerJsonAutostartFileName));
                var ioJsonDef = ToLongPath(Path.Combine(payloadRoot, RedRtDiagnostics.LayerJsonInstallFileName));
                var jsonManifest = File.Exists(ioJsonAuto) ? ioJsonAuto : (File.Exists(ioJsonDef) ? ioJsonDef : "");
                if (string.IsNullOrEmpty(jsonManifest) || IsReparsePoint(jsonManifest))
                    throw new InvalidDataException("RedRT archive missing valid Vulkan layer JSON manifest.");
                var jsonInfo = new FileInfo(jsonManifest);
                if (jsonInfo.Length <= 0 || jsonInfo.Length > 65536)
                    throw new InvalidDataException("RedRT Vulkan layer JSON manifest size invalid.");
                var jsonText = File.ReadAllText(jsonManifest, Encoding.UTF8);
                if (jsonText.IndexOf(RedRtDiagnostics.LayerDllFileName, StringComparison.OrdinalIgnoreCase) < 0)
                    throw new InvalidDataException("RedRT Vulkan layer JSON manifest does not reference " + RedRtDiagnostics.LayerDllFileName + ".");

                var probe = Path.Combine(payloadRoot, RedRtDiagnostics.ProbeFileName);
                if (File.Exists(ToLongPath(probe)) && !IsValidPeFile(probe, true, true, 32 * 1024 * 1024))
                    throw new InvalidDataException("RedRT archive contains invalid 64-bit redrt_dx12_probe.asi.");

                if (!string.Equals(payloadRoot, stage, StringComparison.OrdinalIgnoreCase))
                {
                    outer = Path.Combine(_redRtRoot, ".o-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    var movedRel = payloadRoot.Substring(stage.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    var ioOuter = ToLongPath(outer);
                    var ioStage = ToLongPath(stage);
                    Directory.Move(ioStage, ioOuter);
                    Directory.Move(Path.Combine(ioOuter, movedRel), ioStage);
                    TryDeleteTree(outer);
                    outer = "";
                }

                lock (_gate)
                {
                    var ptr = new ActiveComponentPointer
                    {
                        Version = !string.IsNullOrWhiteSpace(version) ? version.Trim() : "local",
                        Sha256 = sha256Hex.ToLowerInvariant(),
                        Updated = updated ?? "",
                        InstalledAt = NowUnix()
                    };
                    if (beforeCommit != null) beforeCommit();
                    ActivateComponentStage(_redRtRoot, stage, sha12, ptr);
                }
                return true;
            }
            catch
            {
                TryDeleteTree(stage);
                if (!string.IsNullOrEmpty(outer)) TryDeleteTree(outer);
                throw;
            }
        }

        public string InstallLocalRedRtZip(string zipPath)
        {
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
                throw new FileNotFoundException("RedRT archive not found.", zipPath ?? "");
            EnsureUpdatesDirWritable();
            var info = new FileInfo(zipPath);
            if (info.Length <= 0 || info.Length > MaxComponentArchiveBytes)
                throw new InvalidDataException("RedRT archive size out of allowed range.");
            var bytes = File.ReadAllBytes(zipPath);
            var sha = Sha256Hex(bytes);
            var version = "local";
            var name = Path.GetFileNameWithoutExtension(zipPath) ?? "";
            var m = Regex.Match(name, @"(?i)redrt[-_]?v?(\d+\.\d+\.\d+(?:[-+._a-z0-9]*)?)(?:-(?:win64|x86_64))?$");
            if (m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value))
                version = m.Groups[1].Value;
            StageRedRtZip(bytes, version, sha, "");
            return ResolveActiveRedRtDir();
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
            return SelfUpdateLauncherAsync(includePrerelease, mirror, proxy, beforeSwap, null);
        }

        public Task<string> SelfUpdateLauncherAsync(bool includePrerelease, string mirror, UpdateProxyConfig proxy, Action beforeSwap, Action<long, long> onProgress, CancellationToken cancellation = default(CancellationToken), Action beforeCommit = null)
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
                {
                    if (!string.IsNullOrWhiteSpace(_customManifestUrl))
                        throw new InvalidOperationException("In-app launcher self-update is disabled when using a custom update manifest.");
                    best = ResolveBestLauncherRelease(_state != null ? _state.Manifest : null, _state != null ? _state.FallbackStableTag : null, includePrerelease);
                }
                if (best == null || string.IsNullOrEmpty(best.WinUpdateUrl) || string.IsNullOrEmpty(best.WinUpdateSha256))
                    throw new InvalidOperationException("No in-app launcher update archive is published for this version.");
                if ((CompareVersions(best.Version, _currentVersion) ?? 0) <= 0)
                    throw new InvalidOperationException("The launcher is already up to date.");
                if (!IsAllowedManifestTargetUrl("launcherArchive", best.WinUpdateUrl) || !Sha256Regex.IsMatch(best.WinUpdateSha256))
                    throw new InvalidOperationException("Invalid launcher self-update manifest entry.");

                var zipBytes = DownloadWithFallback(best.WinUpdateUrl, MaxLauncherArchiveBytes, 0, cleanMirror, cleanProxy, false, false, onProgress, cancellation);
                var actual = Sha256Hex(zipBytes);
                if (!string.Equals(actual, best.WinUpdateSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Launcher update archive SHA-256 mismatch.");

                cancellation.ThrowIfCancellationRequested();
                ApplyLauncherUpdateZip(zipBytes, installDir, currentExe, beforeSwap, true, delegate
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (beforeCommit != null) beforeCommit();
                });
                return best.Version;
            });
        }

        // Pre-swap executable smoke check (--version) adapted from OpenNR-Installer (Copyright (c) 2026 cLohan, MIT License).
        internal static bool VerifyStagedLauncherRuns(string stagedExe, out string output, int timeoutMs = 15000)
        {
            output = "";
            if (string.IsNullOrWhiteSpace(stagedExe) || !File.Exists(stagedExe)) return false;
            try
            {
                var info = new ProcessStartInfo(stagedExe, "--version")
                {
                    WorkingDirectory = Path.GetDirectoryName(stagedExe) ?? "",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var proc = Process.Start(info))
                {
                    if (proc == null) return false;
                    var outTask = proc.StandardOutput.ReadToEndAsync();
                    var errTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(timeoutMs))
                    {
                        try { proc.Kill(); } catch { }
                        return false;
                    }
                    try { Task.WaitAll(new Task[] { outTask, errTask }, 2000); } catch { }
                    output = outTask.IsCompleted && !outTask.IsFaulted ? (outTask.Result ?? "").Trim() : "";
                    return proc.ExitCode == 0 &&
                        (output.IndexOf("RedOtter", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         output.IndexOf("OptiScalerNR", StringComparison.OrdinalIgnoreCase) >= 0);
                }
            }
            catch
            {
                return false;
            }
        }

        public static void ApplyLauncherUpdateZip(byte[] zipBytes, string installDir, string currentExe, Action beforeSwap, bool startNewProcess)
        {
            ApplyLauncherUpdateZip(zipBytes, installDir, currentExe, beforeSwap, startNewProcess, null);
        }

        static void ApplyLauncherUpdateZip(byte[] zipBytes, string installDir, string currentExe, Action beforeSwap, bool startNewProcess, Action beforeCommit)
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
                var originalFiles = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                var oldExe = currentExe + ".old";
                var rollbackFailed = false;
                Process child = null;

                try
                {
                    if (Directory.GetDirectories(installDir, ".update-backup-*").Length > 0)
                        throw new InvalidOperationException("A previous launcher update backup needs to be recovered before updating.");
                    var written = SafeExtractZip(zipBytes, stageDir, LauncherUpdateAllowlist, false, MaxLauncherArchiveBytes, 64);
                    var stagedPrimary = Path.Combine(stageDir, PrimaryLauncherExeName);
                    var stagedLegacy = Path.Combine(stageDir, LegacyLauncherExeName);
                    var stagedExe = File.Exists(stagedPrimary) ? stagedPrimary : stagedLegacy;
                    if (!IsValidPeFile(stagedExe, true, false, MaxLauncherArchiveBytes))
                        throw new InvalidDataException("Staged launcher EXE failed PE64 validation.");
                    if (startNewProcess)
                    {
                        string probeOut;
                        if (!VerifyStagedLauncherRuns(stagedExe, out probeOut))
                            throw new InvalidOperationException("The downloaded launcher update failed pre-swap --version verification. Nothing was replaced.");
                    }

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

                    if (beforeCommit != null) beforeCommit();
                    if (beforeSwap != null) beforeSwap();

                    Directory.CreateDirectory(backupDir);
                    for (var i = 0; i < written.Count; i++)
                    {
                        var rel = written[i];
                        if (string.Equals(rel, PrimaryLauncherExeName, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(rel, LegacyLauncherExeName, StringComparison.OrdinalIgnoreCase)) continue;
                        var dst = Path.Combine(installDir, rel);
                        var existed = File.Exists(dst);
                        if (existed)
                            File.Copy(dst, Path.Combine(backupDir, rel), true);
                        originalFiles.Add(rel, existed);
                        File.Copy(Path.Combine(stageDir, rel), dst, true);
                    }

                    if (File.Exists(oldExe)) File.Delete(oldExe);
                    RetryFileMove(currentExe, oldExe);
                    movedExeToOld = true;
                    RetryFileMove(stagedExe, currentExe);
                    movedNewExeIn = true;

                    if (startNewProcess)
                    {
                        var eventName = @"Local\OptiScalerNRLauncher_Started_" + tok;
                        using (var started = new EventWaitHandle(false, EventResetMode.ManualReset, eventName))
                        {
                            var info = new ProcessStartInfo(currentExe) { WorkingDirectory = installDir, UseShellExecute = false };
                            info.EnvironmentVariables[StartupEventVariable] = eventName;
                            child = Process.Start(info);
                            var elapsed = Stopwatch.StartNew();
                            while (!started.WaitOne(100))
                                if (child == null || child.HasExited || elapsed.Elapsed.TotalSeconds >= 30)
                                    throw new InvalidOperationException("The updated launcher did not finish starting.");
                        }
                    }
                }
                catch
                {
                    if (child != null)
                    {
                        try
                        {
                            if (!child.HasExited) child.Kill();
                            if (!child.WaitForExit(3000)) throw new IOException("The updated launcher is still running.");
                        }
                        catch
                        {
                            rollbackFailed = true;
                            throw;
                        }
                    }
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
                            try { RetryFileMove(currentExe, currentExe + ".failed-" + tok); } catch { rollbackFailed = true; }
                        }
                    }
                    if (movedExeToOld && File.Exists(oldExe))
                    {
                        try { RetryFileMove(oldExe, currentExe); } catch { rollbackFailed = true; }
                    }
                    foreach (var original in originalFiles)
                    {
                        try
                        {
                            var dst = Path.Combine(installDir, original.Key);
                            if (original.Value) File.Copy(Path.Combine(backupDir, original.Key), dst, true);
                            else File.Delete(dst);
                        }
                        catch { rollbackFailed = true; }
                    }
                    throw;
                }
                finally
                {
                    if (child != null) child.Dispose();
                    try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true); } catch { }
                    try { if (!rollbackFailed && Directory.Exists(backupDir)) Directory.Delete(backupDir, true); } catch { }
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
                TryDeleteTree(_openRrRoot);
            }
            else if (target == "opensr")
            {
                TryDeleteTree(_openSrRoot);
            }
            else if (target == "cameraFilters")
            {
                TryDeleteTree(_cameraFiltersRoot);
            }
            else if (target == "dlssnr")
            {
                TryDeleteTree(_dlssnrRoot);
            }
            else if (target == "rtxRemixMc")
            {
                TryDeleteTree(_rtxMcRoot);
            }
            else if (target == "redrt")
            {
                TryDeleteTree(_redRtRoot);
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
                            Version = "0.9.0m1",
                            LayoutSchema = 2,
                            Updated = "2026-12-08",
                            Win64Url = "https://github.com/" + RepoOwner + "/DLSSNR-AMD/releases/download/v0.9.0m1/RedOtter-dlssnr-win64-0.9.0m1.zip",
                            Win64Sha256 = new string('b', 64),
                            MinLauncherVersion = "2.3.1-alpha1"
                        },
                        OpenRr = new UpdateManifestBinaryItem
                        {
                            Version = "9.0.0",
                            LayoutSchema = 2,
                            Updated = "2026-12-08",
                            Url = "https://github.com/" + RepoOwner + "/OtterRR/releases/download/v9.0.0/OtterRR-v9.0.0-OptiScaler.zip",
                            Sha256 = new string('c', 64),
                            MinLauncherVersion = "2.3.1-alpha1"
                        },
                        OpenSr = new UpdateManifestBinaryItem
                        {
                            Version = "0.9.0plus1",
                            LayoutSchema = 1,
                            Updated = "2026-12-08",
                            Url = "https://github.com/" + RepoOwner + "/OpenSR/releases/download/v0.9.0plus1/OpenSR-v0.9.0plus1-OptiScaler.zip",
                            Sha256 = new string('7', 64),
                            MinLauncherVersion = "2.1.1-alpha6"
                        },
                        CameraFilters = new UpdateManifestBinaryItem
                        {
                            Version = "9.0.0",
                            LayoutSchema = 1,
                            Updated = "2026-12-08",
                            Url = "https://github.com/D-PhoebeFOX/CameraFilters/releases/download/v9.0.0/CameraFilters-v9.0.0-win64.zip",
                            Sha256 = new string('8', 64),
                            MinLauncherVersion = "2.2.0-alpha"
                        },
                        RtxRemixMc = new UpdateManifestBinaryItem
                        {
                            Version = "0.9.0-amd.1",
                            LayoutSchema = 1,
                            Updated = "2026-12-08",
                            Url = "https://github.com/" + RepoOwner + "/rtx-remix-minecraft-amd-patch/releases/download/v0.9.0-amd.1/rtx-remix-minecraft-0.9.0-amd-patch.zip",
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

        struct ComponentRootSpec
        {
            public string Name;
            public string SubDir;
            public string Root;
        }

        ComponentRootSpec[] GetComponentRootSpecs()
        {
            return new[]
            {
                new ComponentRootSpec { Name = "dlssnr", SubDir = "dlssnr", Root = _dlssnrRoot },
                new ComponentRootSpec { Name = "openrr", SubDir = "openrr", Root = _openRrRoot },
                new ComponentRootSpec { Name = "opensr", SubDir = "opensr", Root = _openSrRoot },
                new ComponentRootSpec { Name = "cameraFilters", SubDir = "camera-filters", Root = _cameraFiltersRoot },
                new ComponentRootSpec { Name = "rtxRemixMc", SubDir = "rtx-remix-mc", Root = _rtxMcRoot },
                new ComponentRootSpec { Name = "redrt", SubDir = "redrt", Root = _redRtRoot }
            };
        }

        static bool IsStagingTempDirName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.StartsWith(".s-", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(".s32-", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(".o-", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(".stage-", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(".stage32-", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(".outer-", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(".migrate-", StringComparison.OrdinalIgnoreCase);
        }

        static void CopyDirectorySafe(string srcDir, string dstDir)
        {
            if (string.IsNullOrEmpty(srcDir))
                throw new DirectoryNotFoundException("Source directory is unavailable: ");
            var ioSrc = ToLongPath(srcDir);
            if (!Directory.Exists(ioSrc) || IsReparsePoint(ioSrc))
                throw new DirectoryNotFoundException("Source directory is unavailable: " + srcDir);
            var ioDst = ToLongPath(dstDir);
            Directory.CreateDirectory(ioDst);
            foreach (var file in Directory.GetFiles(ioSrc))
            {
                if (IsReparsePoint(file)) continue;
                File.Copy(file, Path.Combine(ioDst, Path.GetFileName(file)), true);
            }
            foreach (var sub in Directory.GetDirectories(ioSrc))
            {
                if (IsReparsePoint(sub)) continue;
                CopyDirectorySafe(sub, Path.Combine(ioDst, Path.GetFileName(sub)));
            }
        }

        public static long MeasureDirectoryBytes(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return 0;
            try
            {
                var ioDir = ToLongPath(dir);
                if (!Directory.Exists(ioDir) || IsReparsePoint(ioDir)) return 0;
                long total = 0;
                var stack = new Stack<string>();
                stack.Push(ioDir);
                while (stack.Count > 0)
                {
                    var cur = stack.Pop();
                    try
                    {
                        foreach (var file in Directory.GetFiles(cur))
                        {
                            try
                            {
                                if (IsReparsePoint(file)) continue;
                                total += new FileInfo(file).Length;
                            }
                            catch { }
                        }
                        foreach (var sub in Directory.GetDirectories(cur))
                        {
                            try
                            {
                                if (!IsReparsePoint(sub)) stack.Push(sub);
                            }
                            catch { }
                        }
                    }
                    catch { }
                }
                return total;
            }
            catch { return 0; }
        }

        static bool DeleteTreeCore(string path, ref string blockingPath)
        {
            try
            {
                if (IsReparsePoint(path))
                {
                    blockingPath = path;
                    return false;
                }
                foreach (var file in Directory.GetFiles(path))
                {
                    if (IsReparsePoint(file))
                    {
                        blockingPath = file;
                        return false;
                    }
                    try
                    {
                        var attr = File.GetAttributes(file);
                        if ((attr & FileAttributes.ReadOnly) != 0)
                            File.SetAttributes(file, attr & ~FileAttributes.ReadOnly);
                        File.Delete(file);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        blockingPath = file;
                        return false;
                    }
                    catch (IOException)
                    {
                        blockingPath = file;
                        return false;
                    }
                }
                foreach (var sub in Directory.GetDirectories(path))
                {
                    if (!DeleteTreeCore(sub, ref blockingPath)) return false;
                }
                try
                {
                    var dirAttr = File.GetAttributes(path);
                    if ((dirAttr & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(path, dirAttr & ~FileAttributes.ReadOnly);
                    Directory.Delete(path, false);
                    return true;
                }
                catch (UnauthorizedAccessException)
                {
                    blockingPath = path;
                    return false;
                }
                catch (IOException)
                {
                    blockingPath = path;
                    return false;
                }
            }
            catch (Exception)
            {
                blockingPath = path;
                return false;
            }
        }

        public static bool SafeDeleteDirectory(string dir, out string error)
        {
            error = "";
            if (string.IsNullOrWhiteSpace(dir)) return true;
            try
            {
                var full = Path.GetFullPath(StripLongPathPrefix(dir)).TrimEnd('\\', '/');
                var root = (Path.GetPathRoot(full) ?? "").TrimEnd('\\', '/');
                if (string.IsNullOrEmpty(full) || string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                {
                    error = "Refusing to delete drive root.";
                    return false;
                }
                var ioFull = ToLongPath(full);
                if (!Directory.Exists(ioFull)) return true;
                if (IsReparsePoint(ioFull))
                {
                    error = full;
                    return false;
                }
                string blocking = null;
                if (DeleteTreeCore(ioFull, ref blocking)) return true;
                error = string.IsNullOrEmpty(blocking) ? full : StripLongPathPrefix(blocking);
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        static bool SafeDeleteFile(string path)
        {
            try
            {
                if (!File.Exists(path) || IsReparsePoint(path)) return true;
                var attr = File.GetAttributes(path);
                if ((attr & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(path, attr & ~FileAttributes.ReadOnly);
                File.Delete(path);
                return true;
            }
            catch { return false; }
        }

        bool IsSupersededByBundled(string compName, ActiveComponentPointer pointer, string packageRoot)
        {
            var bundled = packageRoot == null ? GetBundledVersion(compName) : GetBundledVersion(compName, packageRoot);
            if (!string.IsNullOrWhiteSpace(pointer.Source) &&
                (CompareComponentVersions(bundled, pointer.BundledAtInstall) ?? 0) <= 0)
                return false;
            var cmp = CompareComponentVersions(pointer.Version, bundled);
            return cmp.HasValue && cmp.Value <= 0;
        }

        bool IsOptiPatcherCacheSuperseded(string asiPath, string metaPath, string packageRoot)
        {
            var bundled = ResolveBundledOptiPatcherPath(packageRoot);
            if (string.IsNullOrEmpty(bundled)) return false;
            try
            {
                var bundledUnix = (long)(File.GetLastWriteTimeUtc(bundled) - UnixEpoch).TotalSeconds;
                var cachedUnix = (long)(File.GetLastWriteTimeUtc(asiPath) - UnixEpoch).TotalSeconds;
                if (!string.IsNullOrEmpty(metaPath) && File.Exists(metaPath) && !IsReparsePoint(metaPath))
                {
                    var meta = JsonUtil.Read<CachedBinaryMeta>(File.ReadAllText(metaPath, Encoding.UTF8));
                    if (meta != null)
                        cachedUnix = Math.Max(cachedUnix, Math.Max(meta.DownloadedAt, ParseIsoDateUnix(meta.Updated)));
                }
                return cachedUnix + 60 < bundledUnix;
            }
            catch { return false; }
        }

        public int MigrateLegacyUpdates(string packageRoot)
        {
            if (!string.IsNullOrWhiteSpace(packageRoot)) SetPackageRoot(packageRoot);
            if (string.IsNullOrWhiteSpace(_legacyUpdatesDir)) return 0;
            try
            {
                if (!Directory.Exists(_legacyUpdatesDir) || IsReparsePoint(_legacyUpdatesDir)) return 0;
                var legFull = Path.GetFullPath(_legacyUpdatesDir).TrimEnd('\\', '/');
                var curFull = Path.GetFullPath(_updatesDir).TrimEnd('\\', '/');
                if (string.Equals(legFull, curFull, StringComparison.OrdinalIgnoreCase)) return 0;
                if (!IsUpdatesDirWritable()) return 0;

                var dirHash = Sha256Hex(Encoding.UTF8.GetBytes(curFull.ToLowerInvariant())).Substring(0, 8);
                using (var mutex = new Mutex(false, @"Local\OptiScalerNRLauncher_UpdatesMigrate_" + dirHash))
                {
                    bool acquired;
                    try { acquired = mutex.WaitOne(0); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) return 0;
                    try
                    {
                        lock (_gate)
                        {
                            Directory.CreateDirectory(_updatesDir);
                            var allSafeToDeleteLegacy = true;
                            var migrated = 0;
                            var specs = GetComponentRootSpecs();
                            for (var i = 0; i < specs.Length; i++)
                            {
                                var spec = specs[i];
                                var legacyCompRoot = Path.Combine(_legacyUpdatesDir, spec.SubDir);
                                if (!Directory.Exists(legacyCompRoot)) continue;
                                if (IsReparsePoint(legacyCompRoot))
                                {
                                    allSafeToDeleteLegacy = false;
                                    continue;
                                }
                                var legacyPtr = ReadActivePointer(legacyCompRoot);
                                string unusedErr;
                                if (legacyPtr == null)
                                {
                                    SafeDeleteDirectory(legacyCompRoot, out unusedErr);
                                    continue;
                                }
                                if (IsSupersededByBundled(spec.Name, legacyPtr, packageRoot))
                                {
                                    SafeDeleteDirectory(legacyCompRoot, out unusedErr);
                                    continue;
                                }
                                var dstPtr = ReadActivePointer(spec.Root);
                                var targetAlreadyCurrent = false;
                                if (dstPtr != null)
                                {
                                    if (string.Equals(dstPtr.Sha256, legacyPtr.Sha256, StringComparison.OrdinalIgnoreCase))
                                    {
                                        targetAlreadyCurrent = true;
                                    }
                                    else if (string.Equals(dstPtr.Source ?? "", legacyPtr.Source ?? "", StringComparison.OrdinalIgnoreCase))
                                    {
                                        var cmpDst = CompareComponentVersions(dstPtr.Version, legacyPtr.Version);
                                        if (cmpDst.HasValue && cmpDst.Value >= 0) targetAlreadyCurrent = true;
                                    }
                                }
                                if (targetAlreadyCurrent)
                                {
                                    SafeDeleteDirectory(legacyCompRoot, out unusedErr);
                                    continue;
                                }

                                var tok = Guid.NewGuid().ToString("N").Substring(0, 8);
                                var srcDir = Path.Combine(legacyCompRoot, legacyPtr.Dir);
                                var stage = Path.Combine(spec.Root, ".migrate-" + legacyPtr.Dir + "-" + tok);
                                var finalDir = Path.Combine(spec.Root, legacyPtr.Dir);
                                try
                                {
                                    Directory.CreateDirectory(ToLongPath(spec.Root));
                                    CopyDirectorySafe(srcDir, stage);
                                    var ioFinal = ToLongPath(finalDir);
                                    if (Directory.Exists(ioFinal))
                                    {
                                        string delErr;
                                        if (!SafeDeleteDirectory(finalDir, out delErr))
                                            throw new IOException("Unable to replace existing target directory: " + delErr);
                                    }
                                    Directory.Move(ToLongPath(stage), ioFinal);
                                    AtomicWriteBytes(Path.Combine(spec.Root, "active.json"), Encoding.UTF8.GetBytes(JsonUtil.Write(legacyPtr)));
                                    PruneOldComponentDirs(spec.Root, legacyPtr.Dir);
                                    var verified = ReadActivePointer(spec.Root);
                                    if (verified == null || !string.Equals(verified.Dir, legacyPtr.Dir, StringComparison.OrdinalIgnoreCase))
                                        throw new IOException("Migrated component verification failed.");
                                    migrated++;
                                    SafeDeleteDirectory(legacyCompRoot, out unusedErr);
                                }
                                catch
                                {
                                    allSafeToDeleteLegacy = false;
                                    SafeDeleteDirectory(stage, out unusedErr);
                                }
                            }

                            var legOp = Path.Combine(_legacyUpdatesDir, "OptiPatcher.asi");
                            var legOpMeta = Path.Combine(_legacyUpdatesDir, "OptiPatcher.meta.json");
                            if (File.Exists(legOp) && !IsReparsePoint(legOp))
                            {
                                try
                                {
                                    var bytes = File.ReadAllBytes(legOp);
                                    var valid = IsValidAsiPe64(bytes) && !IsOptiPatcherCacheSuperseded(legOp, legOpMeta, packageRoot);
                                    var legUtc = File.GetLastWriteTimeUtc(legOp);
                                    var shouldCopy = valid && (!File.Exists(_optiPatcherPath) || legUtc > File.GetLastWriteTimeUtc(_optiPatcherPath).AddSeconds(1));
                                    if (shouldCopy)
                                    {
                                        AtomicWriteBytes(_optiPatcherPath, bytes);
                                        if (File.Exists(legOpMeta) && !IsReparsePoint(legOpMeta))
                                            AtomicWriteBytes(_optiPatcherMetaPath, File.ReadAllBytes(legOpMeta));
                                        migrated++;
                                    }
                                    SafeDeleteFile(legOp);
                                    SafeDeleteFile(legOpMeta);
                                }
                                catch
                                {
                                    allSafeToDeleteLegacy = false;
                                }
                            }
                            else if (File.Exists(legOpMeta) && !IsReparsePoint(legOpMeta))
                            {
                                SafeDeleteFile(legOpMeta);
                            }

                            var legPr = Path.Combine(_legacyUpdatesDir, "presets-overlay.json");
                            if (File.Exists(legPr) && !IsReparsePoint(legPr))
                            {
                                try
                                {
                                    var raw = File.ReadAllBytes(legPr);
                                    var doc = BuiltInAsiPresets.ValidateOverlayBytes(raw);
                                    var valid = doc != null && doc.Revision > BuiltInAsiPresets.BaseRevision;
                                    if (valid && !File.Exists(_presetsOverlayPath))
                                    {
                                        AtomicWriteBytes(_presetsOverlayPath, raw);
                                        BuiltInAsiPresets.LoadOverlay(_presetsOverlayPath);
                                        migrated++;
                                    }
                                    SafeDeleteFile(legPr);
                                }
                                catch
                                {
                                    allSafeToDeleteLegacy = false;
                                }
                            }

                            var legSt = Path.Combine(_legacyUpdatesDir, "updates-state.json");
                            if (File.Exists(legSt) && !IsReparsePoint(legSt))
                            {
                                try
                                {
                                    if (!File.Exists(_statePath))
                                    {
                                        var raw = File.ReadAllBytes(legSt);
                                        var parsed = JsonUtil.Read<UpdatesStateCache>(Encoding.UTF8.GetString(raw));
                                        if (parsed != null && parsed.DirectMetadata)
                                        {
                                            AtomicWriteBytes(_statePath, raw);
                                            _state = parsed;
                                        }
                                    }
                                    SafeDeleteFile(legSt);
                                }
                                catch
                                {
                                    allSafeToDeleteLegacy = false;
                                }
                            }

                            if (allSafeToDeleteLegacy)
                            {
                                string unusedErr;
                                SafeDeleteDirectory(_legacyUpdatesDir, out unusedErr);
                            }
                            return migrated;
                        }
                    }
                    finally
                    {
                        try { mutex.ReleaseMutex(); } catch { }
                    }
                }
            }
            catch { return 0; }
        }

        public int SweepStaleUpdates(string packageRoot)
        {
            if (!string.IsNullOrWhiteSpace(packageRoot)) SetPackageRoot(packageRoot);
            if (string.IsNullOrWhiteSpace(_updatesDir)) return 0;
            try
            {
                if (!Directory.Exists(_updatesDir) || IsReparsePoint(_updatesDir) || !IsUpdatesDirWritable()) return 0;
                lock (_gate)
                {
                    var removed = 0;
                    string unusedErr;
                    foreach (var sub in Directory.GetDirectories(_updatesDir))
                    {
                        var name = Path.GetFileName(sub);
                        if (IsStagingTempDirName(name) && !IsReparsePoint(sub))
                        {
                            if (SafeDeleteDirectory(sub, out unusedErr)) removed++;
                        }
                    }

                    var specs = GetComponentRootSpecs();
                    for (var i = 0; i < specs.Length; i++)
                    {
                        var spec = specs[i];
                        if (!Directory.Exists(spec.Root) || IsReparsePoint(spec.Root)) continue;
                        foreach (var sub in Directory.GetDirectories(spec.Root))
                        {
                            var name = Path.GetFileName(sub);
                            if (IsStagingTempDirName(name) && !IsReparsePoint(sub))
                            {
                                if (SafeDeleteDirectory(sub, out unusedErr)) removed++;
                            }
                        }

                        var ptr = ReadActivePointer(spec.Root);
                        if (ptr == null || IsSupersededByBundled(spec.Name, ptr, packageRoot))
                        {
                            if (SafeDeleteDirectory(spec.Root, out unusedErr)) removed++;
                            continue;
                        }

                        foreach (var sub in Directory.GetDirectories(spec.Root))
                        {
                            var name = Path.GetFileName(sub);
                            if (string.Equals(name, ptr.Dir, StringComparison.OrdinalIgnoreCase)) continue;
                            if (!IsReparsePoint(sub) && SafeDeleteDirectory(sub, out unusedErr)) removed++;
                        }
                    }

                    if (File.Exists(_optiPatcherPath) && ResolveActiveOptiPatcherPath(packageRoot) == null)
                    {
                        if (SafeDeleteFile(_optiPatcherPath)) removed++;
                        SafeDeleteFile(_optiPatcherMetaPath);
                    }
                    else if (!File.Exists(_optiPatcherPath) && File.Exists(_optiPatcherMetaPath))
                    {
                        SafeDeleteFile(_optiPatcherMetaPath);
                    }

                    if (File.Exists(_presetsOverlayPath) && !IsReparsePoint(_presetsOverlayPath))
                    {
                        try
                        {
                            var fi = new FileInfo(_presetsOverlayPath);
                            var removeOverlay = fi.Length <= 0 || fi.Length > MaxJsonBytes;
                            if (!removeOverlay)
                            {
                                var doc = BuiltInAsiPresets.ValidateOverlayBytes(File.ReadAllBytes(_presetsOverlayPath));
                                if (doc == null || doc.Revision <= BuiltInAsiPresets.BaseRevision) removeOverlay = true;
                            }
                            if (removeOverlay && SafeDeleteFile(_presetsOverlayPath))
                            {
                                BuiltInAsiPresets.ResetOverlay();
                                removed++;
                            }
                        }
                        catch { }
                    }
                    return removed;
                }
            }
            catch { return 0; }
        }

        public void Dispose()
        {
            HttpWebRequest req;
            TcpClient[] tunnels;
            lock (_gate)
            {
                _disposed = true;
                req = _activeRequest;
                _activeRequest = null;
                tunnels = new TcpClient[_activeTunnels.Count];
                _activeTunnels.CopyTo(tunnels);
            }
            if (req != null) { try { req.Abort(); } catch { } }
            foreach (var tunnel in tunnels) { try { tunnel.Close(); } catch { } }
        }
    }
}
