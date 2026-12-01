using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;

namespace Dafeiyu
{
    // One instance lives with an interactive Work conversation. Its message references never contain credentials.
    internal sealed class WorkMailHost
    {
        const int MaxResults = 25, MaxReferences = 128, MaxWireCharacters = 22000, MaxBodyCharacters = 10000;
        static readonly string[] Providers = { "gmail", "qq", "netease" };
        static readonly TimeSpan ReferenceLifetime = TimeSpan.FromMinutes(15);
        readonly object referenceGate = new object();
        readonly Dictionary<string, MessageReference> references = new Dictionary<string, MessageReference>(StringComparer.Ordinal);
        readonly Func<string, Mailbox> mailboxFor;
        readonly ReviewDraft review;

        internal delegate Task<bool> ReviewDraft(MailSendMessage message, Func<MailSendMessage, CancellationToken, Task> send, CancellationToken cancel);

        internal WorkMailHost(PetWindow pet, Window owner, Func<bool> ownerCurrent = null)
            : this(CreateMailboxes(pet), (message, send, cancel) => MailComposeWindow.ReviewDraftAsync(owner, message, send, cancel, ownerCurrent)) { }

        internal WorkMailHost(Func<string, Mailbox> mailboxFor, ReviewDraft review)
        {
            this.mailboxFor = mailboxFor;
            this.review = review;
        }

        internal async Task<string> ExecuteAsync(string tool, IDictionary<string, object> args, Action beforeEffect, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                if (tool == "list_mailboxes")
                {
                    RequireKeys(args);
                    return Json(new { mailboxes = Providers.Select(provider =>
                    {
                        var mailbox = mailboxFor(provider);
                        return new { provider = provider, connected = mailbox != null, send_enabled = mailbox != null && mailbox.SendEnabled };
                    }).ToArray() });
                }
                if (tool == "list_mail") RequireKeys(args, "provider", "query", "max_results");
                else if (tool == "read_mail") RequireKeys(args, "provider", "message_id");
                else if (tool == "send_mail")
                {
                    if (beforeEffect == null) return Error(TextResources.Get("workMail.tool.unavailable"));
                    RequireKeys(args, "provider", "to", "cc", "bcc", "subject", "body", "attachments");
                }
                else return Error(TextResources.Get("workMail.tool.invalidArguments"));

                string providerName = Text(args, "provider", 7, true);
                if (!Providers.Contains(providerName, StringComparer.Ordinal)) return Error(TextResources.Get("workMail.tool.invalidArguments"));
                var selected = mailboxFor(providerName);
                if (selected == null) return Error(TextResources.Get("workMail.error.notConnected"));
                if (tool == "list_mail")
                    return await ListAsync(providerName, selected, Text(args, "query", 512).Trim(), ResultLimit(args), cancel).ConfigureAwait(false);
                if (tool == "read_mail")
                    return await ReadAsync(providerName, selected, Text(args, "message_id", 32, true), cancel).ConfigureAwait(false);
                return await SendAsync(providerName, selected, args, beforeEffect, cancel).ConfigureAwait(false);
            }
            catch (InvalidMailArgumentsException) { return Error(TextResources.Get("workMail.tool.invalidArguments")); }
            catch (GmailAppException error) { if (error.DeliveryUnknown) throw UnknownDelivery(); return Error(error.Message); }
            catch (PersonalMailException error) { if (error.DeliveryUnknown) throw UnknownDelivery(); return Error(error.Message); }
            catch (MailSendException error) { return Error(error.Message); }
            catch (OperationCanceledException) { throw; }
            catch (ApiException error) { if (error.Code == "mail_delivery_unknown") throw; return Error(TextResources.Get("workMail.tool.unavailable")); }
            catch (Exception) { return Error(TextResources.Get("workMail.tool.unavailable")); }
        }

