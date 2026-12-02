using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    [DataContract]
    internal sealed class CloudConnection
    {
        [DataMember] public string Id;
        [DataMember] public string Label;
        [DataMember] public string Provider;
        [DataMember] public string Endpoint;
        [DataMember] public string User;
        [DataMember] public string ProtectedSecret;
        [DataMember] public string ProtectedToken;
        [DataMember] public string Directory;
        [DataMember] public string Bucket;
        [DataMember] public string Region;
        [DataMember] public bool Tested;

        internal bool ObjectStore { get { return Provider=="s3"||Provider=="r2"; } }

        internal static string Protect(string value)
        {
            if(String.IsNullOrEmpty(value))return "";
            try{return Convert.ToBase64String(SecretProtection.Protect(Encoding.UTF8.GetBytes(value)));}
            catch(CryptographicException){throw new CloudSyncException("storage");}
        }
        static string Unprotect(string value)
        {
            if(String.IsNullOrEmpty(value))return "";
            try{return Encoding.UTF8.GetString(SecretProtection.Unprotect(Convert.FromBase64String(value)));}
            catch(CryptographicException){throw new CloudSyncException("auth");}
            catch(FormatException){throw new CloudSyncException("auth");}
        }
        internal string Secret { get { return Unprotect(ProtectedSecret); } }
        internal string Token { get { return Unprotect(ProtectedToken); } }

        internal void SetCredentials(CloudConnection previous,string secret,string token)
        {
            bool sameAccount=previous!=null&&previous.Provider==Provider&&previous.Endpoint==Endpoint&&previous.User==User&&previous.Region==Region&&previous.Bucket==Bucket;
            ProtectedSecret=String.IsNullOrEmpty(secret)&&sameAccount?previous.ProtectedSecret:Protect(secret);
            ProtectedToken=String.IsNullOrEmpty(token)&&String.IsNullOrEmpty(secret)&&sameAccount?previous.ProtectedToken:Protect(token);
        }

        internal Uri BaseUri()
        {
            if(Provider!="nextcloud"&&Provider!="webdav"&&Provider!="nutstore"&&Provider!="s3"&&Provider!="r2")throw new CloudSyncException("configuration");
            string endpoint=Endpoint;
            if(Provider=="nutstore")endpoint="https://dav.jianguoyun.com/dav/";
            if(ObjectStore){
                if(String.IsNullOrEmpty(Region)||Region.Length>48||!Region.All(c=>c>='a'&&c<='z'||c>='0'&&c<='9'||c=='-')||
                    String.IsNullOrEmpty(Bucket)||Bucket.Length<3||Bucket.Length>63||!Bucket.All(c=>c>='a'&&c<='z'||c>='0'&&c<='9'||c=='-'||c=='.'))
                    throw new CloudSyncException("configuration");
                if(Provider=="s3")endpoint="https://s3."+Region+(Region.StartsWith("cn-",StringComparison.Ordinal)?".amazonaws.com.cn":".amazonaws.com");
            }
            Uri value;
            if(!Uri.TryCreate(endpoint,UriKind.Absolute,out value)||value.Scheme!="https"||!String.IsNullOrEmpty(value.UserInfo)||
                !String.IsNullOrEmpty(value.Query)||!String.IsNullOrEmpty(value.Fragment))throw new CloudSyncException("configuration");
            if(String.IsNullOrWhiteSpace(User)||User.Length>320||User.Any(Char.IsControl)||!ObjectStore&&User.Contains(":")||String.IsNullOrEmpty(ProtectedSecret))throw new CloudSyncException("configuration");
            return new Uri(value.AbsoluteUri.TrimEnd('/')+"/");
        }

        internal string[] DirectorySegments()
        {
            var parts=(Directory??"").Trim().Trim('/').Split(new[]{'/'},StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length>16||parts.Any(p=>p=="."||p==".."||p.Length>128||p.Any(Char.IsControl)||p.IndexOf('\\')>=0))
                throw new CloudSyncException("configuration");
            return parts;
        }

        internal string TargetKey()
        {
            return CloudSyncJson.Hash(Provider+"|"+BaseUri().AbsoluteUri+"|"+(ObjectStore?"":User)+"|"+Bucket+"|"+Region+"|"+String.Join("/",DirectorySegments()));
        }
    }

    internal sealed class CloudRemote
    {
        internal readonly string ETag;
        internal readonly byte[] Bytes;
        internal CloudRemote(string etag,byte[] bytes){ETag=etag;Bytes=bytes;}
    }

    internal interface ICloudSettingsTransport : IDisposable
    {
        Task<CloudRemote> ReadAsync(CancellationToken token);
        Task<bool> WriteAsync(byte[] content,string expectedETag,CancellationToken token);
        Task ProbeAsync(CancellationToken token);
    }

    internal sealed class CloudSettingsTransport : ICloudSettingsTransport
    {
        const string FileName="deskpet-settings-v1.json";
        readonly CloudConnection configuration;
        readonly Uri baseUri;
        readonly string[] directory;
        readonly HttpClient client;
        readonly string secret;
        readonly string sessionToken;
        readonly Func<DateTime> clock;

        internal CloudSettingsTransport(CloudConnection configuration,HttpMessageHandler handler=null,Func<DateTime> clock=null)
        {
            this.configuration=configuration;
            this.clock=clock??(()=>DateTime.UtcNow);
            baseUri=configuration.BaseUri();
            directory=configuration.DirectorySegments();
            secret=configuration.Secret;
            sessionToken=configuration.Token;
            client=new HttpClient(handler??new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(25)};
        }

        internal static string Escape(string value)
        {
            var text=new StringBuilder();
            foreach(byte b in Encoding.UTF8.GetBytes(value)){
                if(b>='a'&&b<='z'||b>='A'&&b<='Z'||b>='0'&&b<='9'||b=='-'||b=='_'||b=='.'||b=='~')text.Append((char)b);
                else text.Append('%').Append(b.ToString("X2",CultureInfo.InvariantCulture));
            }
            return text.ToString();
        }
        Uri Address(string[] directories,string name)
        {
            var parts=configuration.ObjectStore?new[]{configuration.Bucket}.Concat(directories):directories;
            string relative=String.Join("/",parts.Select(Escape));
            if(relative.Length>0)relative+="/";
            return new Uri(baseUri,relative+(name==null?"":Escape(name)));
        }

        internal static bool Strong(string tag)
        {
            return tag!=null&&tag.Length>=3&&tag.Length<=256&&tag[0]=='"'&&tag[tag.Length-1]=='"'&&
                tag.Skip(1).Take(tag.Length-2).All(c=>c>='!'&&c<='~'&&c!='"');
        }

        async Task<HttpResponseMessage> SendAsync(HttpMethod method,Uri address,byte[] content,string match,bool create,CancellationToken token)
        {
            using(var request=new HttpRequestMessage(method,address)){
                request.Headers.TryAddWithoutValidation("Accept-Encoding","identity");
                request.Headers.TryAddWithoutValidation("Cache-Control","no-cache");
                if(method.Method=="PROPFIND")request.Headers.TryAddWithoutValidation("Depth","0");
                if(match!=null)request.Headers.TryAddWithoutValidation("If-Match",match);
                if(create)request.Headers.TryAddWithoutValidation("If-None-Match","*");
                if(content!=null){
                    request.Content=new ByteArrayContent(content);
                    request.Content.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
                }
                if(configuration.ObjectStore)CloudS3Signature.Sign(request,configuration.User,secret,sessionToken,configuration.Region,content??new byte[0],clock());
                else request.Headers.TryAddWithoutValidation("Authorization","Basic "+Convert.ToBase64String(Encoding.UTF8.GetBytes(configuration.User+":"+secret)));
                try{return await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);}
                catch(HttpRequestException){throw new CloudSyncException("offline");}
                catch(OperationCanceledException){if(token.IsCancellationRequested)throw;throw new CloudSyncException("offline");}
            }
        }

        static void RequireSuccess(HttpResponseMessage response)
        {
            int status=(int)response.StatusCode;
            if(response.IsSuccessStatusCode)return;
            if(status==401||status==403)throw new CloudSyncException("auth");
            if(status==423)throw new CloudSyncException("locked");
            if(status==429||status==503){
                var header=response.Headers.RetryAfter;
                TimeSpan? delay=header==null?null:header.Delta;
                if(header!=null&&header.Date.HasValue)delay=header.Date.Value-DateTimeOffset.UtcNow;
                throw new CloudSyncException("retry",delay);
            }
            throw new CloudSyncException(status>=300&&status<400?"redirect":"server");
        }

        async Task<CloudRemote> ReadAsync(string resource,CancellationToken token)
        {
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)){
                deadline.CancelAfter(TimeSpan.FromSeconds(25));
                try{return await ReadWithDeadlineAsync(resource,deadline.Token).ConfigureAwait(false);}
                catch(CloudSyncException){token.ThrowIfCancellationRequested();throw;}
                catch(OperationCanceledException){token.ThrowIfCancellationRequested();throw new CloudSyncException("offline");}
                catch(HttpRequestException){token.ThrowIfCancellationRequested();throw new CloudSyncException("offline");}
                catch(IOException){token.ThrowIfCancellationRequested();throw new CloudSyncException("offline");}
                catch(ObjectDisposedException){token.ThrowIfCancellationRequested();throw new CloudSyncException("offline");}
            }
        }

        async Task<CloudRemote> ReadWithDeadlineAsync(string resource,CancellationToken token)
        {
            using(var response=await SendAsync(HttpMethod.Get,Address(directory,resource),null,null,false,token).ConfigureAwait(false))
            using(token.Register(response.Dispose)){
                if(response.StatusCode==HttpStatusCode.NotFound)return null;
                RequireSuccess(response);
                if(response.StatusCode!=HttpStatusCode.OK)throw new CloudSyncException("server");
                string tag=response.Headers.ETag==null?null:response.Headers.ETag.ToString();
                if(!Strong(tag))throw new CloudSyncException("etag");
                if(response.Content==null||response.Content.Headers.ContentLength>CloudSettingsDocument.MaximumBytes)throw new CloudSyncException("format");
                using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using(var output=new MemoryStream()){
                    byte[] buffer=new byte[8192];int read;
                    while((read=await input.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))>0){
                        if(output.Length+read>CloudSettingsDocument.MaximumBytes)throw new CloudSyncException("format");
                        output.Write(buffer,0,read);
                    }
                    token.ThrowIfCancellationRequested();
                    return new CloudRemote(tag,output.ToArray());
                }
            }
        }

        async Task<bool> WriteAsync(string resource,byte[] content,string expectedETag,CancellationToken token)
        {
            if(expectedETag!=null&&!Strong(expectedETag))throw new CloudSyncException("etag");
            using(var response=await SendAsync(HttpMethod.Put,Address(directory,resource),content,expectedETag,expectedETag==null,token).ConfigureAwait(false)){
                if(response.StatusCode==HttpStatusCode.PreconditionFailed || configuration.ObjectStore&&response.StatusCode==HttpStatusCode.Conflict)return false;
                RequireSuccess(response);
                return true;
            }
        }

        public Task<CloudRemote> ReadAsync(CancellationToken token) { return ReadAsync(FileName,token); }
        public Task<bool> WriteAsync(byte[] bytes,string expectedETag,CancellationToken token) { return WriteAsync(FileName,bytes,expectedETag,token); }

        async Task EnsureDirectoryAsync(CancellationToken token)
        {
            if(configuration.ObjectStore)return;
            for(int depth=1;depth<=directory.Length;depth++){
                var folder=Address(directory.Take(depth).ToArray(),null);
                using(var response=await SendAsync(new HttpMethod("PROPFIND"),folder,null,null,false,token).ConfigureAwait(false)){
                    if(response.IsSuccessStatusCode)continue;
                    if(response.StatusCode!=HttpStatusCode.NotFound)RequireSuccess(response);
                }
                using(var created=await SendAsync(new HttpMethod("MKCOL"),folder,null,null,false,token).ConfigureAwait(false)){
                    if((int)created.StatusCode!=405)RequireSuccess(created);
                }
            }
        }

        public async Task ProbeAsync(CancellationToken token)
        {
            await EnsureDirectoryAsync(token).ConfigureAwait(false);
            string resource="deskpet-sync-test-"+Guid.NewGuid().ToString("N")+".json";
            byte[] initial=Encoding.UTF8.GetBytes("{\"version\":1}");
            byte[] updated=Encoding.UTF8.GetBytes("{\"version\":2}");
            byte[] rejected=Encoding.UTF8.GetBytes("{\"version\":3}");
            bool ownsProbe=false;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo failure=null;
            try {
                ownsProbe=await WriteAsync(resource,initial,null,token).ConfigureAwait(false);
                if(!ownsProbe)throw new CloudSyncException("etag");
                var first=await ReadAsync(resource,token).ConfigureAwait(false);
                if(first==null||!first.Bytes.SequenceEqual(initial)||
                    await WriteAsync(resource,rejected,null,token).ConfigureAwait(false)||
                    !await WriteAsync(resource,updated,first.ETag,token).ConfigureAwait(false))
                    throw new CloudSyncException("etag");
                var second=await ReadAsync(resource,token).ConfigureAwait(false);
                if(second==null||second.ETag==first.ETag||!second.Bytes.SequenceEqual(updated)||
                    await WriteAsync(resource,rejected,first.ETag,token).ConfigureAwait(false))throw new CloudSyncException("etag");
                var final=await ReadAsync(resource,token).ConfigureAwait(false);
                if(final==null||final.ETag!=second.ETag||!final.Bytes.SequenceEqual(updated))throw new CloudSyncException("etag");
            } catch(Exception error){failure=System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error);}
            if(ownsProbe){
                try {
                    using(var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                    using(var response=await SendAsync(HttpMethod.Delete,Address(directory,resource),null,null,false,cleanup.Token).ConfigureAwait(false)){
                        if(response.StatusCode!=HttpStatusCode.NotFound)RequireSuccess(response);
                    }
                } catch(Exception){if(failure==null)throw;}
            }
            if(failure!=null)failure.Throw();
        }

        public void Dispose() { client.Dispose(); }
    }

    internal static class CloudS3Signature
    {
        static byte[] Hmac(byte[] key,string value)
        {using(var hmac=new HMACSHA256(key))return hmac.ComputeHash(Encoding.UTF8.GetBytes(value));}

        internal static void Sign(HttpRequestMessage request,string key,string secret,string token,string region,byte[] body,DateTime time)
        {
            string date=time.ToUniversalTime().ToString("yyyyMMdd",CultureInfo.InvariantCulture);
            string timestamp=time.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'",CultureInfo.InvariantCulture);
            string payload;
            using(var sha=SHA256.Create())payload=CloudSyncJson.Hex(sha.ComputeHash(body));
            var headers=new SortedDictionary<string,string>(StringComparer.Ordinal){
                {"host",request.RequestUri.Authority},{"x-amz-content-sha256",payload},{"x-amz-date",timestamp}
            };
            if(!String.IsNullOrEmpty(token))headers["x-amz-security-token"]=token;
            foreach(var header in headers)if(header.Key!="host")request.Headers.TryAddWithoutValidation(header.Key,header.Value);
            string signed=String.Join(";",headers.Keys);
            string canonical=request.Method.Method+"\n"+request.RequestUri.AbsolutePath+"\n\n"+
                String.Concat(headers.Select(item=>item.Key+":"+item.Value.Trim()+"\n"))+"\n"+signed+"\n"+payload;
            string scope=date+"/"+region+"/s3/aws4_request";
            string toSign="AWS4-HMAC-SHA256\n"+timestamp+"\n"+scope+"\n"+CloudSyncJson.Hash(canonical);
            byte[] signing=Hmac(Hmac(Hmac(Hmac(Encoding.UTF8.GetBytes("AWS4"+secret),date),region),"s3"),"aws4_request");
            string signature=CloudSyncJson.Hex(Hmac(signing,toSign));
            request.Headers.TryAddWithoutValidation("Authorization","AWS4-HMAC-SHA256 Credential="+key+"/"+scope+", SignedHeaders="+signed+", Signature="+signature);
        }
    }
}
