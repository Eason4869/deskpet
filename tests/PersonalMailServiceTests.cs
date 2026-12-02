using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dafeiyu.Maintenance;

namespace Dafeiyu.Tests
{
    public static class PersonalMailServiceTests
    {
        const string Code = "FAKE_ONLY_SENDING_FIXTURE";
        const string Body = "你好，DeskPet";
        static int checks;

        public static int Main()
        {
            PersonalMailDependencies.Ensure();
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "personal-mail-" + Guid.NewGuid().ToString("N"));
            try
            {
                RunAsync(root).GetAwaiter().GetResult();
                Console.WriteLine("Personal mail tests: " + checks + " passed");
                return 0;
            }
            catch (Exception error) { Console.WriteLine("FAIL " + error); return 1; }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        static async Task RunAsync(string root)
        {
            var fixture = new MailFixture();
            var gate = new DataMaintenanceGate();
            var qq = new PersonalMailService(root, PersonalMailProvider.QQ, gate, fixture.OpenAsync);
            var netEase = new PersonalMailService(root, PersonalMailProvider.NetEase, gate, fixture.OpenAsync);
            var cancel = CancellationToken.None;
            Check(PersonalMailService.HostForEmail(PersonalMailProvider.QQ, "fixture@QQ.COM") == "imap.qq.com" &&
                PersonalMailService.HostForEmail(PersonalMailProvider.NetEase, "fixture@163.com") == "imap.163.com" &&
                PersonalMailService.HostForEmail(PersonalMailProvider.NetEase, "fixture@126.com") == "imap.126.com" &&
                PersonalMailService.HostForEmail(PersonalMailProvider.NetEase, "fixture@yeah.net") == "imap.yeah.net", "personal domains map to fixed IMAP hosts");
            await ErrorAsync(() => qq.ConnectAsync("deskpet@example.invalid", Code, cancel), "personalMail.error.addressQQ");
            await ErrorAsync(() => qq.ConnectAsync("ignored@qq.com.example.invalid", Code, cancel), "personalMail.error.addressQQ");
            await ErrorAsync(() => qq.ConnectAsync("x\r\n@qq.com", Code, cancel), "personalMail.error.addressQQ");
            await ErrorAsync(() => netEase.ConnectAsync("deskpet@qq.com", Code, cancel), "personalMail.error.addressNetEase");
            await ErrorAsync(() => qq.ConnectAsync("fixture@qq.com", "x\nSECRET", cancel), "personalMail.error.authorizationCode");
            using (await gate.BeginAsync()) await ErrorAsync(() => qq.ConnectAsync("fixture@qq.com", Code, cancel), "dataMaintenance.busy");
            bool canceled = false;
            using (var stopped = new CancellationTokenSource())
            {
                stopped.Cancel();
                try { await qq.ConnectAsync("fixture@qq.com", Code, stopped.Token); }
                catch (OperationCanceledException) { canceled = true; }
            }
            Check(canceled && fixture.Opened.Count == 0, "validation, maintenance and cancellation block network admission");

            fixture.RejectLogin = true;
            await ErrorAsync(() => qq.ConnectAsync("fixture@qq.com", Code, cancel), "personalMail.error.authentication");
            Check(qq.ConnectedEmail.Length == 0, "unverified authorization is never persisted");
            fixture.RejectLogin = false;
            await qq.ConnectAsync("fixture@qq.com", Code, cancel);
            var qqOpen = fixture.Opened.Last();
            Check(qqOpen.Host == "imap.qq.com" && qqOpen.Port == 993 && qqOpen.SawExamine, "connect verifies read-only INBOX on IMAP port 993");
            Check(qqOpen.IndexOf(" ID ") < qqOpen.IndexOf(" LOGIN ") && qqOpen.Commands.Any(c => c.Contains("DeskPet")), "DeskPet identifies before authentication when supported");
            fixture.IdAfterAuth = true;
            await netEase.ConnectAsync("fixture@yeah.net", Code, cancel);
            var netEaseOpen = fixture.Opened.Last();
            Check(netEaseOpen.Host == "imap.yeah.net" && netEaseOpen.IndexOf(" LOGIN ") < netEaseOpen.IndexOf(" ID ") && netEaseOpen.IndexOf(" ID ") < netEaseOpen.IndexOf(" EXAMINE "), "NetEase receives client ID when capability appears after login");
            fixture.IdAfterAuth = false;
            await netEase.ListInboxAsync(cancel);
            netEaseOpen = fixture.Opened.Last();
            Check(netEaseOpen.IndexOf(" LOGIN ") < netEaseOpen.IndexOf(" ID ") && netEaseOpen.IndexOf(" ID ") < netEaseOpen.IndexOf(" EXAMINE "),
                "NetEase receives a single ID after login even when the greeting advertised it");
            string qqFile = Path.Combine(root, "personal-mail", "qq.bin");
            Check(File.Exists(qqFile) && File.Exists(Path.Combine(root, "personal-mail", "netease.bin")) &&
                !Encoding.UTF8.GetString(File.ReadAllBytes(qqFile)).Contains(Code), "provider entries are distinct and authorization code is DPAPI protected");
            var reloaded = new PersonalMailService(root, PersonalMailProvider.QQ, null, fixture.OpenAsync);
            Check(reloaded.ConnectedEmail == "fixture@qq.com" && !reloaded.SendEnabled, "login persists with sending off by default");

            var inbox = await qq.ListInboxAsync(cancel);
            var listRequest = fixture.Opened.Last();
            Check(inbox.Count == 2 && inbox[0].Subject == "Fixture message 2" && inbox[0].From.Contains("sender@example.invalid") &&
                inbox[0].Date.Year == 2025 && listRequest.Commands.Any(c => c.Contains(" FETCH 6:30 ")) && listRequest.Commands.All(c => !c.Contains("BODY")),
                "only 25 recent headers are requested and displayed newest first");
            string body = await qq.ReadMessageAsync(inbox[0], cancel);
            Check(body == Body && fixture.Opened.Last().Commands.Any(c => c.Contains("BODY.PEEK[") && c.Contains("<0.262145>")),
                "only the bounded plain body is fetched and transfer encoding decoded without setting Seen");
            fixture.Oversized = true;
            await ErrorAsync(() => qq.ReadMessageAsync(inbox[0], cancel), "personalMail.error.messageTooLarge");
            Check(fixture.Opened.Last().IndexOf("BODY.PEEK[") < 0, "oversize body is refused using metadata only");
            fixture.Oversized = false;
            fixture.HtmlOnly = true;
            await ErrorAsync(() => qq.ReadMessageAsync(inbox[0], cancel), "personalMail.error.noPlainText");
            Check(fixture.Opened.Last().IndexOf("BODY.PEEK[") < 0, "HTML-only body is never downloaded");
            fixture.HtmlOnly = false;
            fixture.Validity++;
            await ErrorAsync(() => qq.ReadMessageAsync(inbox[0], cancel), "personalMail.error.messageChanged");
            fixture.Validity--;
            Check(fixture.Opened.Where(s => s.Port == 993).SelectMany(s => s.Commands).All(command =>
                !command.Contains(" SELECT ") && !command.Contains(" STORE ") && !command.Contains(" APPEND ") && !command.Contains(" EXPUNGE")), "IMAP never selects a writable folder or changes messages");

            const string to = "recipient@example.invalid", bcc = "blind@example.invalid";
            var message = await MailSendMessage.CreateAsync("fixture@qq.com", to, "", bcc, "SMTP fixture", Body, null, cancel);
            int opened = fixture.Opened.Count;
            long oldVersion = qq.ConnectionVersion, mailbox = qq.MailboxVersion;
            await ErrorAsync(() => qq.SendAsync(message, oldVersion, cancel), "mailSend.error.disabled");
            await qq.SetSendEnabledAsync(true, oldVersion, cancel);
            Check(qq.SendEnabled && reloaded.SendEnabled && !netEase.SendEnabled && qq.MailboxVersion == mailbox && qq.ConnectionVersion != oldVersion,
                "sending permission survives reload, is provider-specific and invalidates stale reviews");
            await ErrorAsync(() => qq.SendAsync(message, oldVersion, cancel), "personalMail.error.connectionChanged");
            await ErrorAsync(() => netEase.SendAsync(message, netEase.ConnectionVersion, cancel), "mailSend.error.disabled");
            Check(fixture.Opened.Count == opened, "disabled and stale send attempts never connect to SMTP");
            await qq.SendAsync(message, qq.ConnectionVersion, cancel);
            var smtp = fixture.Opened.Last();
            Check(smtp.Host == "smtp.qq.com" && smtp.Port == 465 && smtp.Submissions == 1 &&
                smtp.Commands.Any(c => c.StartsWith("MAIL FROM:<fixture@qq.com>", StringComparison.Ordinal)) &&
                smtp.Commands.Any(c => c.StartsWith("RCPT TO:<" + to + ">", StringComparison.Ordinal)) &&
                smtp.Commands.Any(c => c.StartsWith("RCPT TO:<" + bcc + ">", StringComparison.Ordinal)) &&
                smtp.Data.Any(c => c == "Subject: SMTP fixture") && smtp.Data.All(c => !c.StartsWith("Bcc:", StringComparison.OrdinalIgnoreCase)),
                "SMTP sends one reviewed MIME message and Bcc only in the envelope");

            await netEase.SetSendEnabledAsync(true, netEase.ConnectionVersion, cancel);
            opened = fixture.Opened.Count;
            await ErrorAsync(() => netEase.SendAsync(message, netEase.ConnectionVersion, cancel), "personalMail.error.connectionChanged");
            Check(fixture.Opened.Count == opened, "a frozen draft for another sender stops before SMTP");
            var netEaseMessage = await MailSendMessage.CreateAsync("fixture@yeah.net", to, "", "", "NetEase fixture", Body, null, cancel);
            await netEase.SendAsync(netEaseMessage, netEase.ConnectionVersion, cancel);
            smtp = fixture.Opened.Last();
            Check(smtp.Host == "smtp.yeah.net" && smtp.Port == 465 && smtp.Submissions == 1, "NetEase sends through its corresponding implicit TLS SMTP endpoint");

            fixture.RejectSend = true;
            await ErrorAsync(() => qq.SendAsync(message, qq.ConnectionVersion, cancel), "mailSend.error.rejected");
            Check(fixture.Opened.Last().Submissions == 1, "explicit server rejection is not retried");
            fixture.RejectSend = false;
            fixture.LoseSendResult = true;
            opened = fixture.Opened.Count;
            await ErrorAsync(() => qq.SendAsync(message, qq.ConnectionVersion, cancel), "mailSend.error.unknown");
            Check(fixture.Opened.Count == opened + 1 && fixture.Opened.Last().Submissions == 1, "lost SMTP reply reports unknown outcome with exactly one attempt");
            fixture.LoseSendResult = false;

            await qq.ConnectAsync("fixture@qq.com", Code, cancel);
            Check(!qq.SendEnabled && qq.MailboxVersion != mailbox, "re-authorizing even the same address clears mail sending permission");
            await ErrorAsync(() => qq.ReadMessageAsync(inbox[0], cancel), "personalMail.error.messageChanged");
            await qq.DisconnectAsync(cancel);
            Check(qq.ConnectedEmail.Length == 0 && !File.Exists(qqFile) && netEase.ConnectedEmail == "fixture@yeah.net", "disconnect removes only the selected provider credential");
            await ErrorAsync(() => qq.ListInboxAsync(cancel), "personalMail.error.notConnected");
            Check(fixture.Opened.All(s => s.Closed), "all IMAP and SMTP connections close after their operation");

            var started = new TaskCompletionSource<bool>();
            var working = new PersonalMailService(root, PersonalMailProvider.QQ, gate, async (host, port, token) =>
            {
                started.SetResult(true);
                await Task.Delay(Timeout.Infinite, token);
                return null;
            });
            var pending = working.ConnectAsync("fixture@qq.com", Code, cancel);
            await started.Task;
            working.Dispose();
            canceled = false;
            try { await pending; }
            catch (OperationCanceledException) { canceled = true; }
            Check(canceled && !File.Exists(qqFile), "disposing the service cancels pending provider access without saving credentials");
            reloaded.Dispose();
            netEase.Dispose();
            qq.Dispose();

            FileCompatibilityDependencies.Ensure();
            string bcl = "Microsoft.Bcl.AsyncInterfaces, Version={0}, Culture=neutral, PublicKeyToken=cc7b13ffcd2ddd51";
            var archive = Assembly.Load(String.Format(bcl, "8.0.0.0"));
            var mail = Assembly.Load(String.Format(bcl, "10.0.0.0"));
            Check(archive.GetName().Version.Major == 8 && mail.GetName().Version.Major == 10, "old archive and new mail assembly identities coexist in the same process");
        }