        async Task<string> ListAsync(string provider, Mailbox mailbox, string query, int limit, CancellationToken cancel)
        {
            var page = await mailbox.List(query, limit, cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            if (!mailbox.CurrentForReading()) return Error(TextResources.Get("workMail.error.listFirst"));
            var headers = new List<object>();
            var admitted = new Dictionary<string, MailItem>();
            bool more = page.HasMore;
            foreach (var item in page.Items.Take(limit))
            {
                string reference = Guid.NewGuid().ToString("N");
                headers.Add(new { message_id = reference, subject = Clean(item.Subject, 220), from = Clean(item.From, 220), date = Date(item.Date) });
                if (Json(new { messages = headers }).Length > MaxWireCharacters - 256)
                {
                    headers.RemoveAt(headers.Count - 1);
                    more = true;
                    break;
                }
                admitted.Add(reference, item);
            }
            Remember(provider, mailbox.ReadVersion, admitted);
            return Json(new { provider = provider, scope = page.Scope, untrusted_mail_data = true, messages = headers, has_more = more });
        }

        async Task<string> ReadAsync(string provider, Mailbox mailbox, string reference, CancellationToken cancel)
        {
            var item = FindReference(provider, mailbox.ReadVersion, reference);
            if (item == null || !mailbox.CurrentForReading()) return Error(TextResources.Get("workMail.error.listFirst"));
            string source = await mailbox.Read(item, cancel).ConfigureAwait(false) ?? "";
            cancel.ThrowIfCancellationRequested();
            if (!mailbox.CurrentForReading()) return Error(TextResources.Get("workMail.error.listFirst"));
            string body = Clean(source, MaxBodyCharacters, true);
            bool truncated = source.Length > MaxBodyCharacters;
            while (true)
            {
                string result = Json(new { provider = provider, message_id = reference, untrusted_mail_data = true,
                    subject = Clean(item.Subject, 220), from = Clean(item.From, 220), date = Date(item.Date), body = body, truncated = truncated });
                if (result.Length <= MaxWireCharacters) return result;
                body = Clean(body, body.Length / 2, true);
                truncated = true;
            }
        }

        async Task<string> SendAsync(string provider, Mailbox mailbox, IDictionary<string, object> args, Action beforeEffect, CancellationToken cancel)
        {
            if (!mailbox.SendEnabled) return Error(TextResources.Get("mailSend.error.disabled"));
            var message = await MailSendMessage.CreateFromWorkspaceFilesAsync(mailbox.Sender, Recipients(args, "to", true),
                Recipients(args, "cc", false), Recipients(args, "bcc", false), Text(args, "subject", MailSendMessage.MaximumSubject, true),
                Text(args, "body", MailSendMessage.MaximumBody, true), Attachments(args), cancel).ConfigureAwait(false);
            if (!mailbox.CurrentForSending()) return Error(TextResources.Get("mailSend.error.wrongAccount"));

            int claimed = 0;
            bool dispatchStarted = false, delivered = false;
            try
            {
                bool approved = await review(message, async (snapshot, token) =>
                {
                    if (!ReferenceEquals(message, snapshot) || Interlocked.CompareExchange(ref claimed, 1, 0) != 0 || !mailbox.CurrentForSending())
                        throw new MailSendException(TextResources.Get("mailSend.error.wrongAccount"));
                    token.ThrowIfCancellationRequested();
                    beforeEffect();
                    dispatchStarted = true;
                    await mailbox.Send(snapshot, token).ConfigureAwait(false);
                    delivered = true;
                }, cancel).ConfigureAwait(false);
                if (approved && delivered) return Json(new { provider = provider, status = "sent" });
                if (dispatchStarted) throw UnknownDelivery();
                return Error(approved ? TextResources.Get("workMail.tool.unavailable") : TextResources.Get("workMail.error.rejectedUser"));
            }
            catch (GmailAppException) { throw; }
            catch (PersonalMailException) { throw; }
            catch (MailSendException) { if (dispatchStarted) throw UnknownDelivery(); throw; }
            catch (Exception) { if (dispatchStarted) throw UnknownDelivery(); throw; }
        }

        static Func<string, Mailbox> CreateMailboxes(PetWindow pet)
        {
            var gmail = pet.GmailApp;
            var qq = pet.QQMail;
            var netEase = pet.NetEaseMail;
            return provider => provider == "gmail" ? Gmail(gmail) : Personal(provider == "qq" ? qq : netEase);
        }

        static Mailbox Gmail(GmailAppService service)
        {
            var status = service.GetStatus();
            if (!status.IsConnected) return null;
            long version = status.ConnectionVersion;
            return new Mailbox
            {
                Sender = status.EmailAddress, SendEnabled = status.IsSendEnabled, ReadVersion = version,
                CurrentForReading = () => service.IsCurrentConnection(version),
                CurrentForSending = () => service.IsCurrentConnection(version),
                List = async (query, size, cancel) =>
                {
                    var page = await service.ListMessagesAsync(query.Length == 0 ? "in:inbox" : query, "", size, cancel, version).ConfigureAwait(false);
                    return new MailPage(page.Messages.Select(item => new MailItem(item.Id, item.Subject, item.From, item.Date)).ToArray(),
                        !String.IsNullOrEmpty(page.NextPageToken), query.Length == 0 ? "inbox" : "gmail_query");
                },
                Read = async (item, cancel) => (await service.GetMessageAsync((string)item.ProviderId, cancel, version).ConfigureAwait(false)).Body,
                Send = (message, cancel) => service.SendAsync(message, version, cancel)
            };
        }

        static Mailbox Personal(PersonalMailService service)
        {
            long readVersion = service.MailboxVersion, sendVersion = service.ConnectionVersion;
            string sender = service.ConnectedEmail;
            bool sendEnabled = service.SendEnabled;
            if (sender.Length == 0 || readVersion != service.MailboxVersion || sendVersion != service.ConnectionVersion) return null;
            return new Mailbox
            {
                Sender = sender, SendEnabled = sendEnabled, ReadVersion = readVersion,
                CurrentForReading = () => service.MailboxVersion == readVersion,
                CurrentForSending = () => service.ConnectionVersion == sendVersion,
                List = async (query, size, cancel) =>
                {
                    var items = await service.ListInboxAsync(cancel).ConfigureAwait(false);
                    var matches = items.Where(item => query.Length == 0 || Matches(item.Subject, query) || Matches(item.From, query)).ToArray();
                    return new MailPage(matches.Take(size).Select(item => new MailItem(item, item.Subject, item.From,
                        item.Date == DateTimeOffset.MinValue ? (DateTimeOffset?)null : item.Date)).ToArray(), matches.Length > size, "recent_inbox");
                },
                Read = (item, cancel) => service.ReadMessageAsync((PersonalMailMessage)item.ProviderId, cancel),
                Send = (message, cancel) => service.SendAsync(message, sendVersion, cancel)
            };
        }

        static bool Matches(string value, string query)
        {
            return value != null && value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void Remember(string provider, long version, IDictionary<string, MailItem> items)
        {
            DateTimeOffset expires = DateTimeOffset.UtcNow + ReferenceLifetime;
            lock (referenceGate)
            {
                foreach (var pair in items) references.Add(pair.Key, new MessageReference(provider, version, pair.Value, expires));
                if (references.Count > MaxReferences)
                {
                    var obsolete = references.OrderBy(pair => pair.Value.Expires).Take(references.Count - MaxReferences).Select(pair => pair.Key).ToArray();
                    foreach (var key in obsolete) references.Remove(key);
                }
            }
        }

        MailItem FindReference(string provider, long version, string id)
        {
            lock (referenceGate)
            {
                MessageReference found;
                if (!references.TryGetValue(id, out found) || found.Provider != provider || found.Version != version) return null;
                if (found.Expires > DateTimeOffset.UtcNow) return found.Item;
                references.Remove(id);
                return null;
            }
        }

        static string Json(object value) { return new JavaScriptSerializer().Serialize(value); }
        static string Error(string message) { return TextResources.Format("agentWorkspace.executeAsync.taskFromResult", message); }
        static ApiException UnknownDelivery() { return new ApiException(TextResources.Get("mailSend.error.unknown"), "mail_delivery_unknown"); }
        static string Date(DateTimeOffset? value) { return value.HasValue ? value.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture) : null; }

        static string Clean(string value, int max, bool preserveLines = false)
        {
            if (String.IsNullOrEmpty(value)) return "";
            var result = new StringBuilder(Math.Min(value.Length, max));
            for (int i = 0; i < value.Length && result.Length < max; i++)
            {
                char ch = value[i];
                if (Char.IsHighSurrogate(ch))
                {
                    if (i + 1 < value.Length && Char.IsLowSurrogate(value[i + 1]) && result.Length + 2 <= max)
                        result.Append(ch).Append(value[++i]);
                    continue;
                }
                if (Char.IsLowSurrogate(ch) || (ch >= '\u202a' && ch <= '\u202e') || (ch >= '\u2066' && ch <= '\u2069')) continue;
                if (!Char.IsControl(ch) || (preserveLines && (ch == '\n' || ch == '\t'))) result.Append(ch);
            }
            return result.ToString();
        }

        static void RequireKeys(IDictionary<string, object> args, params string[] allowed)
        {
            if (args == null || args.Keys.Any(key => !allowed.Contains(key, StringComparer.Ordinal))) throw new InvalidMailArgumentsException();
        }

        static string Text(IDictionary<string, object> args, string key, int maximum, bool required = false)
        {
            object raw;
            if (!args.TryGetValue(key, out raw) && !required) return "";
            string value = raw as string;
            if (value == null || value.Length > maximum) throw new InvalidMailArgumentsException();
            return value;
        }

        static int ResultLimit(IDictionary<string, object> args)
        {
            object raw;
            if (!args.TryGetValue("max_results", out raw)) return 10;
            if (!(raw is int) || (int)raw < 1 || (int)raw > MaxResults) throw new InvalidMailArgumentsException();
            return (int)raw;
        }

        static string Recipients(IDictionary<string, object> args, string key, bool required)
        {
            object raw;
            if (!args.TryGetValue(key, out raw) && !required) return "";
            var list = raw as IList;
            if (list == null || list.Count > 25) throw new InvalidMailArgumentsException();
            if (required && list.Count == 0) throw new InvalidMailArgumentsException();
            var values = new string[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i] as string;
                if (String.IsNullOrWhiteSpace(item) || item.Length > 254) throw new InvalidMailArgumentsException();
                values[i] = item;
            }
            return String.Join(", ", values);
        }

