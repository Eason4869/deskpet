using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dafeiyu.Maintenance;

namespace Dafeiyu
{
    internal enum PersonalMailProvider { QQ, NetEase }

    internal sealed class PersonalMailException : Exception
    {
        internal PersonalMailException(string message, bool deliveryUnknown = false) : base(message) { DeliveryUnknown = deliveryUnknown; }
        internal bool DeliveryUnknown { get; private set; }
    }

    internal sealed class PersonalMailMessage
    {
        internal PersonalMailMessage(string connectionId, uint validity, uint uid, string subject, string from, DateTimeOffset date)
        {
            ConnectionId = connectionId;
            Validity = validity;
            Uid = uid;
            Subject = subject;
            From = from;
            Date = date;
        }

        internal string ConnectionId { get; private set; }
        internal uint Validity { get; private set; }
        internal uint Uid { get; private set; }
        internal string Subject { get; private set; }
        internal string From { get; private set; }
        internal DateTimeOffset Date { get; private set; }
    }

    internal sealed class PersonalMailAccount
    {
        internal readonly string Email, Host, AuthorizationCode, ConnectionId;
        internal readonly bool SendEnabled;

        internal PersonalMailAccount(string email, string host, string code, string connectionId, bool sendEnabled = false)
        {
            Email = email;
            Host = host;
            AuthorizationCode = code;
            ConnectionId = connectionId;
            SendEnabled = sendEnabled;
        }
    }

    internal sealed class PersonalMailService : IDisposable
    {
        readonly PersonalMailProvider provider;
        readonly PersonalMailStore store;
        readonly DataMaintenanceGate maintenance;
        readonly SemaphoreSlim operations = new SemaphoreSlim(1, 1);
        readonly PersonalMailTransport transport;
        readonly object lifecycle = new object();
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        bool disposed;
        long connectionVersion = 1, mailboxVersion = 1;

        internal event Action ConnectionChanged;
        internal long ConnectionVersion { get { return Interlocked.Read(ref connectionVersion); } }
        internal long MailboxVersion { get { return Interlocked.Read(ref mailboxVersion); } }

        internal PersonalMailService(string dataDirectory, PersonalMailProvider provider, DataMaintenanceGate maintenance = null)
            : this(dataDirectory, provider, maintenance, null) { }

        internal PersonalMailService(string dataDirectory, PersonalMailProvider provider, DataMaintenanceGate maintenance, Func<string, int, CancellationToken, Task<Stream>> openFixtureStream)
        {
            this.provider = provider;
            this.maintenance = maintenance;
            store = new PersonalMailStore(dataDirectory, provider);
            PersonalMailDependencies.Ensure();
            transport = new PersonalMailTransport(openFixtureStream);
        }

        internal string ConnectedEmail
        {
            get
            {
                try
                {
                    using (EnterActivity())
                    {
                        var account = store.Read();
                        return account == null ? "" : account.Email;
                    }
                }
                catch (PersonalMailException) { return ""; }
            }
        }

        internal bool SendEnabled
        {
            get
            {
                try
                {
                    using (EnterActivity())
                    {
                        var account = store.Read();
                        return account != null && account.SendEnabled;
                    }
                }
                catch (PersonalMailException) { return false; }
            }
        }