        static async Task ErrorAsync(Func<Task> operation, string key)
        {
            try { await operation(); }
            catch (PersonalMailException error)
            {
                Check(error.Message == TextResources.Get(key) && !error.Message.Contains(Code), "safe localized error: " + key);
                return;
            }
            throw new InvalidOperationException("Expected mail error: " + key);
        }

        static void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
            checks++;
            Console.WriteLine("PASS " + label);
        }

        sealed class MailFixture
        {
            internal readonly List<MailStream> Opened = new List<MailStream>();
            internal bool RejectLogin, IdAfterAuth, HtmlOnly, Oversized, RejectSend, LoseSendResult;
            internal uint Validity = 159;
            internal Task<Stream> OpenAsync(string host, int port, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                var stream = new MailStream(this, host, port);
                Opened.Add(stream);
                return Task.FromResult<Stream>(stream);
            }
        }

        sealed class MailStream : Stream
        {
            readonly MailFixture fixture;
            readonly Queue<byte> replies = new Queue<byte>();
            readonly List<byte> outbound = new List<byte>();
            readonly string encodedBody = Convert.ToBase64String(Encoding.UTF8.GetBytes(Body));
            bool authenticated, readingData;
            internal readonly string Host;
            internal readonly int Port;
            internal readonly List<string> Commands = new List<string>();
            internal readonly List<string> Data = new List<string>();
            internal bool Closed, SawExamine;
            internal int Submissions;

