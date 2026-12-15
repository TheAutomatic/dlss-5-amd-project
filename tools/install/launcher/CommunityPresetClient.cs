using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OptScalerNR.Launcher
{
    [DataContract]
    internal sealed class CommunityPreset
    {
        [DataMember(Name = "id", IsRequired = true)] public string Id { get; set; }
        [DataMember(Name = "game", IsRequired = true)] public string Game { get; set; }
        [DataMember(Name = "gameName", IsRequired = true)] public string GameName { get; set; }
        [DataMember(Name = "code", IsRequired = true)] public string Code { get; set; }
        [DataMember(Name = "createdAt", IsRequired = true)] public string CreatedAt { get; set; }
        [DataMember(Name = "hardware")] public CommunityPresetHardware Hardware { get; set; }
        [DataMember(Name = "tags")] public string[] Tags { get; set; }
        [DataMember(Name = "launcherVersion")] public string LauncherVersion { get; set; }
        [DataMember(Name = "useCount")] public int UseCount { get; set; }
    }

    [DataContract]
    internal sealed class CommunityPresetHardware
    {
        [DataMember(Name = "cpu")] public string Cpu { get; set; }
        [DataMember(Name = "gpu")] public string Gpu { get; set; }
        [DataMember(Name = "memoryGb")] public int MemoryGb { get; set; }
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
        const int RequestTimeoutMs = 15000;
        const int MaxRequestBytes = 72 * 1024;
        const int MaxResponseBytes = 4 * 1024 * 1024;
        static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly string[] NoTags = new string[0];
        readonly Uri _resourceUri;

        [DataContract]
        sealed class PresetList
        {
            [DataMember(Name = "presets", IsRequired = true)] public CommunityPreset[] Presets { get; set; }
        }

        [DataContract]
        sealed class PresetResult
        {
            [DataMember(Name = "preset", IsRequired = true)] public CommunityPreset Preset { get; set; }
        }

        [DataContract]
        sealed class PresetSubmission
        {
            [DataMember(Name = "game")] public string Game { get; set; }
            [DataMember(Name = "gameName")] public string GameName { get; set; }
            [DataMember(Name = "code")] public string Code { get; set; }
            [DataMember(Name = "hardware", EmitDefaultValue = false)] public CommunityPresetHardware Hardware { get; set; }
            [DataMember(Name = "tags", EmitDefaultValue = false)] public string[] Tags { get; set; }
            [DataMember(Name = "launcherVersion", EmitDefaultValue = false)] public string LauncherVersion { get; set; }
        }

        [DataContract]
        sealed class UseSubmission
        {
            [DataMember(Name = "client")] public string Client { get; set; }
            [DataMember(Name = "scope")] public string Scope { get; set; }
            [DataMember(Name = "previous", EmitDefaultValue = false)] public string Previous { get; set; }
        }

        [DataContract]
        sealed class UseResult
        {
            [DataMember(Name = "useCount", IsRequired = true)] public int UseCount { get; set; }
        }

        [DataContract]
        sealed class ServiceError
        {
            [DataMember(Name = "error")] public string Error { get; set; }
        }

        public CommunityPresetClient(string endpoint)
        {
            Uri uri;
            if (!Uri.TryCreate((endpoint ?? "").Trim(), UriKind.Absolute, out uri) ||
                string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 ||
                (uri.Scheme != Uri.UriSchemeHttps && (uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback)))
                throw new ArgumentException("Use an HTTPS preset service URL or a local HTTP URL, without a query or fragment.", "endpoint");

            _resourceUri = new Uri(uri.AbsoluteUri.TrimEnd('/') + "/api/presets");
        }

        public async Task<CommunityPreset[]> ListAsync(string game, bool popular, CancellationToken cancellationToken)
        {
            var query = string.IsNullOrEmpty(game) ? "" : "game=" + Uri.EscapeDataString(game);
            if (popular) query += query.Length == 0 ? "sort=popular" : "&sort=popular";
            var uri = query.Length == 0 ? _resourceUri : new UriBuilder(_resourceUri) { Query = query }.Uri;
            var result = await SendAsync<PresetList>(uri, null, cancellationToken).ConfigureAwait(false);
            if (result.Presets == null) throw new InvalidDataException("The preset service returned no list.");
            foreach (var preset in result.Presets) ValidatePreset(preset);
            return result.Presets;
        }

        public async Task<CommunityPreset> PublishAsync(string game, string gameName, string code,
            CommunityPresetHardware hardware, string[] tags, string launcherVersion, CancellationToken cancellationToken)
        {
            var submission = new PresetSubmission {
                Game = game, GameName = gameName, Code = code, Hardware = hardware, Tags = tags, LauncherVersion = launcherVersion
            };
            var body = Utf8.GetBytes(JsonUtil.Write(submission));
            var result = await SendAsync<PresetResult>(_resourceUri, body, cancellationToken).ConfigureAwait(false);
            ValidatePreset(result.Preset);
            return result.Preset;
        }

        public async Task<int> RecordUseAsync(string id, string client, string previous, CancellationToken cancellationToken)
        {
            if (!IsPresetId(id)) throw new ArgumentException("Invalid preset ID.", "id");
            if (!IsUsageToken(client)) throw new ArgumentException("Invalid usage token.", "client");
            if (previous != null && !IsUsageToken(previous)) throw new ArgumentException("Invalid legacy usage token.", "previous");
            var uri = new Uri(_resourceUri.AbsoluteUri + "/" + id + "/uses");
            var body = Utf8.GetBytes(JsonUtil.Write(new UseSubmission {
                Client = client, Scope = "windows-machine-v1", Previous = previous == client ? null : previous
            }));
            var result = await SendAsync<UseResult>(uri, body, cancellationToken).ConfigureAwait(false);
            if (result.UseCount < 0) throw new InvalidDataException("The preset service returned an invalid usage count.");
            return result.UseCount;
        }

        internal static bool IsUsageToken(string token)
        {
            if (token == null || token.Length != 64) return false;
            foreach (var ch in token)
                if ((ch < '0' || ch > '9') && (ch < 'a' || ch > 'f')) return false;
            return true;
        }

        static bool IsPresetId(string id)
        {
            long number;
            return long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0 &&
                id == number.ToString(CultureInfo.InvariantCulture);
        }

        static void ValidatePreset(CommunityPreset preset)
        {
            if (preset == null || !IsPresetId(preset.Id) || string.IsNullOrWhiteSpace(preset.Game) ||
                string.IsNullOrWhiteSpace(preset.GameName) || string.IsNullOrWhiteSpace(preset.Code) ||
                string.IsNullOrWhiteSpace(preset.CreatedAt))
                throw new InvalidDataException("The preset service returned an incomplete entry.");
            if (preset.UseCount < 0) throw new InvalidDataException("The preset service returned an invalid usage count.");
            if (preset.Tags == null) preset.Tags = NoTags;
        }

        static async Task<T> SendAsync<T>(Uri uri, byte[] body, CancellationToken cancellationToken) where T : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (body != null && body.Length > MaxRequestBytes) throw new InvalidDataException("The preset service request is too large.");
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.Method = body == null ? "GET" : "POST";
            request.Accept = "application/json";
            request.UserAgent = "RedOtter/CommunityPresets";
            request.AllowAutoRedirect = false;
            if (uri.IsLoopback) request.Proxy = null;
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
                                error = errorResult.Error;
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
                try
                {
                    var result = JsonUtil.Read<T>(Utf8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
                    if (result == null) throw new InvalidDataException("The preset service sent no data.");
                    return result;
                }
                catch (SerializationException ex) { throw new InvalidDataException("The preset service sent invalid JSON.", ex); }
                catch (DecoderFallbackException ex) { throw new InvalidDataException("The preset service sent invalid UTF-8.", ex); }
            }
        }
    }
}