        static AgentMailAttachment[] Attachments(IDictionary<string, object> args)
        {
            object raw;
            if (!args.TryGetValue("attachments", out raw)) return null;
            var result = raw as AgentMailAttachment[];
            if (result == null) throw new InvalidMailArgumentsException();
            return result;
        }

        sealed class InvalidMailArgumentsException : Exception { }

        sealed class MessageReference
        {
            internal readonly string Provider;
            internal readonly long Version;
            internal readonly MailItem Item;
            internal readonly DateTimeOffset Expires;
            internal MessageReference(string provider, long version, MailItem item, DateTimeOffset expires)
            { Provider = provider; Version = version; Item = item; Expires = expires; }
        }

        internal sealed class Mailbox
        {
            internal string Sender;
            internal bool SendEnabled;
            internal long ReadVersion;
            internal Func<bool> CurrentForReading, CurrentForSending;
            internal Func<string, int, CancellationToken, Task<MailPage>> List;
            internal Func<MailItem, CancellationToken, Task<string>> Read;
            internal Func<MailSendMessage, CancellationToken, Task> Send;
        }

        internal sealed class MailItem
        {
            internal readonly object ProviderId;
            internal readonly string Subject, From;
            internal readonly DateTimeOffset? Date;
            internal MailItem(object providerId, string subject, string from, DateTimeOffset? date)
            { ProviderId = providerId; Subject = subject; From = from; Date = date; }
        }

        internal sealed class MailPage
        {
            internal readonly MailItem[] Items;
            internal readonly bool HasMore;
            internal readonly string Scope;
            internal MailPage(MailItem[] items, bool more, string scope) { Items = items; HasMore = more; Scope = scope; }
        }
    }
}
