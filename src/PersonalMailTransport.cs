using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using MimeKit.Utils;

namespace Dafeiyu
{
    internal sealed class PersonalMailTransport
    {
        const int ImapPort = 993, SmtpPort = 465;
        internal const int MaxInboxEntries = 25;
        internal const int MaxPlainTextBytes = 256 * 1024;
        readonly Func<string, int, CancellationToken, Task<Stream>> openFixtureStream;

        internal PersonalMailTransport(Func<string, int, CancellationToken, Task<Stream>> openFixtureStream)
        {
            this.openFixtureStream = openFixtureStream;
        }

        internal Task CheckAsync(PersonalMailAccount account, CancellationToken cancel)
        {
            return WithInboxAsync(account, (inbox, token) => Task.FromResult(true), cancel);
        }

        internal Task<IList<PersonalMailMessage>> ListAsync(PersonalMailAccount account, CancellationToken cancel)
        {
            return WithInboxAsync<IList<PersonalMailMessage>>(account, async (inbox, token) =>
            {
                int count = inbox.Count;
                if (count == 0) return new PersonalMailMessage[0];
                uint validity = inbox.UidValidity;
                var summaries = await inbox.FetchAsync(Math.Max(0, count - MaxInboxEntries), count - 1,
                    MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.InternalDate, token).ConfigureAwait(false);
                if (inbox.UidValidity != validity) throw new PersonalMailException(TextResources.Get("personalMail.error.messageChanged"));
                return summaries.Where(item => item.UniqueId.IsValid).OrderByDescending(item => item.Index).Take(MaxInboxEntries)
                    .Select(item => new PersonalMailMessage(account.ConnectionId, validity, item.UniqueId.Id,
                        Limit(item.Envelope == null ? null : item.Envelope.Subject),
                        Limit(item.Envelope == null || item.Envelope.From == null ? null : item.Envelope.From.ToString()), item.Date)).ToArray();
            }, cancel);
        }

        internal Task<string> ReadAsync(PersonalMailAccount account, PersonalMailMessage message, CancellationToken cancel)
        {
            return WithInboxAsync(account, async (inbox, token) =>
            {
                if (inbox.UidValidity != message.Validity || message.Uid == 0) throw new PersonalMailException(TextResources.Get("personalMail.error.messageChanged"));
                var uid = new UniqueId(message.Uid);
                var summaries = await inbox.FetchAsync(new[] { uid }, MessageSummaryItems.UniqueId | MessageSummaryItems.BodyStructure, token).ConfigureAwait(false);
                var summary = summaries.FirstOrDefault(item => item.UniqueId.Id == message.Uid);
                if (summary == null || inbox.UidValidity != message.Validity) throw new PersonalMailException(TextResources.Get("personalMail.error.messageChanged"));
                var part = summary.TextBody;
                if (part == null || part.IsAttachment || !part.ContentType.IsMimeType("text", "plain"))
                    throw new PersonalMailException(TextResources.Get("personalMail.error.noPlainText"));
                if (part.Octets > MaxPlainTextBytes) throw new PersonalMailException(TextResources.Get("personalMail.error.messageTooLarge"));
                if (part.Octets == 0) return "";

                string section = String.IsNullOrEmpty(part.PartSpecifier) ? "TEXT" : part.PartSpecifier;
                using (var encoded = await inbox.GetStreamAsync(uid, section, 0, MaxPlainTextBytes + 1, token).ConfigureAwait(false))
                using (var decoded = new MemoryStream())
                {
                    if (inbox.UidValidity != message.Validity) throw new PersonalMailException(TextResources.Get("personalMail.error.messageChanged"));
                    if (encoded.Length > MaxPlainTextBytes) throw new PersonalMailException(TextResources.Get("personalMail.error.messageTooLarge"));
                    ContentEncoding transfer;
                    if (!MimeUtils.TryParse(part.ContentTransferEncoding, out transfer)) transfer = ContentEncoding.Unspecified;
                    using (var content = new MimeContent(encoded, transfer))
                        await content.DecodeToAsync(decoded, token).ConfigureAwait(false);
                    if (decoded.Length > MaxPlainTextBytes) throw new PersonalMailException(TextResources.Get("personalMail.error.messageTooLarge"));
                    decoded.Position = 0;
                    using (var reader = new StreamReader(decoded, TextEncoding(part.ContentType.Charset), true)) return reader.ReadToEnd();
                }
            }, cancel);
        }

