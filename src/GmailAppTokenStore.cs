using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Dafeiyu
{
    internal sealed class GmailAppCredentials
    {
        internal string ClientId, EmailAddress, AccessToken, RefreshToken;
        internal DateTimeOffset ExpiresUtc;
        internal bool CanSend, SendEnabled;
    }

    internal sealed class GmailAppTokenStore
    {
        const int MaximumBytes = 48 * 1024;
        readonly object gate = new object();
        readonly string directory, path, clientPath;

        internal GmailAppTokenStore(string root)
        {
            if (String.IsNullOrWhiteSpace(root)) throw new ArgumentException("root");
            directory = Path.Combine(Path.GetFullPath(root), "gmail-app");
            path = Path.Combine(directory, "tokens.bin");
            clientPath = Path.Combine(directory, "client.bin");
        }

        internal bool Exists { get { lock (gate) return File.Exists(path); } }

        internal GmailAppCredentials Read()
        {
            lock (gate)
            {
                byte[] plain = null;
                try
                {
                    plain = ReadProtected(path);
                    if (plain == null) return null;
                    var json = GmailAppJson.Parse(new UTF8Encoding(false, true).GetString(plain));
                    long expires;
                    var value = new GmailAppCredentials
                    {
                        ClientId = GmailAppJson.String(json, "client_id"), EmailAddress = GmailAppJson.String(json, "email_address"),
                        AccessToken = GmailAppJson.String(json, "access_token"), RefreshToken = GmailAppJson.String(json, "refresh_token"),
                        CanSend = GmailAppJson.String(json, "gmail_send_scope") == "1",
                        SendEnabled = GmailAppJson.String(json, "send_enabled") == "1"
                    };
                    value.SendEnabled &= value.CanSend;
                    if (!GmailAppJson.IsCredential(value.ClientId) || !GmailAppJson.IsEmail(value.EmailAddress)
                        || !GmailAppJson.IsCredential(value.AccessToken) || !GmailAppJson.IsCredential(value.RefreshToken)
                        || !Int64.TryParse(GmailAppJson.String(json, "expires_utc_ticks"), NumberStyles.None, CultureInfo.InvariantCulture, out expires))
                        throw StorageError();
                    value.ExpiresUtc = new DateTimeOffset(expires, TimeSpan.Zero);
                    return value;
                }
                catch (Exception error)
                {
                    if (!IsStorageError(error)) throw;
                    throw StorageError();
                }
                finally { if (plain != null) Array.Clear(plain, 0, plain.Length); }
            }
        }

        internal void Write(GmailAppCredentials value)
        {
            WriteProtected(path, new Dictionary<string, string>
            {
                { "client_id", value.ClientId }, { "email_address", value.EmailAddress },
                { "access_token", value.AccessToken }, { "refresh_token", value.RefreshToken },
                { "gmail_send_scope", value.CanSend ? "1" : "0" }, { "send_enabled", value.SendEnabled ? "1" : "0" },
                { "expires_utc_ticks", value.ExpiresUtc.UtcTicks.ToString(CultureInfo.InvariantCulture) }
            });
        }

        internal GmailAppOAuthClient ReadClient()
        {
            lock (gate)
            {
                byte[] plain = null;
                try
                {
                    plain = ReadProtected(clientPath);
                    return plain == null ? null : GmailAppOAuthClient.Parse(plain);
                }
                catch (Exception error)
                {
                    if (!IsStorageError(error)) throw;
                    throw StorageError();
                }
                finally { if (plain != null) Array.Clear(plain, 0, plain.Length); }
            }
        }

        internal void WriteClient(GmailAppOAuthClient client)
        {
            WriteProtected(clientPath, new Dictionary<string, object>
            {
                { "installed", new Dictionary<string, string> { { "client_id", client.Id }, { "client_secret", client.Secret } } }
            });
        }

        static byte[] ReadProtected(string target)
        {
            var cipher = ReadFile(target, MaximumBytes);
            return cipher == null ? null : SecretProtection.Unprotect(cipher);
        }

        void WriteProtected(string target, object value)
        {
            lock (gate)
            {
                byte[] plain = null;
                string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    plain = Encoding.UTF8.GetBytes(GmailAppJson.Serialize(value));
                    var cipher = SecretProtection.Protect(plain);
                    if (cipher.Length > MaximumBytes) throw StorageError();
                    Directory.CreateDirectory(directory);
                    using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        file.Write(cipher, 0, cipher.Length);
                        file.Flush(true);
                    }
                    AtomicFile.Commit(temporary, target);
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
        }

        internal void Delete()
        {
            lock (gate)
            {
                try { File.Delete(path); }
                catch (DirectoryNotFoundException) { }
                catch (Exception error)
                {
                    if (!IsStorageError(error)) throw;
                    throw StorageError();
                }
            }
        }

        internal static byte[] ReadFile(string filename, int limit)
        {
            try
            {
                using (var stream = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    return ReadStream(stream, limit);
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        internal static byte[] ReadStream(Stream stream, int limit)
        {
            long length = stream.Length;
            if (length == 0 || length > limit) throw new InvalidDataException();
            var bytes = new byte[(int)length];
            int position = 0;
            while (position < bytes.Length)
            {
                int count = stream.Read(bytes, position, bytes.Length - position);
                if (count == 0) throw new EndOfStreamException();
                position += count;
            }
            return bytes;
        }

        internal static bool IsStorageError(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is CryptographicException
                || error is System.Security.SecurityException || error is ArgumentException || error is InvalidOperationException || error is FormatException;
        }

        static GmailAppException StorageError()
        {
            return new GmailAppException(TextResources.Get("gmailApp.storageError"));
        }
    }
}
