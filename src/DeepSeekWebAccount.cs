using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Dafeiyu
{
    internal sealed class DeepSeekWebReply
    {
        internal string Text, ProfileId, Topic;
    }

    internal sealed class DeepSeekWebAccount : IDisposable
    {
        private static readonly SemaphoreSlim Generation=new SemaphoreSlim(1,1);
        private static readonly TimeSpan InitializationTimeout=TimeSpan.FromSeconds(18);
        private static readonly TimeSpan PageTimeout=TimeSpan.FromSeconds(14);
        private static readonly TimeSpan ScriptTimeout=TimeSpan.FromSeconds(6);
        private static readonly TimeSpan ReplyTimeout=TimeSpan.FromMinutes(3);
        private const string Site=DeepSeekWebPage.Origin+"/";
        private readonly Dispatcher dispatcher;
        private readonly string root;
        private readonly CancellationTokenSource shutdown=new CancellationTokenSource();
        private readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=512*1024};
        private Browser browser;
        private Task<Browser> initialization;
        private Task<bool> signIn;
        private Task<bool> titleHomeLoad;
        private Task<DeepSeekWebReply> generation;
        private Task websiteObserver;
        private Task retiredProfileCleanup;
        private bool retiredProfileCleanupQueued;
        private CancellationTokenSource signInCancellation;
        private CancellationTokenSource generationCancellation;
        private string profileId, mappingId, uncertainId, uncertainTopic;
        private volatile bool connected, busy;
        private bool disposed, disconnecting, identityLost, identityWriteFailed;
        private readonly Func<bool> enabled;

        internal DeepSeekWebAccount(string dataRoot,Func<bool> enabled=null)
        {
            dispatcher=Dispatcher.CurrentDispatcher;
            this.enabled=enabled;
            string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if(String.IsNullOrEmpty(local))throw new InvalidOperationException();
            // The selected data directory namespaces the profile, but the profile is outside DeskPet data exports.
            string key=CodexOAuthStore.Digest(Path.GetFullPath(dataRoot).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar).ToUpperInvariant());
            root=Path.Combine(local,"DafeiyuDeskPet","deepseek-web",key.Substring(0,24));
        }

        internal bool Connected {get{return connected;}}
        internal bool Busy {get{return busy;}}
        internal event Action Changed;
        internal void RequireEnabled()
        {
            if(enabled!=null&&!enabled())throw new ApiException(TextResources.Get("deepSeekWeb.disabled"));
        }

        internal Task<bool> EnsureSignedInAsync(Window owner)
        { return Dispatch(()=>EnsureCoreAsync(owner)); }

        internal Task OpenWebsiteAsync(Window owner)
        { return Dispatch(()=>OpenWebsiteCoreAsync(owner)); }

        internal Task DisconnectAsync()
        { return Dispatch(DisconnectCoreAsync); }

        internal Task<DeepSeekWebReply> SendAsync(string profileId,string topic,string prompt,Action<string> snapshot,
            CancellationToken token,Action<string,string> bind=null)
        { return Dispatch(()=>BeginSendAsync(profileId,topic,prompt,snapshot,token,bind)); }

        internal Task<string> ReadTopicTitleAsync(string profileId,string topic)
        { return Dispatch(()=>ReadTopicTitleCoreAsync(profileId,topic)); }

        internal void RequireCurrentTopicProfile(string requestedProfile)
        {
            if(!String.Equals(requestedProfile,GetMappingId(),StringComparison.Ordinal))
                throw new ApiException(TextResources.Get("deepSeekWeb.newTopic"));
        }

        private Task<T> Dispatch<T>(Func<Task<T>> action)
        { return dispatcher.CheckAccess()?action():dispatcher.InvokeAsync(action).Task.Unwrap(); }

        private Task Dispatch(Func<Task> action)
        { return dispatcher.CheckAccess()?action():dispatcher.InvokeAsync(action).Task.Unwrap(); }

        private static ApiException Notice(string key)
        {
            switch(key)
            {
                case "busy": return new ApiException(TextResources.Get("deepSeekWeb.busy"));
                case "textOnly": return new ApiException(TextResources.Get("deepSeekWeb.textOnly"));
                case "unconfirmed": return new ApiException(TextResources.Get("deepSeekWeb.unconfirmed"));
                default: return new ApiException(TextResources.Get("deepSeekWeb.unavailable"));
            }
        }

        private void ChangedState()
        { var changed=Changed;if(changed!=null)changed(); }

        private void SetConnected(bool value)
        { if(connected!=value){connected=value;ChangedState();} }

        private void CheckAvailable()
        {
            if(disposed)throw Notice("unavailable");
            if(disconnecting)throw Notice("busy");
        }

        private void CheckProfileAvailable()
        {
            CheckAvailable();
            if(File.Exists(Marker("retiring-profile-id")))
            {
                try { CompleteProfileRotation(); }
                catch(Exception error){if(!BrowserFailure(error))throw;throw Notice("unavailable");}
            }
            if(identityWriteFailed)throw Notice("unavailable");
        }

        private Task<bool> EnsureCoreAsync(Window owner)
        {
            RequireEnabled();
            CheckProfileAvailable();
            if(busy)throw Notice("busy");
            ScheduleRetiredProfileCleanup();
            if(signIn==null || signIn.IsCompleted)signIn=SignInCoreAsync(owner);
            return signIn;
        }

        private async Task<bool> SignInCoreAsync(Window owner)
        {
            using(var cancel=CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token))
            {
                signInCancellation=cancel;
                Browser page=null;
                SignInProgress progress=null;
                Action closed=()=>cancel.Cancel();
                EventHandler ownerClosed=(sender,args)=>cancel.Cancel();
                try
                {
                    if(owner!=null)owner.Closed+=ownerClosed;
                    if(!connected && (browser==null || !browser.UserVisible))
                    {
                        progress=new SignInProgress(owner,closed);
                        progress.Show();
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        cancel.Token.ThrowIfCancellationRequested();
                    }
                    if(titleHomeLoad!=null)await WithinAsync(titleHomeLoad,InitializationTimeout+PageTimeout,cancel.Token);
                    page=await GetBrowserAsync(cancel.Token);
                    page.Dismissed+=closed;
                    if(!page.HasNavigated)await page.NavigateAsync(Site,cancel.Token);
                    if(await WaitForChatAsync(page,null,TimeSpan.FromSeconds(2),cancel.Token,stopAtSignIn:true))
                    {
                        cancel.Token.ThrowIfCancellationRequested();
                        page.Hide(owner);
                        SetConnected(true);
                        return true;
                    }
                    SetConnected(false);
                    if(progress!=null)progress.Dismiss();
                    page.Show(owner,topmost:true);
                    if(!page.OnOfficialSite)await page.NavigateAsync(Site,cancel.Token);
                    if(!await WaitForChatAsync(page,null,TimeSpan.FromMinutes(8),cancel.Token))return false;
                    cancel.Token.ThrowIfCancellationRequested();
                    page.Hide(owner);
                    SetConnected(true);
                    return true;
                }
                catch(OperationCanceledException) { return false; }
                catch(Exception error)
                {
                    if(!(error is ApiException) && !BrowserFailure(error))throw;
                    SetConnected(false);
                    throw Notice("unavailable");
                }
                finally
                {
                    if(progress!=null)progress.Dismiss();
                    if(owner!=null)owner.Closed-=ownerClosed;
                    if(page!=null){page.Dismissed-=closed;page.Hide(owner);}
                    if(ReferenceEquals(signInCancellation,cancel))signInCancellation=null;
                }
            }
        }

        private async Task OpenWebsiteCoreAsync(Window owner)
        {
            CheckProfileAvailable();
            if(busy)throw Notice("busy");
            ScheduleRetiredProfileCleanup();
            try
            {
                if(titleHomeLoad!=null)await WithinAsync(titleHomeLoad,InitializationTimeout+PageTimeout,shutdown.Token);
                var page=await GetBrowserAsync(shutdown.Token);
                if(busy || disconnecting)throw Notice("busy");
                page.Show(owner);
                if(!page.HasNavigated || !page.OnOfficialSite)await page.NavigateAsync(Site,shutdown.Token);
                if(websiteObserver==null || websiteObserver.IsCompleted)websiteObserver=ObserveWebsiteAsync(page);
            }
            catch(Exception error)
            {
                if(!BrowserFailure(error))throw;
                throw Notice("unavailable");
            }
        }

        private async Task<string> ReadTopicTitleCoreAsync(string requestedProfile,string topic)
        {
            if(String.IsNullOrEmpty(requestedProfile) || !DeepSeekWebPage.IsTopic(topic) || disposed || disconnecting)return "";
            try
            {
                CheckProfileAvailable();
                if(requestedProfile!=GetMappingId())return "";
                if(browser==null || !browser.HasNavigated)
                {
                    if((signIn!=null && !signIn.IsCompleted) || busy)return "";
                    if(titleHomeLoad==null || titleHomeLoad.IsCompleted)titleHomeLoad=LoadTitleHomeAsync();
                    if(!await titleHomeLoad)return "";
                }
                var page=browser;
                var clock=Stopwatch.StartNew();
                do
                {
                    if(page==null || !page.OnOfficialSite || disconnecting || requestedProfile!=GetMappingId())return "";
                    var title=json.Deserialize<string>(await ScriptAsync(page,"title("+json.Serialize(topic)+")",shutdown.Token));
                    if(disconnecting || disposed || requestedProfile!=GetMappingId())return "";
                    if(!String.IsNullOrWhiteSpace(title))return title;
                    await Task.Delay(300,shutdown.Token);
                }
                while(clock.Elapsed<TimeSpan.FromSeconds(3));
            }
            catch(Exception error)
            {
                if(!(error is ApiException) && !(error is OperationCanceledException) && !BrowserFailure(error))throw;
            }
            return "";
        }

        private async Task<bool> LoadTitleHomeAsync()
        {
            try
            {
                var page=await GetBrowserAsync(shutdown.Token);
                if(disconnecting || disposed)return false;
                if(!page.HasNavigated)await page.NavigateAsync(Site,shutdown.Token);
                return true;
            }
            catch(Exception error)
            {
                if(!(error is ApiException) && !(error is OperationCanceledException) && !BrowserFailure(error))throw;
                return false;
            }
        }

        private async Task ObserveWebsiteAsync(Browser page)
        {
            try
            {
                while(!shutdown.IsCancellationRequested && ReferenceEquals(browser,page) && page.UserVisible && !busy && !disconnecting)
                {
                    var reading=await ReadProbeAsync(page,shutdown.Token);
                    if(!ReferenceEquals(browser,page) || disconnecting)return;
                    if(reading!=null && reading.signedIn && uncertainId!=null && !reading.busy && reading.path==page.CurrentPath)
                    {
                        var turn=json.Deserialize<Reading>(await ScriptAsync(page,"read("+json.Serialize(uncertainId)+")",shutdown.Token));
                        if(reading.path==page.CurrentPath)
                        {
                            bool confirmedTurn=IsCurrentTopic(page,turn) && turn.valid && turn.settled;
                            bool inspectedTopic=reading.path==uncertainTopic && reading.hasHistory && (turn==null || !turn.valid);
                            // The user can navigate or reload the official site to dismiss an abandoned browser turn.
                            bool replacedPage=turn!=null && !turn.tracked &&
                                ((DeepSeekWebPage.IsFresh(reading.path) && !reading.hasHistory) ||
                                    (uncertainTopic==null && DeepSeekWebPage.IsTopic(reading.path) && reading.hasHistory));
                            if(confirmedTurn || inspectedTopic || replacedPage){uncertainId=null;uncertainTopic=null;}
                        }
                    }
                    await Task.Delay(700,shutdown.Token);
                }
            }
            catch(Exception error)
            {
                if(!BrowserFailure(error) && !(error is OperationCanceledException))throw;
                if(!disposed && !disconnecting && !busy && ReferenceEquals(browser,page))SetConnected(false);
            }
        }

        private Task<DeepSeekWebReply> BeginSendAsync(string requestedProfile,string topic,string prompt,Action<string> snapshot,
            CancellationToken token,Action<string,string> bind)
        {
            RequireEnabled();
            CheckProfileAvailable();
            if(generation!=null && !generation.IsCompleted)throw Notice("busy");
            generation=RunSendAsync(requestedProfile,topic,prompt,snapshot,token,bind);
            return generation;
        }

        private async Task<DeepSeekWebReply> RunSendAsync(string requestedProfile,string topic,string prompt,Action<string> snapshot,
            CancellationToken token,Action<string,string> bind)
        {
            using(var cancel=CancellationTokenSource.CreateLinkedTokenSource(token,shutdown.Token))
            {
                generationCancellation=cancel;
                try { return await SendCoreAsync(requestedProfile,topic,prompt,snapshot,cancel.Token,bind); }
                finally { if(ReferenceEquals(generationCancellation,cancel))generationCancellation=null; }
            }
        }

        private async Task<DeepSeekWebReply> SendCoreAsync(string requestedProfile,string topic,string prompt,Action<string> snapshot,
            CancellationToken token,Action<string,string> bind)
        {
            token.ThrowIfCancellationRequested();
            bool fresh=String.IsNullOrEmpty(requestedProfile) && String.IsNullOrEmpty(topic);
            if(!fresh && (String.IsNullOrEmpty(requestedProfile) || !DeepSeekWebPage.IsTopic(topic)))throw Notice("unconfirmed");
            if(String.IsNullOrWhiteSpace(prompt) || prompt.Length>DeepSeekWebTurn.MaxPromptLength)throw Notice("textOnly");
            if(uncertainId!=null)throw Notice("unconfirmed");
            if(!connected)throw Notice("unavailable");
            if(!fresh)RequireCurrentTopicProfile(requestedProfile);
            if((signIn!=null && !signIn.IsCompleted) || !Generation.Wait(0))throw Notice("busy");

            busy=true;
            uncertainTopic=fresh?null:topic;
            Browser page=null;
            string id=Guid.NewGuid().ToString("N");
            bool dispatched=false;
            try
            {
                ChangedState();
                Exception failure;
                try
                {
                    page=await GetBrowserAsync(token);
                    var previous=await ReadProbeAsync(page,token);
                    if(previous!=null && previous.busy)throw Notice("busy");
                    if(!connected)throw Notice("unavailable");
                    page.Hide();
                    if(fresh || page.CurrentPath!=topic)await page.NavigateAsync(fresh?Site:DeepSeekWebPage.Origin+topic,token);
                    if(!await WaitForChatAsync(page,fresh?"":topic,PageTimeout,token))
                        throw Notice(fresh?"unavailable":"unconfirmed");

                    token.ThrowIfCancellationRequested();
                    RequireEnabled();
                    dispatched=true;
                    string result=json.Deserialize<string>(await ScriptAsync(page,"start("+json.Serialize(id)+","+
                        json.Serialize(fresh?"":topic)+","+json.Serialize(prompt)+")",token));
                    if(result!="sent")
                    {
                        dispatched=result!="busy" && result!="unavailable" && result!="wrong-topic" && result!="draft";
                        if(result=="busy")throw Notice("busy");
                        if(result=="unavailable")throw Notice("unavailable");
                        throw Notice("unconfirmed");
                    }
                    return await ReadReplyAsync(page,id,topic,snapshot,token,bind);
                }
                catch(Exception error)
                {
                    if(!BrowserFailure(error) && !(error is OperationCanceledException) && !(error is ApiException))throw;
                    failure=error;
                }
                return await FinishFailedSendAsync(page,id,dispatched,failure,token);
            }
            finally { ReleaseGeneration(); }
        }

        private async Task<DeepSeekWebReply> FinishFailedSendAsync(Browser page,string id,bool dispatched,Exception error,CancellationToken token)
        {
            if(token.IsCancellationRequested || shutdown.IsCancellationRequested)
            {
                if(dispatched && !await TryStopAsync(page,id))
                {
                    uncertainId=id;
                    throw Notice("unconfirmed");
                }
                throw new OperationCanceledException(token.IsCancellationRequested?token:shutdown.Token);
            }
            if(dispatched)uncertainId=id;
            if(error is ApiException)throw error;
            throw Notice(dispatched?"unconfirmed":"unavailable");
        }

        private void ReleaseGeneration()
        {
            busy=false;
            Generation.Release();
            ChangedState();
        }

        private async Task<DeepSeekWebReply> ReadReplyAsync(Browser page,string id,string expected,Action<string> snapshot,
            CancellationToken token,Action<string,string> bind)
        {
            string text="";
            string topic=expected??"";
            bool generating=false;
            var clock=Stopwatch.StartNew();
            var lastChange=clock.Elapsed;
            while(clock.Elapsed<ReplyTimeout)
            {
                await Task.Delay(230,token);
                var reading=json.Deserialize<Reading>(await ScriptAsync(page,"read("+json.Serialize(id)+")",token));
                bool currentTopic=IsCurrentTopic(page,reading);
                if(currentTopic && (topic.Length==0 || reading.topic==topic))uncertainTopic=reading.topic;
                if(reading==null || !reading.valid)
                {
                    if(reading!=null && reading.signedOut)RecordSignedOut();
                    break;
                }
                generating|=reading.busy;
                if(currentTopic)
                {
                    if(topic.Length!=0 && reading.topic!=topic)break;
                    topic=reading.topic;
                    string current=reading.text??"";
                    if(current.Length>50000)break;
                    if(bind!=null && current.Trim().Length>0)
                    {
                        token.ThrowIfCancellationRequested();
                        bind(GetMappingId(),topic);
                        bind=null;
                    }
                    if(current!=text)
                    {
                        text=current;
                        lastChange=clock.Elapsed;
                        if(snapshot!=null)snapshot(text);
                    }
                    if(text.Trim().Length>0 && !reading.busy && (generating || reading.finished) &&
                        clock.Elapsed-lastChange>=TimeSpan.FromMilliseconds(700))
                    {
                        token.ThrowIfCancellationRequested();
                        return new DeepSeekWebReply{Text=text,ProfileId=GetMappingId(),Topic=topic};
                    }
                }
                if(!generating && text.Length==0 && clock.Elapsed>TimeSpan.FromSeconds(25))break;
            }
            throw Notice("unconfirmed");
        }

        private static bool IsCurrentTopic(Browser page,Reading reading)
        { return reading!=null && reading.tracked && DeepSeekWebPage.IsTopic(reading.topic) && page.CurrentPath==reading.topic; }

        private async Task<bool> TryStopAsync(Browser page,string id)
        {
            if(page==null)return false;
            using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            {
                try
                {
                    bool clicked=false;
                    do
                    {
                        var turn=json.Deserialize<Reading>(await ScriptAsync(page,"read("+json.Serialize(id)+")",timeout.Token));
                        if(turn==null || !turn.tracked || turn.signedOut)return false;
                        if(IsCurrentTopic(page,turn))
                        {
                            if(uncertainTopic!=null && uncertainTopic!=turn.topic)return false;
                            uncertainTopic=turn.topic;
                            if(turn.valid && turn.busy && !clicked)
                                clicked=json.Deserialize<bool?>(await ScriptAsync(page,"stop("+json.Serialize(id)+")",timeout.Token))==true;
                            else if(turn.valid && !turn.busy && (clicked || turn.settled))
                            {
                                var probe=await ReadProbeAsync(page,timeout.Token);
                                if(probe!=null && probe.signedIn && !probe.busy && probe.path==turn.topic && page.CurrentPath==turn.topic)
                                    return true;
                            }
                        }
                        else if(uncertainTopic!=null && uncertainTopic!=page.CurrentPath)return false;
                        await Task.Delay(220,timeout.Token);
                    }
                    while(!timeout.IsCancellationRequested);
                }
                catch(Exception error)
                {
                    if(!(error is OperationCanceledException) && !BrowserFailure(error))throw;
                }
            }
            return false;
        }

        private async Task<Reading> ReadProbeAsync(Browser page,CancellationToken token)
        {
            if(!page.OnOfficialSite)return null;
            var result=json.Deserialize<Reading>(await ScriptAsync(page,"probe()",token));
            if(disposed || !ReferenceEquals(browser,page))return null;
            if(disconnecting)return result;
            if(result!=null && result.signedOut)RecordSignedOut();
            else if(result!=null && result.signedIn && result.path==page.CurrentPath)
            {
                if(identityWriteFailed)throw Notice("unavailable");
                identityLost=false;
                SetConnected(true);
            }
            return result;
        }

        private async Task<bool> WaitForChatAsync(Browser page,string requiredPath,TimeSpan timeout,CancellationToken token,bool stopAtSignIn=false)
        {
            var clock=Stopwatch.StartNew();
            do
            {
                token.ThrowIfCancellationRequested();
                var reading=await ReadProbeAsync(page,token);
                if(stopAtSignIn && reading!=null && reading.signedOut)return false;
                if(reading!=null && reading.signedIn && reading.path==page.CurrentPath &&
                    (requiredPath==null || (requiredPath==""?DeepSeekWebPage.IsFresh(reading.path):
                        reading.path==requiredPath && reading.hasHistory)))return true;
                if(clock.Elapsed>=timeout)return false;
                await Task.Delay(250,token);
            }
            while(clock.Elapsed<timeout);
            return false;
        }

        private Task<string> ScriptAsync(Browser page,string command,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return WithinAsync(page.ExecuteAsync(DeepSeekWebPage.Invoke(command)),ScriptTimeout,token);
        }

        private async Task<Browser> GetBrowserAsync(CancellationToken token)
        {
            if(initialization==null || initialization.IsFaulted || initialization.IsCanceled || browser.IsDisposed)
            {
                WebPreviewRuntime.Ensure();
                browser=CreateBrowser(ProfilePath(GetProfileId()));
                browser.SignedOut+=RecordSignedOut;
                initialization=InitializeAsync(browser);
            }
            return await WithinAsync(initialization,InitializationTimeout,token);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Browser CreateBrowser(string profile) { return new Browser(profile); }

        private static async Task<Browser> InitializeAsync(Browser page)
        {
            try { await WithinAsync(page.InitializeAsync(),InitializationTimeout,CancellationToken.None);return page; }
            catch { page.Dispose();throw; }
        }

        private static async Task<T> WithinAsync<T>(Task<T> task,TimeSpan timeout,CancellationToken token)
        {
            using(var wait=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                if(await Task.WhenAny(task,Task.Delay(timeout,wait.Token))!=task)
                {
                    ObserveFault(task);
                    token.ThrowIfCancellationRequested();
                    throw new TimeoutException();
                }
                wait.Cancel();
                token.ThrowIfCancellationRequested();
                return await task;
            }
        }

        private static void ObserveFault(Task task)
        {
            task.ContinueWith(failed=>GC.KeepAlive(failed.Exception),CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        }

        private string GetProfileId()
        {
            if(profileId!=null)return profileId;
            return profileId=ReadMarker("profile-id")??WriteMarker("profile-id",Guid.NewGuid().ToString("N"));
        }

        private string GetMappingId()
        { return mappingId??(mappingId=ReadMarker("mapping-id")??GetProfileId()); }

        private string Marker(string name) { return Path.Combine(root,name); }

        private string ReadMarker(string name)
        {
            string marker=Marker(name);
            Guid id;
            return File.Exists(marker) && new FileInfo(marker).Length==32 &&
                Guid.TryParseExact(File.ReadAllText(marker),"N",out id)?id.ToString("N"):null;
        }

        private string WriteMarker(string name,string id)
        {
            Directory.CreateDirectory(root);
            string staging=Marker(name+"."+Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                File.WriteAllText(staging,id);
                AtomicFile.Commit(staging,Marker(name));
                return id;
            }
            finally { if(File.Exists(staging))File.Delete(staging); }
        }

        private string ProfilePath(string id) { return Path.Combine(root,"profile-"+id); }

        private void RecordSignedOut()
        {
            if(disposed || disconnecting)return;
            if(!identityLost)
            {
                try
                {
                    mappingId=WriteMarker("mapping-id",Guid.NewGuid().ToString("N"));
                    identityLost=true;
                    identityWriteFailed=false;
                }
                catch(Exception error)
                {
                    if(!BrowserFailure(error))throw;
                    identityWriteFailed=true;
                }
            }
            SetConnected(false);
        }

        private async Task DisconnectCoreAsync()
        {
            CheckAvailable();
            disconnecting=true;
            try
            {
                if(generationCancellation!=null)generationCancellation.Cancel();
                if(generation!=null && !generation.IsCompleted)
                    try { await generation; }
                    catch(OperationCanceledException) {}
                    catch(ApiException) {}
                if(signInCancellation!=null)signInCancellation.Cancel();
                if(signIn!=null && !signIn.IsCompleted)try{await signIn;}catch(ApiException){}
                if(titleHomeLoad!=null && !titleHomeLoad.IsCompleted)await titleHomeLoad;
                if(initialization!=null && !initialization.IsCompleted)
                    try { await WithinAsync(initialization,InitializationTimeout,shutdown.Token); }
                    catch(Exception error) { if(!BrowserFailure(error))throw; }
                string current=GetProfileId();
                string retiring=ReadMarker("retiring-profile-id");
                if(retiring==null)retiring=WriteMarker("retiring-profile-id",current);
                if(retiring==current && browser!=null && browser.Ready)
                {
                    try { await WithinAsync(browser.ClearDataAsync(),ScriptTimeout,shutdown.Token); }
                    catch(Exception error) { if(!BrowserFailure(error))throw; }
                }
                CompleteProfileRotation();
                ScheduleRetiredProfileCleanup();
            }
            catch(Exception error)
            {
                if(!BrowserFailure(error))throw;
                throw Notice("unavailable");
            }
            finally { disconnecting=false;ChangedState(); }
        }

        private const string CleanupMarkerPrefix="cleanup-profile-";

        private void CompleteProfileRotation()
        {
            string retiring=ReadMarker("retiring-profile-id");
            if(retiring==null)throw new IOException();
            CloseBrowser();
            // Persist cleanup first so a restart can finish the rotation without reopening the old profile.
            WriteMarker(CleanupMarkerPrefix+retiring,retiring);
            if(GetProfileId()==retiring)profileId=WriteMarker("profile-id",Guid.NewGuid().ToString("N"));
            File.Delete(Marker("mapping-id"));
            mappingId=null;
            identityLost=false;
            identityWriteFailed=false;
            uncertainId=null;
            uncertainTopic=null;
            File.Delete(Marker("retiring-profile-id"));
            SetConnected(false);
        }

        private void CloseBrowser()
        {
            var page=browser;
            browser=null;
            initialization=null;
            websiteObserver=null;
            if(page==null)return;
            page.SignedOut-=RecordSignedOut;
            page.Dispose();
        }

        private void ScheduleRetiredProfileCleanup()
        {
            if(retiredProfileCleanupQueued)return;
            if(retiredProfileCleanup!=null && !retiredProfileCleanup.IsCompleted)
            {
                // A new request can arrive after this pass has used its last retry.
                retiredProfileCleanupQueued=true;
                ObserveFault(ResumeRetiredProfileCleanupAsync(retiredProfileCleanup));
                return;
            }
            var pending=new List<string>();
            try
            {
                if(!Directory.Exists(root))return;
                string active=ReadMarker("profile-id");
                if(active==null)return;
                foreach(string marker in Directory.EnumerateFiles(root,CleanupMarkerPrefix+"*"))
                {
                    string name=Path.GetFileName(marker);
                    Guid id;
                    if(!Guid.TryParseExact(name.Substring(CleanupMarkerPrefix.Length),"N",out id))continue;
                    string retired=id.ToString("N");
                    if(retired!=active && ReadMarker(name)==retired)pending.Add(retired);
                }
            }
            catch(Exception error) { if(!BrowserFailure(error))throw;return; }
            if(pending.Count==0)return;
            retiredProfileCleanup=Task.Run(()=>{
                foreach(string retired in pending)
                {
                    try
                    {
                        if(DeleteProfile(ProfilePath(retired)))File.Delete(Marker(CleanupMarkerPrefix+retired));
                    }
                    catch(Exception error){if(!BrowserFailure(error))throw;}
                }
            });
            ObserveFault(retiredProfileCleanup);
        }

        private async Task ResumeRetiredProfileCleanupAsync(Task previous)
        {
            try { await previous.ConfigureAwait(false); }
            finally
            {
                if(!dispatcher.HasShutdownStarted)
                    ObserveFault(dispatcher.InvokeAsync(()=>{
                        retiredProfileCleanupQueued=false;
                        if(!disposed)ScheduleRetiredProfileCleanup();
                    },DispatcherPriority.Background).Task);
            }
        }

        private bool DeleteProfile(string profile)
        {
            if(!String.Equals(Path.GetDirectoryName(Path.GetFullPath(profile)),root,StringComparison.OrdinalIgnoreCase))return false;
            for(int attempt=0;attempt<8;attempt++)
            {
                try
                {
                    if(!Directory.Exists(profile))return true;
                    for(var entry=new DirectoryInfo(profile);entry!=null;entry=entry.Parent)
                        if((entry.Attributes & FileAttributes.ReparsePoint)!=0)return false;
                    if(ContainsLinks(profile))return false;
                    Directory.Delete(profile,true);
                    return true;
                }
                catch(Exception error) { if(!BrowserFailure(error))throw;Thread.Sleep(175); }
            }
            return false;
        }

        private static bool ContainsLinks(string directory)
        {
            foreach(string path in Directory.EnumerateFileSystemEntries(directory))
            {
                FileAttributes attributes=File.GetAttributes(path);
                if((attributes & FileAttributes.ReparsePoint)!=0 ||
                    ((attributes & FileAttributes.Directory)!=0 && ContainsLinks(path)))return true;
            }
            return false;
        }

        private static bool BrowserFailure(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is SecurityException ||
                error is InvalidOperationException || error is ArgumentException || error is NotSupportedException ||
                error is TimeoutException || error is COMException || error is DllNotFoundException ||
                error is TypeInitializationException || error.GetType().FullName=="Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException";
        }

        public void Dispose()
        {
            if(!dispatcher.CheckAccess() && !dispatcher.HasShutdownStarted){dispatcher.Invoke(new Action(Dispose));return;}
            if(disposed)return;
            disposed=true;
            shutdown.Cancel();
            CloseBrowser();
            connected=false;
        }

        private sealed class Reading
        {
            public bool valid {get;set;}
            public bool tracked {get;set;}
            public bool signedIn {get;set;}
            public bool signedOut {get;set;}
            public bool hasHistory {get;set;}
            public string path {get;set;}
            public string topic {get;set;}
            public string text {get;set;}
            public bool busy {get;set;}
            public bool finished {get;set;}
            public bool settled {get;set;}
        }

        internal sealed class SignInProgress : Window
        {
            private bool closed, completed;

            internal SignInProgress(Window owner,Action cancel)
            {
                Name="DeepSeekWebConnectingWindow";
                Width=390;
                SizeToContent=SizeToContent.Height;
                ShowActivated=false;
                Topmost=true;
                WindowStartupLocation=WindowStartupLocation.CenterScreen;
                if(owner!=null && owner.IsLoaded && owner.IsVisible)Owner=owner;
                LocalizedUi.Set(this,"Title",()=>TextResources.Get("deepSeekWeb.connecting"));
                var indicator=new ProgressBar{Name="DeepSeekWebConnectingProgress",IsIndeterminate=true,Height=6,
                    Foreground=Ui.Blue,Background=Ui.Pale,BorderThickness=new Thickness(0),Margin=new Thickness(0,0,0,4)};
                DialogUi.ApplyTitled(this,indicator);
                Closed+=delegate{closed=true;if(!completed)cancel();};
            }

            internal void Dismiss()
            {
                if(closed)return;
                completed=true;
                Close();
            }
        }

        private sealed class Browser : IDisposable
        {
            private readonly string path;
            private readonly Window window;
            private readonly WebView2 web;
            private Window visibleOwner;
            private bool disposed;
            internal event Action Dismissed;
            internal event Action SignedOut;
            internal bool HasNavigated {get;private set;}
            internal bool UserVisible {get;private set;}
            internal bool Ready {get{return !disposed && web.CoreWebView2!=null;}}
            internal bool IsDisposed {get{return disposed;}}
            internal string CurrentPath {get{return Ready?DeepSeekWebPage.Path(web.CoreWebView2.Source):null;}}
            internal bool OnOfficialSite
            {
                get { Uri address;return Ready && Uri.TryCreate(web.CoreWebView2.Source,UriKind.Absolute,out address) && DeepSeekWebPage.IsOfficial(address); }
            }

            internal Browser(string path)
            {
                this.path=path;
                web=new WebView2();
                window=new Window{Width=960,Height=720,
                    Content=web,ShowInTaskbar=false,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,
                    Left=SystemParameters.VirtualScreenLeft-1000,Top=SystemParameters.VirtualScreenTop};
                window.Closing+=OnClosing;
                window.Closed+=delegate{if(!disposed){disposed=true;UserVisible=false;web.Dispose();var dismissed=Dismissed;if(dismissed!=null)dismissed();}};
            }

            internal async Task<bool> InitializeAsync()
            {
                window.Show();
                WebPreviewRuntime.ConfigureNativeLoader();
                var options=new CoreWebView2EnvironmentOptions{AllowSingleSignOnUsingOSPrimaryAccount=false,AreBrowserExtensionsEnabled=false,
                    AdditionalBrowserArguments="--disable-sync --no-first-run --no-default-browser-check"};
                var environment=await CoreWebView2Environment.CreateAsync(null,path,options);
                if(disposed)throw new ObjectDisposedException("DeepSeekWebBrowser");
                await web.EnsureCoreWebView2Async(environment);
                if(disposed)throw new ObjectDisposedException("DeepSeekWebBrowser");
                var core=web.CoreWebView2;
                core.Settings.AreHostObjectsAllowed=false;
                core.Settings.IsWebMessageEnabled=false;
                core.Settings.AreDevToolsEnabled=false;
                core.Settings.AreDefaultContextMenusEnabled=false;
                core.Settings.IsStatusBarEnabled=false;
                core.PermissionRequested+=delegate(object sender,CoreWebView2PermissionRequestedEventArgs args){args.State=CoreWebView2PermissionState.Deny;};
                core.DownloadStarting+=delegate(object sender,CoreWebView2DownloadStartingEventArgs args){args.Cancel=true;args.Handled=true;};
                core.LaunchingExternalUriScheme+=delegate(object sender,CoreWebView2LaunchingExternalUriSchemeEventArgs args){args.Cancel=true;};
                core.NavigationStarting+=delegate(object sender,CoreWebView2NavigationStartingEventArgs args)
                {
                    Uri uri;
                    if(!Uri.TryCreate(args.Uri,UriKind.Absolute,out uri) ||
                        !(DeepSeekWebPage.IsOfficial(uri) || (UserVisible && IsSignInHost(uri))))args.Cancel=true;
                };
                core.SourceChanged+=delegate
                {
                    Uri uri;
                    if(Uri.TryCreate(core.Source,UriKind.Absolute,out uri) && DeepSeekWebPage.IsOfficial(uri) &&
                        DeepSeekWebPage.IsSignIn(uri.AbsolutePath))
                    {
                        var changed=SignedOut;
                        if(changed!=null)changed();
                    }
                };
                core.NewWindowRequested+=delegate(object sender,CoreWebView2NewWindowRequestedEventArgs args)
                {
                    Uri uri;
                    args.Handled=true;
                    if(!args.IsUserInitiated || !UserVisible || !Uri.TryCreate(args.Uri,UriKind.Absolute,out uri))return;
                    if(DeepSeekWebPage.IsOfficial(uri))core.Navigate(uri.AbsoluteUri);
                    else if(IsSignInHost(uri))args.Handled=false;
                };
                return true;
            }

            internal async Task NavigateAsync(string address,CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                var core=web.CoreWebView2;
                var completed=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                ulong? navigationId=null;
                EventHandler<CoreWebView2NavigationStartingEventArgs> starting=(sender,args)=>
                { if(!navigationId.HasValue && args.Uri==address)navigationId=args.NavigationId; };
                EventHandler<CoreWebView2NavigationCompletedEventArgs> finished=(sender,args)=>
                { if(navigationId==args.NavigationId)completed.TrySetResult(args.IsSuccess); };
                core.NavigationStarting+=starting;
                core.NavigationCompleted+=finished;
                try
                {
                    core.Navigate(address);
                    if(!await WithinAsync(completed.Task,PageTimeout,token))throw new IOException();
                    HasNavigated=true;
                }
                finally { core.NavigationStarting-=starting;core.NavigationCompleted-=finished; }
            }

            internal Task<string> ExecuteAsync(string script)
            { return web.CoreWebView2.ExecuteScriptAsync(script); }

            internal async Task<bool> ClearDataAsync()
            { await web.CoreWebView2.Profile.ClearBrowsingDataAsync();return true; }

            internal void Show(Window owner,bool topmost=false)
            {
                if(topmost)window.Topmost=true;
                if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
                if(!UserVisible)
                {
                    window.Title=TextResources.Get("deepSeekWeb.signIn");
                    UserVisible=true;
                    Place(owner);
                }
                visibleOwner=owner;
                if(window.Activate())web.Focus();
            }

            private void Place(Window owner)
            {
                var ownerHandle=owner!=null && owner.IsVisible?new WindowInteropHelper(owner).Handle:IntPtr.Zero;
                var area=ownerHandle==IntPtr.Zero?DesktopInterop.WorkArea(DesktopInterop.Cursor()):DesktopInterop.WorkArea(ownerHandle);
                var anchor=ownerHandle==IntPtr.Zero?area:DesktopInterop.Bounds(ownerHandle);
                var source=PresentationSource.FromVisual(ownerHandle==IntPtr.Zero?window:owner);
                double scale=source==null || source.CompositionTarget==null?1:source.CompositionTarget.TransformToDevice.M11;
                window.Width=Math.Min(960,area.Width/scale);
                window.Height=Math.Min(720,area.Height/scale);
                double width=window.Width*scale,height=window.Height*scale;
                DesktopInterop.Move(new WindowInteropHelper(window).Handle,PetMath.ClampPosition(
                    anchor.Left+(anchor.Width-width)/2,anchor.Top+(anchor.Height-height)/2,width,height,area));
            }

            internal void Hide(Window restoreOwner=null)
            {
                if(disposed)return;
                restoreOwner=restoreOwner??visibleOwner;
                visibleOwner=null;
                bool restore=window.IsActive && restoreOwner!=null && restoreOwner.IsVisible;
                UserVisible=false;
                window.Topmost=false;
                // Keep WebView2 rendering after dismissing the popup. Hiding the native
                // window makes the site defer rendering the new conversation.
                window.Title=String.Empty;
                window.Left=SystemParameters.VirtualScreenLeft-window.Width-40;
                window.Top=SystemParameters.VirtualScreenTop;
                window.WindowState=WindowState.Normal;
                if(restore)restoreOwner.Activate();
            }

            private void OnClosing(object sender,CancelEventArgs args)
            {
                if(disposed || window.Dispatcher.HasShutdownStarted)return;
                args.Cancel=true;
                Hide();
                var dismissed=Dismissed;
                if(dismissed!=null)dismissed();
            }

            private static bool IsSignInHost(Uri uri)
            {
                return uri.Scheme==Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length==0 &&
                    (uri.IdnHost=="accounts.google.com" || uri.IdnHost=="appleid.apple.com");
            }

            public void Dispose()
            {
                if(disposed)return;
                disposed=true;
                UserVisible=false;
                try { web.Dispose(); }
                finally { if(!window.Dispatcher.HasShutdownStarted)window.Close(); }
            }
        }
    }
}