            internal MailStream(MailFixture fixture, string host, int port)
            {
                this.fixture = fixture;
                Host = host;
                Port = port;
                Reply(port == 993 ? "* OK [CAPABILITY " + Capabilities + "] DeskPet fixture\r\n" : "220 fixture ESMTP\r\n");
            }

            string Capabilities { get { return "IMAP4rev1 NAMESPACE" + (!fixture.IdAfterAuth || authenticated ? " ID" : ""); } }
            internal int IndexOf(string text) { return Commands.FindIndex(command => command.Contains(text)); }
            void Reply(string value) { foreach (byte next in Encoding.UTF8.GetBytes(value)) replies.Enqueue(next); }

            void Imap(string line)
            {
                int separator = line.IndexOf(' ');
                string tag = line.Substring(0, separator);
                string command = line.Substring(separator + 1);
                if (command.StartsWith("CAPABILITY", StringComparison.Ordinal)) Reply("* CAPABILITY " + Capabilities + "\r\n");
                else if (command.StartsWith("ID ", StringComparison.Ordinal)) Reply("* ID (\"name\" \"Fixture\")\r\n");
                else if (command.StartsWith("LOGIN ", StringComparison.Ordinal))
                {
                    if (fixture.RejectLogin) { Reply(tag + " NO [AUTHENTICATIONFAILED] rejected " + Code + "\r\n"); return; }
                    authenticated = true;
                    Reply(tag + " OK [CAPABILITY " + Capabilities + "] authenticated\r\n");
                    return;
                }
                else if (command.StartsWith("NAMESPACE", StringComparison.Ordinal)) Reply("* NAMESPACE ((\"\" \"/\")) NIL NIL\r\n");
                else if (command.StartsWith("LIST", StringComparison.Ordinal)) Reply("* LIST (\\HasNoChildren) \"/\" \"INBOX\"\r\n");
                else if (command.StartsWith("EXAMINE", StringComparison.Ordinal))
                {
                    SawExamine = true;
                    Reply("* FLAGS (\\Seen)\r\n* 30 EXISTS\r\n* 0 RECENT\r\n* OK [UIDVALIDITY " + fixture.Validity + "] fixture\r\n" + tag + " OK [READ-ONLY] examining INBOX\r\n");
                    return;
                }
                else if (command.Contains("BODY.PEEK["))
                {
                    int start = command.IndexOf("BODY.PEEK[", StringComparison.Ordinal) + "BODY.PEEK[".Length;
                    string section = command.Substring(start, command.IndexOf(']', start) - start);
                    Reply("* 30 FETCH (UID 102 BODY[" + section + "]<0> {" + encodedBody.Length + "}\r\n" + encodedBody + ")\r\n");
                }
                else if (command.Contains("BODYSTRUCTURE"))
                {
                    int octets = fixture.Oversized ? 300000 : encodedBody.Length;
                    Reply("* 30 FETCH (UID 102 BODYSTRUCTURE (\"TEXT\" \"" + (fixture.HtmlOnly ? "HTML" : "PLAIN") +
                        "\" (\"CHARSET\" \"UTF-8\") NIL NIL \"BASE64\" " + octets + " 1 NIL NIL NIL NIL))\r\n");
                }
                else if (command.StartsWith("FETCH ", StringComparison.Ordinal))
                {
                    Reply(Envelope(29, 101, "Fixture message 1"));
                    Reply(Envelope(30, 102, "Fixture message 2"));
                }
                else if (!command.StartsWith("LOGOUT", StringComparison.Ordinal)) throw new IOException("Unexpected fixture IMAP command");
                Reply(tag + " OK fixture\r\n");
            }

