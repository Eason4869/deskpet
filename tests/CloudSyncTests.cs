using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu.Tests
{
    internal static class CloudSyncTests
    {
        static readonly CancellationToken NoCancellation=CancellationToken.None;

        internal static int Run()
        {
            ProjectionAndMerge();
            DavConditionalWrites().GetAwaiter().GetResult();
            DavRejectsIgnoredETags().GetAwaiter().GetResult();
            S3Signature();
            CoordinateDevices().GetAwaiter().GetResult();
            DeferredUpdateDoesNotOverrideConflict().GetAwaiter().GetResult();
            CancelledRoundCannotPublishCompanion().GetAwaiter().GetResult();
            RecoverConfirmedCloudChoice().GetAwaiter().GetResult();
            ConnectionWriteFailureKeepsActiveSettings().GetAwaiter().GetResult();
            return 0;
        }

        static void Check(bool condition,string description)
        {
            if(!condition)throw new Exception(description);
        }

        static void ProjectionAndMerge()
        {
            var local = new PetSettings { ThemeMode="dark", AgentWorkspace="SENSITIVE-PATH", DesktopObservationEnabled=true };
            local.Text.ApiKey="SENSITIVE-KEY";
            var snapshot=CloudSettingsProjection.Capture(local);
            Check(snapshot.ContainsKey("ThemeMode")&&!snapshot.ContainsKey("AgentWorkspace")&&
                !snapshot.ContainsKey("DesktopObservationEnabled")&&!snapshot.ContainsKey("Text"),
                "Cloud settings must use a portable whitelist.");
            var baseline=new Dictionary<string,string>{{"ThemeMode","light"},{"VoiceName","base"}};
            var remote=new Dictionary<string,string>{{"ThemeMode","light"},{"VoiceName","remote"}};
            var edited=new Dictionary<string,string>{{"ThemeMode","dark"},{"VoiceName","local"}};
            var merged=CloudSettingsMerge.Merge(baseline,edited,remote);
            Check(merged.Remote["ThemeMode"]=="dark"&&merged.Conflicts.Count==1&&merged.Remote["VoiceName"]=="remote",
                "Disjoint updates and conflicts must be independent.");
            Console.WriteLine("PASS: Cloud sync settings projection and three-way merge");
        }

        static CloudConnection DavProfile(string name)
        {
            return new CloudConnection {
                Label=name,Provider="nextcloud",Endpoint="https://example.test/cloud/remote.php/dav/files/user/",
                User="user",ProtectedSecret=CloudConnection.Protect("test-password"),Directory="sync folder/中文"
            };
        }

        static async Task DavConditionalWrites()
        {
            var handler=new ConditionalDav();
            using(var transport=new CloudSettingsTransport(DavProfile("Nextcloud"),handler)) {
                await transport.ProbeAsync(NoCancellation);
                Check(handler.DirectoryChecks==2&&handler.DirectoriesCreated==2&&handler.ProbesRemoved==1&&handler.Files.Count==0,
                    "WebDAV probing must create missing directory segments and remove its disposable object.");
                Check(handler.LastPutPath.StartsWith("/cloud/remote.php/dav/files/user/sync%20folder/%E4%B8%AD%E6%96%87/",StringComparison.Ordinal),
                    "WebDAV must preserve the server's base path and escape each directory segment.");
                var initial=Encoding.UTF8.GetBytes("first");
                var updated=Encoding.UTF8.GetBytes("other");
                Check(await transport.WriteAsync(initial,null,NoCancellation),"conditional creation failed");
                var first=await transport.ReadAsync(NoCancellation);
                Check(first.Bytes.SequenceEqual(initial)&&CloudSettingsTransport.Strong(first.ETag),"initial read must preserve bytes and a strong ETag");
                Check(!await transport.WriteAsync(updated,null,NoCancellation),"a duplicate conditional creation must be rejected");
                Check(await transport.WriteAsync(updated,first.ETag,NoCancellation),"the current ETag must admit a conditional update");
                Check(!await transport.WriteAsync(initial,first.ETag,NoCancellation),"a stale ETag must reject a write");
                var latest=await transport.ReadAsync(NoCancellation);
                Check(latest.ETag!=first.ETag&&latest.Bytes.SequenceEqual(updated),"the stale write must leave the winning bytes and ETag intact");
            }
            Console.WriteLine("PASS: WebDAV directory and conditional write semantics");
        }

        static async Task DavRejectsIgnoredETags()
        {
            var handler=new ConditionalDav{IgnoreStaleMatch=true};
            using(var transport=new CloudSettingsTransport(DavProfile("Ignores If-Match"),handler)) {
                try {
                    await transport.ProbeAsync(NoCancellation);
                    throw new Exception("a server ignoring stale If-Match passed the probe");
                } catch(CloudSyncException error) {
                    Check(error.Code=="etag","an unsafe provider must report an ETag capability error");
                }
                Check(handler.StaleMatchesSeen==1&&handler.ProbesRemoved==1&&handler.Files.Count==0,
                    "a failed ETag probe must still remove its disposable object");
            }
            Console.WriteLine("PASS: WebDAV refuses a server ignoring stale If-Match");
        }

        static void S3Signature()
        {
            // AWS S3's documented GET Object example, adapted to retrieve the whole object.
            // The expected signature was calculated separately with Python hashlib and hmac.
            using(var request=new HttpRequestMessage(HttpMethod.Get,"https://examplebucket.s3.amazonaws.com/test.txt")) {
                var clock=new DateTime(2013,5,24,0,0,0,DateTimeKind.Utc);
                CloudS3Signature.Sign(request,"AKIAIOSFODNN7EXAMPLE","wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY","",
                    "us-east-1",new byte[0],clock);
                string auth=request.Headers.GetValues("Authorization").Single();
                Check(auth.StartsWith("AWS4-HMAC-SHA256 Credential=AKIAIOSFODNN7EXAMPLE/20130524/us-east-1/s3/aws4_request,",StringComparison.Ordinal)&&
                    auth.Contains("SignedHeaders=host;x-amz-content-sha256;x-amz-date")&&
                    auth.EndsWith("Signature=df548e2ce037944d03f3e68682813b093763996d597cf890ca3d9037fd231eb4",StringComparison.Ordinal),
                    "S3 SigV4 canonical request and signature must match the independent AWS fixture");
                Check(request.Headers.GetValues("x-amz-date").Single()=="20130524T000000Z","S3 timestamp must use UTC and the AWS basic format");
            }
            Console.WriteLine("PASS: S3 SigV4 signing matches fixed AWS example credentials and UTC time");
        }

        static async Task CoordinateDevices()
        {
            string directory=Path.Combine(Path.GetTempPath(),"DeskPet-CloudSync-"+Guid.NewGuid().ToString("N"));
            var cloud=new SharedCloud();
            try {
                var firstSettings=new PetSettings{ThemeMode="light",AgentWorkspace="first-local-folder"};
                var secondSettings=new PetSettings{ThemeMode="light",AgentWorkspace="second-local-folder"};
                var firstStore=new SettingsStore(Path.Combine(directory,"first","settings.json"));
                var secondStore=new SettingsStore(Path.Combine(directory,"second","settings.json"));
                firstStore.Save(firstSettings);
                secondStore.Save(secondSettings);
                using(var first=Client(firstStore,firstSettings,cloud))
                using(var second=Client(secondStore,secondSettings,cloud)) {
                    var fresh=await first.PrepareAsync(DavProfile("First"),NoCancellation);
                    Check(fresh.Remote==null&&cloud.Document==null,"preview must not create the real remote document");
                    await first.ActivateAsync(fresh,false,false,NoCancellation);
                    var existing=await second.PrepareAsync(DavProfile("Second"),NoCancellation);
                    await second.ActivateAsync(existing,false,true,NoCancellation);
                    Check(first.Status=="synced"&&second.Status=="synced","both devices must establish a baseline");

                    firstSettings.ChatArtworkOpacity=38;
                    secondSettings.PlainTextEditor=!secondSettings.PlainTextEditor;
                    firstStore.Save(firstSettings);
                    secondStore.Save(secondSettings);
                    await first.SyncNowAsync(NoCancellation);
                    await second.SyncNowAsync(NoCancellation);
                    await first.SyncNowAsync(NoCancellation);
                    Check(secondSettings.ChatArtworkOpacity==38&&firstSettings.PlainTextEditor==secondSettings.PlainTextEditor,
                        "independent local changes must converge on both devices");
                    Check(firstSettings.AgentWorkspace=="first-local-folder"&&secondSettings.AgentWorkspace=="second-local-folder",
                        "portable updates must leave per-device agent directories alone");

                    firstSettings.ThemeMode="dark";
                    secondSettings.ThemeMode="system";
                    firstStore.Save(firstSettings);
                    secondStore.Save(secondSettings);
                    await first.SyncNowAsync(NoCancellation);
                    await second.SyncNowAsync(NoCancellation);
                    var conflict=second.Conflicts.Single();
                    Check(second.Status=="conflict"&&conflict.Key=="ThemeMode"&&conflict.Local=="system"&&conflict.Remote=="dark"&&secondSettings.ThemeMode=="system",
                        "same-field edits must retain both versions and expose the conflict");
                    var keepCloud=new Dictionary<string,bool>{{"ThemeMode",true}};
                    await second.ResolveAsync(keepCloud,NoCancellation);
                    Check(second.Status=="synced"&&second.Conflicts.Count==0&&secondSettings.ThemeMode=="dark",
                        "choosing the presented cloud value must apply it and clear the conflict");

                    firstSettings.ThemeMode="light";
                    secondSettings.ThemeMode="system";
                    firstStore.Save(firstSettings);
                    secondStore.Save(secondSettings);
                    await first.SyncNowAsync(NoCancellation);
                    await second.SyncNowAsync(NoCancellation);
                    Check(second.Status=="conflict","the second pair of edits must create another conflict");
                    cloud.Update("ThemeMode","dark");
                    await second.ResolveAsync(keepCloud,NoCancellation);
                    Check(second.Status=="changed"&&secondSettings.ThemeMode=="system"&&cloud.Document.Fields["ThemeMode"]=="dark",
                        "a stale conflict selection must neither apply nor write the newly changed field");
                    await second.SyncNowAsync(NoCancellation);
                    await first.SyncNowAsync(NoCancellation);

                    secondSettings.SendOnEnter=!secondSettings.SendOnEnter;
                    secondStore.Save(secondSettings);
                    cloud.OnNextConditionalWrite=()=>cloud.Update("ChatArtworkOpacity","57");
                    await second.SyncNowAsync(NoCancellation);
                    Check(cloud.RejectedWrites==1&&second.Status=="synced"&&secondSettings.ChatArtworkOpacity==57&&
                        cloud.Document.Fields["SendOnEnter"]==(secondSettings.SendOnEnter?"true":"false"),
                        "a compare-and-swap collision must refetch and merge both later edits before retrying");

                    var preview=await first.PrepareAsync(DavProfile("Changed preview"),NoCancellation);
                    cloud.Update("ChatArtworkOpacity","61");
                    try {
                        await first.ActivateAsync(preview,false,true,NoCancellation);
                        throw new Exception("stale connection preview was accepted");
                    } catch(CloudSyncException error) {
                        Check(error.Code=="changed"&&first.Active.Label=="First","a stale preview must preserve the existing connection");
                    }

                    var confirmed=await first.PrepareAsync(DavProfile("Concurrent local edit"),NoCancellation);
                    int activationReads=0;
                    cloud.OnRead=()=>{
                        if(++activationReads!=2)return;
                        cloud.OnRead=null;
                        firstSettings.ChatArtworkOpacity=72;
                        firstStore.Save(firstSettings);
                    };
                    await first.ActivateAsync(confirmed,false,true,NoCancellation);
                    Check(first.Status=="changed"&&first.Active.Label=="First"&&firstSettings.ChatArtworkOpacity==72&&
                        cloud.Document.Fields["ChatArtworkOpacity"]=="61",
                        "a stale confirmation must preserve the prior connection and both settings versions");
                    await first.SyncNowAsync(NoCancellation);
                    Check(first.Status=="conflict"&&first.Conflicts.Any(item=>item.Key=="ChatArtworkOpacity"),
                        "a stale confirmation must not block normal sync on the prior connection");

                    cloud.Remove();
                    await second.SyncNowAsync(NoCancellation);
                    Check(second.Status=="missing"&&cloud.Document==null,"removing an existing remote file must not recreate it automatically");
                }
            } finally {
                if(Directory.Exists(directory))Directory.Delete(directory,true);
            }
            Console.WriteLine("PASS: Two-device merge, conflict resolution, stale preview, conditional retry, and remote deletion");
        }

        static async Task DeferredUpdateDoesNotOverrideConflict()
        {
            string directory=Path.Combine(Path.GetTempPath(),"DeskPet-CloudSync-"+Guid.NewGuid().ToString("N"));
            var cloud=new SharedCloud();
            bool secondCanApply=true;
            try {
                var firstSettings=new PetSettings{ThemeMode="light"};
                var secondSettings=new PetSettings{ThemeMode="light"};
                var firstStore=new SettingsStore(Path.Combine(directory,"first","settings.json"));
                var secondStore=new SettingsStore(Path.Combine(directory,"second","settings.json"));
                firstStore.Save(firstSettings);
                secondStore.Save(secondSettings);
                using(var first=Client(firstStore,firstSettings,cloud))
                using(var second=Client(secondStore,secondSettings,cloud,()=>secondCanApply)) {
                    await first.ActivateAsync(await first.PrepareAsync(DavProfile("First"),NoCancellation),false,false,NoCancellation);
                    await second.ActivateAsync(await second.PrepareAsync(DavProfile("Second"),NoCancellation),false,true,NoCancellation);

                    secondCanApply=false;
                    firstSettings.ThemeMode="dark";
                    firstStore.Save(firstSettings);
                    await first.SyncNowAsync(NoCancellation);
                    await second.SyncNowAsync(NoCancellation);
                    Check(second.Status=="pending"&&second.HasDeferred&&secondSettings.ThemeMode=="light",
                        "a blocked cloud preference must remain deferred until local settings can be updated");

                    secondSettings.ThemeMode="system";
                    secondStore.Save(secondSettings);
                    firstSettings.ThemeMode="light";
                    firstStore.Save(firstSettings);
                    await first.SyncNowAsync(NoCancellation);
                    secondCanApply=true;
                    await second.SyncNowAsync(NoCancellation);
                    var conflict=second.Conflicts.Single();
                    Check(second.Status=="conflict"&&conflict.Key=="ThemeMode"&&conflict.Local=="system"&&conflict.Remote=="light"&&
                        secondSettings.ThemeMode=="system"&&cloud.Document.Fields["ThemeMode"]=="light",
                        "an older deferred cloud preference must leave both newer versions intact");
                }
            } finally {
                if(Directory.Exists(directory))Directory.Delete(directory,true);
            }
            Console.WriteLine("PASS: Deferred cloud preference preserves newer local and cloud edits");
        }

        static async Task CancelledRoundCannotPublishCompanion()
        {
            string directory=Path.Combine(Path.GetTempPath(),"DeskPet-CloudSync-"+Guid.NewGuid().ToString("N"));
            var cloud=new SharedCloud();
            var entered=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var prepared=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var settings=new PetSettings{SelectedCompanionKey="official:e-bao"};
            var store=new SettingsStore(Path.Combine(directory,"settings.json"));
            store.Save(settings);
            try {
                using(var cancel=new CancellationTokenSource())
                using(var sync=new CloudSyncService(store,settings,()=>true,_=>true,async (changes,token)=>{
                    entered.TrySetResult(true);
                    await prepared.Task;
                    token.ThrowIfCancellationRequested();
                    settings.SelectedCompanionKey=changes["SelectedCompanionKey"];
                },_=>cloud.Open())){
                    await sync.ActivateAsync(await sync.PrepareAsync(DavProfile("Device"),NoCancellation),false,false,NoCancellation);
                    cloud.Update("SelectedCompanionKey","official:dafeiyu");
                    var round=sync.SyncNowAsync(cancel.Token);
                    Check(await Task.WhenAny(entered.Task,round)==entered.Task,"the sync round must reach companion preparation");
                    cancel.Cancel();
                    prepared.SetResult(true);
                    await round;
                    Check(settings.SelectedCompanionKey=="official:e-bao","a cancelled round must not publish its prepared companion");
                    await sync.SyncNowAsync(NoCancellation);
                    Check(sync.HasDeferred&&cloud.Document.Fields["SelectedCompanionKey"]=="official:dafeiyu",
                        "a companion changed in the UI can remain pending until its selection is saved");
                    store.Save(settings);
                    await sync.SyncNowAsync(NoCancellation);
                    Check(!sync.HasDeferred&&settings.SelectedCompanionKey=="official:dafeiyu","a durably applied companion must settle the pending change");
                }
            } finally {
                if(Directory.Exists(directory))Directory.Delete(directory,true);
            }
            Console.WriteLine("PASS: Cancelled cloud round keeps the prior companion");
        }

        static async Task RecoverConfirmedCloudChoice()
        {
            string directory=Path.Combine(Path.GetTempPath(),"DeskPet-CloudSync-"+Guid.NewGuid().ToString("N"));
            var cloud=new SharedCloud();
            try {
                var hostSettings=new PetSettings{ThemeMode="dark"};
                var hostStore=new SettingsStore(Path.Combine(directory,"host","settings.json"));
                hostStore.Save(hostSettings);
                using(var host=Client(hostStore,hostSettings,cloud))
                    await host.ActivateAsync(await host.PrepareAsync(DavProfile("Host"),NoCancellation),false,false,NoCancellation);

                foreach(bool changedAfterWrite in new[]{false,true}){
                    string device=changedAfterWrite?"edited":"unchanged";
                    var settings=new PetSettings{ThemeMode="light"};
                    settings.PersonaOverrides[device]="An independently edited persona.";
                    var store=new SettingsStore(Path.Combine(directory,device,"settings.json"));
                    store.Save(settings);
                    using(var joining=Client(store,settings,cloud)){
                        var preview=await joining.PrepareAsync(DavProfile(device),NoCancellation);
                        cloud.LoseNextWriteResponse=true;
                        await joining.ActivateAsync(preview,false,true,NoCancellation);
                        Check(joining.Status=="offline"&&settings.ThemeMode=="light"&&cloud.Document.Fields["persona/"+device]==settings.PersonaOverrides[device],
                            "the remote write must succeed before the local client loses its response");
                    }
                    if(changedAfterWrite){
                        settings.ThemeMode="system";
                        store.Save(settings);
                    }
                    var reopened=store.Load();
                    using(var recovered=Client(store,reopened,cloud)){
                        await recovered.SyncNowAsync(NoCancellation);
                        if(changedAfterWrite)
                            Check(recovered.Conflicts.Any(item=>item.Key=="ThemeMode"&&item.Local=="system"&&item.Remote=="dark")&&reopened.ThemeMode=="system",
                                "recovery must retain a later local edit even if it equals the initial default");
                        else
                            Check(recovered.Conflicts.All(item=>item.Key!="ThemeMode")&&reopened.ThemeMode=="dark",
                                "recovery must finish applying the confirmed cloud choice after a lost response");
                    }
                }
            } finally {
                if(Directory.Exists(directory))Directory.Delete(directory,true);
            }
            Console.WriteLine("PASS: Recovery applies confirmed cloud settings and protects subsequent local edits");
        }

        static CloudSyncService Client(SettingsStore store,PetSettings settings,SharedCloud cloud,Func<bool> canApply=null)
        {
            return new CloudSyncService(store,settings,canApply??(()=>true),_=>true,(_,token)=>Task.FromResult(0),_=>cloud.Open());
        }

        static async Task ConnectionWriteFailureKeepsActiveSettings()
        {
            string directory=Path.Combine(Path.GetTempPath(),"DeskPet-CloudSync-"+Guid.NewGuid().ToString("N"));
            try
            {
                var settings=new PetSettings();
                var store=new SettingsStore(Path.Combine(directory,"settings.json"));
                store.Save(settings);
                using(var client=Client(store,settings,new SharedCloud()))
                {
                    await client.ActivateAsync(await client.PrepareAsync(DavProfile("Active"),NoCancellation),true,false,NoCancellation);
                    var active=client.Active;
                    Check(active!=null&&client.Automatic,"the starting connection is active and automatic");
                    string syncDirectory=Path.Combine(store.DirectoryPath,"cloud-sync");
                    string savedDirectory=syncDirectory+".saved";
                    Directory.Move(syncDirectory,savedDirectory);
                    File.WriteAllText(syncDirectory,"");
                    try
                    {
                        bool saveFailed=false;
                        try{client.SetAutomatic(false);}catch(IOException){saveFailed=true;}
                        Check(saveFailed&&client.Automatic,"a failed automatic setting write leaves the active sync configuration in use");
                        saveFailed=false;
                        try{client.Remove(active.Id);}catch(IOException){saveFailed=true;}
                        Check(saveFailed&&client.Active==active&&client.Automatic&&client.Profiles.Count==1,
                            "a failed removal keeps the active profile and automatic setting");
                    }
                    finally
                    {
                        File.Delete(syncDirectory);
                        Directory.Move(savedDirectory,syncDirectory);
                    }
                    var persisted=CloudSyncJson.Load<CloudSyncConnections>(Path.Combine(syncDirectory,"connections.json"));
                    Check(persisted.Automatic&&persisted.ActiveId==active.Id&&persisted.Profiles.Count==1,
                        "failed writes preserve the stored active connection");
                }
            }
            finally {if(Directory.Exists(directory))Directory.Delete(directory,true);}
            Console.WriteLine("PASS: Failed connection writes keep the active sync configuration");
        }

        sealed class ConditionalDav : HttpMessageHandler
        {
            internal readonly Dictionary<string,CloudRemote> Files=new Dictionary<string,CloudRemote>();
            internal bool IgnoreStaleMatch;
            internal int DirectoryChecks,DirectoriesCreated,ProbesRemoved,StaleMatchesSeen;
            internal string LastPutPath;
            int revision;

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                string path=request.RequestUri.AbsolutePath;
                Check(request.Headers.Authorization!=null&&request.Headers.Authorization.Scheme=="Basic","WebDAV requires Basic authorization in this fixture");
                Check(request.Headers.GetValues("Accept-Encoding").Single()=="identity","ETag reads must disable transformed content");
                switch(request.Method.Method){
                    case "PROPFIND":
                        DirectoryChecks++;
                        Check(request.Headers.GetValues("Depth").Single()=="0","directory existence must be checked with PROPFIND Depth: 0");
                        return new HttpResponseMessage(HttpStatusCode.NotFound);
                    case "MKCOL":
                        DirectoriesCreated++;
                        return new HttpResponseMessage(HttpStatusCode.Created);
                    case "DELETE":
                        Check(path.Contains("deskpet-sync-test-"),"probe cleanup must never delete the real remote settings");
                        if(Files.Remove(path))ProbesRemoved++;
                        return new HttpResponseMessage(HttpStatusCode.NoContent);
                    case "GET":
                        CloudRemote existing;
                        if(!Files.TryGetValue(path,out existing))return new HttpResponseMessage(HttpStatusCode.NotFound);
                        var read=new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(existing.Bytes)};
                        read.Headers.ETag=new EntityTagHeaderValue(existing.ETag);
                        return read;
                    case "PUT":
                        LastPutPath=path;
                        bool create=request.Headers.IfNoneMatch.Any(tag=>tag.Tag=="*");
                        string match=request.Headers.IfMatch.Select(tag=>tag.ToString()).SingleOrDefault();
                        Check(create!=(match!=null),"WebDAV writes must send exactly one of If-None-Match: * or a strong If-Match");
                        CloudRemote current;
                        bool exists=Files.TryGetValue(path,out current);
                        if(create&&exists)return new HttpResponseMessage(HttpStatusCode.PreconditionFailed);
                        if(!create&&(!exists||current.ETag!=match)){
                            StaleMatchesSeen++;
                            if(!IgnoreStaleMatch)return new HttpResponseMessage(HttpStatusCode.PreconditionFailed);
                        }
                        Files[path]=new CloudRemote(ETag(++revision),await request.Content.ReadAsByteArrayAsync());
                        return new HttpResponseMessage(exists?HttpStatusCode.NoContent:HttpStatusCode.Created);
                    default: throw new Exception("unexpected HTTP request "+request.Method);
                }
            }
        }

        static string ETag(int revision)
        {
            return "\"rev-"+revision.ToString(CultureInfo.InvariantCulture)+"\"";
        }

        sealed class SharedCloud
        {
            CloudRemote current;
            int revision;
            internal int RejectedWrites {get;private set;}
            internal Action OnNextConditionalWrite;
            internal Action OnRead;
            internal bool LoseNextWriteResponse;
            internal CloudSettingsDocument Document {get{return current==null?null:CloudSettingsDocument.Read(current.Bytes);}}
            internal ICloudSettingsTransport Open() {return new ClientTransport(this);}
            internal void Remove(){current=null;}

            internal void Update(string key,string value)
            {
                var document=Document;
                document.Fields[key]=value;
                current=new CloudRemote(ETag(++revision),CloudSyncJson.Write(document));
            }

            sealed class ClientTransport : ICloudSettingsTransport
            {
                readonly SharedCloud cloud;
                internal ClientTransport(SharedCloud cloud){this.cloud=cloud;}
                public Task ProbeAsync(CancellationToken token){token.ThrowIfCancellationRequested();return Task.FromResult(0);}
                public Task<CloudRemote> ReadAsync(CancellationToken token)
                {
                    token.ThrowIfCancellationRequested();
                    var onRead=cloud.OnRead;
                    if(onRead!=null)onRead();
                    return Task.FromResult(cloud.current);
                }
                public Task<bool> WriteAsync(byte[] content,string expectedETag,CancellationToken token)
                {
                    token.ThrowIfCancellationRequested();
                    if(expectedETag!=null&&cloud.OnNextConditionalWrite!=null){
                        var otherWrite=cloud.OnNextConditionalWrite;
                        cloud.OnNextConditionalWrite=null;
                        otherWrite();
                    }
                    if((cloud.current==null?null:cloud.current.ETag)!=expectedETag){
                        cloud.RejectedWrites++;
                        return Task.FromResult(false);
                    }
                    cloud.current=new CloudRemote(ETag(++cloud.revision),content);
                    if(cloud.LoseNextWriteResponse){
                        cloud.LoseNextWriteResponse=false;
                        throw new CloudSyncException("offline");
                    }
                    return Task.FromResult(true);
                }
                public void Dispose(){}
            }
        }
    }
}
