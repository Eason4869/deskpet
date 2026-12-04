using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal sealed class DeepSeekHarnessAuth
    {
        internal const string Protocol = "deepseek-harness";
        internal const string TokenHeader = "x-dsh-auth-token";
        const string PlatformHost = "platform.deepseek.com";
        const string PlatformOrigin = "https://" + PlatformHost;
        const string AuthPath = "/auth-api/v0/dsh/";
        const string CallbackPath = "/oauth/callback";
        const string ProfilePath = "/auth-api/v0/users/current";
        const string BalancePath = "/api/v0/users/get_user_summary";
        const string LogoutPath = "/auth-api/v0/users/logout";
        const int MaximumPlatformBytes = 65536, MaximumCallbackBytes = 16384;
        static readonly TimeSpan LoginTimeout = TimeSpan.FromMinutes(10);
        static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(5);
        static readonly Regex WalletAmount = new Regex(@"\A-?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?\z", RegexOptions.CultureInvariant);
        internal static readonly DeepSeekHarnessAuth Default = new DeepSeekHarnessAuth(CreateHttp, DeviceId);

        readonly Func<ConnectionSettings, HttpClient> createHttp;
        readonly Func<string> deviceId;

        internal DeepSeekHarnessAuth(Func<ConnectionSettings, HttpClient> createHttp, Func<string> deviceId)
        {
            this.createHttp = createHttp;
            this.deviceId = deviceId;
        }

        internal async Task<AuthorizationLocalRecord> LoginAsync(ConnectionSettings settings, Action<Uri> open, CancellationToken token)
        {
            string state = Secret(), verifier = Secret(), authorizeId = null, grant = null;
            var headers = new ClientMetadata();
            var listener = new TcpListener(IPAddress.Loopback, 0);
            var elapsed = Stopwatch.StartNew();
            bool completed = false;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(LoginTimeout);
                try
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    listener.Start();
                    var redirect = new Uri("http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture) + CallbackPath);
                    using (var http = Client(settings))
                    {
                        var init = await RequestAsync(http, HttpMethod.Post, AuthPath + "auth_init", headers, null, new
                        {
                            code_challenge = Base64Url(Hash(verifier)), code_challenge_method = "S256", state,
                            redirect_uri = redirect.AbsoluteUri, locale = headers.Locale, login_source = "web"
                        }, deadline.Token).ConfigureAwait(false);
                        authorizeId = VisibleAscii(Text(init, "authorize_id"), 2048);
                        var authorizePage = BrowserPage(Text(init, "authorize_url"), "/dsh/authorize");
                        double seconds = Number(Value(init, "expires_in"));
                        if (authorizeId == null || authorizePage == null || !(seconds > 0)) throw new PlatformFailure();

                        var remaining = LoginTimeout - elapsed.Elapsed;
                        if (remaining <= TimeSpan.Zero) throw new ApiException(TextResources.Get("codexOAuth.errorTimeout"));
                        deadline.CancelAfter(TimeSpan.FromSeconds(Math.Min(seconds, remaining.TotalSeconds)));
                        deadline.Token.ThrowIfCancellationRequested();
                        try { open(authorizePage); }
                        catch (Exception) { throw new ApiException(TextResources.Get("codexOAuth.errorBrowser")); }
                        string code = await ReadCallbackAsync(listener, redirect, state, deadline.Token).ConfigureAwait(false);
                        deadline.Token.ThrowIfCancellationRequested();

                        var exchange = await RequestAsync(http, HttpMethod.Post, AuthPath + "auth_exchange", headers, null, new
                        {
                            code, code_verifier = verifier, redirect_uri = redirect.AbsoluteUri, device_id = deviceId(),
                            device_model = DevicePlatform() + "-" + DeviceArchitecture(), os_version = DevicePlatform() + " " + Environment.OSVersion.Version
                        }, deadline.Token).ConfigureAwait(false);
                        grant = VisibleAscii(Text(exchange, "token"), 8192);
                        if (grant == null || BrowserPage(Text(exchange, "authorized_url"), "/dsh/authorized") == null) throw new PlatformFailure();

                        var account = await ReadProfileAsync(http, headers, grant, deadline.Token).ConfigureAwait(false);
                        string exchangeId = ProfileId(Value(exchange, "user") as Dictionary<string, object>);
                        if (exchangeId != null && exchangeId != account.Identity) throw new PlatformFailure("differentAccount");
                        deadline.Token.ThrowIfCancellationRequested();
                        completed = true;
                        return account;
                    }
                }
                catch (OperationCanceledException) { throw LoginFailure(token, deadline.Token); }
                catch (PlatformFailure error)
                {
                    throw LoginFailure(token, deadline.Token, error.StatusKey);
                }
                catch (SocketException) { throw LoginFailure(token, deadline.Token); }
                catch (ObjectDisposedException) { throw LoginFailure(token, deadline.Token); }
                catch (IOException) { throw LoginFailure(token, deadline.Token); }
                catch (UnauthorizedAccessException) { throw LoginFailure(token, deadline.Token); }
                catch (CryptographicException) { throw LoginFailure(token, deadline.Token); }
                finally
                {
                    listener.Stop();
                    if (!completed) AbandonLogin(settings, headers, authorizeId, verifier, grant);
                }
            }
        }

        internal async Task<AuthorizationUsage> UsageAsync(ConnectionSettings settings, AuthorizationLocalRecord record, CancellationToken token)
        {
            string grant = Grant(record);
            if (grant == null) return new AuthorizationUsage { StatusKey = "signedOut" };
            var headers = new ClientMetadata();
            var usage = new AuthorizationUsage();
            try
            {
                using (var http = Client(settings))
                {
                    var profile = await ReadProfileAsync(http, headers, grant, token).ConfigureAwait(false);
                    if (profile.Identity != record.Identity) return new AuthorizationUsage { StatusKey = "differentAccount" };
                    usage.ProfileRead = true;
                    usage.ProfileAvatarUrl = profile.AvatarUrl;
                    var balance = await RequestAsync(http, HttpMethod.Get, BalancePath, headers, grant, null, token).ConfigureAwait(false);
                    var rows = new List<AuthorizationUsageRow>();
                    AddWallets(rows, Value(balance, "normal_wallets"), false);
                    AddWallets(rows, Value(balance, "bonus_wallets"), true);
                    usage.Rows = rows.ToArray();
                    usage.RefreshedAt = DateTimeOffset.UtcNow;
                    return usage;
                }
            }
            catch (PlatformFailure error) { usage.StatusKey=error.StatusKey;return usage; }
        }

        internal async Task<bool> TryDisconnectAsync(ConnectionSettings settings, AuthorizationLocalRecord record, CancellationToken token)
        {
            string grant = Grant(record);
            return grant != null && await CleanupAsync(settings, LogoutPath, new ClientMetadata(), grant, null, token).ConfigureAwait(false);
        }

        async void AbandonLogin(ConnectionSettings settings, ClientMetadata headers, string authorizeId, string verifier, string grant)
        {
            if (grant != null)
                await CleanupAsync(settings, LogoutPath, headers, grant, null, CancellationToken.None).ConfigureAwait(false);
            else if (authorizeId != null)
                await CleanupAsync(settings, AuthPath + "auth_cancel", headers, null,
                    new { authorize_id = authorizeId, code_verifier = verifier }, CancellationToken.None).ConfigureAwait(false);
        }

        async Task<bool> CleanupAsync(ConnectionSettings settings, string path, ClientMetadata headers, string grant, object body, CancellationToken token)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(CleanupTimeout);
                try
                {
                    using (var http = Client(settings))
                        await RequestAsync(http, HttpMethod.Post, path, headers, grant, body, deadline.Token).ConfigureAwait(false);
                    return true;
                }
                catch (PlatformFailure) { return false; }
                catch (OperationCanceledException) { return false; }
                catch (InvalidOperationException) { return false; }
            }
        }

        static async Task<AuthorizationLocalRecord> ReadProfileAsync(HttpClient http, ClientMetadata headers, string grant, CancellationToken token)
        {
            var current = await RequestAsync(http, HttpMethod.Get, ProfilePath, headers, grant, null, token).ConfigureAwait(false);
            string id = ProfileId(current);
            if (id == null) throw new PlatformFailure("usageIdentityUnavailable");
            var identity = Value(current, "id_profile") as Dictionary<string, object>;
            string label = FirstLabel(Text(identity, "name"), Text(current, "mobile"), Text(current, "mobile_number"), Text(current, "email"));
            Uri avatar;
            return new AuthorizationLocalRecord
            {
                Id = id, Identity = id, Protocol = Protocol, AccessToken = grant, Label = label,
                AvatarUrl = AuthorizationAvatar.TryGetUri(Protocol, Text(identity, "picture"), out avatar) ? avatar.AbsoluteUri : null
            };
        }

        static void AddWallets(List<AuthorizationUsageRow> rows, object value, bool bonus)
        {
            var wallets = value as object[];
            if (wallets == null) throw new PlatformFailure();
            foreach (object item in wallets)
            {
                var wallet = item as Dictionary<string, object>;
                string currency = Text(wallet, "currency"), amount = Text(wallet, "balance");
                decimal balance;
                if ((currency != "CNY" && currency != "USD") || amount == null || amount.Length > 96 || !WalletAmount.IsMatch(amount) ||
                    !Decimal.TryParse(amount,NumberStyles.Float,CultureInfo.InvariantCulture,out balance))
                    throw new PlatformFailure();
                if (bonus && balance<=Decimal.Zero) continue;
                var rounded=Decimal.Round(balance,2,MidpointRounding.AwayFromZero);
                rows.Add(new AuthorizationUsageRow
                {
                    Label = bonus ? TextResources.Get("authorizationCenter.deepseekBonusWallet") : TextResources.Get("authorizationCenter.deepseekWallet"),
                    Amount = (rounded==Decimal.Zero?Decimal.Zero:rounded).ToString("F2",CultureInfo.CurrentCulture) + " " + currency
                });
            }
        }

        static async Task<Dictionary<string, object>> RequestAsync(HttpClient http, HttpMethod method, string path, ClientMetadata headers,
            string grant, object body, CancellationToken token)
        {
            try
            {
                using (var request = new HttpRequestMessage(method, PlatformOrigin + path))
                {
                    request.Headers.Accept.ParseAdd("application/json");
                    request.Headers.UserAgent.ParseAdd("DeskPet/" + ReleaseInfo.DisplayVersion);
                    request.Headers.TryAddWithoutValidation("x-client-platform", "web");
                    request.Headers.TryAddWithoutValidation("x-client-bundle-id", "");
                    request.Headers.TryAddWithoutValidation("x-client-version", ReleaseInfo.DisplayVersion);
                    request.Headers.TryAddWithoutValidation("x-client-locale", headers.Locale);
                    request.Headers.TryAddWithoutValidation("x-client-timezone-offset", headers.Offset);
                    if (grant != null) request.Headers.TryAddWithoutValidation(TokenHeader, grant);
                    var json = new JavaScriptSerializer { MaxJsonLength = MaximumPlatformBytes, RecursionLimit = 20 };
                    if (body != null) request.Content = new StringContent(json.Serialize(body), Encoding.UTF8, "application/json");
                    using (var response = await http.SendAsync(request, token).ConfigureAwait(false))
                    {
                        token.ThrowIfCancellationRequested();
                        if (grant != null && response.StatusCode == HttpStatusCode.Unauthorized) throw new PlatformFailure("signedOut");
                        if (!response.IsSuccessStatusCode || response.Content == null) throw new PlatformFailure();
                        string content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        var envelope = json.DeserializeObject(content) as Dictionary<string, object>;
                        double code = Number(Value(envelope, "code"));
                        if (grant != null && code == 40003) throw new PlatformFailure("signedOut");
                        var data = Value(envelope, "data") as Dictionary<string, object>;
                        if (code != 0 || Number(Value(data, "biz_code")) != 0) throw new PlatformFailure();
                        return Value(data, "biz_data") as Dictionary<string, object>;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                token.ThrowIfCancellationRequested();
                throw new PlatformFailure();
            }
            catch (HttpRequestException) { throw new PlatformFailure(); }
            catch (IOException) { throw new PlatformFailure(); }
            catch (ArgumentException) { throw new PlatformFailure(); }
            catch (InvalidOperationException) { throw new PlatformFailure(); }
        }

        HttpClient Client(ConnectionSettings settings)
        {
            try
            {
                var client = createHttp(settings);
                client.Timeout = TimeSpan.FromSeconds(25);
                client.MaxResponseContentBufferSize = MaximumPlatformBytes;
                return client;
            }
            catch (InvalidOperationException) { throw new PlatformFailure(); }
        }

        static HttpClient CreateHttp(ConnectionSettings settings)
        {
#if !PORTABLE
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
#endif
            var proxy = settings != null && settings.UseProxy ? new WebProxy(ProxyConfiguration.Endpoint(settings.ProxyAddress), false) : null;
            return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = proxy != null, Proxy = proxy });
        }

        static async Task<string> ReadCallbackAsync(TcpListener listener, Uri redirect, string state, CancellationToken token)
        {
            using (token.Register(listener.Stop))
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    using (var browser = await listener.AcceptTcpClientAsync().ConfigureAwait(false))
                    using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
                    using (deadline.Token.Register(browser.Close))
                    {
                        deadline.CancelAfter(CleanupTimeout);
                        string code = null;
                        try
                        {
                            var stream = browser.GetStream();
                            string request = await ReadHeadersAsync(stream, deadline.Token).ConfigureAwait(false);
                            code = CallbackCode(request, redirect.Authority, state);
                            string status = code == null ? "400 Bad Request" : "200 OK";
                            byte[] body = code == null ? new byte[0] : Encoding.UTF8.GetBytes(TextResources.Get("codexOAuth.browserComplete"));
                            var header = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: text/plain; charset=utf-8\r\n" +
                                "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\nContent-Length: " +
                                body.Length.ToString(CultureInfo.InvariantCulture) + "\r\n\r\n");
                            await stream.WriteAsync(header, 0, header.Length, deadline.Token).ConfigureAwait(false);
                            await stream.WriteAsync(body, 0, body.Length, deadline.Token).ConfigureAwait(false);
                        }
                        catch (IOException) { }
                        catch (SocketException) { }
                        catch (ObjectDisposedException) { }
                        catch (OperationCanceledException) { }
                        token.ThrowIfCancellationRequested();
                        if (code != null) return code;
                    }
                }
            }
        }

        static async Task<string> ReadHeadersAsync(NetworkStream stream, CancellationToken token)
        {
            var buffer = new byte[MaximumCallbackBytes];
            int length = 0;
            while (length < buffer.Length)
            {
                int read = await stream.ReadAsync(buffer, length, Math.Min(2048, buffer.Length - length), token).ConfigureAwait(false);
                if (read == 0) break;
                int end = length + read;
                for (int i = Math.Max(3, length); i < end; i++)
                    if (buffer[i - 3] == '\r' && buffer[i - 2] == '\n' && buffer[i - 1] == '\r' && buffer[i] == '\n')
                        return Encoding.ASCII.GetString(buffer, 0, i - 3);
                length = end;
            }
            return null;
        }

        static string CallbackCode(string request, string authority, string state)
        {
            if (request == null) return null;
            string[] lines = request.Split(new[] { "\r\n" }, StringSplitOptions.None);
            string[] first = lines[0].Split(' ');
            var hosts = lines.Skip(1).Where(line => line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (first.Length != 3 || first[0] != "GET" || (first[2] != "HTTP/1.1" && first[2] != "HTTP/1.0") ||
                hosts.Length != 1 || hosts[0].Substring(5).Trim() != authority || first[1].IndexOf('#') >= 0 ||
                !first[1].StartsWith(CallbackPath + "?", StringComparison.Ordinal)) return null;

            var query = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string part in first[1].Substring(CallbackPath.Length + 1).Split('&'))
            {
                int separator = part.IndexOf('=');
                string name = WebUtility.UrlDecode(separator < 0 ? part : part.Substring(0, separator));
                if (name != "state" && name != "code") continue;
                if (query.ContainsKey(name)) return null;
                query.Add(name, separator < 0 ? "" : WebUtility.UrlDecode(part.Substring(separator + 1)));
            }
            string receivedState, code;
            return query.TryGetValue("state", out receivedState) && SameState(receivedState, state) && query.TryGetValue("code", out code)
                ? VisibleAscii(code, 4096) : null;
        }

        static bool SameState(string received, string expected)
        {
            if (received.Length != expected.Length) return false;
            int difference = 0;
            for (int i = 0; i < expected.Length; i++) difference |= received[i] ^ expected[i];
            return difference == 0;
        }

        static Uri BrowserPage(string value, string path)
        {
            Uri uri;
            if (value == null || value.Length > 8192 || value.Any(c => Char.IsWhiteSpace(c) || Char.IsControl(c) || c == '\\') ||
                !Uri.TryCreate(value, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host != PlatformHost ||
                !uri.IsDefaultPort || uri.UserInfo.Length != 0 || value.IndexOf('#') >= 0 || uri.AbsolutePath != path) return null;

            // Uri normalizes percent escapes and dot segments. The browser must receive the exact route supplied by Platform.
            int authorityStart = value.IndexOf("://", StringComparison.Ordinal) + 3;
            int pathStart = value.IndexOf('/', authorityStart);
            if (authorityStart < 3 || pathStart < 0) return null;
            string authority = value.Substring(authorityStart, pathStart - authorityStart);
            if (!authority.Equals(PlatformHost, StringComparison.OrdinalIgnoreCase) &&
                !authority.Equals(PlatformHost + ":443", StringComparison.OrdinalIgnoreCase)) return null;
            int queryStart = value.IndexOf('?', pathStart);
            int pathEnd = queryStart < 0 ? value.Length : queryStart;
            return value.Substring(pathStart, pathEnd - pathStart) == path ? uri : null;
        }

        static string DeviceId()
        {
            string directory = AuthorizationAccounts.StorageDirectory;
            string path = Path.Combine(directory, "deepseek-harness-device-id");
            Directory.CreateDirectory(directory);
            if (!File.Exists(path))
            {
                string staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(staging, Guid.NewGuid().ToString("D"));
                    try { File.Move(staging, path); }
                    catch (IOException) { if (!File.Exists(path)) throw; }
                }
                finally { if (File.Exists(staging)) File.Delete(staging); }
            }
            Guid id;
            if (!Guid.TryParseExact(File.ReadAllText(path), "D", out id) || id == Guid.Empty) throw new PlatformFailure();
            return id.ToString("D");
        }

        static string DevicePlatform()
        {
#if PORTABLE
            if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.OSX)) return "darwin";
            if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Linux)) return "linux";