        internal async Task ConnectAsync(string email, string authorizationCode, CancellationToken cancel)
        {
            await RunAsync(async token =>
            {
                email = (email ?? "").Trim();
                string host = HostForEmail(provider, email);
                if (host == null) throw new PersonalMailException(provider == PersonalMailProvider.QQ ? TextResources.Get("personalMail.error.addressQQ") : TextResources.Get("personalMail.error.addressNetEase"));
                string code = (authorizationCode ?? "").Trim();
                if (!IsAuthorizationCode(code)) throw new PersonalMailException(TextResources.Get("personalMail.error.authorizationCode"));
                var account = new PersonalMailAccount(email, host, code, Guid.NewGuid().ToString("N"));
                await transport.CheckAsync(account, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                store.Write(account);
                Interlocked.Increment(ref connectionVersion);
                Interlocked.Increment(ref mailboxVersion);
                return true;
            }, cancel).ConfigureAwait(false);
            NotifyConnectionChanged();
        }

        internal async Task DisconnectAsync(CancellationToken cancel)
        {
            await RunAsync(token =>
            {
                token.ThrowIfCancellationRequested();
                store.Delete();
                Interlocked.Increment(ref connectionVersion);
                Interlocked.Increment(ref mailboxVersion);
                return Task.FromResult(true);
            }, cancel).ConfigureAwait(false);
            NotifyConnectionChanged();
        }

        internal Task<IList<PersonalMailMessage>> ListInboxAsync(CancellationToken cancel)
        {
            return RunAsync(token => transport.ListAsync(RequireAccount(), token), cancel);
        }

        internal Task<string> ReadMessageAsync(PersonalMailMessage message, CancellationToken cancel)
        {
            return RunAsync(token =>
            {
                var account = RequireAccount();
                if (message == null || message.ConnectionId != account.ConnectionId)
                    throw new PersonalMailException(TextResources.Get("personalMail.error.messageChanged"));
                return transport.ReadAsync(account, message, token);
            }, cancel);
        }

        internal Task SetSendEnabledAsync(bool enabled, long version, CancellationToken cancel)
        {
            return RunAsync(token =>
            {
                var account = RequireCurrentAccount(version);
                token.ThrowIfCancellationRequested();
                if (account.SendEnabled != enabled)
                {
                    store.Write(new PersonalMailAccount(account.Email, account.Host, account.AuthorizationCode, account.ConnectionId, enabled));
                    Interlocked.Increment(ref connectionVersion);
                }
                return Task.FromResult(true);
            }, cancel);
        }

        internal Task SendAsync(MailSendMessage message, long version, CancellationToken cancel)
        {
            return RunAsync(async token =>
            {
                var account = RequireCurrentAccount(version);
                if (!account.SendEnabled) throw new PersonalMailException(TextResources.Get("mailSend.error.disabled"));
                if (message == null || !String.Equals(account.Email, message.Sender, StringComparison.OrdinalIgnoreCase))
                    throw new PersonalMailException(TextResources.Get("personalMail.error.connectionChanged"));
                await transport.SendAsync(account, message, token).ConfigureAwait(false);
                return true;
            }, cancel, 60);
        }

        PersonalMailAccount RequireCurrentAccount(long version)
        {
            if (version != ConnectionVersion) throw new PersonalMailException(TextResources.Get("personalMail.error.connectionChanged"));
            return RequireAccount();
        }

        void NotifyConnectionChanged()
        {
            var changed = ConnectionChanged;
            if (changed != null) changed();
        }

        PersonalMailAccount RequireAccount()
        {
            var account = store.Read();
            if (account == null) throw new PersonalMailException(TextResources.Get("personalMail.error.notConnected"));
            return account;
        }

        IDisposable EnterActivity()
        {
            if (maintenance == null) return null;
            IDisposable activity;
            if (!maintenance.TryEnterActivity(out activity)) throw new PersonalMailException(TextResources.Get("dataMaintenance.busy"));
            return activity;
        }

        async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancel, int timeoutSeconds = 25)
        {
            cancel.ThrowIfCancellationRequested();
            CancellationTokenSource deadline;
            lock (lifecycle)
            {
                if (disposed) throw new ObjectDisposedException("PersonalMailService");
                deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel, lifetime.Token);
            }
            using (deadline)
            using (EnterActivity())
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
                try
                {
                    await operations.WaitAsync(deadline.Token).ConfigureAwait(false);
                    try { return await operation(deadline.Token).ConfigureAwait(false); }
                    finally { operations.Release(); }
                }
                catch (OperationCanceledException)
                {
                    cancel.ThrowIfCancellationRequested();
                    lock (lifecycle) { if (disposed) throw; }
                    throw new PersonalMailException(TextResources.Get("personalMail.error.connection"));
                }
            }
        }

        public void Dispose()
        {
            lock (lifecycle)
            {
                if (disposed) return;
                disposed = true;
            }
            lifetime.Cancel();
            lifetime.Dispose();
        }

        internal static string HostForEmail(PersonalMailProvider provider, string email)
        {
            if (String.IsNullOrEmpty(email) || email.Length > 254) return null;
            int separator = email.IndexOf('@');
            if (separator < 1 || separator > 64) return null;
            for (int i = 0; i < separator; i++)
            {
                char ch = email[i];
                if (!((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-' || ch == '.' || ch == '+')) return null;
            }
            string domain = email.Substring(separator + 1).ToLowerInvariant();
            if (provider == PersonalMailProvider.QQ) return domain == "qq.com" ? "imap.qq.com" : null;
            if (provider != PersonalMailProvider.NetEase) return null;
            switch (domain)
            {
                case "163.com": return "imap.163.com";
                case "126.com": return "imap.126.com";
                case "yeah.net": return "imap.yeah.net";
                default: return null;
            }
        }

        internal static bool IsAuthorizationCode(string code)
        {
            if (String.IsNullOrEmpty(code) || code.Length > 128) return false;
            foreach (char ch in code)
                if (ch < '!' || ch > '~') return false;
            return true;
        }
    }

    internal sealed class PersonalMailStore
    {
        readonly string path;
        readonly PersonalMailProvider provider;
        readonly UTF8Encoding encoding = new UTF8Encoding(false, true);

        internal PersonalMailStore(string root, PersonalMailProvider provider)
        {
            this.provider = provider;
            string name;
            switch (provider)
            {
                case PersonalMailProvider.QQ: name = "qq"; break;
                case PersonalMailProvider.NetEase: name = "netease"; break;
                default: throw new ArgumentOutOfRangeException("provider");
            }
            path = Path.Combine(Path.GetFullPath(root), "personal-mail", name + ".bin");
        }

        internal PersonalMailAccount Read()
        {
            byte[] plain = null;
            try
            {
                var cipher = GmailAppTokenStore.ReadFile(path, 16 * 1024);
                if (cipher == null) return null;
                plain = SecretProtection.Unprotect(cipher);
                var fields = encoding.GetString(plain).Split('\n');
                if (fields.Length != 4) throw StorageError();
                string host = PersonalMailService.HostForEmail(provider, fields[0]);
                Guid connection;
                if (host == null || !PersonalMailService.IsAuthorizationCode(fields[1]) || !Guid.TryParseExact(fields[2], "N", out connection)
                    || (fields[3] != "0" && fields[3] != "1"))
                    throw StorageError();
                return new PersonalMailAccount(fields[0], host, fields[1], fields[2], fields[3] == "1");
            }
            catch (Exception error)
            {
                if (!IsStorageError(error)) throw;
                throw StorageError();
            }
            finally { if (plain != null) Array.Clear(plain, 0, plain.Length); }
        }

        internal void Write(PersonalMailAccount account)
        {
            byte[] plain = null;
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                plain = encoding.GetBytes(account.Email + "\n" + account.AuthorizationCode + "\n" + account.ConnectionId + "\n" + (account.SendEnabled ? "1" : "0"));
                var cipher = SecretProtection.Protect(plain);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(cipher, 0, cipher.Length);
                    file.Flush(true);
                }
                AtomicFile.Commit(temporary, path);
            }
            catch (Exception error)
            {
                if (!IsStorageError(error)) throw;
                throw StorageError();
            }
            finally
            {
                if (plain != null) Array.Clear(plain, 0, plain.Length);
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal void Delete()
        {
            try { File.Delete(path); }
            catch (DirectoryNotFoundException) { }
            catch (Exception error)
            {
                if (!IsStorageError(error)) throw;
                throw StorageError();
            }
        }

        static bool IsStorageError(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is CryptographicException
                || error is SecurityException || error is ArgumentException || error is InvalidOperationException;
        }

        static PersonalMailException StorageError() { return new PersonalMailException(TextResources.Get("personalMail.error.storage")); }
    }
}
