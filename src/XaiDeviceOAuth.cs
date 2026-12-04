using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal sealed class XaiDeviceOAuth
    {
        internal const string Protocol = "xai-oauth";
        internal const string Resource = "https://api.x.ai/v1";
        const string Auth = "https://auth.x.ai/oauth2/";
        const string ClientVariable = "DESKPET_XAI_OAUTH_CLIENT_ID";
        const string Scope = "openid profile email offline_access api:access";
        const string DeviceGrant = "urn:ietf:params:oauth:grant-type:device_code";
        const string CodeQuery = "?user_code=";
        const int MaximumBody = 65536;
        static readonly Regex ClientFormat = new Regex(@"\A[A-Za-z0-9._-]{8,128}\z", RegexOptions.CultureInvariant);
        static readonly Regex CodeFormat = new Regex(@"\A[A-Z0-9]{4,8}-[A-Z0-9]{4,8}\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex BearerFormat = new Regex(@"\A[A-Za-z0-9._~+/=-]{1,16384}\z", RegexOptions.CultureInvariant);
        internal static readonly XaiDeviceOAuth Default = new XaiDeviceOAuth(CreateHttp, ReadClientId, Task.Delay);

        readonly Func<ConnectionSettings, HttpClient> createHttp;
        readonly Func<string> readClientId;
        readonly Func<TimeSpan, CancellationToken, Task> delay;

        internal XaiDeviceOAuth(Func<ConnectionSettings, HttpClient> createHttp, Func<string> readClientId,
            Func<TimeSpan, CancellationToken, Task> delay)
        {
            this.createHttp = createHttp;
            this.readClientId = readClientId;
            this.delay = delay;
        }

        internal static bool IsConfigured { get { return IsDeskPetClient(ReadClientId()); } }

        internal async Task<AuthorizationLocalRecord> LoginAsync(ConnectionSettings settings, Action<Uri> open,
            Func<string, Uri, Task> showDevice, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string clientId = readClientId();
            if (!IsDeskPetClient(clientId)) throw Error("authorizationCenter.xaiClientMissing");
            using (var client = createHttp(settings))
            {
                var device = await PostAsync(client, "device/code", new Dictionary<string, string> {
                    { "client_id", clientId }, { "scope", Scope }
                }, token).ConfigureAwait(false);
                EnsureSuccess(device);
                string deviceCode = String(device.Values, "device_code"), userCode = String(device.Values, "user_code");
                long expires = Seconds(device.Values, "expires_in");
                Uri verificationPage = VerificationPage(device.Values, userCode);
                if (deviceCode.Length == 0 || deviceCode.Length > 4096 || expires <= 0 || verificationPage == null)
                    throw Error("codexOAuth.errorInvalidResponse");
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(Math.Min(expires, 900)));
                    try
                    {
                        if (showDevice != null) await showDevice(userCode, verificationPage).ConfigureAwait(false);
                        deadline.Token.ThrowIfCancellationRequested();
                        if (open != null)
                        {
                            try { open(verificationPage); }
                            catch (Exception error)
                            {
                                if (showDevice == null || !(error is ApiException || error is InvalidOperationException ||
                                    error is System.ComponentModel.Win32Exception || error is IOException)) throw;
                            }
                        }
                        long interval = Seconds(device.Values, "interval");
                        var grant = await PollAsync(client, clientId, deviceCode, interval > 0 ? interval : 5, deadline.Token).ConfigureAwait(false);
                        return await ReadAccountAsync(client, clientId, grant, deadline.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        token.ThrowIfCancellationRequested();
                        throw Error("codexOAuth.errorTimeout");
                    }
                }
            }
        }

        internal async Task<AuthorizationLocalRecord> RefreshAsync(ConnectionSettings settings, AuthorizationLocalRecord record,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (record == null) return null;
            string clientId = readClientId();
            if (!IsDeskPetClient(clientId)) throw Error("authorizationCenter.xaiClientMissing");
            if (!MatchesClient(record, clientId)) throw Error("authorizationCenter.xaiClientRejected");
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (BearerFormat.IsMatch(record.AccessToken ?? "") &&
                record.ExpiresAt > now + (string.IsNullOrEmpty(record.RefreshToken) ? 0 : 60)) return record;
            if (string.IsNullOrEmpty(record.RefreshToken)) return null;
            using (var client = createHttp(settings))
            {
                var reply = await PostAsync(client, "token", new Dictionary<string, string> {
                    { "client_id", clientId }, { "grant_type", "refresh_token" }, { "refresh_token", record.RefreshToken }
                }, token).ConfigureAwait(false);
                if (reply.Error == "invalid_grant" || reply.Error == "invalid_token") return null;
                EnsureSuccess(reply);
                string refresh;
                long expiresAt;
                string access = ReadAccessToken(reply, out refresh, out expiresAt);
                // Refresh rotates the credentials for the same grant whose subject UserInfo verified at sign-in.
                return new AuthorizationLocalRecord {
                    Id = record.Id, Protocol = Protocol, Identity = record.Identity, Label = record.Label,
                    AvatarUrl = record.AvatarUrl, AccessToken = access, ExpiresAt = expiresAt,
                    RefreshToken = refresh.Length > 0 ? refresh : record.RefreshToken
                };
            }
        }

        internal async Task<bool> DisconnectAsync(ConnectionSettings settings, AuthorizationLocalRecord record, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (record == null) return true;
            string clientId = readClientId();
            if (!MatchesClient(record, clientId)) return false;
            bool refresh = !string.IsNullOrEmpty(record.RefreshToken);
            string credential = refresh ? record.RefreshToken : record.AccessToken;
            if (string.IsNullOrEmpty(credential)) return true;
            try
            {
                using (var client = createHttp(settings))
                using (var request = new HttpRequestMessage(HttpMethod.Post, Auth + "revoke"))
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(5));
                    request.Content = new FormUrlEncodedContent(new Dictionary<string, string> {
                        { "client_id", clientId }, { "token", credential }, { "token_type_hint", refresh ? "refresh_token" : "access_token" }
                    });
                    using (var response = await client.SendAsync(request, deadline.Token).ConfigureAwait(false))
                        return response.IsSuccessStatusCode;
                }
            }
            catch (OperationCanceledException) { token.ThrowIfCancellationRequested();return false; }
            catch (HttpRequestException) { return false; }
        }

        async Task<OAuthReply> PollAsync(HttpClient client, string clientId, string deviceCode, long interval, CancellationToken token)
        {
            var form = new Dictionary<string, string> {
                { "client_id", clientId }, { "grant_type", DeviceGrant }, { "device_code", deviceCode }
            };
            while (true)
            {
                await delay(TimeSpan.FromSeconds(Math.Min(interval, 901)), token).ConfigureAwait(false);
                var reply = await PostAsync(client, "token", form, token).ConfigureAwait(false);
                if (reply.Success) return reply;
                if (reply.Error == "authorization_pending") continue;
                if (reply.Error == "slow_down") { interval = Math.Min(interval, 901) + 5; continue; }
                EnsureSuccess(reply);
            }
        }

        static string ReadAccessToken(OAuthReply grant, out string refresh, out long expiresAt)
        {
            string access = String(grant.Values, "access_token");
            refresh = String(grant.Values, "refresh_token");
            long expires = Seconds(grant.Values, "expires_in");
            if (!BearerFormat.IsMatch(access) || refresh.Length > 16384 || expires <= 0 || expires > 366 * 24 * 60 * 60 ||
                !string.Equals(String(grant.Values, "token_type"), "Bearer", StringComparison.OrdinalIgnoreCase))
                throw Error("codexOAuth.errorInvalidResponse");
            expiresAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + expires;
            return access;
        }

        static async Task<AuthorizationLocalRecord> ReadAccountAsync(HttpClient client, string clientId, OAuthReply grant,
            CancellationToken token)
        {
            string refresh;
            long expiresAt;
            string access = ReadAccessToken(grant, out refresh, out expiresAt);
            OAuthReply profile;
            using (var request = new HttpRequestMessage(HttpMethod.Get, Auth + "userinfo"))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
                profile = await SendAsync(client, request, token).ConfigureAwait(false);
            }
            EnsureSuccess(profile);
            string subject = String(profile.Values, "sub"), email = String(profile.Values, "email");
            string name = String(profile.Values, "name"), avatar = String(profile.Values, "picture");
            if (string.IsNullOrWhiteSpace(subject) || subject.Length > 256) throw Error("codexOAuth.errorInvalidResponse");
            return new AuthorizationLocalRecord {
                Id = AccountId(clientId, subject), Protocol = Protocol, Identity = subject,
                Label = email.Length > 0 ? email : name.Length > 0 ? name : "xAI",
                AvatarUrl = avatar, AccessToken = access, RefreshToken = refresh, ExpiresAt = expiresAt
            };
        }

        static Uri VerificationPage(Dictionary<string, object> device, string code)
        {
            if (!CodeFormat.IsMatch(code)) return null;
            Uri basic = OfficialPage(String(device, "verification_uri"));
            if (basic == null || basic.Query.Length != 0) return null;
            string query = CodeQuery + Uri.EscapeDataString(code);
            string supplied = String(device, "verification_uri_complete");
            if (supplied.Length == 0) return new Uri(basic.AbsoluteUri + query);
            Uri complete = OfficialPage(supplied);
            return complete != null && complete.Query == query ? complete : null;
        }

        static Uri OfficialPage(string address)
        {
            Uri uri;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || uri.Scheme != "https" || !uri.IsDefaultPort ||
                uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != "/oauth2/device" ||
                (uri.Host != "accounts.x.ai" && uri.Host != "auth.x.ai")) return null;
            return uri;
        }

        static string ReadClientId() { return Environment.GetEnvironmentVariable(ClientVariable); }

        static bool IsDeskPetClient(string clientId)
        {
            // This is the first-party Grok CLI client. DeskPet requires its own registration.
            return clientId != null && ClientFormat.IsMatch(clientId) &&
                !string.Equals(clientId, "b1a00492-073a-47ea-816f-4c329264a828", StringComparison.OrdinalIgnoreCase);
        }

        static bool MatchesClient(AuthorizationLocalRecord record, string clientId)
        {
            return record != null && record.Protocol == Protocol && IsDeskPetClient(clientId) &&
                !string.IsNullOrEmpty(record.Identity) && record.Id == AccountId(clientId, record.Identity);
        }

        static string AccountId(string clientId, string subject) { return CodexOAuthStore.Digest(clientId + "\n" + subject); }

        static object Field(Dictionary<string, object> values, string name)
        {
            object value;
            return values != null && values.TryGetValue(name, out value) ? value : null;
        }

        static string String(Dictionary<string, object> values, string name) { return Field(values, name) as string ?? ""; }

        static long Seconds(Dictionary<string, object> values, string name)
        {
            object value = Field(values, name);
            return value is int ? (int)value : value is long ? (long)value : 0;
        }

        static HttpClient CreateHttp(ConnectionSettings settings)
        {
#if !PORTABLE
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
#endif
            var proxy = settings.UseProxy ? new WebProxy(ProxyConfiguration.Endpoint(settings.ProxyAddress), false) : null;
            var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = proxy != null, Proxy = proxy };
            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = MaximumBody };
        }

        static async Task<OAuthReply> PostAsync(HttpClient client, string path, Dictionary<string, string> form, CancellationToken token)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Post, Auth + path))
            {
                request.Content = new FormUrlEncodedContent(form);
                return await SendAsync(client, request, token).ConfigureAwait(false);
            }
        }

        static async Task<OAuthReply> SendAsync(HttpClient client, HttpRequestMessage request, CancellationToken token)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(25));
                try
                {
                    using (var response = await client.SendAsync(request, deadline.Token).ConfigureAwait(false))
                    {
                        if ((int)response.StatusCode >= 500) throw Error("codexOAuth.errorNetwork");
                        string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if (json.Length > MaximumBody) throw Error("codexOAuth.errorInvalidResponse");
                        var values = new JavaScriptSerializer { MaxJsonLength = MaximumBody, RecursionLimit = 16 }.DeserializeObject(json) as Dictionary<string, object>;
                        if (values == null) throw Error("codexOAuth.errorInvalidResponse");
                        return new OAuthReply(response.IsSuccessStatusCode && !values.ContainsKey("error"), values);
                    }
                }
                catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); throw Error("codexOAuth.errorTimeout"); }
                catch (HttpRequestException) { throw Error("codexOAuth.errorNetwork"); }
                catch (ArgumentException) { throw Error("codexOAuth.errorInvalidResponse"); }
                catch (InvalidOperationException) { throw Error("codexOAuth.errorInvalidResponse"); }
            }
        }

        static void EnsureSuccess(OAuthReply reply)
        {
            if (reply.Success) return;
            switch (reply.Error)
            {
                case "invalid_client":
                case "unauthorized_client":
                case "unsupported_grant_type":
                case "invalid_scope": throw Error("authorizationCenter.xaiClientRejected");
                case "access_denied": throw Error("authorizationCenter.signedOut");
                case "expired_token": throw Error("codexOAuth.errorTimeout");
                default: throw Error("codexOAuth.errorInvalidResponse");
            }
        }

        static ApiException Error(string key)
        {
            switch(key)
            {
                case "authorizationCenter.xaiClientMissing": return new ApiException(TextResources.Get("authorizationCenter.xaiClientMissing"));
                case "authorizationCenter.xaiClientRejected": return new ApiException(TextResources.Get("authorizationCenter.xaiClientRejected"));
                case "authorizationCenter.signedOut": return new ApiException(TextResources.Get("authorizationCenter.signedOut"));
                case "codexOAuth.errorTimeout": return new ApiException(TextResources.Get("codexOAuth.errorTimeout"));
                case "codexOAuth.errorNetwork": return new ApiException(TextResources.Get("codexOAuth.errorNetwork"));
                default: return new ApiException(TextResources.Get("codexOAuth.errorInvalidResponse"));
            }
        }

        sealed class OAuthReply
        {
            internal readonly bool Success;
            internal readonly Dictionary<string, object> Values;
            internal string Error { get { return String(Values, "error"); } }

            internal OAuthReply(bool success, Dictionary<string, object> values) { Success = success; Values = values; }
        }
    }
}