#endif
            return "win32";
        }

        static string DeviceArchitecture()
        {
#if PORTABLE
            string architecture = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString();
#else
            string architecture = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ?? Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "";
#endif
            if (architecture.Equals("ARM64", StringComparison.OrdinalIgnoreCase)) return "arm64";
            if (architecture.Equals("ARM", StringComparison.OrdinalIgnoreCase)) return "arm";
            return Environment.Is64BitOperatingSystem ? "x64" : "ia32";
        }

        static string ProfileId(Dictionary<string, object> profile)
        {
            string id = VisibleAscii(Text(profile, "id"), 256);
            return id == null ? null : BitConverter.ToString(Hash(PlatformOrigin + "\n" + id)).Replace("-", "").ToLowerInvariant();
        }

        static string FirstLabel(params string[] values)
        {
            foreach (string value in values)
                if (!String.IsNullOrWhiteSpace(value) && value.Length <= 256 && !value.Any(Char.IsControl)) return value.Trim();
            return "DeepSeek";
        }

        static object Value(Dictionary<string, object> map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) ? value : null;
        }

        static string Text(Dictionary<string, object> map, string key) { return Value(map, key) as string; }

        static double Number(object value)
        {
            if (!(value is int || value is long || value is decimal || value is double)) return Double.NaN;
            double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            return Double.IsInfinity(number) ? Double.NaN : number;
        }

        internal static bool HasGrant(AuthorizationLocalRecord record) { return Grant(record) != null; }

        static string Grant(AuthorizationLocalRecord record)
        {
            return record == null || record.Protocol != Protocol ? null : VisibleAscii(record.AccessToken, 8192);
        }

        static string VisibleAscii(string value, int limit)
        {
            return !String.IsNullOrEmpty(value) && value.Length <= limit && value.All(c => c >= 33 && c <= 126) ? value : null;
        }

        static string Secret()
        {
            var bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return Base64Url(bytes);
        }

        static byte[] Hash(string value)
        {
            using (var sha = SHA256.Create()) return sha.ComputeHash(Encoding.UTF8.GetBytes(value));
        }

        static string Base64Url(byte[] value) { return Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        static ApiException LoginFailure(CancellationToken caller, CancellationToken deadline, string status = null)
        {
            caller.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested) return new ApiException(TextResources.Get("codexOAuth.errorTimeout"));
            if (status == "differentAccount") return new ApiException(TextResources.Get("authorizationCenter.differentAccount"));
            return new ApiException(TextResources.Get("authorizationCenter.deepseekSignInFailed"));
        }

        sealed class ClientMetadata
        {
            internal readonly string Locale = TextResources.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh_CN" : "en_US";
            internal readonly string Offset = ((long)DateTimeOffset.Now.Offset.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        sealed class PlatformFailure : Exception
        {
            internal readonly string StatusKey;
            internal PlatformFailure(string statusKey = "refreshFailed") { StatusKey = statusKey; }
        }
    }
}
