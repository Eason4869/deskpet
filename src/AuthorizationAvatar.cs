using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    internal static class AuthorizationAvatar
    {
        const int MaximumBytes=192*1024;
        const int MaximumCacheEntries=32;
        static readonly HttpClient Client=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false })
            { Timeout=TimeSpan.FromSeconds(8) };
        static readonly object Gate=new object();
        static readonly Dictionary<Uri,CacheEntry> Cache=new Dictionary<Uri,CacheEntry>();

        sealed class CacheEntry
        {
            internal Task<byte[]> Image;
            internal DateTimeOffset Started;
        }

        internal static string GitHubProfile(string identity,string reported)
        {
            long id;
            if(!Int64.TryParse(identity,NumberStyles.None,CultureInfo.InvariantCulture,out id) || id<=0)return null;
            string path="/u/"+id.ToString(CultureInfo.InvariantCulture);
            Uri avatar;
            return (TryGetUri("copilot-cli",reported,out avatar) && avatar.AbsolutePath==path
                ? avatar.GetLeftPart(UriPartial.Path) : "https://avatars.githubusercontent.com"+path)+"?s=80";
        }

        internal static async Task<byte[]> LoadAsync(string protocol,string url,CancellationToken token)
        {
            Uri uri;
            if(token.IsCancellationRequested || !TryGetUri(protocol,url,out uri))return null;
            Task<byte[]> download;
            lock(Gate)
            {
                var now=DateTimeOffset.UtcNow;
                CacheEntry entry;
                if(Cache.TryGetValue(uri,out entry) && now-entry.Started < TimeSpan.FromMinutes(
                    entry.Image.Status==TaskStatus.RanToCompletion && entry.Image.Result!=null?30:2))
                    download=entry.Image;
                else
                {
                    if(!Cache.ContainsKey(uri) && Cache.Count>=MaximumCacheEntries)
                        Cache.Remove(Cache.OrderBy(item=>item.Value.Started).First().Key);
                    download=DownloadAsync(uri);
                    Cache[uri]=new CacheEntry { Image=download, Started=now };
                }
            }
            if(!token.CanBeCanceled)return await download.ConfigureAwait(false);
            var cancelled=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using(token.Register(()=>cancelled.TrySetResult(true)))
                return await Task.WhenAny(download,cancelled.Task).ConfigureAwait(false)==download
                    ? await download.ConfigureAwait(false):null;
        }

        internal static bool TryGetUri(string protocol,string value,out Uri uri)
        {
            if(String.IsNullOrEmpty(value) || value.Length>2048 || !Uri.TryCreate(value,UriKind.Absolute,out uri) ||
                uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo.Length!=0 || uri.Fragment.Length!=0)
            {
                uri=null;
                return false;
            }
            if(protocol=="copilot-cli")return uri.Host=="avatars.githubusercontent.com" && uri.AbsolutePath.StartsWith("/u/",StringComparison.Ordinal);
            if(protocol=="codex-oauth")
                return uri.Host=="cdn.auth0.com" || uri.Host=="images.openai.com" || uri.Host=="files.oaiusercontent.com" ||
                    uri.Host.EndsWith(".oaistatic.com",StringComparison.Ordinal) || IsGoogleAvatar(uri.Host);
            if(protocol=="antigravity-cli")return IsGoogleAvatar(uri.Host);
            if(protocol==DeepSeekHarnessAuth.Protocol)return uri.Host=="deepseek.com" ||
                uri.Host.EndsWith(".deepseek.com",StringComparison.Ordinal);
            if(protocol=="grok-cli" || protocol==XaiDeviceOAuth.Protocol)return uri.Host=="imagedelivery.net" || uri.Host=="pbs.twimg.com" ||
                uri.Host.EndsWith(".x.ai",StringComparison.Ordinal);
            return false;
        }

        static bool IsGoogleAvatar(string host)
        {
            return host=="lh3.googleusercontent.com" || host=="lh4.googleusercontent.com" ||
                host=="lh5.googleusercontent.com" || host=="lh6.googleusercontent.com";
        }

        static async Task<byte[]> DownloadAsync(Uri uri)
        {
            using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8)))
            using(var request=new HttpRequestMessage(HttpMethod.Get,uri))
            {
                request.Headers.UserAgent.ParseAdd("DeskPet/"+ReleaseInfo.DisplayVersion);
                try
                {
                    using(var response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false))
                        return await ReadImageResponseAsync(uri,response,timeout.Token).ConfigureAwait(false);
                }
                catch(HttpRequestException) { return null; }
                catch(IOException) { return null; }
                catch(InvalidOperationException) { return null; }
                catch(OperationCanceledException) { return null; }
            }
        }

        internal static async Task<byte[]> ReadImageResponseAsync(Uri uri,HttpResponseMessage response,CancellationToken token)
        {
            if(!response.IsSuccessStatusCode || response.Content==null || response.Content.Headers.ContentLength>MaximumBytes)return null;
            var contentType=response.Content.Headers.ContentType;
            string type=contentType==null?null:contentType.MediaType.ToLowerInvariant();
            // DeepSeek's profile CDN also serves valid avatars as generic binary objects.
            bool checkSignature=uri.Host=="static.deepseek.com" &&
                (type=="binary/octet-stream" || type=="application/octet-stream");
            if(!checkSignature && type!="image/png" && type!="image/jpeg" && type!="image/webp")return null;
            using(token.Register(response.Dispose))
            using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using(var data=new MemoryStream())
            {
                var buffer=new byte[8192];
                int count;
                while((count=await stream.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))>0)
                {
                    if(data.Length+count>MaximumBytes)return null;
                    data.Write(buffer,0,count);
                }
                if(data.Length==0)return null;
                var bytes=data.ToArray();
                return !checkSignature || HasRasterSignature(bytes)?bytes:null;
            }
        }

        static bool HasRasterSignature(byte[] bytes)
        {
            return (bytes.Length>=3 && bytes[0]==0xff && bytes[1]==0xd8 && bytes[2]==0xff) ||
                (bytes.Length>=8 && bytes[0]==0x89 && bytes[1]=='P' && bytes[2]=='N' && bytes[3]=='G' &&
                    bytes[4]==0x0d && bytes[5]==0x0a && bytes[6]==0x1a && bytes[7]==0x0a) ||
                (bytes.Length>=12 && bytes[0]=='R' && bytes[1]=='I' && bytes[2]=='F' && bytes[3]=='F' &&
                    bytes[8]=='W' && bytes[9]=='E' && bytes[10]=='B' && bytes[11]=='P');
        }
    }
}