            static string Envelope(int index, int uid, string name)
            {
                return "* " + index + " FETCH (UID " + uid + " INTERNALDATE \"01-Jan-2025 00:00:00 +0000\" ENVELOPE ("+
                    "\"Wed, 01 Jan 2025 00:00:00 +0000\" \"" + name + "\" ((\"Sender\" NIL \"sender\" \"example.invalid\")) NIL NIL NIL NIL NIL NIL NIL))\r\n";
            }

            void Smtp(string line)
            {
                if (readingData)
                {
                    if (line != ".") { Data.Add(line); return; }
                    CompleteData();
                    return;
                }
                if (line.StartsWith("EHLO ", StringComparison.Ordinal)) Reply("250-Fixture SMTP\r\n250-AUTH PLAIN\r\n250 SIZE 15000000\r\n");
                else if (line.StartsWith("AUTH PLAIN ", StringComparison.Ordinal)) Reply("235 authenticated\r\n");
                else if (line.StartsWith("MAIL FROM:", StringComparison.Ordinal) || line.StartsWith("RCPT TO:", StringComparison.Ordinal) || line == "RSET") Reply("250 okay\r\n");
                else if (line == "DATA") { readingData = true; Reply("354 ready\r\n"); }
                else if (line == "QUIT") Reply("221 goodbye\r\n");
                else throw new IOException("Unexpected fixture SMTP command");
            }

