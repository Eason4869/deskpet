using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal enum CodexOAuthError { Reauthorize, PlanPermission, UsageLimit, Network, Proxy, InvalidResponse, Callback, Timeout, Browser, Storage }
    internal sealed class CodexOAuthException : InvalidOperationException
    {
        internal readonly CodexOAuthError Kind;
        internal readonly string Stage;
        internal CodexOAuthException(CodexOAuthError kind,string stage)
            :base(CodexOAuth.Text(kind.ToString())+" · "+CodexOAuth.Text(stage))
        { Kind=kind; Stage=stage; }
    }
    internal sealed class CodexAccessLease
    {
        internal string AccessToken, ProxyMode, ProxyAddress;
        internal DateTime ExpiresUtc;
    }
    internal sealed class CodexRegistration
    {
        public string ProviderId, RegistrationId, ClientId, Subject, Email, IdToken, AccessToken, RefreshToken, Scope, WorkspaceId, AccountId;
        public long Expires, EarliestRefresh;
    }
    internal sealed class CodexAccountChoice
    {
        internal readonly string RegistrationId, Label;
        internal readonly bool SignedIn, PlanAllowed;
        internal CodexAccountChoice(CodexRegistration record)
        {
            RegistrationId=record.RegistrationId;
            Label=String.IsNullOrEmpty(record.Email)?record.Subject:record.Email;
            SignedIn=!String.IsNullOrEmpty(record.IdToken);
            PlanAllowed=System.Array.IndexOf((record.Scope??"").Split(' '),CodexOAuth.PlanScope)>=0;
        }
    }
    internal sealed class CodexOAuthStore
    {
        readonly string root;
        internal CodexOAuthStore(string root) { this.root=root; }
        internal static string Digest(string value)
        {
            using(var hash=SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","").ToLowerInvariant();
        }
        string PathFor(string provider,string registration)
        {
            return Path.Combine(root,Digest(provider).Substring(0,32)+"."+registration+".bin");
        }
        internal System.Collections.Generic.IEnumerable<CodexRegistration> Accounts(string provider)
        {
            if(!Directory.Exists(root))yield break;
            foreach(var path in Directory.GetFiles(root,Digest(provider).Substring(0,32)+".*.bin")) {
                var name=Path.GetFileName(path).Split('.');
                if(name.Length==3 && ValidId(name[1]))yield return Read(provider,name[1]);
            }
        }
        internal System.Collections.Generic.IEnumerable<CodexRegistration> AllAccounts()
        {
            if(!Directory.Exists(root))yield break;
            foreach(string path in Directory.GetFiles(root,"*.bin"))
            {
                CodexRegistration entry;
                try { entry=ReadPath(path); }
                catch(CodexOAuthException) { continue; }
                yield return entry;
            }
        }
        static bool ValidId(string value)
        { return value!=null && value.Length==64 && System.Linq.Enumerable.All(value,c=>c>='a'&&c<='f'||c>='0'&&c<='9'); }
        internal async Task<FileStream> LockAsync(string key,CancellationToken token)
        {
            Directory.CreateDirectory(root);
            string path=Path.Combine(root,Digest(key)+".lock");
            for(int i=0;;i++) {
                token.ThrowIfCancellationRequested();
                try { return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None); }
                catch(IOException e) { int code=e.HResult&65535; if((code!=32 && code!=33)||i>=1200)throw new CodexOAuthException(CodexOAuthError.Storage,"credentials"); }
                await Task.Delay(100,token).ConfigureAwait(false);
            }
        }
        internal async Task<string> HostAsync(CancellationToken token)
        {
            using(await LockAsync("host",token).ConfigureAwait(false)) {
                var path=Path.Combine(root,"host-id");
                if(File.Exists(path)) {
                    var id=File.ReadAllText(path);
                    Guid guid;
                    if(!id.StartsWith("urn:uuid:",StringComparison.Ordinal)||!Guid.TryParse(id.Substring(9),out guid))
                        throw new CodexOAuthException(CodexOAuthError.Storage,"credentials");
                    return id;
                }
                string host="urn:uuid:"+Guid.NewGuid().ToString("D");
                Write(path,Encoding.UTF8.GetBytes(host)); return host;
            }
        }
        internal CodexRegistration Read(string provider,string registration)
        {
            if(String.IsNullOrEmpty(provider)||!ValidId(registration))throw new CodexOAuthException(CodexOAuthError.Reauthorize,"credentials");
            string path=PathFor(provider,registration);
            if(!File.Exists(path))throw new CodexOAuthException(CodexOAuthError.Reauthorize,"credentials");
            return ReadPath(path);
        }
        CodexRegistration ReadPath(string path)
        {
            try {
                byte[] plain=SecretProtection.Unprotect(File.ReadAllBytes(path));
                try {
                    var entry=new JavaScriptSerializer().Deserialize<CodexRegistration>(Encoding.UTF8.GetString(plain));
                    if(entry==null||String.IsNullOrEmpty(entry.ProviderId)||!ValidId(entry.RegistrationId)||
                        path!=PathFor(entry.ProviderId,entry.RegistrationId)||
                        entry.RegistrationId!=Digest(entry.ClientId+"\n"+entry.Subject))throw new InvalidDataException();
                    return entry;
                } finally { Array.Clear(plain,0,plain.Length); }
            } catch(Exception) { throw new CodexOAuthException(CodexOAuthError.Storage,"credentials"); }
        }
        internal void Save(CodexRegistration entry)
        {
            var plain=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(entry));
            try { Write(PathFor(entry.ProviderId,entry.RegistrationId),SecretProtection.Protect(plain)); }
            finally { Array.Clear(plain,0,plain.Length); }
        }
        internal void Forget(string provider,string registration)
        {
            if(ValidId(registration))File.Delete(PathFor(provider,registration));
        }
        static void Write(string path,byte[] data)
        {
            string temp=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".tmp");
            try {
                using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) { file.Write(data,0,data.Length); file.Flush(true); }
                AtomicFile.Commit(temp,path);
            } finally { if(File.Exists(temp))File.Delete(temp); }
        }
    }
}
