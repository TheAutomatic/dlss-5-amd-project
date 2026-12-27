using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OptScalerNR.Launcher
{
    [DataContract]
    internal sealed class CommunityPresetManifest
    {
        [DataMember(Name = "schema")] public int Schema { get; set; }
        [DataMember(Name = "enabled")] public bool Enabled { get; set; }
        [DataMember(Name = "indexUrls")] public string[] IndexUrls { get; set; }
        [DataMember(Name = "tagsUrl")] public string TagsUrl { get; set; }
        [DataMember(Name = "relayEndpoint")] public string RelayEndpoint { get; set; }
        [DataMember(Name = "minLauncherVersion")] public string MinLauncherVersion { get; set; }

        internal bool IsEnabledFor(string launcherVersion)
        {
            return Schema == 1 && Enabled && (string.IsNullOrWhiteSpace(MinLauncherVersion) ||
                (LauncherUpdateManager.CompareVersions(launcherVersion, MinLauncherVersion) ?? -1) >= 0);
        }

        internal static Uri HttpsUrl(string value, bool relay)
        {
            Uri uri;
            if (!Uri.TryCreate(value == null ? "" : value.Trim(), UriKind.Absolute, out uri) ||
                uri.Scheme != Uri.UriSchemeHttps || uri.Host.Length == 0 || uri.UserInfo.Length != 0 ||
                uri.Fragment.Length != 0 || (relay && (uri.Port != 443 || uri.Query.Length != 0))) return null;
            return uri;
        }
    }

    [DataContract]
    internal sealed class CommunityPreset
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "kind")] public string Kind { get; set; }
        [DataMember(Name = "exe")] public string Exe { get; set; }
        [DataMember(Name = "game")] public string Game { get; set; }
        [DataMember(Name = "gameName")] public string GameName { get; set; }
        [DataMember(Name = "gameNameZh")] public string GameNameZh { get; set; }
        [DataMember(Name = "gameNameEn")] public string GameNameEn { get; set; }
        [DataMember(Name = "code")] public string Code { get; set; }
        [DataMember(Name = "createdAt")] public string CreatedAt { get; set; }
        [DataMember(Name = "hardware")] public CommunityPresetHardware Hardware { get; set; }
        [DataMember(Name = "tags")] public string[] Tags { get; set; }
        [DataMember(Name = "launcherVersion")] public string LauncherVersion { get; set; }
        [DataMember(Name = "versions")] public CommunityPresetVersions Versions { get; set; }

        internal string DisplayName(bool chinese)
        {
            var preferred = CommunityPresetClient.DisplayText(chinese ? GameNameZh : GameNameEn, 120);
            if (preferred.Length != 0) return preferred;
            var common = CommunityPresetClient.DisplayText(GameName, 120);
            if (common.Length != 0) return common;
            var game = CommunityPresetClient.DisplayText(Game, 120);
            return game.Length != 0 ? game : CommunityPresetClient.DisplayText(Exe, 120);
        }
    }

    [DataContract]
    internal sealed class CommunityPresetVersions
    {
        [DataMember(Name = "launcher")] public string Launcher { get; set; }
        [DataMember(Name = "dlssnr")] public string Dlssnr { get; set; }
        [DataMember(Name = "cameraFilters")] public string CameraFilters { get; set; }
    }

    [DataContract]
    internal sealed class CommunityPresetHardware
    {
        [DataMember(Name = "cpu")] public string Cpu { get; set; }
        [DataMember(Name = "gpu")] public string Gpu { get; set; }
        [DataMember(Name = "memoryGb")] public int MemoryGb { get; set; }
    }

    [DataContract]
    internal class CommunityTagLabel
    {
        [DataMember(Name = "labelZh")] public string LabelZh;
        [DataMember(Name = "labelEn")] public string LabelEn;

        internal string Localize(bool chinese)
        {
            var preferred = CommunityPresetClient.DisplayText(chinese ? LabelZh : LabelEn, 60);
            return preferred.Length != 0 ? preferred : CommunityPresetClient.DisplayText(chinese ? LabelEn : LabelZh, 60);
        }
    }

    [DataContract]
    internal sealed class CommunityTag : CommunityTagLabel
    {
        [DataMember(Name = "id")] public string Id;
    }

    [DataContract]
    internal sealed class CommunityTagGroup : CommunityTagLabel
    {
        [DataMember(Name = "singleSelect")] public bool SingleSelect;
        [DataMember(Name = "tags")] public CommunityTag[] Tags;
    }

    [DataContract]
    internal sealed class CommunityTagCatalog
    {
        [DataMember(Name = "schema")] public int Schema;
        [DataMember(Name = "maxTagsPerPreset")] public int MaxTags;
        [DataMember(Name = "groups")] public CommunityTagGroup[] Groups;

        static readonly Regex TagId = new Regex(@"^[a-z0-9][a-z0-9_-]{0,31}$", RegexOptions.Compiled);

        internal static readonly CommunityTagCatalog Default = new CommunityTagCatalog {
            Schema = 1, MaxTags = 3, Groups = new[] {
                new CommunityTagGroup { LabelZh = "调校取向", LabelEn = "Tuning Focus", SingleSelect = true, Tags = new[] {
                    Tag("balanced", "均衡", "Balanced"),
                    Tag("quality", "画质优先", "Quality"),
                    Tag("performance", "性能优先", "Performance")
                } },
                new CommunityTagGroup { LabelZh = "色彩与光影", LabelEn = "Color & Lighting", Tags = new[] {
                    Tag("natural", "自然", "Natural"),
                    Tag("vivid", "鲜艳", "Vivid"),
                    Tag("warm", "暖色", "Warm"),
                    Tag("cool", "冷色", "Cool"),
                    Tag("cinematic", "电影感", "Cinematic"),
                    Tag("low-light", "暗光 / 夜景", "Low Light"),
                    Tag("shadow-lift", "暗部提亮", "Shadow Lift"),
                    Tag("high-contrast", "高对比", "High Contrast"),
                    Tag("dehaze", "去灰通透", "Dehaze"),
                    Tag("hdr", "HDR 适配", "HDR Tuned")
                } },
                new CommunityTagGroup { LabelZh = "画面质感", LabelEn = "Visual Feel", Tags = new[] {
                    Tag("sharp", "锐利清晰", "Sharp"),
                    Tag("soft", "柔和", "Soft"),
                    Tag("realistic", "写实", "Realistic"),
                    Tag("anime", "二次元 / 风格化", "Stylized / Anime"),
                    Tag("other", "其他", "Other")
                } }
            }
        };

        static CommunityTag Tag(string id, string zh, string en)
        {
            return new CommunityTag { Id = id, LabelZh = zh, LabelEn = en };
        }

        internal static CommunityTagCatalog Normalize(CommunityTagCatalog catalog)
        {
            if (catalog == null || catalog.Schema != 1 || catalog.Groups == null)
                throw new InvalidDataException("The tag catalog uses an unsupported format.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var groups = new List<CommunityTagGroup>();
            foreach (var group in catalog.Groups)
            {
                if (group == null || group.Tags == null || group.Localize(false).Length == 0) continue;
                group.Tags = group.Tags.Where(tag => tag != null && tag.Id != null && TagId.IsMatch(tag.Id) &&
                    tag.Localize(false).Length != 0 && ids.Add(tag.Id)).ToArray();
                if (group.Tags.Length != 0) groups.Add(group);
            }
            if (groups.Count == 0) throw new InvalidDataException("The tag catalog contains no usable tags.");
            catalog.Groups = groups.ToArray();
            if (catalog.MaxTags <= 0 || catalog.MaxTags > 3) catalog.MaxTags = 3;
            return catalog;
        }

        internal string Label(string id, bool chinese)
        {
            var tag = Groups.SelectMany(group => group.Tags).FirstOrDefault(candidate => candidate.Id == id);
            return tag != null ? tag.Localize(chinese) : null;
        }
    }

    internal sealed class CommunityPresetServiceException : IOException
    {
        public HttpStatusCode StatusCode { get; private set; }
        public string ServerError { get; private set; }

        public CommunityPresetServiceException(HttpStatusCode statusCode, string serverError)
            : base("The preset service returned HTTP " + (int)statusCode + ".")
        {
            StatusCode = statusCode;
            ServerError = serverError;
        }
    }

    internal sealed class CommunityPresetClient
    {
        internal const string PresetKind = "dlssnr-mz5";
        internal const string PresetKindDlssnrMz6 = "dlssnr-mz6";
        internal const string PresetKindCombined = "dlssnr-cf-mz6";
        internal const string PresetKindCameraFilters = "camerafilters-mz6";
        const int RequestTimeoutMs = 15000;
        const int MaxRequestBytes = 72 * 1024;
        const int MaxResponseBytes = 4 * 1024 * 1024;
        static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly Regex DisplaySeparators = new Regex(@"[\s\p{Cc}\p{Cf}]+", RegexOptions.Compiled);
        readonly CommunityPresetManifest _manifest;
        readonly UpdateProxyConfig _proxy;
        readonly LauncherUpdateManager _updates;

        static CommunityPresetClient()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
        }

        [DataContract]
        sealed class PresetList
        {
            [DataMember(Name = "schema")] public int Schema { get; set; }
            [DataMember(Name = "presets", IsRequired = true)] public CommunityPreset[] Presets { get; set; }
        }

        [DataContract]
        sealed class SubmissionReceipt
        {
            [DataMember(Name = "status")] public string Status { get; set; }
            [DataMember(Name = "relayId")] public string RelayId { get; set; }
        }

        [DataContract]
        sealed class PresetSubmission
        {
            [DataMember(Name = "kind")] public string Kind { get; set; }
            [DataMember(Name = "exe")] public string Exe { get; set; }
            [DataMember(Name = "game")] public string Game { get; set; }
            [DataMember(Name = "gameName")] public string GameName { get; set; }
            [DataMember(Name = "code")] public string Code { get; set; }
            [DataMember(Name = "hardware", EmitDefaultValue = false)] public CommunityPresetHardware Hardware { get; set; }
            [DataMember(Name = "tags", EmitDefaultValue = false)] public string[] Tags { get; set; }
            [DataMember(Name = "launcherVersion", EmitDefaultValue = false)] public string LauncherVersion { get; set; }
            [DataMember(Name = "versions")] public CommunityPresetVersions Versions { get; set; }
        }

        [DataContract]
        sealed class ServiceError
        {
            [DataMember(Name = "error")] public string Error { get; set; }
            [DataMember(Name = "message")] public string Message { get; set; }
        }

        internal CommunityPresetClient(CommunityPresetManifest manifest, UpdateProxyConfig proxy, LauncherUpdateManager updates = null)
        {
            _manifest = manifest;
            _proxy = proxy;
            _updates = updates;
        }

        internal async Task<CommunityPreset[]> ListAsync(CancellationToken cancellationToken)
        {
            Exception failure = null;
            foreach (var url in _manifest.IndexUrls ?? new string[0])
            {
                var uri = CommunityPresetManifest.HttpsUrl(url, false);
                if (uri == null) continue;
                try
                {
                    var list = await SendAsync<PresetList>(uri, null, cancellationToken).ConfigureAwait(false);
                    if (list.Presets == null || (list.Schema != 0 && list.Schema != 1))
                        throw new InvalidDataException("The preset index uses an unsupported format.");
                    return list.Presets;
                }
                catch (Exception ex)
                {
                    if (!IsRequestFailure(ex)) throw;
                    failure = ex;
                }
            }
            if (failure != null) throw failure;
            throw new InvalidDataException("The manifest contains no usable preset index URL.");
        }

        internal async Task<CommunityTagCatalog> LoadTagsAsync(CancellationToken cancellationToken)
        {
            var uri = CommunityPresetManifest.HttpsUrl(_manifest.TagsUrl, false);
            if (uri != null)
            {
                try
                {
                    var catalog = await SendAsync<CommunityTagCatalog>(uri, null, cancellationToken).ConfigureAwait(false);
                    return CommunityTagCatalog.Normalize(catalog);
                }
                catch (Exception ex)
                {
                    if (!IsRequestFailure(ex)) throw;
                }
            }
            return CommunityTagCatalog.Default;
        }

        internal Task<string> PublishAsync(string game, string gameName, string code,
            CommunityPresetHardware hardware, string[] tags, CommunityPresetVersions versions, CancellationToken cancellationToken)
        {
            return PublishAsync(PresetKind, game, gameName, code, hardware, tags, versions, cancellationToken);
        }

        internal async Task<string> PublishAsync(string kind, string game, string gameName, string code,
            CommunityPresetHardware hardware, string[] tags, CommunityPresetVersions versions, CancellationToken cancellationToken)
        {
            var relay = CommunityPresetManifest.HttpsUrl(_manifest.RelayEndpoint, true);
            if (relay == null) throw new InvalidOperationException("The preset relay is unavailable.");
            var normalizedKind = string.IsNullOrWhiteSpace(kind) ? PresetKind : kind.Trim();
            if (normalizedKind != PresetKind && normalizedKind != PresetKindDlssnrMz6 &&
                normalizedKind != PresetKindCombined && normalizedKind != PresetKindCameraFilters)
                throw new InvalidDataException("Unsupported community preset kind.");
            var submission = new PresetSubmission {
                Kind = normalizedKind, Exe = game, Game = game, GameName = gameName, Code = code, Hardware = hardware,
                Tags = tags, LauncherVersion = versions.Launcher, Versions = versions
            };
            var uri = new Uri(relay.AbsoluteUri.TrimEnd('/') + "/api/presets");
            var body = Utf8.GetBytes(JsonUtil.Write(submission));
            var receipt = await SendAsync<SubmissionReceipt>(uri, body, cancellationToken).ConfigureAwait(false);
            if (receipt.Status != "accepted" || string.IsNullOrWhiteSpace(receipt.RelayId))
                throw new InvalidDataException("The preset relay did not acknowledge the submission.");
            return receipt.RelayId.Trim();
        }

        internal static bool UsesTunnelProxy(UpdateProxyConfig proxy)
        {
            return proxy != null && (proxy.Mode == "https" || proxy.Mode == "socks4" || proxy.Mode == "socks5");
        }

        internal static bool IsRequestFailure(Exception error)
        {
            return error is IOException || error is InvalidDataException || error is WebException || error is TimeoutException || error is SocketException;
        }

        internal static string DisplayText(string value, int maximum)
        {
            if (maximum <= 0) return "";
            var result = DisplaySeparators.Replace(value ?? "", " ").Trim();
            if (result.Length <= maximum) return result;
            int length = char.IsHighSurrogate(result[maximum - 1]) ? maximum - 1 : maximum;
            return result.Substring(0, length).TrimEnd();
        }

        internal static CommunityPreset[] SelectPresets(IEnumerable<CommunityPreset> entries, string game)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var rows = entries.Where(preset => IsSupportedPreset(preset) &&
                (string.IsNullOrEmpty(game) || MatchesGameTag(preset.Exe, game) || MatchesGameTag(preset.Game, game)) && ids.Add(preset.Id));
            return rows.OrderByDescending(preset => ParseDate(preset.CreatedAt))
                .ThenByDescending(preset => long.Parse(preset.Id, CultureInfo.InvariantCulture)).ToArray();
        }

        static bool IsSupportedPreset(CommunityPreset preset)
        {
            long number;
            return preset != null &&
                (string.IsNullOrEmpty(preset.Kind) || preset.Kind == PresetKind ||
                 preset.Kind == PresetKindDlssnrMz6 || preset.Kind == PresetKindCombined ||
                 preset.Kind == PresetKindCameraFilters) &&
                long.TryParse(preset.Id, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0 &&
                preset.Id == number.ToString(CultureInfo.InvariantCulture) &&
                (!string.IsNullOrWhiteSpace(preset.Exe) || !string.IsNullOrWhiteSpace(preset.Game)) &&
                !string.IsNullOrWhiteSpace(preset.Code);
        }

        internal static bool MatchesKindAndCode(string kind, MochizukiShareCode.DecodedCode decoded)
        {
            if (decoded == null) return false;
            var k = string.IsNullOrEmpty(kind) ? PresetKind : kind;
            if (k == PresetKind) return decoded.Version <= 5 && !decoded.HasCameraFilters;
            if (k == PresetKindDlssnrMz6) return decoded.Version == 6 && decoded.HasDlssnr && !decoded.HasCameraFilters;
            if (k == PresetKindCombined) return decoded.Version == 6 && decoded.HasDlssnr && decoded.HasCameraFilters;
            if (k == PresetKindCameraFilters) return decoded.Version == 6 && !decoded.HasDlssnr && decoded.HasCameraFilters;
            return false;
        }

        internal static bool MatchesGameTag(string name, string gameTag)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(gameTag) ||
                name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0) return false;
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            return string.Equals(name, gameTag, StringComparison.OrdinalIgnoreCase);
        }

        static readonly HashSet<string> GenericExeTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "client-win64-shipping",
            "client-wingdk-shipping",
            "client-win32-shipping",
            "game-win64-shipping",
            "game-wingdk-shipping",
            "game-win32-shipping",
            "shipping-win64-shipping",
            "unrealgame-win64-shipping",
            "client",
            "game",
            "launcher",
            "start",
            "main",
            "app",
            "bootstrap",
            "nvremixbridge"
        };

        internal static bool IsGenericExeTag(string tag)
        {
            var norm = MochizukiShareCode.NormalizeGameTag(tag);
            return !string.IsNullOrEmpty(norm) && GenericExeTags.Contains(norm);
        }

        internal static string NormalizeNameKey(string value)
        {
            var text = DisplayText(value, 120).ToLowerInvariant();
            if (text.Length == 0) return "";
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
                if (char.IsLetterOrDigit(text[i])) sb.Append(text[i]);
            return sb.ToString();
        }

        internal static bool IsUsableCustomGameName(string candidate, string gameTag)
        {
            var text = DisplayText(candidate, 120);
            if (text.Length == 0) return false;
            var normTag = MochizukiShareCode.NormalizeGameTag(gameTag);
            if (!string.IsNullOrEmpty(normTag) && string.Equals(text, normTag, StringComparison.OrdinalIgnoreCase))
                return false;
            if (IsGenericExeTag(text)) return false;
            if (GamePaths.IsGenericSubdirName(text)) return false;
            return true;
        }

        internal static string ResolvePublishGameName(GameInfo game, string gameTag)
        {
            var normTag = MochizukiShareCode.NormalizeGameTag(gameTag);
            if (game != null && !string.IsNullOrWhiteSpace(game.CustomName) && IsUsableCustomGameName(game.CustomName, normTag))
                return DisplayText(game.CustomName, 120);

            var catId = BuiltInAsiPresets.DetectCategory(game);
            if (!string.IsNullOrEmpty(catId))
            {
                var cat = BuiltInAsiPresets.FindCategory(catId);
                var labelEn = cat != null ? DisplayText(cat.LabelEn, 120) : "";
                if (labelEn.Length != 0) return labelEn;
            }

            var display = game != null ? DisplayText(game.DisplayName, 120) : "";
            if (IsUsableCustomGameName(display, normTag)) return display;
            if (!IsGenericExeTag(normTag) && display.Length != 0 && !GamePaths.IsGenericSubdirName(display) &&
                !string.Equals(display, normTag, StringComparison.OrdinalIgnoreCase))
                return display;

            if (game != null)
            {
                var inferred = DisplayText(GamePaths.InferGameNameFromExe(game.Exe, game.RootDirectory), 120);
                if (IsUsableCustomGameName(inferred, normTag)) return inferred;
            }

            if (display.Length != 0 && !GamePaths.IsGenericSubdirName(display)) return display;
            return !string.IsNullOrEmpty(normTag) ? normTag : "";
        }

        internal static bool MatchesCurrentGame(
            CommunityPreset preset, GameInfo selectedGame, string gameTag, string detectedCategory, string resolvedGameName)
        {
            if (preset == null || string.IsNullOrEmpty(gameTag)) return false;
            if (!string.IsNullOrEmpty(detectedCategory) && MatchesGameTag(preset.Game, detectedCategory))
                return true;
            if (!IsGenericExeTag(gameTag))
                return MatchesGameTag(preset.Exe, gameTag) || MatchesGameTag(preset.Game, gameTag);
            if (IsUsableCustomGameName(resolvedGameName, gameTag))
            {
                var key = NormalizeNameKey(resolvedGameName);
                if (key.Length >= 2)
                {
                    if (NormalizeNameKey(preset.GameName) == key ||
                        NormalizeNameKey(preset.GameNameEn) == key ||
                        NormalizeNameKey(preset.GameNameZh) == key ||
                        NormalizeNameKey(preset.Game) == key)
                        return true;
                }
            }
            bool unclassified = string.IsNullOrWhiteSpace(preset.Game) ||
                                MatchesGameTag(preset.Game, preset.Exe);
            return unclassified && MatchesGameTag(preset.Exe, gameTag);
        }

        static DateTimeOffset ParseDate(string value)
        {
            DateTimeOffset date;
            return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out date)
                ? date : DateTimeOffset.MinValue;
        }

        async Task<T> SendAsync<T>(Uri uri, byte[] body, CancellationToken cancellationToken) where T : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (LauncherUpdateManager.IsNetworkDisabled()) throw new IOException("Network is disabled.");
            if (body != null && body.Length > MaxRequestBytes) throw new InvalidDataException("The preset service request is too large.");
            if (UsesTunnelProxy(_proxy))
            {
                if (_updates == null) throw new InvalidOperationException("Tunnel proxy requires update manager.");
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    deadline.CancelAfter(RequestTimeoutMs);
                    try
                    {
                        var result = await Task.Run(delegate
                        {
                            return _updates.SendHttpsJsonOverTunnel(uri, body, MaxResponseBytes, 4096, RequestTimeoutMs, _proxy, "RedOtter/CommunityPresets", deadline.Token);
                        }, deadline.Token).ConfigureAwait(false);
                        if (result.StatusCode < 200 || result.StatusCode >= 300)
                        {
                            string error = null;
                            if (result.Body != null && result.Body.Length > 0)
                            {
                                try
                                {
                                    var errorResult = DecodeJson<ServiceError>(result.Body, result.Body.Length);
                                    error = DisplayText(string.IsNullOrWhiteSpace(errorResult.Message) ? errorResult.Error : errorResult.Message, 200);
                                }
                                catch (InvalidDataException) { }
                            }
                            throw new CommunityPresetServiceException((HttpStatusCode)result.StatusCode, error);
                        }
                        if (result.Body == null) throw new InvalidDataException("The preset service sent no data.");
                        return DecodeJson<T>(result.Body, result.Body.Length);
                    }
                    catch (Exception ex)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (deadline.IsCancellationRequested) throw new TimeoutException("The preset service did not respond in time.", ex);
                        throw;
                    }
                }
            }
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.Method = body == null ? "GET" : "POST";
            request.Accept = "application/json";
            request.UserAgent = "RedOtter/CommunityPresets";
            request.AllowAutoRedirect = false;
            if (_proxy != null && _proxy.Mode == "direct") request.Proxy = null;
            else if (_proxy != null && _proxy.Mode == "http")
                request.Proxy = new WebProxy(new UriBuilder(Uri.UriSchemeHttp, _proxy.Host, _proxy.Port).Uri);
            if (body != null)
            {
                request.ContentType = "application/json; charset=utf-8";
                request.ContentLength = body.Length;
            }

            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            using (deadline.Token.Register(request.Abort))
            {
                deadline.CancelAfter(RequestTimeoutMs);
                try
                {
                    using (var response = await GetResponseAsync(request, body, deadline.Token).ConfigureAwait(false))
                    {
                        var status = (int)response.StatusCode;
                        if (status < 200 || status >= 300)
                        {
                            string error = null;
                            try
                            {
                                var errorResult = await ReadJsonAsync<ServiceError>(response, 4096, deadline.Token).ConfigureAwait(false);
                                error = DisplayText(string.IsNullOrWhiteSpace(errorResult.Message) ? errorResult.Error : errorResult.Message, 200);
                            }
                            catch (InvalidDataException) { }
                            throw new CommunityPresetServiceException(response.StatusCode, error);
                        }
                        return await ReadJsonAsync<T>(response, MaxResponseBytes, deadline.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (deadline.IsCancellationRequested) throw new TimeoutException("The preset service did not respond in time.", ex);
                    throw;
                }
            }
        }

        static async Task<HttpWebResponse> GetResponseAsync(HttpWebRequest request, byte[] body, CancellationToken cancellationToken)
        {
            try
            {
                if (body != null)
                {
                    using (var stream = await request.GetRequestStreamAsync().ConfigureAwait(false))
                        await stream.WriteAsync(body, 0, body.Length, cancellationToken).ConfigureAwait(false);
                }
                return (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false);
            }
            catch (WebException ex)
            {
                var response = ex.Response as HttpWebResponse;
                if (response == null) throw;
                return response;
            }
        }

        static async Task<T> ReadJsonAsync<T>(HttpWebResponse response, int maxBytes, CancellationToken cancellationToken) where T : class
        {
            if (response.ContentLength > maxBytes) throw new InvalidDataException("The preset service response is too large.");
            using (var input = response.GetResponseStream())
            using (var buffer = new MemoryStream())
            {
                if (input == null) throw new InvalidDataException("The preset service sent no data.");
                var chunk = new byte[8192];
                int count;
                while ((count = await input.ReadAsync(chunk, 0, chunk.Length, cancellationToken).ConfigureAwait(false)) != 0)
                {
                    if (buffer.Length + count > maxBytes) throw new InvalidDataException("The preset service response is too large.");
                    buffer.Write(chunk, 0, count);
                }
                cancellationToken.ThrowIfCancellationRequested();
                return DecodeJson<T>(buffer.GetBuffer(), (int)buffer.Length);
            }
        }

        static T DecodeJson<T>(byte[] bytes, int count) where T : class
        {
            try
            {
                var result = JsonUtil.Read<T>(Utf8.GetString(bytes, 0, count));
                if (result == null) throw new InvalidDataException("The preset service sent no data.");
                return result;
            }
            catch (SerializationException ex) { throw new InvalidDataException("The preset service sent invalid JSON.", ex); }
            catch (DecoderFallbackException ex) { throw new InvalidDataException("The preset service sent invalid UTF-8.", ex); }
        }
    }
}
