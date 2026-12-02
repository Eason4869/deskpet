using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MimeKit;

namespace Dafeiyu.Tests
{
    public static class WorkMailHostTests
    {
        static readonly CancellationToken Token = CancellationToken.None;
        static int checks;

        public static int Main()
        {
            PersonalMailDependencies.Ensure();
            try
            {
                RunAsync().GetAwaiter().GetResult();
                Console.WriteLine("Work mail host tests: " + checks + " passed");
                return 0;
            }
            catch (Exception error) { Console.WriteLine("FAIL " + error); return 1; }
        }

        static async Task RunAsync()
        {
            var fixture = new MailboxFixture();
            var host = new WorkMailHost(fixture.MailboxFor, fixture.ReviewAsync);
            var status = await host.ExecuteAsync("list_mailboxes", Args(), null, Token);
            var mailboxes = Array(Json(status), "mailboxes").ToArray();
            Check(mailboxes.Select(item => item["provider"]).SequenceEqual(new[] { "gmail", "qq", "netease" }) &&
                (bool)mailboxes[0]["connected"] && (bool)mailboxes[1]["connected"] && !(bool)mailboxes[2]["connected"] &&
                !status.Contains("@") && fixture.Lists == 0, "listing only exposes provider and permission states without email or content");
            await Failure(host.ExecuteAsync("list_mail", Args("provider", "netease"), null, Token), "extensions.mailNotConnected");
            await Failure(host.ExecuteAsync("list_mail", Args("provider", "external"), null, Token), "workMail.tool.invalidArguments");
            await Failure(host.ExecuteAsync("list_mail", Args("provider", "gmail", "max_results", 26), null, Token), "workMail.tool.invalidArguments");
            Check(fixture.Lists == 0, "invalid and disconnected calls never contact a mailbox");

            var list = await host.ExecuteAsync("list_mail", Args("provider", "gmail", "query", "subject:fixture", "max_results", 1), null, Token);
            var result = Json(list);
            string reference = (string)Array(result, "messages").Single()["message_id"];
            Check(fixture.LastQuery == "subject:fixture" && fixture.LastLimit == 1 && (bool)result["untrusted_mail_data"] &&
                (bool)result["has_more"] && reference.Length == 32 && !list.Contains("provider-message-id"),
                "headers return an opaque conversation reference, data marker and bounded search status");
            var readArgs = Args("provider", "gmail", "message_id", reference);
            var anotherChat = new WorkMailHost(fixture.MailboxFor, fixture.ReviewAsync);
            await Failure(anotherChat.ExecuteAsync("read_mail", readArgs, null, Token), "workMail.error.listFirst");
            await Failure(host.ExecuteAsync("read_mail", Args("provider", "qq", "message_id", reference), null, Token), "workMail.error.listFirst");
            await Failure(host.ExecuteAsync("read_mail", Args("provider", "gmail", "message_id", new string('a', 32)), null, Token), "workMail.error.listFirst");
            Check(fixture.Reads == 0, "independent chats, incorrect providers and invented IDs never fetch content");

            string read = await host.ExecuteAsync("read_mail", readArgs, null, Token);
            var message = Json(read);
            Check(fixture.Reads == 1 && (bool)message["untrusted_mail_data"] && (bool)message["truncated"] &&
                read.Length < 22001 && ((string)message["body"]).StartsWith("Reference only\n", StringComparison.Ordinal) &&
                ((string)message["body"]).IndexOf('\u202e') < 0, "message body is bounded and structured as untrusted plain data");
            fixture.Version++;
            await Failure(host.ExecuteAsync("read_mail", readArgs, null, Token), "workMail.error.listFirst");
            Check(fixture.Reads == 1, "reconnecting invalidates prior message references");

            var send = Args("provider", "qq", "to", new[] { "dest@example.invalid" }, "cc", new[] { "copy@example.invalid" },
                "bcc", new[] { "blind@example.invalid" }, "subject", "Ready for review", "body", "Fixture text");
            Action beforeEffect = () => fixture.JournalMarks++;
            await Failure(host.ExecuteAsync("send_mail", send, null, Token), "workMail.tool.unavailable");
            await Failure(host.ExecuteAsync("send_mail", send, beforeEffect, Token), "mailSend.error.disabled");
            Check(fixture.Reviews == 0 && fixture.Sends == 0, "disabled sending never opens an approval or provider");
            fixture.SendEnabled = true;
            send.Add("attachments", new[] { "E:/outside/private.txt" });
            await Failure(host.ExecuteAsync("send_mail", send, beforeEffect, Token), "workMail.tool.invalidArguments");
            var rawAttachment = new byte[] { 10, 20, 30 };
            send["attachments"] = new[] { new AgentMailAttachment("fixture.bin", rawAttachment) };
            await Failure(host.ExecuteAsync("send_mail", send, beforeEffect, Token), "workMail.error.rejectedUser");
            Check(fixture.Reviews == 1 && fixture.JournalMarks == 0 && fixture.Sends == 0, "review rejection returns before recording any effect");

            fixture.Approve = true;
            fixture.ChangeConnectionInReview = true;
            await Failure(host.ExecuteAsync("send_mail", send, beforeEffect, Token), "mailSend.error.wrongAccount");
            Check(fixture.JournalMarks == 0 && fixture.Sends == 0, "account changes during review cancel before marking a send");
            fixture.ChangeConnectionInReview = false;
            fixture.FakePositive = true;
            await Failure(host.ExecuteAsync("send_mail", send, beforeEffect, Token), "workMail.tool.unavailable");
            Check(fixture.JournalMarks == 0 && fixture.Sends == 0, "review disposition alone cannot report success without a confirmed provider result");
            fixture.FakePositive = false;
            fixture.OnReview = () => rawAttachment[0] = 255;
            var sent = Json(await host.ExecuteAsync("send_mail", send, beforeEffect, Token));
            Check((string)sent["status"] == "sent" && fixture.Sends == 1 && fixture.JournalMarks == 1 && fixture.JournalAtSend == 1 &&
                fixture.AttachmentFirstByte == 10 && fixture.SentMessage.Sender == "qq@example.invalid" &&
                fixture.SentMessage.To.Contains("dest@example.invalid") && fixture.SentMessage.Bcc.Contains("blind@example.invalid"),
                "confirmed send journals before provider access and transmits exactly the frozen reviewed message");
            fixture.OnReview = null;
            fixture.RejectProvider = true;
            await Failure(host.ExecuteAsync("send_mail", send, beforeEffect, Token), "mailSend.error.rejected");
            fixture.RejectProvider = false;
            fixture.UnknownDelivery = true;
            bool unknown = false;
            try { await host.ExecuteAsync("send_mail", send, beforeEffect, Token); }
            catch (ApiException error) { unknown = error.Code == "mail_delivery_unknown"; }
            Check(unknown && fixture.Sends == 3 && fixture.JournalMarks == 3, "ambiguous provider result remains pending for reconciliation with no replay");
        }