            void CompleteData()
            {
                readingData = false;
                Submissions++;
                if (!fixture.LoseSendResult) Reply(fixture.RejectSend ? "554 rejected message\r\n" : "250 queued\r\n");
            }

            public override bool CanRead { get { return true; } }
            public override bool CanWrite { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count)
            {
                int available = Math.Min(count, replies.Count);
                for (int i = 0; i < available; i++) buffer[offset + i] = replies.Dequeue();
                return available;
            }
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel)
            {
                cancel.ThrowIfCancellationRequested();
                return Task.FromResult(Read(buffer, offset, count));
            }
            public override void Write(byte[] buffer, int offset, int count)
            {
                for (int i = offset; i < offset + count; i++)
                {
                    byte value = buffer[i];
                    if (value != '\n') { if (value != '\r') outbound.Add(value); continue; }
                    string line = Encoding.UTF8.GetString(outbound.ToArray());
                    outbound.Clear();
                    if (!readingData) Commands.Add(line);
                    if (Port == 993) Imap(line); else Smtp(line);
                }
            }
            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancel)
            {
                cancel.ThrowIfCancellationRequested();
                Write(buffer, offset, count);
                return Task.FromResult(true);
            }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long length) { throw new NotSupportedException(); }
            protected override void Dispose(bool disposing) { Closed = true; base.Dispose(disposing); }
        }
    }
}
