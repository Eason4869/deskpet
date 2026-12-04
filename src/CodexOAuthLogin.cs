using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    internal sealed partial class CodexOAuth
    {
        internal static string Base64Url(byte[] bytes)
        { return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_'); }
        static byte[] Decode(string input)
        {
            if(input.Any(c=>!(c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c=='-'||c=='_')))throw new FormatException();
            return Convert.FromBase64String(input.Replace('-','+').Replace('_','/').PadRight((input.Length+3)/4*4,'='));
        }
        static string RandomValue()
        {
            var bytes=new byte[32]; using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes); return Base64Url(bytes);
        }
        static string Query(Dictionary<string,string> data)
        { return String.Join("&",data.Select(pair=>Uri.EscapeDataString(pair.Key)+"="+Uri.EscapeDataString(pair.Value))); }
        internal static Dictionary<string,object> Identity(string jwt,Dictionary<string,object> jwks,string clientId,string nonce)
        {
            try {
                var parts=jwt.Split('.');
                if(parts.Length!=3 || jwt.Length>64000)throw new FormatException();
                var header=Parse(Encoding.UTF8.GetString(Decode(parts[0])));
                string kid=Str(header,"kid");
                if(Str(header,"alg")!="RS256" || kid.Length==0)throw new FormatException();
                var keys=Field(jwks,"keys") as object[] ?? new object[0];
                var key=keys.OfType<Dictionary<string,object>>().Single(k=>Str(k,"kid")==kid && Str(k,"kty")=="RSA" &&
                    (Str(k,"use")=="" || Str(k,"use")=="sig") && (Str(k,"alg")=="" || Str(k,"alg")=="RS256"));
                using(var rsa=RSA.Create()) {
                    byte[] modulus=Decode(Str(key,"n"));
                    if(modulus.Length<256)throw new FormatException();
                    rsa.ImportParameters(new RSAParameters { Modulus=modulus, Exponent=Decode(Str(key,"e")) });
                    if(!rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0]+"."+parts[1]),Decode(parts[2]),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))throw new FormatException();
                }
                var claims=Parse(Encoding.UTF8.GetString(Decode(parts[1])));
                var audiences=Field(claims,"aud") as object[];
                bool matched=audiences==null?Str(claims,"aud")==clientId:audiences.Contains(clientId) &&
                    (audiences.Length==1||Str(claims,"azp")==clientId);
                if(!matched || (Field(claims,"azp")!=null && Str(claims,"azp")!=clientId) ||
                    Str(claims,"iss")!=Issuer || String.IsNullOrWhiteSpace(Str(claims,"sub")) || Str(claims,"nonce")!=nonce ||
                    Number(claims,"exp")<=Now || Number(claims,"iat")<=0 || Number(claims,"iat")>Now+5 || Number(claims,"nbf")>Now+5)
                    throw new FormatException();
                return claims;
            } catch(Exception) { throw new CodexOAuthException(CodexOAuthError.InvalidResponse,"identity"); }
        }
        internal IEnumerable<CodexAccountChoice> Accounts(string providerId) { return store.Accounts(providerId).Select(record=>new CodexAccountChoice(record)); }
        internal IEnumerable<CodexRegistration> AllAccounts() { return store.AllAccounts(); }
        internal CodexRegistration Registration(TextProviderSettings provider,string registration) { return store.Read(AuthorizationAccounts.Owner(provider),registration); }
        internal static string RegisteredWorkspace(CodexRegistration registration)
        {
            if(!String.IsNullOrEmpty(registration.WorkspaceId))return registration.WorkspaceId;
            var auth=Field(StoredIdentityClaims(registration),"https://api.openai.com/auth") as Dictionary<string,object>;
            return Str(auth,"chatgpt_account_id");
        }
        internal static string RegisteredPicture(CodexRegistration registration)
        {
            return Str(StoredIdentityClaims(registration),"picture");
        }
        static Dictionary<string,object> StoredIdentityClaims(CodexRegistration registration)
        {
            try {
                var parts=(registration.IdToken??"").Split('.');
                return parts.Length==3?Parse(Encoding.UTF8.GetString(Decode(parts[1]))):null;
            } catch(FormatException) { return null; }
            catch(ArgumentException) { return null; }
            catch(CodexOAuthException) { return null; }
        }
        internal void DiscardDraft(string providerId,string registrationId) { store.Forget(providerId,registrationId); }
        internal async Task<bool> RemoveProviderAsync(TextProviderSettings provider,CancellationToken token)
        {
            bool revoked=true;
            foreach(var entry in Accounts(provider.Id).ToArray()) {
                var selected=provider.Copy(); selected.Connection.OAuthRegistrationId=entry.RegistrationId;
                revoked=await DisconnectAsync(selected,token).ConfigureAwait(false)&&revoked;
                using(await store.LockAsync(entry.RegistrationId,token).ConfigureAwait(false))store.Forget(provider.Id,entry.RegistrationId);
            }
            return revoked;
        }
        internal async Task<CodexAccountChoice> LoginAsync(TextProviderSettings provider,bool switchAccount,Action<Uri> open,CancellationToken token)
        {
            var config=provider.Connection.Copy();
            CodexRegistration old=null;
            if(!switchAccount && !String.IsNullOrEmpty(config.OAuthRegistrationId))old=store.Read(provider.Id,config.OAuthRegistrationId);
            string host=await store.HostAsync(token).ConfigureAwait(false);
            string state=RandomValue(), nonce=RandomValue(), verifier=RandomValue(), challenge;
            using(var hash=SHA256.Create())challenge=Base64Url(hash.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
            var listener=new TcpListener(IPAddress.Loopback,0);
            listener.Server.ExclusiveAddressUse=true;
            listener.Start();
            try {
                string callback="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/auth/callback";
                var parameters=new Dictionary<string,string> {
                    {"response_type","code"},{"client_id",old==null?"dynamic_agent_client":old.ClientId},
                    {"ext_agent_host_id",host},{"redirect_uri",callback},{"resource",Resource},
                    {"scope","openid profile email offline_access resource.invoke "+PlanScope},{"state",state},
                    {"nonce",nonce},{"code_challenge",challenge},{"code_challenge_method","S256"}
                };
                if(old==null)parameters.Add("agent_name_hint","DeskPet");
                else {
                    if(!String.IsNullOrEmpty(old.Email))parameters.Add("login_hint",old.Email);
                    if(!String.IsNullOrEmpty(old.IdToken))parameters.Add("id_token_hint",old.IdToken);
                    if(!(old.Scope??"").Split(' ').Contains(PlanScope))parameters.Add("prompt","consent");
                }
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                    deadline.CancelAfter(loginTimeout);
                    Dictionary<string,string> result;
                    try {
                        token.ThrowIfCancellationRequested();
                        open(new Uri(Issuer+"/api/accounts/authorize?"+Query(parameters)));
                        result=await CallbackAsync(listener,new Uri(callback),state,deadline.Token).ConfigureAwait(false);
                    } catch(Exception e) {
                        token.ThrowIfCancellationRequested();
                        if(deadline.IsCancellationRequested)throw new CodexOAuthException(CodexOAuthError.Timeout,"callback");
                        if(e is CodexOAuthException)throw;
                        throw new CodexOAuthException(CodexOAuthError.Browser,"callback");
                    }
                    string issued,code,error;
                    if(result.TryGetValue("error",out error))throw new CodexOAuthException(error=="access_denied"?CodexOAuthError.PlanPermission:CodexOAuthError.Callback,"callback");
                    if(!result.TryGetValue("client_id",out issued)&&old!=null)issued=old.ClientId;
                    if(String.IsNullOrWhiteSpace(issued)||issued=="dynamic_agent_client"||issued.Length>512||(old!=null&&issued!=old.ClientId)||
                        !result.TryGetValue("code",out code)||String.IsNullOrWhiteSpace(code))throw new CodexOAuthException(CodexOAuthError.Callback,"callback");
                    using(var client=clientFactory(config)) {
                        var reply=await TokenAsync(client,config,new Dictionary<string,string> {
                            {"grant_type","authorization_code"},{"client_id",issued},{"code",code},{"code_verifier",verifier},{"redirect_uri",callback},{"resource",Resource}
                        },"exchange",deadline.Token).ConfigureAwait(false);
                        using(var req=new HttpRequestMessage(HttpMethod.Get,Issuer+"/.well-known/jwks.json"))
                        using(var res=await SendAsync(client,req,config,"identity",deadline.Token).ConfigureAwait(false)) {
                            string jwt=Str(reply,"id_token");
                            var claims=Identity(jwt,Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false)),issued,nonce);
                            string subject=Str(claims,"sub");
                            if(old!=null && subject!=old.Subject)throw new CodexOAuthException(CodexOAuthError.InvalidResponse,"identity");
                            string id=CodexOAuthStore.Digest(issued+"\n"+subject);
                            var entry=new CodexRegistration { ProviderId=provider.Id, RegistrationId=id, ClientId=issued,
                                Subject=subject, Email=Str(claims,"email"), IdToken=jwt, Scope=Str(reply,"scope"),
                                WorkspaceId=Str(claims,"workspace_id"), AccountId=Str(claims,"account_id") };
                            if((entry.Scope??"").Split(' ').Contains(PlanScope))ApplyTokens(entry,reply,false);
                            else if(old!=null && (old.Scope??"").Split(' ').Contains(PlanScope))
                                throw new CodexOAuthException(CodexOAuthError.PlanPermission,"scope");
                            using(await store.LockAsync(id,deadline.Token).ConfigureAwait(false)) {
                                deadline.Token.ThrowIfCancellationRequested();
                                store.Save(entry);
                            }
                            return new CodexAccountChoice(entry);
                        }
                    }
                }
            } finally { listener.Stop(); }
        }
        static async Task<Dictionary<string,string>> CallbackAsync(TcpListener server,Uri redirect,string state,CancellationToken token)
        {
            using(token.Register(server.Stop)) {
                while(true) {
                    token.ThrowIfCancellationRequested();
                    using(var socket=await server.AcceptTcpClientAsync().ConfigureAwait(false))
                    using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token))
                    using(deadline.Token.Register(socket.Close)) {
                        deadline.CancelAfter(TimeSpan.FromSeconds(5));
                        try {
                            var stream=socket.GetStream(); var buf=new byte[2048]; var request=new StringBuilder();
                            while(request.Length<16384 && request.ToString().IndexOf("\r\n\r\n",StringComparison.Ordinal)<0) {
                                int count=await stream.ReadAsync(buf,0,buf.Length,deadline.Token).ConfigureAwait(false);
                                if(count==0)break; request.Append(Encoding.ASCII.GetString(buf,0,count));
                            }
                            var lines=request.ToString().Split(new[]{"\r\n"},StringSplitOptions.None);
                            var first=lines[0].Split(' '); var hosts=lines.Where(l=>l.StartsWith("Host:",StringComparison.OrdinalIgnoreCase)).ToArray();
                            if(request.Length>=16384 || first.Length!=3 || first[0]!="GET" || hosts.Length!=1 || hosts[0].Substring(5).Trim()!=redirect.Authority ||
                                !first[1].StartsWith(redirect.AbsolutePath+"?",StringComparison.Ordinal))continue;
                            var values=new Dictionary<string,string>(StringComparer.Ordinal);
                            foreach(var field in first[1].Substring(redirect.AbsolutePath.Length+1).Split('&')) {
                                int pos=field.IndexOf('='); if(pos<=0)continue;
                                var name=WebUtility.UrlDecode(field.Substring(0,pos));
                                if(values.ContainsKey(name))throw new CodexOAuthException(CodexOAuthError.Callback,"callback");
                                values[name]=WebUtility.UrlDecode(field.Substring(pos+1));
                            }
                            string actual;
                            if(!values.TryGetValue("state",out actual)||actual!=state)throw new CodexOAuthException(CodexOAuthError.Callback,"callback");
                            var message=Encoding.UTF8.GetBytes(Text("browserComplete"));
                            var header=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\nContent-Length: "+message.Length+"\r\n\r\n");
                            await stream.WriteAsync(header,0,header.Length,deadline.Token).ConfigureAwait(false);
                            await stream.WriteAsync(message,0,message.Length,deadline.Token).ConfigureAwait(false);
                            token.ThrowIfCancellationRequested();
                            return values;
                        } catch(IOException) { token.ThrowIfCancellationRequested(); }
                          catch(ObjectDisposedException) { token.ThrowIfCancellationRequested(); }
                          catch(OperationCanceledException) { token.ThrowIfCancellationRequested(); }
                    }
                }
            }
        }
        internal async Task<bool> DisconnectAsync(TextProviderSettings provider,CancellationToken token,bool forget=false)
        {
            var config=provider.Connection.Copy(); string id=config.OAuthRegistrationId;
            using(await store.LockAsync(id,token).ConfigureAwait(false)) {
                var record=store.Read(provider.Id,id);
                if(String.IsNullOrEmpty(record.RefreshToken)) {
                    if(forget)store.Forget(provider.Id,id);
                    else {ClearTokens(record);store.Save(record);}
                    return true;
                }
                bool revoked=false;
                using(var client=clientFactory(config)) {
                    for(int attempt=0;attempt<2&&!revoked;attempt++) {
                        try {
                            using(var req=new HttpRequestMessage(HttpMethod.Get,Issuer+"/.well-known/openid-configuration"))
                            using(var res=await SendAsync(client,req,config,"disconnect",token).ConfigureAwait(false)) {
                                var discovery=Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false)); Uri endpoint;
                                if(Str(discovery,"issuer")!=Issuer||!Uri.TryCreate(Str(discovery,"revocation_endpoint"),UriKind.Absolute,out endpoint)||
                                    endpoint.GetLeftPart(UriPartial.Authority)!=Issuer || endpoint.UserInfo.Length!=0)break;
                                using(var post=new HttpRequestMessage(HttpMethod.Post,endpoint)) {
                                    post.Content=new FormUrlEncodedContent(new Dictionary<string,string>{{"token",record.RefreshToken},{"client_id",record.ClientId},{"token_type_hint","refresh_token"}});
                                    using(var response=await SendAsync(client,post,config,"disconnect",token).ConfigureAwait(false))revoked=response.StatusCode==HttpStatusCode.OK;
                                }
                            }
                        } catch(CodexOAuthException) { }
                        if(!revoked&&attempt==0)await Task.Delay(500,token).ConfigureAwait(false);
                    }
                }
                if(forget)store.Forget(provider.Id,id);
                else {ClearTokens(record);store.Save(record);}
                return revoked;
            }
        }
    }
}