        static async Task Failure(Task<string> operation, string key)
        {
            string result = await operation;
            Check(TextResources.IsToolError(result) && result.Contains(TextResources.Get(key)), "safe terminal outcome: " + key);
        }

        static Dictionary<string, object> Args(params object[] pairs)
        {
            var result = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) result[(string)pairs[i]] = pairs[i + 1];
            return result;
        }

        static Dictionary<string, object> Json(string value) { return (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(value); }
        static IEnumerable<Dictionary<string, object>> Array(Dictionary<string, object> value, string key)
        { return ((object[])value[key]).Cast<Dictionary<string, object>>(); }

        static void Check(bool passed, string description)
        {
            if (!passed) throw new InvalidOperationException(description);
            checks++;
            Console.WriteLine("PASS " + description);
        }

        sealed class MailboxFixture
        {
            internal long Version = 1;
            internal bool SendEnabled, Approve, ChangeConnectionInReview, FakePositive, RejectProvider, UnknownDelivery;
            internal int Lists, Reads, Reviews, Sends, JournalMarks, JournalAtSend, AttachmentFirstByte, LastLimit;
            internal string LastQuery;
            internal Action OnReview;
            internal MailSendMessage SentMessage;

            internal WorkMailHost.Mailbox MailboxFor(string provider)
            {
                if (provider == "netease") return null;
                long version = Version;
                return new WorkMailHost.Mailbox
                {
                    Sender = provider + "@example.invalid", SendEnabled = SendEnabled, ReadVersion = version,
                    CurrentForReading = () => version == Version, CurrentForSending = () => version == Version,
                    List = (query, limit, token) =>
                    {
                        Lists++;
                        LastQuery = query;
                        LastLimit = limit;
                        return Task.FromResult(new WorkMailHost.MailPage(new[]
                        {
                            new WorkMailHost.MailItem("provider-message-id", "Fixture subject", "fixture@example.invalid", DateTimeOffset.Now)
                        }, true, "fixture"));
                    },
                    Read = (item, token) =>
                    {
                        Reads++;
                        return Task.FromResult("Reference only\r\n\u202e" + new String('<', 30000));
                    },
                    Send = (message, token) =>
                    {
                        Sends++;
                        JournalAtSend = JournalMarks;
                        SentMessage = message;
                        if (RejectProvider) throw new PersonalMailException(TextResources.Get("mailSend.error.rejected"));
                        if (UnknownDelivery) throw new PersonalMailException("different display language", true);
                        using (var mime = message.CreateMime())
                        using (var bytes = new MemoryStream())
                        {
                            var attachment = (MimePart)mime.Attachments.Single();
                            attachment.Content.DecodeTo(bytes);
                            AttachmentFirstByte = bytes.ToArray()[0];
                        }
                        return Task.FromResult(true);
                    }
                };
            }

            internal async Task<bool> ReviewAsync(MailSendMessage message, Func<MailSendMessage, CancellationToken, Task> send, CancellationToken cancel)
            {
                Reviews++;
                if (!Approve) return false;
                if (ChangeConnectionInReview) Version++;
                if (FakePositive) return true;
                if (OnReview != null) OnReview();
                await send(message, cancel);
                return true;
            }
        }
    }
}
