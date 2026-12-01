using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu.Tests
{
    public static class GmailAppServiceTests
    {
        public static int Main()
        {
            try
            {
                PersonalMailDependencies.Ensure();
                RunAsync().GetAwaiter().GetResult();
                Console.WriteLine("Gmail app service tests passed.");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        static async Task RunAsync()
        {
            string root = Path.Combine(Environment.CurrentDirectory, "work", "deskpet-gmail-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string manifest = Path.Combine(root, "deskpet-gmail-oauth.json");
                string data = Path.Combine(root, "data");
                using (var unavailable = new GmailAppService(data, manifest, new GoogleFixture(), _ =>
                    { throw new InvalidOperationException("Unconfigured Gmail opened a browser."); }))
                {
                    Assert(!unavailable.GetStatus().IsConfigured, "Absent manifest must disable sign-in.");
                    try
                    {
                        await unavailable.ConnectAsync(CancellationToken.None);
                        throw new InvalidOperationException("Unconfigured Gmail accepted sign-in.");
                    }
                    catch (GmailAppException) { }
                }

                File.WriteAllText(manifest, "{\"installed\":{\"client_id\":\"123-example.apps.googleusercontent.com\",\"client_secret\":\"desktop-example\",\"token_uri\":\"https://example.invalid\"}}");
                await CheckAccountAsync(data, manifest);
                await CheckConnectionChangeAsync(data, manifest);
                await CheckCancelAsync(data, manifest);
                await CheckScopeAsync(data, manifest);
                await CheckClientImportAsync(root, manifest);
                await CheckSendAsync(root, manifest);
                await CheckConnectionErrorsAsync(root, manifest);
            }
            finally { Directory.Delete(root, true); }
        }

        static async Task CheckConnectionErrorsAsync(string root, string manifest)
        {
            string data = Path.Combine(root, "connection-errors");
            var google = new GoogleFixture { AuthorizationError = "{\"error\":\"invalid_client\",\"error_description\":\"PRIVATE-FIXTURE\"}" };
            Task callback = null;
            using (var service = new GmailAppService(data, manifest, google, uri => { callback = CompleteBrowserAsync(uri, google); }))
            {
                var error = await ConnectionErrorAsync(service);
                await callback;
                Assert(error.Message == TextResources.Get("gmailApp.tokenClientRejected") && !error.Message.Contains("PRIVATE-FIXTURE"),
                    "A rejected token exchange must identify the client setup problem without copying private details.");
                google.AuthorizationError = null;
                google.ProfileStatus = HttpStatusCode.Forbidden;
                google.ProfileError = "{\"error\":{\"status\":\"PERMISSION_DENIED\",\"details\":[{\"reason\":\"SERVICE_DISABLED\",\"metadata\":{\"consumer\":\"PRIVATE-FIXTURE\"}}]}}";
                error = await ConnectionErrorAsync(service);
                await callback;
                Assert(error.ApiSetupRequired && error.Message == TextResources.Get("gmailApp.profileApiDisabled") && !error.Message.Contains("PRIVATE-FIXTURE"),
                    "A disabled Gmail API must offer an actionable profile error without printing Google project data.");
                Assert(!service.GetStatus().IsConnected && !service.GetStatus().HasLocalCredentials,
                    "Neither a failed exchange nor a failed mailbox profile may persist a connection.");
                google.ProfileError = "{}";
                error = await ConnectionErrorAsync(service);
                await callback;
                Assert(!error.ApiSetupRequired && error.Message == TextResources.Format("gmailApp.profileHttpError", 403),
                    "Other profile HTTP failures must still identify their stage and status.");
            }
        }

        static async Task<GmailAppException> ConnectionErrorAsync(GmailAppService service)
        {
            try { await service.ConnectAsync(CancellationToken.None); }
            catch (GmailAppException error) { return error; }
            throw new InvalidOperationException("The connection should have failed.");
        }

        static async Task CheckSendAsync(string root, string manifest)
        {
            var cancel = CancellationToken.None;
            string data = Path.Combine(root, "send-data");
            string attachment = Path.Combine(root, "reviewed.txt");
            File.WriteAllText(attachment, "Frozen reviewed bytes");
            var draft = await MailSendMessage.CreateAsync("pet@example.com", "friend@example.com", "", "private@example.com",
                "Reviewed subject", "Reviewed text", new[] { attachment }, cancel);
            File.WriteAllText(attachment, "Later changes");
            var google = new GoogleFixture();
            Task callback = null;
            using (var service = new GmailAppService(data, manifest, google, uri =>
            {
                var scope = Fields(uri.Query)["scope"];
                bool sending = scope.IndexOf(GmailAppOAuth.SendScope, StringComparison.Ordinal) >= 0;
                if (sending) Assert(Fields(uri.Query)["login_hint"] == "pet@example.com", "Send consent must target the connected account.");
                google.GrantScope = sending && google.DeclineSend ? GmailAppOAuth.Scope : scope;
                callback = CompleteBrowserAsync(uri, google, sending);
            }))
            {
                var readOnly = await service.ConnectAsync(cancel);
                await callback;
                Assert(!readOnly.IsSendEnabled, "A new mailbox starts with sending disabled.");
                await RejectSend(() => service.SendAsync(draft, readOnly.ConnectionVersion, cancel));
                google.DeclineSend = true;
                await RejectSend(() => service.SetSendEnabledAsync(true, readOnly.ConnectionVersion, cancel));
                await callback;
                Assert(!service.GetStatus().IsSendEnabled, "Read-only consent must not turn on sending.");
                google.DeclineSend = false;
                google.EmailAddress = "other@example.com";
                await RejectSend(() => service.SetSendEnabledAsync(true, readOnly.ConnectionVersion, cancel));
                await callback;
                Assert(!service.GetStatus().IsSendEnabled && service.GetStatus().EmailAddress == "pet@example.com",
                    "Consent from a different Google account must not replace the connected account.");
                google.EmailAddress = "pet@example.com";
                await service.SetSendEnabledAsync(true, readOnly.ConnectionVersion, cancel);
                await callback;
                var enabled = service.GetStatus();
                Assert(enabled.IsSendEnabled && enabled.ConnectionVersion != readOnly.ConnectionVersion && google.SendCount == 0,
                    "Enabling sending persists authorization and does not submit a message.");
                await RejectSend(() => service.SendAsync(draft, readOnly.ConnectionVersion, cancel));
                await service.SendAsync(draft, enabled.ConnectionVersion, cancel);
                Assert(google.SendCount == 1, "One confirmed send must make exactly one request.");
                google.SendStatus = HttpStatusCode.ServiceUnavailable;
                await RejectSend(() => service.SendAsync(draft, enabled.ConnectionVersion, cancel));
                Assert(google.SendCount == 2, "An ambiguous provider failure must not submit the same message again.");
            }
            using (var service = new GmailAppService(data, manifest, new GoogleFixture(),
                _ => { throw new InvalidOperationException("Approved sending re-opened the browser."); }))
            {
                var enabled = service.GetStatus();
                Assert(enabled.IsSendEnabled, "The sending setting survives an application restart.");
                await service.SetSendEnabledAsync(false, enabled.ConnectionVersion, cancel);
                var disabled = service.GetStatus();
                await RejectSend(() => service.SendAsync(draft, disabled.ConnectionVersion, cancel));
                await service.SetSendEnabledAsync(true, disabled.ConnectionVersion, cancel);
                Assert(service.GetStatus().IsSendEnabled, "Local re-enable can reuse the same Google send grant.");
            }
        }

        static async Task RejectSend(Func<Task> operation)
        {
            try { await operation(); }
            catch (GmailAppException) { return; }
            throw new InvalidOperationException("Expected Gmail operation to be rejected.");
        }

        static async Task CheckClientImportAsync(string root, string manifest)
        {
            string data = Path.Combine(root, "imported-client-data");
            string missing = Path.Combine(root, "missing-manifest.json");
            string source = Path.Combine(root, "downloaded-client.json");
            var google = new GoogleFixture();
            using (var service = new GmailAppService(data, missing, google, _ =>
                { throw new InvalidOperationException("Import opened a browser without an authorization request."); }))
            {
                File.WriteAllText(source, "{\"web\":{\"client_id\":\"123-import.apps.googleusercontent.com\",\"client_secret\":\"desktop-example\"}}");
                try
                {
                    await service.ImportClientAsync(source, CancellationToken.None);
                    throw new InvalidOperationException("A web OAuth client was imported as a desktop client.");
                }
                catch (GmailAppException) { }
                Assert(!service.GetStatus().IsConfigured, "Invalid client imports must leave configuration unchanged.");

                File.WriteAllText(source, "{\"installed\":{\"client_id\":\"123-import.apps.googleusercontent.com\",\"client_secret\":\"desktop-example\",\"token_uri\":\"https://example.invalid\"}}");
                using (var canceled = new CancellationTokenSource())
                {
                    canceled.Cancel();
                    try
                    {
                        await service.ImportClientAsync(source, canceled.Token);
                        throw new InvalidOperationException("Cancelled Gmail client import was accepted.");
                    }
                    catch (OperationCanceledException) { }
                }
                Assert(!service.GetStatus().IsConfigured, "Cancelling import must leave configuration unchanged.");

                await service.ImportClientAsync(source, CancellationToken.None);
                var imported = service.GetStatus();
                Assert(imported.IsConfigured && imported.HasImportedClient && !imported.IsConnected && google.RequestCount == 0,
                    "Client import prepares sign-in without authorizing or contacting Google.");
                var files = Directory.GetFiles(data, "*", SearchOption.AllDirectories);
                Assert(files.Length == 1 && !Encoding.UTF8.GetString(File.ReadAllBytes(files[0])).Contains("desktop-example"),
                    "The OAuth client must be stored protected rather than copied as plaintext.");
            }

            File.Delete(source);
            Task callback = null;
            using (var service = new GmailAppService(data, manifest, google, uri =>
            {
                Assert(Fields(uri.Query)["client_id"] == "123-import.apps.googleusercontent.com",
                    "The imported client survives restart and remains selected when a build provides a bundled client.");
                callback = CompleteBrowserAsync(uri, google);
            }))
            {
                var connected = await service.ConnectAsync(CancellationToken.None);
                await callback;
                File.Copy(manifest, source);
                try
                {
                    await service.ImportClientAsync(source, CancellationToken.None);
                    throw new InvalidOperationException("Imported a different client over an authorized connection.");
                }
                catch (GmailAppException) { }
                Assert(service.GetStatus().IsConnected && service.IsCurrentConnection(connected.ConnectionVersion),
                    "Rejecting a client replacement must leave the current mailbox connection intact.");
                await service.DisconnectAsync(CancellationToken.None);
                await service.ImportClientAsync(source, CancellationToken.None);
                var replaced = service.GetStatus();
                Assert(replaced.IsConfigured && replaced.HasImportedClient && !replaced.HasLocalCredentials,
                    "Once Gmail is disconnected, a valid client can replace the imported configuration.");
            }
        }

        static async Task CheckConnectionChangeAsync(string data, string manifest)
        {
            var google = new GoogleFixture();
            Task callback = null;
            using (var service = new GmailAppService(data, manifest, google, uri => { callback = CompleteBrowserAsync(uri, google); }))
            {
                var ready = service.GetStatus();
                Assert(ready.IsConfigured && !ready.HasImportedClient,
                    "A bundled client is ready for browser authorization without being a custom import.");
                var first = await service.ConnectAsync(CancellationToken.None);
                await callback;
                int changes = 0;
                service.ConnectionChanged += () => changes++;
                await service.DisconnectAsync(CancellationToken.None);
                Assert(changes == 1 && !service.IsCurrentConnection(first.ConnectionVersion),
                    "Disconnect must invalidate the open mailbox connection once.");
                google.EmailAddress = "other@example.com";
                var second = await service.ConnectAsync(CancellationToken.None);
                await callback;
                Assert(changes == 2 && second.EmailAddress == "other@example.com" && service.IsCurrentConnection(second.ConnectionVersion),
                    "Reconnecting must issue a distinct mailbox connection.");
                int before = google.RequestCount;
                foreach (var stale in new Func<Task>[]
                {
                    () => service.GetMessageAsync("test123", CancellationToken.None, first.ConnectionVersion),
                    () => service.ListMessagesAsync("old search", null, 12, CancellationToken.None, first.ConnectionVersion)
                })
                {
                    try { await stale(); throw new InvalidOperationException("A stale mailbox read used the new connection."); }
                    catch (GmailAppException) { }
                }
                Assert(google.RequestCount == before, "Stale mailbox requests must not reach Gmail.");
                var message = await service.GetMessageAsync("test123", CancellationToken.None, second.ConnectionVersion);
                Assert(message.HasPlainTextBody, "Current mailbox requests still read messages.");
                await service.DisconnectAsync(CancellationToken.None);
            }
        }

        static async Task CheckAccountAsync(string data, string manifest)
        {
            var google = new GoogleFixture();
            Task callback = null;
            using (var service = new GmailAppService(data, manifest, google, authorizeUri =>
                { callback = CompleteBrowserAsync(authorizeUri, google); }))
            {
                var connected = await service.ConnectAsync(CancellationToken.None);
                Assert(callback != null, "Sign-in must open the system browser.");
                await callback;
                Assert(connected.IsConnected && connected.EmailAddress == "pet@example.com", "Gmail profile must identify the connected account.");
                var files = Directory.GetFiles(data, "*", SearchOption.AllDirectories);
                Assert(files.Length == 1, "Only one encrypted token file must be persisted.");
                Assert(!Encoding.UTF8.GetString(File.ReadAllBytes(files[0])).Contains("refresh-example"), "Token must not be stored as plaintext.");
            }

            google = new GoogleFixture();
            using (var service = new GmailAppService(data, manifest, google, _ =>
                { throw new InvalidOperationException("Stored Gmail authorization opened a browser."); }))
            {
                Assert(service.GetStatus().EmailAddress == "pet@example.com", "Account identity must survive a restart.");
                var page = await service.ListMessagesAsync("from:pet@example.com & label:inbox", "before/+", 10, CancellationToken.None);
                Assert(google.RefreshCount == 1, "An unauthorized request must refresh and retry once.");
                Assert(page.NextPageToken == "after/+" && page.Messages.Count == 1, "Search must preserve paging and load message metadata.");
                Assert(page.Messages[0].Subject == "Schedule" && page.Messages[0].From == "Friend <friend@example.com>", "Metadata must contain recipient-visible headers.");

                var plain = await service.GetMessageAsync("test123", CancellationToken.None);
                Assert(plain.HasPlainTextBody && plain.Body == "Safe plain text", "Read must select inline text/plain and ignore attachments and HTML.");
                var html = await service.GetMessageAsync("html123", CancellationToken.None);
                Assert(!html.HasPlainTextBody && String.IsNullOrEmpty(html.Body) && html.Snippet == "Fallback", "HTML-only content must expose its inert snippet.");
                int before = google.RequestCount;
                try
                {
                    await service.GetMessageAsync("../profile", CancellationToken.None);
                    throw new InvalidOperationException("Invalid message ID reached Gmail.");
                }
                catch (GmailAppException) { }
                Assert(google.RequestCount == before, "Invalid message IDs must not leave the app.");

                google.FailRevoke = true;
                var disconnected = await service.DisconnectAsync(CancellationToken.None);
                Assert(disconnected.WasConnected && !disconnected.Revoked, "Failed Google revocation must be reported as local-only disconnect.");
                Assert(!service.GetStatus().IsConnected && Directory.GetFiles(data, "*", SearchOption.AllDirectories).Length == 0,
                    "Disconnect must delete local credentials even when Google is unavailable.");
            }

            google = new GoogleFixture();
            using (var service = new GmailAppService(data, manifest, google, uri => { callback = CompleteBrowserAsync(uri, google); }))
            {
                await service.ConnectAsync(CancellationToken.None);
                await callback;
                var disconnected = await service.DisconnectAsync(CancellationToken.None);
                Assert(disconnected.WasConnected && disconnected.Revoked, "A successful Google revocation must be reported.");
            }
        }

        static async Task CheckCancelAsync(string data, string manifest)
        {
            using (var cancel = new CancellationTokenSource())
            using (var service = new GmailAppService(data, manifest, new GoogleFixture(), _ => cancel.Cancel()))
            {
                try
                {
                    await service.ConnectAsync(cancel.Token);
                    throw new InvalidOperationException("Cancelled sign-in must stop awaiting the callback.");
                }
                catch (OperationCanceledException) { }
                Assert(!service.GetStatus().IsConnected, "Cancelled sign-in must leave no credentials.");
            }
        }

        static async Task CheckScopeAsync(string data, string manifest)
        {
            var google = new GoogleFixture { GrantScope = "https://www.googleapis.com/auth/gmail.readonly https://www.googleapis.com/auth/gmail.send" };
            Task callback = null;
            using (var service = new GmailAppService(data, manifest, google, uri => { callback = CompleteBrowserAsync(uri, google); }))
            {
                try
                {
                    await service.ConnectAsync(CancellationToken.None);
                    throw new InvalidOperationException("A broader authorization scope was accepted.");
                }
                catch (GmailAppException) { }
                await callback;
                Assert(google.RequestCount == 1 && !service.GetStatus().HasLocalCredentials,
                    "A non-readonly grant must be rejected before using or persisting credentials.");
            }
        }

        static async Task CompleteBrowserAsync(Uri authorizeUri, GoogleFixture google, bool authorizeSend = false)
        {
            Assert(authorizeUri.GetLeftPart(UriPartial.Path) == "https://accounts.google.com/o/oauth2/v2/auth", "Browser must open Google's official OAuth page.");
            var query = Fields(authorizeUri.Query);
            Assert(query["scope"] == GmailAppOAuth.Scope + (authorizeSend ? " " + GmailAppOAuth.SendScope : ""),
                "Sign-in must request only the approved Gmail read and optional send scopes.");
            Assert(query["code_challenge_method"] == "S256" && query["state"].Length >= 43, "Sign-in must use PKCE S256 and a random state.");
            Assert(!query.ContainsKey("client_secret"), "The desktop client secret must not enter the browser URL.");
            google.Challenge = query["code_challenge"];
            string redirect = query["redirect_uri"];
            Assert(new Uri(redirect).Host == "127.0.0.1", "OAuth callback must bind to loopback.");
            using (var browser = new HttpClient(new HttpClientHandler { UseProxy = false }))
            {
                var invalid = await browser.GetAsync(redirect + "?state=wrong&code=ignored");
                Assert(invalid.StatusCode == HttpStatusCode.BadRequest, "Wrong state must be ignored by the callback listener.");
                var valid = await browser.GetAsync(redirect + "?state=" + query["state"] + "&code=code-example");
                Assert(valid.IsSuccessStatusCode, "Correct state must complete the callback.");
                Assert(!(await valid.Content.ReadAsStringAsync()).Contains("code-example"), "Callback must not echo the authorization code.");
            }
        }

        sealed class GoogleFixture : HttpMessageHandler
        {
            internal string Challenge;
            internal string GrantScope = "https://www.googleapis.com/auth/gmail.readonly";
            internal string EmailAddress = "pet@example.com";
            internal int RequestCount, RefreshCount, SendCount;
            internal bool FailRevoke, DeclineSend;
            internal HttpStatusCode SendStatus = HttpStatusCode.OK;
            internal string AuthorizationError, ProfileError;
            internal HttpStatusCode ProfileStatus = HttpStatusCode.OK;

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref RequestCount);
                Assert(request.RequestUri.Scheme == "https", "Provider requests must use HTTPS.");
                if (request.RequestUri.Host == "oauth2.googleapis.com")
                {
                    Assert(request.Method == HttpMethod.Post, "OAuth requests must submit credentials in the body.");
                    var fields = Fields(await request.Content.ReadAsStringAsync());
                    if (request.RequestUri.AbsolutePath == "/revoke")
                    {
                        Assert(fields["token"] == "refresh-example", "Disconnect must revoke the refresh token.");
                        return FailRevoke ? Response(HttpStatusCode.ServiceUnavailable, "{}") : Response(HttpStatusCode.OK, "{}");
                    }
                    Assert(request.RequestUri.AbsolutePath == "/token" && fields["client_secret"] == "desktop-example", "Token exchange must use the installed client at Google's endpoint.");
                    if (fields["grant_type"] == "refresh_token")
                    {
                        Interlocked.Increment(ref RefreshCount);
                        Assert(fields["refresh_token"] == "refresh-example", "Refresh must use the persisted token.");
                        return Response(HttpStatusCode.OK, "{\"access_token\":\"refreshed-example\",\"expires_in\":3600,\"token_type\":\"Bearer\"}");
                    }
                    Assert(fields["grant_type"] == "authorization_code" && fields["code"] == "code-example", "Only the verified browser callback may exchange a code.");
                    Assert(fields["code_verifier"].Length >= 43, "Token exchange must present the original verifier.");
                    using (var sha = SHA256.Create())
                    {
                        var encoded = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(fields["code_verifier"]))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                        Assert(encoded == Challenge, "Token exchange verifier must match the browser challenge.");
                    }
                    if (AuthorizationError != null) return Response(HttpStatusCode.BadRequest, AuthorizationError);
                    return Response(HttpStatusCode.OK, "{\"access_token\":\"access-example\",\"refresh_token\":\"refresh-example\",\"expires_in\":3600,\"token_type\":\"Bearer\",\"scope\":\"" + GrantScope + "\"}");
                }

                Assert(request.RequestUri.Host == "gmail.googleapis.com" && request.Headers.Authorization.Scheme == "Bearer",
                    "Mailbox requests must use a bearer header at Google's Gmail endpoint.");
                string path = request.RequestUri.AbsolutePath;
                if (path == "/gmail/v1/users/me/messages/send")
                {
                    Interlocked.Increment(ref SendCount);
                    Assert(request.Method == HttpMethod.Post && request.Content.Headers.ContentType.MediaType == "application/json",
                        "A send must post a MIME payload as JSON.");
                    var json = GmailAppJson.Parse(await request.Content.ReadAsStringAsync());
                    string raw = GmailAppJson.String(json, "raw").Replace('-', '+').Replace('_', '/');
                    var bytes = Convert.FromBase64String(raw.PadRight((raw.Length + 3) / 4 * 4, '='));
                    using (var stream = new MemoryStream(bytes))
                    {
                        var mime = MimeKit.MimeMessage.Load(stream);
                        Assert(mime.From.Mailboxes.Single().Address == "pet@example.com" &&
                            mime.To.Mailboxes.Single().Address == "friend@example.com" &&
                            mime.Bcc.Mailboxes.Single().Address == "private@example.com" && mime.Subject == "Reviewed subject" &&
                            mime.TextBody.Trim() == "Reviewed text", "MIME must match the reviewed send.");
                        var part = (MimeKit.MimePart)mime.Attachments.Single();
                        using (var frozen = new MemoryStream())
                        {
                            part.Content.DecodeTo(frozen);
                            Assert(part.FileName == "reviewed.txt" && Encoding.UTF8.GetString(frozen.ToArray()) == "Frozen reviewed bytes",
                                "The send must use reviewed attachment bytes, even if the original file changed.");
                        }
                    }
                    return Response(SendStatus, "{\"id\":\"sent123\"}");
                }
                Assert(request.Method == HttpMethod.Get, "Other mailbox operations must be reads.");
                if (path == "/gmail/v1/users/me/profile")
                    return Response(ProfileStatus, ProfileError ?? "{\"emailAddress\":\"" + EmailAddress + "\"}");
                var query = Fields(request.RequestUri.Query);
                if (path == "/gmail/v1/users/me/messages")
                {
                    Assert(query["q"] == "from:pet@example.com & label:inbox" && query["pageToken"] == "before/+" && query["maxResults"] == "10", "Gmail must receive the exact bounded search and page token.");
                    if (request.Headers.Authorization.Parameter == "access-example") return Response(HttpStatusCode.Unauthorized, "{}");
                    return Response(HttpStatusCode.OK, "{\"messages\":[{\"id\":\"test123\"}],\"nextPageToken\":\"after/+\"}");
                }

                const string Meta = "\"id\":\"test123\",\"snippet\":\"Fallback\",\"internalDate\":\"1740000000000\"";
                if (path == "/gmail/v1/users/me/messages/html123")
                    return Response(HttpStatusCode.OK, "{\"id\":\"html123\",\"snippet\":\"Fallback\",\"payload\":{\"mimeType\":\"text/html\",\"body\":{\"data\":\"PGltZyBzcmM9J2h0dHBzOi8vZXhhbXBsZS5jb20nPg\"}}}");
                Assert(path == "/gmail/v1/users/me/messages/test123", "No attachment or unexpected endpoint is allowed.");
                if (query["format"] == "metadata")
                    return Response(HttpStatusCode.OK, "{" + Meta + ",\"payload\":{\"headers\":[{\"name\":\"Subject\",\"value\":\"Schedule\"},{\"name\":\"From\",\"value\":\"Friend <friend@example.com>\"}]}}");
                Assert(query["format"] == "full", "Explicit message read must request message content.");
                return Response(HttpStatusCode.OK, "{" + Meta + ",\"payload\":{\"mimeType\":\"multipart/mixed\",\"parts\":[{\"mimeType\":\"text/plain\",\"filename\":\"secret.txt\",\"body\":{\"data\":\"bm8\"}},{\"mimeType\":\"multipart/alternative\",\"parts\":[{\"mimeType\":\"text/html\",\"body\":{\"data\":\"bm8\"}},{\"mimeType\":\"text/plain\",\"body\":{\"data\":\"U2FmZSBwbGFpbiB0ZXh0\"}}]}]}}");
            }

            static HttpResponseMessage Response(HttpStatusCode code, string json)
            {
                return new HttpResponseMessage(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            }
        }

        static Dictionary<string, string> Fields(string text)
        {
            return text.TrimStart('?').Split('&').Select(field => field.Split(new[] { '=' }, 2)).GroupBy(part => WebUtility.UrlDecode(part[0]))
                .ToDictionary(group => group.Key, group => WebUtility.UrlDecode(group.First().Last()));
        }

        static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
