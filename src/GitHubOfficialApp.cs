using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal sealed class GitHubOfficialAccount
    {
        internal readonly string Id, Login;

        internal GitHubOfficialAccount(string id, string login)
        {
            Id = id;
            Login = login;
        }
    }

    internal sealed class GitHubOfficialAppException : InvalidOperationException
    {
        internal readonly string Key;
        internal readonly bool Transient;

        internal GitHubOfficialAppException(string key) : this(key, TextResources.Get(key), false) { }

        internal GitHubOfficialAppException(string key, string message, bool transient) : base(message)
        {
            Key = key;
            Transient = transient;
        }
    }

    internal sealed class GitHubOfficialApp
    {
        internal const string AppUrl = "https://github.com/apps/deskpet-ebao";
        internal const string InstallationUrl = AppUrl + "/installations/new";
        internal static readonly GitHubOfficialApp Default = new GitHubOfficialApp(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DafeiyuDeskPet", "github-app"));

        const string ClientId = "Iv23liHylPL1csH1IEhY";
        const string DeviceUrl = "https://github.com/login/device";
        const string OAuthTokenUrl = "https://github.com/login/oauth/access_token";
        const string DeviceGrant = "urn:ietf:params:oauth:grant-type:device_code";
        const string GitHubUser = "https://api.github.com/user";
        const string Failed = "gitHubApp.officialFailed";
        const string Reauthorize = "gitHubApp.officialReauthorize";
        const string DeviceDisabled = "gitHubApp.officialDeviceDisabled";
        const string Denied = "codexOAuth.cancelled";
        const string Timeout = "gitHubApp.timeout";
        const string StorageFailed = "gitHubApp.saveFailed";
        const int MaxBodyBytes = 64 * 1024;
        static readonly Regex UserCodePattern = new Regex(@"\A[A-Z0-9]{4}-[A-Z0-9]{4}\z");
        static readonly Regex DeviceCodePattern = new Regex(@"\A[A-Za-z0-9]{40}\z");
        static readonly Regex LoginPattern = new Regex(@"\A[A-Za-z0-9_][A-Za-z0-9_-]{0,99}(?:\[bot\])?\z");
        static readonly Regex TokenPattern = new Regex(@"\Agh[ur]_[A-Za-z0-9_.~+/-]+={0,2}\z");
        readonly string storageDirectory;
        readonly Func<string, HttpClient> createHttp;
        readonly Func<TimeSpan, CancellationToken, Task> delay;
        readonly Func<DateTimeOffset> utcNow;

        internal GitHubOfficialApp(string storageDirectory, Func<string, HttpClient> createHttp = null,
            Func<TimeSpan, CancellationToken, Task> delay = null, Func<DateTimeOffset> utcNow = null)
        {
            this.storageDirectory = Path.GetFullPath(storageDirectory);
            this.createHttp = createHttp ?? CreateHttp;
            this.delay = delay ?? Task.Delay;
            this.utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        }

        internal async Task<GitHubOfficialAccount> LoginAsync(string proxyAddress, Func<string, Task> onDeviceCode,
            Action<Uri> openBrowser, CancellationToken token)
        {
            using (var http = createHttp(proxyAddress))
            {
                var device = await PostAsync(http, DeviceUrl + "/code", new Dictionary<string, string>
                {
                    { "client_id", ClientId }, { "scope", "offline_access" }
                }, token).ConfigureAwait(false);
                string error = ReadText(device, "error");
                if (error == "device_flow_disabled") throw Error(DeviceDisabled);
                string code = ReadText(device, "device_code");
                string userCode = ReadText(device, "user_code");
                long expires = ReadInteger(device, "expires_in");
                long interval = device.ContainsKey("interval") ? ReadInteger(device, "interval") : 5;
                if (error.Length != 0 || !DeviceCodePattern.IsMatch(code) || !UserCodePattern.IsMatch(userCode) ||
                    ReadText(device, "verification_uri") != DeviceUrl || expires <= 0 || interval <= 0)
                    throw Error(Failed);

                Credential credential;
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(Math.Min(900, expires)));
                    try
                    {
                        deadline.Token.ThrowIfCancellationRequested();
                        if (onDeviceCode != null)
                        {
                            try { await onDeviceCode(userCode).ConfigureAwait(false); }
                            catch (Exception) { } // Clipboard access can fail after the code is shown.
                        }
                        deadline.Token.ThrowIfCancellationRequested();
                        openBrowser(new Uri(DeviceUrl));
                        credential = await PollAsync(http, code, interval, deadline.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        token.ThrowIfCancellationRequested();
                        if (deadline.IsCancellationRequested) throw Error(Timeout);
                        throw;
                    }
                }

                var account = await ReadIdentityAsync(http, credential.AccessToken, token).ConfigureAwait(false);
                using (await LockAsync(account.Id, token).ConfigureAwait(false))
                {
                    token.ThrowIfCancellationRequested();
                    Save(account.Id, credential);
                }
                return account;
            }
        }

        async Task<GitHubOfficialAccount> ReadIdentityAsync(HttpClient http, string accessToken, CancellationToken token)
        {
            for (int attempt = 0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                using (var request = new HttpRequestMessage(HttpMethod.Get, GitHubUser))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                    request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
                    try
                    {
                        var identity = await SendAsync(http, request, token).ConfigureAwait(false);
                        long id = ReadInteger(identity, "id");
                        string login = ReadText(identity, "login");
                        if (id <= 0 || !LoginPattern.IsMatch(login)) throw Error(Failed);
                        return new GitHubOfficialAccount(id.ToString(CultureInfo.InvariantCulture), login);
                    }
                    catch (GitHubOfficialAppException error)
                    {
                        if (!error.Transient || attempt >= 2) throw;
                    }
                }
                await delay(TimeSpan.FromSeconds(attempt + 1), token).ConfigureAwait(false);
            }
        }

        async Task<Credential> PollAsync(HttpClient http, string code, long interval, CancellationToken token)
        {
            var form = new Dictionary<string, string>
            {
                { "client_id", ClientId }, { "device_code", code }, { "grant_type", DeviceGrant }
            };
            while (true)
            {
                // The device expires within 15 minutes. A longer interval can only end at the deadline.
                await delay(TimeSpan.FromSeconds(Math.Min(interval, 900)), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var reply = await PostAsync(http, OAuthTokenUrl, form, token).ConfigureAwait(false);
                switch (ReadText(reply, "error"))
                {
                    case "": return ReadGrant(reply, Failed);
                    case "authorization_pending": break;
                    case "slow_down":
                        interval = Math.Max(Math.Min(interval, 900) + 5, ReadInteger(reply, "interval"));
                        break;
                    case "expired_token":
                    case "token_expired": throw Error(Timeout);
                    case "access_denied": throw Error(Denied);
                    case "device_flow_disabled": throw Error(DeviceDisabled);
                    default: throw Error(Failed);
                }
            }
        }

        internal bool HasAccount(string accountId)
        {
            if (!ValidAccountId(accountId)) return false;
            try
            {
                var credential = Read(accountId);
                long now = utcNow().ToUnixTimeSeconds();
                return credential != null && (credential.ExpiresAt > now || credential.RefreshExpiresAt > now);
            }
            catch (GitHubOfficialAppException) { return false; }
        }

        internal async Task<string> GetTokenAsync(string accountId, string proxyAddress, CancellationToken token)
        {
            if (!ValidAccountId(accountId)) throw Error(Reauthorize);
            using (await LockAsync(accountId, token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                var credential = Read(accountId);
                if (credential == null) throw Error(Reauthorize);
                long now = utcNow().ToUnixTimeSeconds();
                if (credential.ExpiresAt > now + 90) return credential.AccessToken;
                if (credential.RefreshExpiresAt <= now)
                {
                    if (credential.ExpiresAt > now) return credential.AccessToken;
                    throw Error(Reauthorize);
                }

                // GitHub invalidates the old refresh token on use. Persist its replacement even
                // when the original caller cancels after the request is sent.
                using (var http = createHttp(proxyAddress))
                {
                    token.ThrowIfCancellationRequested();
                    var reply = await PostAsync(http, OAuthTokenUrl, new Dictionary<string, string>
                    {
                        { "client_id", ClientId }, { "grant_type", "refresh_token" },
                        { "refresh_token", credential.RefreshToken }
                    }, CancellationToken.None).ConfigureAwait(false);
                    switch (ReadText(reply, "error"))
                    {
                        case "": break;
                        case "bad_refresh_token":
                        case "invalid_grant":
                            DeleteCredential(accountId);
                            throw Error(Reauthorize);
                        default: throw Error(Failed);
                    }
                    var replacement = ReadGrant(reply, Reauthorize);
                    Save(accountId, replacement);
                    token.ThrowIfCancellationRequested();
                    return replacement.AccessToken;
                }
            }
        }

        internal async Task DisconnectAsync(string accountId, CancellationToken token)
        {
            if (!ValidAccountId(accountId)) return;
            using (await LockAsync(accountId, token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                DeleteCredential(accountId);
            }
        }

        void DeleteCredential(string accountId)
        {
            try { File.Delete(CredentialPath(accountId)); }
            catch (IOException) { throw Error(StorageFailed); }
            catch (UnauthorizedAccessException) { throw Error(StorageFailed); }
        }

        Credential ReadGrant(Dictionary<string, object> reply, string error)
        {
            long expires = ReadInteger(reply, "expires_in");
            long refreshExpires = ReadInteger(reply, "refresh_token_expires_in");
            long now = utcNow().ToUnixTimeSeconds();
            var credential = new Credential
            {
                AccessToken = ReadText(reply, "access_token"),
                RefreshToken = ReadText(reply, "refresh_token"),
                ExpiresAt = now + Math.Min(expires, 28800),
                RefreshExpiresAt = now + Math.Min(refreshExpires, 15897600)
            };
            if (expires <= 0 || refreshExpires <= 0 || !credential.HasTokens() ||
                !String.Equals(ReadText(reply, "token_type"), "bearer", StringComparison.OrdinalIgnoreCase))
                throw Error(error);
            return credential;
        }

        static HttpClient CreateHttp(string proxyAddress)
        {
            var proxy = String.IsNullOrWhiteSpace(proxyAddress) ? null : new WebProxy(ProxyConfiguration.Endpoint(proxyAddress));
            var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = proxy != null };
            if (proxy != null) handler.Proxy = proxy;
            var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = MaxBodyBytes };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("DeskPet/" + ReleaseInfo.DisplayVersion);
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            return http;
        }

        static async Task<Dictionary<string, object>> PostAsync(HttpClient http, string url, Dictionary<string, string> form,
            CancellationToken token)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) })
                return await SendAsync(http, request, token).ConfigureAwait(false);
        }

        static async Task<Dictionary<string, object>> SendAsync(HttpClient http, HttpRequestMessage request, CancellationToken token)
        {
            try
            {
                using (var response = await http.SendAsync(request, token).ConfigureAwait(false))
                {
                    bool oauthError = request.Method == HttpMethod.Post && response.StatusCode == HttpStatusCode.BadRequest;
                    if (!response.IsSuccessStatusCode && !oauthError)
                    {
                        int status = (int)response.StatusCode;
                        throw Error(Failed, status == 408 || (status >= 500 && status <= 504));
                    }
                    if (response.Content == null) throw Error(Failed);
                    string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var data = Serializer().DeserializeObject(json) as Dictionary<string, object>;
                    if (data == null || (oauthError && ReadText(data, "error").Length == 0)) throw Error(Failed);
                    return data;
                }
            }
            catch (GitHubOfficialAppException) { throw; }
            catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); throw Error(Timeout, true); }
            catch (HttpRequestException) { throw Error(Failed, true); }
            catch (ArgumentException) { throw Error(Failed); }
            catch (InvalidOperationException) { throw Error(Failed); }
        }

        async Task<FileStream> LockAsync(string id, CancellationToken token)
        {
            string path = Path.Combine(storageDirectory, id + ".lock");
            for (int attempt = 0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    Directory.CreateDirectory(storageDirectory);
                    return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException e)
                {
                    int code = e.HResult & 0xffff;
                    if (attempt >= 350 || (code != 11 && code != 32 && code != 33 && code != 35)) throw Error(StorageFailed);
                }
                catch (UnauthorizedAccessException) { throw Error(StorageFailed); }
                await Task.Delay(100, token).ConfigureAwait(false);
            }
        }

        Credential Read(string id)
        {
            try
            {
                byte[] encrypted;
                using (var file = new FileStream(CredentialPath(id), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (file.Length <= 0 || file.Length > MaxBodyBytes) throw Error(StorageFailed);
                    using (var reader = new BinaryReader(file)) encrypted = reader.ReadBytes((int)file.Length);
                }
                byte[] clear = SecretProtection.Unprotect(encrypted);
                try
                {
                    var data = Serializer().DeserializeObject(Encoding.UTF8.GetString(clear)) as Dictionary<string, object>;
                    if (data == null || ReadText(data, "Id") != id) throw Error(StorageFailed);
                    var credential = new Credential
                    {
                        AccessToken = ReadText(data, "AccessToken"),
                        RefreshToken = ReadText(data, "RefreshToken"),
                        ExpiresAt = ReadInteger(data, "ExpiresAt"),
                        RefreshExpiresAt = ReadInteger(data, "RefreshExpiresAt")
                    };
                    if (!credential.HasTokens() || credential.ExpiresAt <= 0 || credential.RefreshExpiresAt <= 0)
                        throw Error(StorageFailed);
                    return credential;
                }
                finally { Array.Clear(clear, 0, clear.Length); }
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (IOException) { throw Error(StorageFailed); }
            catch (UnauthorizedAccessException) { throw Error(StorageFailed); }
            catch (CryptographicException) { throw Error(StorageFailed); }
            catch (ArgumentException) { throw Error(StorageFailed); }
            catch (InvalidOperationException) { throw Error(StorageFailed); }
        }

        void Save(string id, Credential credential)
        {
            byte[] clear = Encoding.UTF8.GetBytes(Serializer().Serialize(new
            {
                Id = id, credential.AccessToken, credential.RefreshToken, credential.ExpiresAt, credential.RefreshExpiresAt
            }));
            string temporary = Path.Combine(storageDirectory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                byte[] encrypted = SecretProtection.Protect(clear);
                try
                {
                    using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        file.Write(encrypted, 0, encrypted.Length);
                        file.Flush(true);
                    }
                    AtomicFile.Commit(temporary, CredentialPath(id));
                }
                finally { File.Delete(temporary); }
            }
            catch (IOException) { throw Error(StorageFailed); }
            catch (UnauthorizedAccessException) { throw Error(StorageFailed); }
            catch (CryptographicException) { throw Error(StorageFailed); }
            catch (InvalidOperationException) { throw Error(StorageFailed); }
            finally { Array.Clear(clear, 0, clear.Length); }
        }

        string CredentialPath(string id) { return Path.Combine(storageDirectory, id + ".bin"); }

        static bool ValidAccountId(string value)
        {
            long id;
            return Int64.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id) &&
                id > 0 && id.ToString(CultureInfo.InvariantCulture) == value;
        }

        static JavaScriptSerializer Serializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = MaxBodyBytes, RecursionLimit = 16 };
        }

        static string ReadText(Dictionary<string, object> data, string field)
        {
            object value;
            return data.TryGetValue(field, out value) ? value as string ?? "" : "";
        }

        static long ReadInteger(Dictionary<string, object> data, string field)
        {
            object value;
            if (!data.TryGetValue(field, out value)) return 0;
            return value is int ? (int)value : value is long ? (long)value : 0;
        }

        static GitHubOfficialAppException Error(string key, bool transient = false)
        {
            string message;
            switch (key)
            {
                case Reauthorize: message = TextResources.Get("gitHubApp.officialReauthorize"); break;
                case DeviceDisabled: message = TextResources.Get("gitHubApp.officialDeviceDisabled"); break;
                case Denied: message = TextResources.Get("codexOAuth.cancelled"); break;
                case Timeout: message = TextResources.Get("gitHubApp.timeout"); break;
                case StorageFailed: message = TextResources.Get("gitHubApp.saveFailed"); break;
                default: message = TextResources.Get("gitHubApp.officialFailed"); break;
            }
            return new GitHubOfficialAppException(key, message, transient);
        }

        sealed class Credential
        {
            internal string AccessToken, RefreshToken;
            internal long ExpiresAt, RefreshExpiresAt;

            internal bool HasTokens()
            {
                return AccessToken != null && AccessToken.StartsWith("ghu_", StringComparison.Ordinal) && TokenPattern.IsMatch(AccessToken) &&
                    RefreshToken != null && RefreshToken.StartsWith("ghr_", StringComparison.Ordinal) && TokenPattern.IsMatch(RefreshToken);
            }
        }
    }
}
