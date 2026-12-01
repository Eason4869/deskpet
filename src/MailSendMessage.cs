using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using MimeKit.Utils;

namespace Dafeiyu
{
    internal sealed class MailSendException : Exception
    {
        internal MailSendException(string message) : base(message) { }
    }

    internal sealed class MailSendMessage
    {
        internal const int MaximumSubject = 500, MaximumBody = 64000, MaximumAttachments = 8;
        const int MaximumRecipients = 25, MaximumAttachmentBytes = 8 * 1024 * 1024;

        sealed class Attachment
        {
            internal readonly string Name;
            internal readonly byte[] Bytes;
            internal Attachment(string name, byte[] bytes) { Name = name; Bytes = bytes; }
        }

        readonly MailboxAddress sender;
        readonly MailboxAddress[] to, cc, bcc;
        readonly Attachment[] attachments;
        readonly string messageId = MimeUtils.GenerateMessageId();
        readonly DateTimeOffset date = DateTimeOffset.Now;

        MailSendMessage(MailboxAddress sender, MailboxAddress[] to, MailboxAddress[] cc, MailboxAddress[] bcc,
            string subject, string body, Attachment[] attachments)
        {
            this.sender = sender;
            this.to = to;
            this.cc = cc;
            this.bcc = bcc;
            this.attachments = attachments;
            Sender = sender.Address;
            To = Addresses(to);
            Cc = Addresses(cc);
            Bcc = Addresses(bcc);
            Subject = subject;
            Body = body;
            AttachmentNames = Array.AsReadOnly(attachments.Select(attachment => attachment.Name).ToArray());
        }

        internal string Sender { get; private set; }
        internal string To { get; private set; }
        internal string Cc { get; private set; }
        internal string Bcc { get; private set; }
        internal string Subject { get; private set; }
        internal string Body { get; private set; }
        internal IList<string> AttachmentNames { get; private set; }

        internal static async Task<MailSendMessage> CreateAsync(string sender, string to, string cc, string bcc,
            string subject, string body, IList<string> attachmentPaths, CancellationToken cancel)
        {
            var senderList = Parse(sender);
            var recipients = Parse(to);
            var copies = Parse(cc);
            var blindCopies = Parse(bcc);
            if (senderList.Length != 1 || recipients.Length == 0 ||
                recipients.Length + copies.Length + blindCopies.Length > MaximumRecipients) throw InvalidRecipients();
            subject = (subject ?? "").Trim();
            body = body ?? "";
            if (subject.Length > MaximumSubject || subject.Any(Char.IsControl) || body.Length > MaximumBody ||
                body.IndexOf('\0') >= 0 || (subject.Length == 0 && String.IsNullOrWhiteSpace(body)))
                throw new MailSendException(TextResources.Get("mailSend.error.content"));

            var paths = attachmentPaths == null ? new string[0] : attachmentPaths.ToArray();
            if (paths.Length > MaximumAttachments) throw AttachmentTooLarge();
            var attachments = new List<Attachment>(paths.Length);
            int remainingBytes = MaximumAttachmentBytes;
            foreach (string path in paths)
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    string name = Path.GetFileName(path);
                    if (String.IsNullOrWhiteSpace(name) || name.Any(Char.IsControl)) throw InvalidAttachment();
                    using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true))
                    {
                        if (file.Length > remainingBytes) throw AttachmentTooLarge();
                        var bytes = new byte[(int)file.Length];
                        int offset = 0;
                        while (offset < bytes.Length)
                        {
                            int read = await file.ReadAsync(bytes, offset, bytes.Length - offset, cancel).ConfigureAwait(false);
                            if (read == 0) throw InvalidAttachment();
                            offset += read;
                        }
                        remainingBytes -= bytes.Length;
                        attachments.Add(new Attachment(name, bytes));
                    }
                }
                catch (IOException) { throw InvalidAttachment(); }
                catch (UnauthorizedAccessException) { throw InvalidAttachment(); }
                catch (ArgumentException) { throw InvalidAttachment(); }
                catch (NotSupportedException) { throw InvalidAttachment(); }
            }

            cancel.ThrowIfCancellationRequested();
            return new MailSendMessage(senderList[0], recipients, copies, blindCopies, subject, body, attachments.ToArray());
        }

        internal MimeMessage CreateMime()
        {
            var body = new BodyBuilder { TextBody = Body };
            foreach (var attachment in attachments) body.Attachments.Add(attachment.Name, attachment.Bytes);
            var mime = new MimeMessage { Subject = Subject, MessageId = messageId, Date = date, Body = body.ToMessageBody() };
            mime.From.Add(new MailboxAddress(sender.Name, sender.Address));
            mime.To.AddRange(to.Select(Clone));
            mime.Cc.AddRange(cc.Select(Clone));
            mime.Bcc.AddRange(bcc.Select(Clone));
            return mime;
        }

        static MailboxAddress[] Parse(string input)
        {
            if (String.IsNullOrWhiteSpace(input)) return new MailboxAddress[0];
            InternetAddressList parsed;
            if (input.Length > 4000 || input.Any(Char.IsControl) || !InternetAddressList.TryParse(input, out parsed))
                throw InvalidRecipients();
            var addresses = parsed.OfType<MailboxAddress>().ToArray();
            if (addresses.Length != parsed.Count || addresses.Any(address =>
                address.Address.IndexOf('@') < 1 || address.Address.EndsWith("@", StringComparison.Ordinal))) throw InvalidRecipients();
            return addresses;
        }

        static MailboxAddress Clone(MailboxAddress value) { return new MailboxAddress(value.Name, value.Address); }
        static string Addresses(MailboxAddress[] addresses) { return String.Join(", ", addresses.Select(address => address.ToString())); }
        static MailSendException InvalidRecipients() { return new MailSendException(TextResources.Get("mailSend.error.addresses")); }
        static MailSendException InvalidAttachment() { return new MailSendException(TextResources.Get("mailSend.error.attachment")); }
        static MailSendException AttachmentTooLarge() { return new MailSendException(TextResources.Get("mailSend.error.attachmentLimit")); }
    }
}
