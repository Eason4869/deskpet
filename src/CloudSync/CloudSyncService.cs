using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    [DataContract]
    internal sealed class CloudSyncConnections
    {
        [DataMember] public List<CloudConnection> Profiles=new List<CloudConnection>();
        [DataMember] public string ActiveId;
        [DataMember] public bool Automatic;
        [DataMember] public string Device;
    }

    [DataContract]
    internal sealed class CloudSyncState
    {
        [DataMember] public string Workspace;
        [DataMember] public Dictionary<string,string> Baseline;
        [DataMember] public List<CloudSyncConflict> Conflicts=new List<CloudSyncConflict>();
        [DataMember] public Dictionary<string,string> Deferred=new Dictionary<string,string>();
        [DataMember] public Dictionary<string,string> Fallback=new Dictionary<string,string>();
        [DataMember] public long LastSuccess;
        [DataMember] public bool NeedsConfirmation;
        [DataMember] public CloudSyncIntent Intent;
    }

    [DataContract]
    internal sealed class CloudSyncIntent
    {
        [DataMember] public string Workspace;
        [DataMember] public string Digest;
        [DataMember] public string ExpectedETag;
        [DataMember] public Dictionary<string,string> ExpectedLocal;
        [DataMember] public Dictionary<string,string> Incoming;
        [DataMember] public Dictionary<string,string> Outgoing;
    }

    internal sealed class CloudSyncPreview
    {
        internal readonly CloudConnection Profile;
        internal readonly string ETag;
        internal readonly Dictionary<string,string> Local;
        internal readonly CloudSettingsDocument Remote;
        internal readonly int Differences;
        internal CloudSyncPreview(CloudConnection profile,string etag,Dictionary<string,string> local,CloudSettingsDocument remote)
        {
            Profile=profile;ETag=etag;Local=local;Remote=remote;
            Differences=remote==null?local.Count:local.Keys.Concat(remote.Fields.Keys).Distinct(StringComparer.Ordinal)
                .Count(key=>CloudSettingsProjection.Get(local,key)!=CloudSettingsProjection.Get(remote.Fields,key));
        }
    }

    internal sealed class CloudSyncService : IDisposable
    {
        readonly SettingsStore store;
        readonly PetSettings settings;
        readonly Func<bool> canApply;
        readonly Func<string,bool> available;
        readonly Func<Dictionary<string,string>,CancellationToken,Task> publish;
        readonly Action<PetSettings> prepare;
        readonly Func<CloudConnection,ICloudSettingsTransport> transport;
        readonly string directory;
        readonly string connectionsPath;
        CloudSyncConnections connections;
        readonly SemaphoreSlim roundGate=new SemaphoreSlim(1,1);
        CancellationTokenSource lifetime=new CancellationTokenSource();
        CloudSyncState current;
        bool syncing,disposed;
        int observedWrites;
        int generation, failures;
        DateTime lastTick=DateTime.UtcNow, nextPoll=DateTime.MinValue, scheduledWrite=DateTime.MaxValue, backoffUntil;
        SynchronizationContext context;
        bool watchingNetwork;
        internal event Action Changed;
        internal string Status { get; private set; }
        internal DateTime? LastSuccess
        {get{return current!=null&&current.LastSuccess>0&&current.LastSuccess<=DateTime.MaxValue.Ticks?(DateTime?)new DateTime(current.LastSuccess,DateTimeKind.Utc).ToLocalTime():null;}}
        internal IList<CloudConnection> Profiles {get{return connections.Profiles.AsReadOnly();}}
        internal CloudConnection Active {get{return connections.Profiles.Find(item=>item.Id==connections.ActiveId);}}
        internal bool Automatic {get{return connections.Automatic;}}
        internal bool Busy {get{return syncing;}}
        internal IList<CloudSyncConflict> Conflicts {get{return current==null||current.Conflicts==null?new List<CloudSyncConflict>().AsReadOnly():current.Conflicts.AsReadOnly();}}
        internal bool HasDeferred {get{return current!=null&&current.Deferred!=null&&current.Deferred.Any(item=>item.Value!=null);}}

        internal CloudSyncService(SettingsStore store,PetSettings settings,Func<bool> canApply,Func<string,bool> available,
            Func<Dictionary<string,string>,CancellationToken,Task> publish,Func<CloudConnection,ICloudSettingsTransport> transport=null,Action<PetSettings> prepare=null)
        {
            this.store=store;this.settings=settings;this.canApply=canApply;this.available=available;this.publish=publish;this.prepare=prepare;
            this.transport=transport??(config=>new CloudSettingsTransport(config));
            directory=Path.Combine(store.DirectoryPath,"cloud-sync");
            connectionsPath=Path.Combine(directory,"connections.json");
            try {
                connections=CloudSyncJson.Load<CloudSyncConnections>(connectionsPath);
                if(connections.Profiles==null)connections.Profiles=new List<CloudConnection>();
                if(Active!=null)current=LoadState(Active);
                Status=Active==null?"unconfigured":connections.Automatic?"waiting":"paused";
            } catch(IOException){
                connections=new CloudSyncConnections();
                Status="storage";
            } catch(UnauthorizedAccessException){
                connections=new CloudSyncConnections();
                Status="storage";
            }
            if(String.IsNullOrEmpty(connections.Device))connections.Device=Guid.NewGuid().ToString("N");
            observedWrites=store.CompletedSnapshotWrites;
        }

        CloudSyncState LoadState(CloudConnection profile)
        {
            var state=CloudSyncJson.Load<CloudSyncState>(StatePath(profile));
            if(state.Conflicts==null)state.Conflicts=new List<CloudSyncConflict>();
            if(state.Deferred==null)state.Deferred=new Dictionary<string,string>();
            if(state.Fallback==null)state.Fallback=new Dictionary<string,string>();
            if(state.Intent!=null&&(state.Intent.Outgoing==null||state.Intent.Incoming==null||state.Intent.ExpectedLocal==null))
                throw new CloudSyncException("format");
            return state;
        }
        string StatePath(CloudConnection profile){return Path.Combine(directory,profile.TargetKey()+".json");}

        internal void Tick()
        {
            if(disposed)return;
            if(!watchingNetwork){
                context=SynchronizationContext.Current;
                if(context!=null){
                    try{System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged+=NetworkAvailable;watchingNetwork=true;}
                    catch(System.Net.NetworkInformation.NetworkInformationException){}
                    catch(PlatformNotSupportedException){}
                }
            }
            var now=DateTime.UtcNow;
            if(now-lastTick>TimeSpan.FromSeconds(15)){nextPoll=now;backoffUntil=now;}
            lastTick=now;
            int revision=store.CompletedSnapshotWrites;
            if(revision!=observedWrites){observedWrites=revision;scheduledWrite=now.AddSeconds(3);}
            if(Active!=null&&Automatic&&!syncing&&now>=backoffUntil&&(now>=nextPoll||now>=scheduledWrite))RunScheduled();
        }
        void NetworkAvailable(object sender,System.Net.NetworkInformation.NetworkAvailabilityEventArgs change)
        {
            if(!change.IsAvailable||context==null)return;
            context.Post(_=>{if(!disposed){nextPoll=DateTime.MinValue;backoffUntil=DateTime.MinValue;Tick();}},null);
        }
        async void RunScheduled(){await SyncNowAsync(CancellationToken.None);}

        internal async Task<CloudSyncPreview> PrepareAsync(CloudConnection profile,CancellationToken token)
        {
            using(var backend=transport(profile)){
                await backend.ProbeAsync(token);
                var remote=await backend.ReadAsync(token);
                return new CloudSyncPreview(profile,remote==null?null:remote.ETag,ReadLocal(),remote==null?null:CloudSettingsDocument.Read(remote.Bytes));
            }
        }

        internal async Task ActivateAsync(CloudSyncPreview preview,bool automatic,bool useCloud,CancellationToken token)
        {
            if(preview==null||disposed)throw new CloudSyncException("configuration");
            int previousGeneration=generation;
            using(var backend=transport(preview.Profile)){
                var latest=await backend.ReadAsync(token);
                if((latest==null?null:latest.ETag)!=preview.ETag || !Same(preview.Local,ReadLocal()))throw new CloudSyncException("changed");
            }
            token.ThrowIfCancellationRequested();
            if(disposed||generation!=previousGeneration)throw new CloudSyncException("changed");
            ResetRound();
            await RunAsync(preview,useCloud,automatic,null,token);
        }

        void ConfirmConnection(CloudConnection profile,CloudSyncState state,bool automatic)
        {
            if(String.IsNullOrEmpty(state.Workspace)){
                state.NeedsConfirmation=true;
                CloudSyncJson.Save(StatePath(profile),state);
            }
            if(String.IsNullOrEmpty(profile.Id))profile.Id=Guid.NewGuid().ToString("N");
            profile.Tested=true;
            var next=new CloudSyncConnections{
                Device=connections.Device, Profiles=new List<CloudConnection>(connections.Profiles),
                ActiveId=profile.Id, Automatic=automatic
            };
            int index=next.Profiles.FindIndex(item=>item.Id==profile.Id);
            if(index>=0)next.Profiles[index]=profile;else next.Profiles.Add(profile);
            CloudSyncJson.Save(connectionsPath,next);
            connections=next;
            current=state;
        }

        internal void SetAutomatic(bool value)
        {
            if(Active==null||Automatic==value)return;
            var next=CopyConnections();
            next.Automatic=value;
            CloudSyncJson.Save(connectionsPath,next);
            connections=next;
            if(!value){ResetRound();SetStatus("paused");}else {nextPoll=DateTime.MinValue;SetStatus("waiting");}
        }

        internal void Remove(string id)
        {
            bool removingActive=Active!=null&&Active.Id==id;
            var next=CopyConnections();
            if(next.Profiles.RemoveAll(item=>item.Id==id)==0)return;
            if(removingActive){
                next.ActiveId=null;next.Automatic=false;
            }
            CloudSyncJson.Save(connectionsPath,next);
            connections=next;
            if(removingActive){ResetRound();current=null;}
            if(Active==null)SetStatus("unconfigured");else NotifyChanged();
        }

        CloudSyncConnections CopyConnections()
        {
            return new CloudSyncConnections {
                Device=connections.Device,ActiveId=connections.ActiveId,Automatic=connections.Automatic,
                Profiles=new List<CloudConnection>(connections.Profiles)
            };
        }

        void ResetRound()
        {
            generation++;
            lifetime.Cancel();lifetime.Dispose();lifetime=new CancellationTokenSource();
            syncing=false;nextPoll=DateTime.MinValue;scheduledWrite=DateTime.MaxValue;backoffUntil=DateTime.MinValue;failures=0;
        }

        internal Task SyncNowAsync(CancellationToken token)
        {return RunAsync(null,false,false,null,token);}
        internal Task ResolveAsync(Dictionary<string,bool> useCloud,CancellationToken token)
        {return RunAsync(null,false,false,useCloud,token);}

        Dictionary<string,string> ReadLocal()
        {return CloudSettingsProjection.Capture(store.ReadCloudSnapshot(settings));}

        async Task RunAsync(CloudSyncPreview preview,bool useCloud,bool automatic,Dictionary<string,bool> resolution,CancellationToken external)
        {
            var profile=preview==null?Active:preview.Profile;
            if(profile==null||disposed||syncing)return;
            int round=generation;
            syncing=true;
            scheduledWrite=DateTime.MaxValue;
            SetStatus("syncing");
            using(var linked=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token,external)){
                bool entered=false;
                try {
                    await roundGate.WaitAsync(linked.Token);
                    entered=true;
                    linked.Token.ThrowIfCancellationRequested();
                    Directory.CreateDirectory(directory);
                    using(var lease=new FileStream(Path.Combine(directory,"sync.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
                    using(var backend=transport(profile)){
                        for(int attempt=0;attempt<3;attempt++){
                            linked.Token.ThrowIfCancellationRequested();
                            if(await SyncRoundAsync(profile,backend,preview,useCloud,automatic,resolution,linked.Token)){
                                nextPoll=DateTime.UtcNow.AddSeconds(180+new Random().Next(-10,11));
                                failures=0;backoffUntil=DateTime.MinValue;
                                if(round==generation)SetStatus(Conflicts.Count>0?"conflict":HasDeferred?"pending":"synced");
                                return;
                            }
                            if(preview!=null||resolution!=null)throw new CloudSyncException("changed");
                        }
                        throw new CloudSyncException("retry");
                    }
                } catch(OperationCanceledException) {
                    if(round==generation&&!disposed)SetStatus("waiting");
                } catch(CloudSyncException e) {
                    if(round==generation&&!disposed){
                        failures=Math.Min(failures+1,6);
                        var delay=e.RetryAfter??TimeSpan.FromSeconds(e.Code=="locked"?3:Math.Min(180,5*(1<<failures)));
                        backoffUntil=DateTime.UtcNow.AddSeconds(Math.Max(2,Math.Min(3600,delay.TotalSeconds)));
                        nextPoll=backoffUntil;
                        SetStatus(e.Code);
                    }
                } catch(IOException){if(round==generation&&!disposed){nextPoll=DateTime.UtcNow.AddSeconds(15);SetStatus("storage");}}
                catch(UnauthorizedAccessException){if(round==generation&&!disposed){nextPoll=DateTime.UtcNow.AddMinutes(1);SetStatus("storage");}}
                finally{
                    if(entered)roundGate.Release();
                    if(round==generation){syncing=false;NotifyChanged();}
                }
            }
        }

        async Task<bool> SyncRoundAsync(CloudConnection profile,ICloudSettingsTransport backend,CloudSyncPreview preview,
            bool useCloud,bool automatic,Dictionary<string,bool> resolution,CancellationToken token)
        {
            var target=await backend.ReadAsync(token);
            token.ThrowIfCancellationRequested();
            string tag=target==null?null:target.ETag;
            if(preview!=null&&tag!=preview.ETag)throw new CloudSyncException("changed");
            var state=LoadState(profile);
            var remote=target==null?null:CloudSettingsDocument.Read(target.Bytes);
            if(preview!=null&&remote==null&&!String.IsNullOrEmpty(state.Workspace))state=new CloudSyncState();
            bool committedIntent=state.Intent!=null&&remote!=null&&state.Intent.Workspace==remote.Workspace&&state.Intent.Digest==Digest(target.Bytes);
            if(state.NeedsConfirmation&&preview==null&&!committedIntent)throw new CloudSyncException("changed");
            if(remote==null && !String.IsNullOrEmpty(state.Workspace))throw new CloudSyncException("missing");
            if(remote==null && preview==null && state.Intent==null)throw new CloudSyncException("missing");
            if(remote!=null&&!String.IsNullOrEmpty(state.Workspace)&&remote.Workspace!=state.Workspace)throw new CloudSyncException("workspace");
            var actual=ReadLocal();
            if(preview!=null&&!Same(preview.Local,actual))throw new CloudSyncException("changed");
            var local=new Dictionary<string,string>(actual,StringComparer.Ordinal);
            var baseline=state.Baseline??CloudSettingsProjection.Capture(new PetSettings());
            var remoteFields=remote==null?new Dictionary<string,string>():remote.Fields;
            if(committedIntent){
                foreach(var item in state.Intent.Outgoing){
                    if(item.Value==null)baseline.Remove(item.Key);else baseline[item.Key]=item.Value;
                }
                // The confirmed incoming value is still pending. Reconcile it against the local value that the user confirmed.
                foreach(string key in state.Intent.Incoming.Keys){
                    string expected=CloudSettingsProjection.Get(state.Intent.ExpectedLocal,key);
                    if(expected==null)baseline.Remove(key);else baseline[key]=expected;
                }
                state.Workspace=remote.Workspace;
            }
            foreach(var item in state.Deferred)
                if(CloudSettingsProjection.Get(local,item.Key)==CloudSettingsProjection.Get(state.Fallback,item.Key))
                    local[item.Key]=item.Value;
            CloudMergeResult merged=CloudSettingsMerge.Merge(baseline,local,remoteFields);
            if(remote==null)merged.Remote.Clear();
            if(remote==null){
                foreach(var item in local){merged.Remote[item.Key]=item.Value;merged.Baseline[item.Key]=item.Value;}
            }
            if(useCloud && remote!=null){
                foreach(var item in remoteFields){
                    merged.Remote[item.Key]=item.Value;
                    merged.Baseline[item.Key]=item.Value;
                    if(CloudSettingsProjection.Get(local,item.Key)!=item.Value)merged.LocalChanges[item.Key]=item.Value;
                }
                merged.Conflicts.Clear();
            }
            if(resolution!=null){
                foreach(var choice in resolution){
                    var conflict=merged.Conflicts.Find(item=>item.Key==choice.Key);
                    var shown=current==null?null:current.Conflicts.Find(item=>item.Key==choice.Key);
                    if(conflict==null||shown==null||shown.Local!=conflict.Local||shown.Remote!=conflict.Remote)throw new CloudSyncException("changed");
                    string selected=choice.Value?conflict.Remote:conflict.Local;
                    merged.Remote[conflict.Key]=selected;
                    merged.Baseline[conflict.Key]=selected;
                    if(choice.Value)merged.LocalChanges[conflict.Key]=selected;
                    merged.Conflicts.Remove(conflict);
                }
            }
            foreach(var item in state.Deferred){
                if(CloudSettingsProjection.Get(actual,item.Key)==CloudSettingsProjection.Get(state.Fallback,item.Key)&&
                    CloudSettingsProjection.Get(merged.Baseline,item.Key)==item.Value&&
                    !merged.Conflicts.Any(conflict=>conflict.Key==item.Key)&&!merged.LocalChanges.ContainsKey(item.Key))
                    merged.LocalChanges[item.Key]=item.Value;
            }
            var submitted=new CloudSettingsDocument{Workspace=remote==null?(state.Intent==null?Guid.NewGuid().ToString("N"):state.Intent.Workspace):remote.Workspace,Fields=merged.Remote,Device=connections.Device};
            byte[] payload=null;
            if(remote==null||!Same(merged.Remote,remoteFields)){
                payload=CloudSyncJson.Write(submitted);
                if(payload.Length>CloudSettingsDocument.MaximumBytes||submitted.Fields.Count>CloudSettingsDocument.MaximumFields)throw new CloudSyncException("format");
            }
            if(preview!=null)ConfirmConnection(profile,state,automatic);
            if(payload!=null){
                state.Intent=new CloudSyncIntent{Workspace=submitted.Workspace,Digest=Digest(payload),ExpectedETag=tag,ExpectedLocal=actual,
                    Incoming=merged.LocalChanges,Outgoing=merged.Remote.Where(item=>!merged.LocalChanges.ContainsKey(item.Key)&&CloudSettingsProjection.Get(remoteFields,item.Key)!=item.Value)
                        .ToDictionary(item=>item.Key,item=>item.Value,StringComparer.Ordinal)};
                CloudSyncJson.Save(StatePath(profile),state);
                if(!await backend.WriteAsync(payload,tag,token)){
                    state.Intent=null;
                    CloudSyncJson.Save(StatePath(profile),state);
                    return false;
                }
            }
            token.ThrowIfCancellationRequested();
            state.Workspace=submitted.Workspace;
            var applied=new Dictionary<string,string>(StringComparer.Ordinal);
            if(merged.LocalChanges.Count>0&&canApply()){
                applied=store.ApplyCloudSettings(settings,actual,merged.LocalChanges,available,prepare);
                string companion;
                merged.LocalChanges.TryGetValue("SelectedCompanionKey",out companion);
                var updates=new Dictionary<string,string>(applied,StringComparer.Ordinal);
                if(companion!=null&&available(companion)&&canApply()&&
                    CloudSettingsProjection.Get(ReadLocal(),"SelectedCompanionKey")==CloudSettingsProjection.Get(actual,"SelectedCompanionKey")&&
                    CloudSettingsProjection.Get(CloudSettingsProjection.Capture(settings),"SelectedCompanionKey")==CloudSettingsProjection.Get(actual,"SelectedCompanionKey"))
                    updates["SelectedCompanionKey"]=companion;
                if(updates.Count>0){
                    await publish(updates,token);
                    token.ThrowIfCancellationRequested();
                    if(companion!=null&&settings.SelectedCompanionKey==companion&&updates.ContainsKey("SelectedCompanionKey")&&
                        CloudSettingsProjection.Get(ReadLocal(),"SelectedCompanionKey")==companion)
                        applied["SelectedCompanionKey"]=companion;
                }
            }
            token.ThrowIfCancellationRequested();
            state.Deferred.Clear();state.Fallback.Clear();
            var latestLocal=merged.LocalChanges.Count>applied.Count?ReadLocal():actual;
            foreach(var item in merged.LocalChanges.Where(item=>!applied.ContainsKey(item.Key))){
                string latest=CloudSettingsProjection.Get(latestLocal,item.Key);
                if(latest!=CloudSettingsProjection.Get(actual,item.Key)){
                    if(latest==item.Value)continue;
                    string before;
                    if(baseline.TryGetValue(item.Key,out before))merged.Baseline[item.Key]=before;else merged.Baseline.Remove(item.Key);
                    merged.Conflicts.Add(new CloudSyncConflict{Key=item.Key,Local=latest,Remote=item.Value});
                    continue;
                }
                state.Deferred[item.Key]=item.Value;
                state.Fallback[item.Key]=CloudSettingsProjection.Get(actual,item.Key);
            }
            state.Conflicts=merged.Conflicts;
            state.Baseline=merged.Baseline;
            state.Intent=null;
            state.NeedsConfirmation=false;
            state.LastSuccess=DateTime.UtcNow.Ticks;
            CloudSyncJson.Save(StatePath(profile),state);
            current=state;
            return true;
        }

        static string Digest(byte[] bytes){return CloudSyncJson.Hash(Convert.ToBase64String(bytes));}
        internal static bool Same(Dictionary<string,string> first,Dictionary<string,string> second)
        {return first.Count==second.Count&&first.All(item=>second.ContainsKey(item.Key)&&second[item.Key]==item.Value);}
        void SetStatus(string value){Status=value;NotifyChanged();}
        void NotifyChanged(){var handler=Changed;if(handler!=null)handler();}
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            if(watchingNetwork)System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged-=NetworkAvailable;
            lifetime.Cancel();lifetime.Dispose();
        }
    }

    public sealed partial class SettingsStore
    {
        PetSettings ReadCloudSnapshotLocked(PetSettings initial)
        {
            if(!File.Exists(path))return Snapshot(initial);
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                var copy=(PetSettings)new DataContractJsonSerializer(typeof(PetSettings)).ReadObject(stream);
                if(copy==null)throw new CloudSyncException("storage");
                copy.Normalize();
                return copy;
            }
        }

        internal PetSettings ReadCloudSnapshot(PetSettings initial)
        {
            writes.Wait();
            try{return ReadCloudSnapshotLocked(initial);}
            catch(SerializationException){throw new CloudSyncException("storage");}
            finally{writes.Release();}
        }

        internal Dictionary<string,string> ApplyCloudSettings(PetSettings live,Dictionary<string,string> expected,
            Dictionary<string,string> changes,Func<string,bool> available,Action<PetSettings> prepare)
        {
            var applied=new Dictionary<string,string>(StringComparer.Ordinal);
            using(var publication=TryBeginExplicitSave()){
                if(publication==null)return applied;
                writes.Wait();
                try {
                    var candidate=ReadCloudSnapshotLocked(live);
                    var disk=CloudSettingsProjection.Capture(candidate);
                    var visible=CloudSettingsProjection.Capture(live);
                    foreach(var change in changes){
                        if(change.Key=="SelectedCompanionKey")continue;
                        string baseline=CloudSettingsProjection.Get(expected,change.Key);
                        if(CloudSettingsProjection.Get(disk,change.Key)==baseline&&CloudSettingsProjection.Get(visible,change.Key)==baseline&&
                            CloudSettingsProjection.Apply(candidate,change.Key,change.Value,available))
                            applied.Add(change.Key,change.Value);
                    }
                    if(applied.Count==0)return applied;
                    candidate.ActiveVoiceRecommendations=live.ActiveVoiceRecommendations;
                    bool refresh=prepare!=null&&CloudSettingsProjection.TouchesPersona(applied,candidate.SkinId);
                    if(refresh)prepare(candidate);
                    string previous=committedLanguage;
                    try {
                        if(applied.ContainsKey("UiLanguage"))committedLanguage=candidate.UiLanguage;
                        SaveSnapshot(candidate,Interlocked.Increment(ref writeState.Order));
                    } catch { committedLanguage=previous;throw; }
                    foreach(var item in applied){
                        CloudSettingsProjection.Apply(live,item.Key,item.Value,available);
                    }
                    if(refresh)prepare(live);
                    return applied;
                } catch(SerializationException){throw new CloudSyncException("storage");}
                finally{writes.Release();}
            }
        }
    }
}