        async Task<T> WithInboxAsync<T>(PersonalMailAccount account, Func<IMailFolder, CancellationToken, Task<T>> read, CancellationToken cancel)
        {
            try
            {
                using (var client = new ImapClient())
                using (var fixture = openFixtureStream == null ? null : await openFixtureStream(account.Host, ImapPort, cancel).ConfigureAwait(false))
                {
                    if (openFixtureStream == null)
                        await client.ConnectAsync(account.Host, ImapPort, SecureSocketOptions.SslOnConnect, cancel).ConfigureAwait(false);
                    else
                        await client.ConnectAsync(fixture, account.Host, ImapPort, SecureSocketOptions.None, cancel).ConfigureAwait(false);
                    return await UseInboxAsync(client, account, read, cancel).ConfigureAwait(false);
                }
            }
            catch (MessageNotFoundException) { throw new PersonalMailException(TextResources.Get("personalMail.error.messageChanged")); }
            catch (Exception error)
            {
                if (!IsTransportError(error)) throw;
                cancel.ThrowIfCancellationRequested();
                throw new PersonalMailException(TextResources.Get("personalMail.error.connection"));
            }
        }

        static async Task<T> UseInboxAsync<T>(ImapClient client, PersonalMailAccount account, Func<IMailFolder, CancellationToken, Task<T>> read, CancellationToken cancel)
        {
            // NetEase checks the identity sent after login before allowing folder access.
            bool identified = account.Host == "imap.qq.com" && client.Capabilities.Contains("ID");
            var identity = new ImapImplementation { Name = "DeskPet" };
            if (identified) await client.IdentifyAsync(identity, cancel).ConfigureAwait(false);
            await AuthenticateAsync(client, account, cancel).ConfigureAwait(false);
            if (!identified && client.Capabilities.Contains("ID"))
                await client.IdentifyAsync(identity, cancel).ConfigureAwait(false);

            var inbox = client.Inbox;
            var access = await inbox.OpenAsync(FolderAccess.ReadOnly, cancel).ConfigureAwait(false);
            if (access != FolderAccess.ReadOnly) throw new PersonalMailException(TextResources.Get("personalMail.error.connection"));
            return await read(inbox, cancel).ConfigureAwait(false);
        }

        internal async Task SendAsync(PersonalMailAccount account, MailSendMessage message, CancellationToken cancel)
        {
            string host = "smtp." + account.Host.Substring("imap.".Length);
            using (var client = new SmtpClient())
            using (var fixture = openFixtureStream == null ? null : await openFixtureStream(host, SmtpPort, cancel).ConfigureAwait(false))
            {
                try
                {
                    if (openFixtureStream == null)
                        await client.ConnectAsync(host, SmtpPort, SecureSocketOptions.SslOnConnect, cancel).ConfigureAwait(false);
                    else
                        await client.ConnectAsync(fixture, host, SmtpPort, SecureSocketOptions.None, cancel).ConfigureAwait(false);
                    await AuthenticateAsync(client, account, cancel).ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    if (!IsTransportError(error)) throw;
                    cancel.ThrowIfCancellationRequested();
                    throw new PersonalMailException(TextResources.Get("personalMail.error.connection"));
                }

                using (var mime = message.CreateMime())
                {
                    cancel.ThrowIfCancellationRequested();
                    try { await client.SendAsync(mime, cancel).ConfigureAwait(false); }
                    catch (SmtpCommandException) { throw new PersonalMailException(TextResources.Get("mailSend.error.rejected")); }
                    catch (Exception error)
                    {
                        if (!(error is OperationCanceledException) && !IsTransportError(error)) throw;
                        throw new PersonalMailException(TextResources.Get("mailSend.error.unknown"), true);
                    }
                }
            }
        }

        static async Task AuthenticateAsync(MailService client, PersonalMailAccount account, CancellationToken cancel)
        {
            client.AuthenticationMechanisms.Remove("XOAUTH2");
            client.AuthenticationMechanisms.Remove("OAUTHBEARER");
            try { await client.AuthenticateAsync(account.Email, account.AuthorizationCode, cancel).ConfigureAwait(false); }
            catch (MailKit.Security.AuthenticationException) { throw new PersonalMailException(TextResources.Get("personalMail.error.authentication")); }
            catch (CommandException) { throw new PersonalMailException(TextResources.Get("personalMail.error.authentication")); }
        }

        static bool IsTransportError(Exception error)
        {
            return error is IOException || error is SocketException || error is ProtocolException || error is CommandException
                || error is SslHandshakeException || error is ServiceNotAuthenticatedException || error is ServiceNotConnectedException
                || error is FolderNotFoundException || error is FolderNotOpenException || error is ParseException;
        }

        static Encoding TextEncoding(string charset)
        {
            if (!String.IsNullOrWhiteSpace(charset))
            {
                try { return Encoding.GetEncoding(charset); }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
            }
            return Encoding.UTF8;
        }

        static string Limit(string text)
        {
            const int max = 500;
            if (String.IsNullOrEmpty(text) || text.Length <= max) return text ?? "";
            return text.Substring(0, Char.IsHighSurrogate(text[max - 1]) ? max - 1 : max);
        }
    }
}
