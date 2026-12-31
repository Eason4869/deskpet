using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    public enum ConversationStage { Idle, Recording, Recognizing, Thinking, Speaking }
    internal enum WorkAttention { None, Approval, Answer }

    internal sealed class DeepSeekWebTurn
    {
        internal const int MaxPromptLength = 8000;
        internal readonly string Text, Persona;
        private readonly LanguageSelection language;

        internal DeepSeekWebTurn(string text,string persona,LanguageSelection language)
        { Text=text;Persona=persona;this.language=language; }

        internal string ForSite(string previousFingerprint,out string fingerprint)
        {
            fingerprint=previousFingerprint;
            if(String.IsNullOrWhiteSpace(Persona))return Text;

            string currentFingerprint;
            using(var sha=SHA256.Create())
                currentFingerprint=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Persona))).Replace("-","").ToLowerInvariant();
            if(currentFingerprint==previousFingerprint)return Text;

            string prompt=Persona+"\n\n"+TextResources.Get("deepSeekWeb.personaSuffix",language)+"\n"+Text;
            if(prompt.Length>MaxPromptLength)throw new ApiException(TextResources.Get("deepSeekWeb.personaMessageTooLong",language));
            fingerprint=currentFingerprint;
            return prompt;
        }
    }

    public sealed partial class ConversationSession : IDisposable
    {
        string inputDraft="";
        internal string InputDraft {get{return inputDraft;}set{value=value??"";if(inputDraft==value)return;inputDraft=value;if(draftStore!=null&&draftPersistence())draftStore.Set(draftScope,value);var changed=InputDraftChanged;if(changed!=null)changed();}}
        internal event Action InputDraftChanged;
        ComposerDraftStore draftStore;string draftScope;Func<bool> draftPersistence;
        readonly Dictionary<string,string> memoryDrafts=new Dictionary<string,string>();
        internal void BindDraft(ComposerDraftStore store,string scope,Func<bool> enabled)
        {
            if(draftStore!=null){memoryDrafts[draftScope]=inputDraft;draftStore.Flush();draftStore.WarningChanged-=OnWarningChanged;}
            draftStore=store;draftScope=scope;draftPersistence=enabled??(()=>true);
            string remembered;inputDraft=draftPersistence()?store.Get(scope):memoryDrafts.TryGetValue(scope,out remembered)?remembered:"";store.WarningChanged+=OnWarningChanged;
            var changed=InputDraftChanged;if(changed!=null)changed();
        }
        internal void FinishDraft()
        {
            if(draftStore==null)return;
            draftStore.Set(draftScope,"");draftStore.Flush();draftStore.WarningChanged-=OnWarningChanged;draftStore=null;
        }
        internal void FlushDraft(){if(draftStore!=null)draftStore.Flush();}
        private readonly IConversationApi api;
        private readonly IReplySpeech speech;
        private readonly Func<IAudioRecorder> microphone;
        private readonly HistoryStore store;
        private readonly AgentTaskStore taskStore;
        private readonly Dictionary<string,AgentTaskState> agentTasks=new Dictionary<string,AgentTaskState>();
        internal Func<string,string,IList<AgentGuidance>> GuidanceReader;
        internal Action<string,IList<AgentGuidance>> GuidanceApplied;
        internal string ActiveAgentWorkspace{get{lock(gate)return active!=null && active.Snapshot.AgentEnabled?active.Snapshot.AgentWorkspace:null;}}
        internal AgentMailToolHandler InteractiveWorkMail {get;set;}
        internal PluginLibrary WorkPluginLibrary {get;set;}
        internal WorkPluginDraftSource WorkPluginSource {get;set;}
        internal bool IsPluginAuthoring {get;set;}
#if !PORTABLE
        internal ComposerWorkReference DraftWorkReference {get;set;}
#endif
        readonly Dictionary<string, WorkPluginCandidate> workPluginCandidates = new Dictionary<string, WorkPluginCandidate>();
        internal WorkPluginCandidate PluginCandidate(string replyId)
        {
            lock(gate)
            {
                WorkPluginCandidate candidate;
                return workPluginCandidates.TryGetValue(replyId,out candidate)?candidate:null;
            }
        }
        internal void DiscardPluginCandidate(string replyId,WorkPluginCandidate candidate)
        {
            lock(gate)
            {
                if(!ReferenceEquals(PluginCandidate(replyId),candidate))return;
                workPluginCandidates.Remove(replyId);
                candidate.Dispose();
            }
        }
        bool StagePluginCandidate(Operation op, PluginPreview preview, CancellationToken cancel)
        {
            lock(gate)
            {
                cancel.ThrowIfCancellationRequested();
                if(disposed||active!=op||op.ReplyId==null||WorkPluginLibrary==null)return false;
                if(op.PluginDraftSource==null&&WorkPluginLibrary.Find(preview.Manifest.name)!=null)
                    throw new InvalidOperationException("A plugin with this ID is already installed. Use a new plugin ID.");
                var candidate=new WorkPluginCandidate(preview,op.PluginDraftSource);
                var previous=PluginCandidate(op.ReplyId);
                workPluginCandidates[op.ReplyId]=candidate;
                if(previous!=null)previous.Dispose();
                UpdateReply(op,op.Partial.ToString(),"pending",false);
                return true;
            }
        }
        public event Action AgentTaskChanged;
        public IAgentApprovalProvider ApprovalProvider {get;set;}
        internal AgentPermissionSelection PermissionOverride;
        public McpConnectionManager McpConnections {get;set;}
        public bool NeedsExecutionReconciliation {get{lock(gate){AgentTaskState state;return agentTasks.TryGetValue(personaId,out state)&&state.Status=="needs_reconciliation";}}}
        public string AgentTaskWarning {get{return taskStore==null?"":taskStore.Warning;}}
        public AgentTaskState CurrentAgentTask {get{lock(gate){AgentTaskState task;return agentTasks.TryGetValue(personaId,out task)?task.Copy():null;}}}
        internal ChatMessage LatestGeneratedPlan { get { lock(gate)return History.LatestGeneratedPlan; } }
        public IReadOnlyList<AgentChildResult> Subagents
        {
            get { lock(gate) { AgentTaskState current;agentTasks.TryGetValue(personaId,out current);return History.Subagents(current); } }
        }
        private readonly Func<bool> saveEnabled;
        private readonly object gate=new object();
        internal object SynchronizationRoot { get { return gate; } }
        private Operation active;
        private bool disposed;private AgentSessionModel kernelSession;private AgentSessionStore kernelStore;private string kernelWarning="";private bool kernelReadFailed;
        private readonly Dictionary<string,ConversationLog> histories=new Dictionary<string,ConversationLog>();
        private string personaId="";
        public ConversationLog History { get; private set; }
        internal IList<ChatMessage> SnapshotPublicContext()
        {
            lock(gate)return History.Messages.Where(m=>(m.Role=="user"||m.Role=="assistant")&&(!String.IsNullOrWhiteSpace(m.Content)||(m.Attachments!=null&&m.Attachments.Count>0))).Select(m=>{var copy=new ChatMessage(m.Role,m.Content);copy.SetAttachments(ChatAttachment.Snapshot(m.Attachments));return copy;}).ToList();
        }
        public ConversationStage Stage { get; private set; }
        string runtimeAction="idle";
        public string RuntimeAction {get{return runtimeAction;}private set{runtimeAction=value;}}
        public int TerminalRevision {get;private set;}
        public bool IsBusy { get { lock(gate) return active!=null; } }
        public Task WaitForIdleAsync(){lock(gate)return Task.WhenAll(active==null?Task.FromResult(true):active.Complete.Task,imageRepairTail);}
        public string PersonaId { get { lock(gate)return personaId; } }
        string lastNotice;
        LocalizedMessage localizedNotice;
        public string LastNotice { get{var notice=localizedNotice;return notice==null?lastNotice:notice.Value;} private set{lastNotice=value;localizedNotice=null;} }
        internal Func<AgentQuestionRequest,CancellationToken,Task<GitHubClient>> GitHubConnectionRequest {get;set;}
        internal Func<string,AgentQuestionRequest,IAgentQuestionProvider,CancellationToken,Task<string>> GitHubProjectLinkRequest {get;set;}
        void SetLocalizedNotice(LocalizedMessage message){localizedNotice=message;lastNotice=null;}
        string imageHistoryWarning="";
        public string HistoryWarning { get { return String.Join(" ",new[]{store==null?"":store.Warning,kernelWarning,imageHistoryWarning,draftStore==null?"":draftStore.Warning}.Where(s=>!String.IsNullOrEmpty(s))); } }
        public event Action StateChanged;
        public event Action<ChatMessage> MessageAdded;
        // An optional owner transaction, after image validation and before the first
        // real user turn enters history. Failure admits neither history nor model work.
        public Func<Task> BeforeUserTurnAcceptedAsync {get;set;}
        internal Func<ConversationSession,bool> CanAutoReadReply {get;set;}
        public event Action<ChatMessage> MessageUpdated;
        public event Action HistoryChanged;
        private sealed class Operation
        {
            public readonly CancellationTokenSource Cancel=new CancellationTokenSource();
            public readonly CancellationTokenSource SpeechCancel=new CancellationTokenSource();
            public readonly TaskCompletionSource<bool> Complete=new TaskCompletionSource<bool>();
            public LanguageSelection Language;public IDisposable Maintenance;public PetSettings Snapshot,Live; public IAudioRecorder Recorder; public bool Finishing; public int Ended;public string Outcome="";
            public Action<string> RecordingFailure;public Action AgentStarted;public Action<bool> ImagePreprocessing;public bool DeferredKernel,KernelStarted;public string KernelInputId;
            public int ReplyRetryAttempt,PendingApprovals,PendingAnswers;
            public WorkAttention Attention
            {
                get{return PendingAnswers>0?WorkAttention.Answer:PendingApprovals>0?WorkAttention.Approval:WorkAttention.None;}
            }
            public ConversationLog History;public string PersonaId,ReplyId,GuidanceId,Source="text";public IList<ChatMessage> SteeringContext;
            public readonly StringBuilder Partial=new StringBuilder();public readonly Stopwatch Checkpoint=Stopwatch.StartNew();
            public readonly StringBuilder Reasoning=new StringBuilder();public readonly Stopwatch ThinkingTime=Stopwatch.StartNew();public readonly Stopwatch ProcessingTime=new Stopwatch();public List<ChatAttachment> Attachments;
            public WorkPluginDraftSource PluginDraftSource;public bool PluginAuthoring;
            public WorkToolReference ToolReference;public string ToolSkill;
            public WorkReferenceBadge WorkReference;
            public PluginActionRequest PluginRequest;public AgentWorkspace Workspace;public AgentTaskState ResumeTask;public bool AgentTaskFinished;
            public CodexWorkBinding Codex;
            public Func<DeepSeekWebTurn,Action<string>,CancellationToken,Task<string>> WebReply;
            internal bool ReportedContext;
            public string ManagedGoal,GoalRevision;
            public AgentTurnRecording TurnRecording;public bool TurnRecordingDisabled;
            public string RelationshipCompanionId,RelationshipEventId;public bool RelationshipWork,RelationshipSucceeded;
            public readonly List<AgentToolEvent> ToolEvents=new List<AgentToolEvent>();public bool Regenerating;
            public long ToolResultOrder;
            public readonly HashSet<string> PresentedGuidance=new HashSet<string>();
        }
        private Func<bool> deepSeekWebSelected;
        private Func<DeepSeekWebTurn,Action<string>,CancellationToken,Task<string>> deepSeekWebReply;
        private Action<bool> resetDeepSeekWebTopic;

        internal bool UsesDeepSeekWeb { get { return deepSeekWebSelected != null && deepSeekWebSelected(); } }

        internal void ConfigureDeepSeekWeb(Func<bool> selected, Func<DeepSeekWebTurn,Action<string>,CancellationToken,Task<string>> reply,
            Action<bool> resetTopic=null)
        {
            deepSeekWebSelected = selected;
            deepSeekWebReply = reply;
            resetDeepSeekWebTopic = resetTopic;
        }

        public ConversationSession(IConversationApi transport,IReplySpeech output,Func<IAudioRecorder> recorderFactory,HistoryStore historyStore=null,Func<bool> persistenceEnabled=null,string imageConversationId=null,Dafeiyu.Maintenance.DataMaintenanceGate maintenance=null)
        { Maintenance=maintenance??new Dafeiyu.Maintenance.DataMaintenanceGate();using(Maintenance.EnterActivity()){maintenanceRegistration=Maintenance.Register(DrainMaintenanceAsync,owner:this);ImageConversationId=String.IsNullOrWhiteSpace(imageConversationId)?CreateImageConversationId(historyStore):imageConversationId;api=transport;speech=output;microphone=recorderFactory;store=historyStore;taskStore=store==null?null:new AgentTaskStore(System.IO.Path.Combine(store.DirectoryPath,"agent-tasks"));if(taskStore!=null)taskStore.WarningChanged+=OnWarningChanged;saveEnabled=persistenceEnabled??delegate{return true;};History=new ConversationLog();histories[""]=History;LastNotice="";if(store!=null)store.WarningChanged+=OnWarningChanged; }}
        private void OnWarningChanged() { if(!disposed && StateChanged!=null)StateChanged(); }
        private ConversationLog GetHistory(string id)
        {
            ConversationLog history;
            lock(gate)if(histories.TryGetValue(id,out history))return history;
            // Storage completion can publish warnings back into the session/queue.
            // Never wait for that worker while holding the session gate.
            var loaded=new ConversationLog();loaded.ConfigureImageUsage(imageUsage);if(store!=null)loaded.Replace(store.Load(id));
            lock(gate){if(histories.TryGetValue(id,out history)){loaded.ReleaseImageUsage();return history;}histories[id]=loaded;return loaded;}
        }
        private void Save(string id,ConversationLog history,Dafeiyu.Maintenance.UninstallOwner owner=null)
        {
            if(store==null||!saveEnabled())return;
            try{if(owner!=null)owner.Require(Maintenance);PromoteImageTasksAsync(history,CancellationToken.None,owner).GetAwaiter().GetResult();history.PersistGeneratedImages(ImageStore);var all=history.Messages;var accepted=all.Where((m,i)=>m.Source!="proactive" || all.Skip(i+1).Any(next=>next.Role=="user" && next.Source!="guide" && !next.SyntheticInput && next.Status=="complete")).ToList();if(accepted.Count==0)return;imageHistoryWarning="";store.SaveAsync(id,accepted).ContinueWith(t=>{if(t.Status==TaskStatus.RanToCompletion&&String.IsNullOrEmpty(store.Warning)){foreach(var item in accepted)FileContentService.Track(AttachmentDataRoot,item.Attachments,false);history.ReconcileImageUsage();}});}
            catch(Exception error){if(!(error is System.IO.IOException||error is UnauthorizedAccessException||error is InvalidOperationException))throw;imageHistoryWarning=TextResources.Get("conversationSession.save.imageHistoryWarning");OnWarningChanged();}
        }
        public AgentSessionModel KernelSession{get{return kernelSession;}}
        internal void ConfigureKernelSession(AgentSessionModel model,AgentSessionStore store){kernelSession=model;kernelStore=store;}
        internal void ReportKernelWarning(string warning){kernelWarning=warning??"";kernelReadFailed=true;}
        private void FinishOperation(Operation op)
        {
            try
            {
                if(kernelSession!=null&&op.KernelStarted)
                {
                    if(op.Outcome=="complete")kernelSession.CompleteStep(op.ReplyId);
                    else if(op.Outcome=="cancelled" || (op.Outcome.Length==0 && op.Cancel.IsCancellationRequested))kernelSession.CancelStep(op.ReplyId);
                    else kernelSession.FailStep(op.ReplyId);
                    op.KernelStarted=false;
                }
                if(kernelStore==null || kernelSession==null)return;
                try{if(saveEnabled() && op.Snapshot.SaveChatHistory){if(kernelReadFailed)return;kernelStore.Save(kernelSession);}else{kernelStore.Clear();kernelReadFailed=false;}kernelWarning="";}
                catch(Exception e){if(!AgentSessionStore.StorageError(e))throw;kernelWarning=TextResources.Get("conversationSession.finishOperation.kernelWarning");}
            }
            finally{End(op);}
        }
        public void SelectPersona(string id)
        {using(Maintenance.EnterActivity()){
            id=id??"";
            lock(gate){if(active!=null)throw new InvalidOperationException(TextResources.Get("conversationSession.selectPersona.text"));if(disposed)throw new ObjectDisposedException("ConversationSession");}
            var selected=GetHistory(id);
            lock(gate)
            {
                if(active!=null) throw new InvalidOperationException(TextResources.Get("conversationSession.selectPersona.text"));
                if(disposed)throw new ObjectDisposedException("ConversationSession");History=selected;personaId=id;if(imageInputRouter!=null)imageInputRouter.Clear();CancelPredictions();
            }
            if(HistoryChanged!=null)HistoryChanged();
        }}
        public void AddLiveTurn(string id,string user,string reply,string status="complete",string logicalTurnId=null,string companionId=null,bool realUserCompletion=false,RelationshipTime completedTime=null)
        {using(Maintenance.EnterActivity()){
            id=id??"";var history=GetHistory(id);
            lock(gate) {
                if(disposed || (String.IsNullOrWhiteSpace(reply) && (status=="complete" || String.IsNullOrWhiteSpace(user))))return;
                if(status!="complete" && status!="interrupted" && status!="cancelled" && status!="error")status="interrupted";
                bool previousRelationshipSuccess=realUserCompletion && history.RelationshipHasSucceeded(logicalTurnId);
                ChatMessage input;var output=history.BeginTurn(String.IsNullOrWhiteSpace(user)?TextResources.Get("conversationSession.addLiveTurn.historyBeginTurn"):user,"live",out input);if(String.IsNullOrWhiteSpace(user))input=history.MarkSyntheticInput(input.Id);output=history.Update(output.Id,reply,status);if(realUserCompletion){history.BindRelationship(output.Id,companionId,logicalTurnId,false,previousRelationshipSuccess);if(status=="complete")history.MarkRelationshipSucceeded(logicalTurnId);}Save(id,history);
                if(id==personaId){Emit(input);if(output!=null)Emit(output);}
                if(realUserCompletion && !previousRelationshipSuccess && status=="complete" && !String.IsNullOrWhiteSpace(user) && !String.IsNullOrWhiteSpace(reply) && Relationships!=null)Relationships.Enqueue(companionId,RelationshipEventType.CompletedConversation,logicalTurnId,completedTime??RelationshipTime.Current());
            }
        }}
        internal Func<IDisposable> RequestActivityAdmission;
        internal IDisposable EnterRequestActivity()
        {
            var ordinary=Maintenance.EnterActivity();
            try{return RequestActivityAdmission==null?ordinary:new RequestActivity(ordinary,RequestActivityAdmission());}
            catch{ordinary.Dispose();throw;}
        }
        sealed class RequestActivity:IDisposable
        {
            IDisposable ordinary,binding;
            internal RequestActivity(IDisposable ordinary,IDisposable binding){this.ordinary=ordinary;this.binding=binding;}
            public void Dispose(){var project=Interlocked.Exchange(ref binding,null);try{if(project!=null)project.Dispose();}finally{var activity=Interlocked.Exchange(ref ordinary,null);if(activity!=null)activity.Dispose();}}
        }
        private Operation Begin(PetSettings settings,ConversationStage stage,Action checkAdmission=null)
        {
            Operation op;
            lock(gate)
            {
                if(disposed) throw new ObjectDisposedException("ConversationSession");
                if(active!=null) throw new InvalidOperationException(TextResources.Get("conversationSession.begin.text"));
                if(checkAdmission!=null)checkAdmission();
                var admission=EnterRequestActivity();try{op=new Operation { Language=LanguageRequestScope.Capture(),Maintenance=admission,Snapshot=settings.Copy(),Live=settings,History=History,PersonaId=personaId,Codex=SubscriptionBinding(settings.AgentEnabled) }; op.Snapshot.Text.RequestContextCapacity=ModelContextCapacity.Budget(op.Snapshot.Text,op.Snapshot.AgentContextTokenLimit);op.RelationshipCompanionId=CaptureRelationshipCompanion();op.RelationshipEventId="turn-"+Guid.NewGuid().ToString("N");op.RelationshipWork=settings.AgentEnabled;op.PluginAuthoring=IsPluginAuthoring;op.PluginDraftSource=IsPluginAuthoring?WorkPluginSource:null;active=op; LastNotice="";CancelPredictions();}catch{admission.Dispose();throw;}
                var goal=GoalOptions==null?null:GoalOptions();
                if(goal!=null&&!String.IsNullOrEmpty(goal.Goal)&&goal.Goal==op.Snapshot.AgentGoal)
                {
                    op.ManagedGoal=goal.Goal;
                    op.GoalRevision=goal.GoalRevision;
                }
            }
            SetStage(stage); return op;
        }
        private void SetStage(ConversationStage stage)
        { Stage=stage;if(stage!=ConversationStage.Idle)RuntimeAction=stage==ConversationStage.Recording?"waiting":stage==ConversationStage.Recognizing?"review":stage==ConversationStage.Speaking?"waving":"running"; if(!disposed && StateChanged!=null) StateChanged(); }
        void SetRuntimeAction(Operation op,string action)
        {if(disposed || active!=op || op.Cancel.IsCancellationRequested || RuntimeAction==action)return;RuntimeAction=action;if(StateChanged!=null)StateChanged();}
        private void Emit(ChatMessage message)
        { if(!disposed && MessageAdded!=null) MessageAdded(message.Copy()); }
        internal void RegisterGuidance(string persona,string id,string text,IList<ChatAttachment> files)
        {using(Maintenance.EnterActivity()){
            var history=GetHistory(persona);lock(gate){if(disposed)return;history.RegisterGuidance(id,text,files);if(active!=null&&active.PersonaId==persona&&active.History==history&&active.ReplyId!=null&&Stage==ConversationStage.Thinking&&!active.Cancel.IsCancellationRequested)PresentGuidance(active,id,text,files);Save(persona,history);if(persona==personaId && HistoryChanged!=null)HistoryChanged();}
        }}
        void PresentGuidance(Operation op,string id,string text,IList<ChatAttachment> files)
        {
            if(!op.PresentedGuidance.Add(id))return;
            var previous=op.History.Messages.FirstOrDefault(m=>m.Id==op.ReplyId);
            // Presentation follows the latest user input; the operation, timer,
            // cancellation token and in-flight tool continue unchanged.
            FinishAgentTurnSegment(op,op.Partial.ToString(),"complete",false,op.ToolEvents.Where(AgentTurnRecording.IsUnfinished));
            op.History.Update(op.ReplyId,op.Partial.ToString(),"complete",op.Reasoning.ToString(),op.ThinkingTime.ElapsedMilliseconds,op.ToolEvents.Where(e=>!AgentTurnRecording.IsUnfinished(e)),op.ProcessingTime.ElapsedMilliseconds);
            if(op.PendingAnswers==0)op.History.RemoveEmptyReply(op.ReplyId);
            op.Partial.Clear();op.Reasoning.Clear();op.ToolEvents.RemoveAll(e=>!AgentTurnRecording.IsUnfinished(e));
            ChatMessage user;var reply=op.History.BeginGuidance(id,text,out user);op.History.Attach(user.Id,files);op.ReplyId=reply.Id;
            op.History.StartProcessing(reply.Id,op.Snapshot.AgentEnabled,previous==null?null:previous.ProcessingStartedAt,op.Snapshot.SkinId);
            if(op.Workspace!=null)op.History.LinkAgentTask(reply.Id,op.Workspace.TaskState.Id);
            op.History.Update(reply.Id,"","pending",null,0,op.ToolEvents,op.ProcessingTime.ElapsedMilliseconds,
                false,op.ReplyRetryAttempt,op.Attention);
            if(op.TurnRecording!=null)BeginAgentTurnSegment(op,op.Workspace.TaskState.Id);
        }
        public Task SendTextAsync(string text,PetSettings settings,string petName,IList<ChatMessage> steeringContext=null,IList<ChatAttachment> attachments=null,AgentTaskState resumeTask=null,string kernelInputId=null,string guidanceId=null,Action onAgentStarted=null,string relationshipCompanionId=null,Action<bool> onImagePreprocessing=null)
        {
            return SendQueuedTextAsync(text,settings,petName,steeringContext,attachments,resumeTask,kernelInputId,guidanceId,
                onAgentStarted,relationshipCompanionId,onImagePreprocessing,null);
        }

        internal async Task SendQueuedTextAsync(string text,PetSettings settings,string petName,IList<ChatMessage> steeringContext,
            IList<ChatAttachment> attachments,AgentTaskState resumeTask,string kernelInputId,string guidanceId,Action onAgentStarted,
            string relationshipCompanionId,Action<bool> onImagePreprocessing,Action checkAdmission,PluginActionRequest pluginRequest=null,
            WorkToolReference toolReference=WorkToolReference.None,string toolSkill=null,WorkReferenceBadge workReference=null)
        {
            pluginRequest=pluginRequest??(resumeTask==null?null:resumeTask.PluginRequest);
            if(pluginRequest!=null)
            {
                InstalledPlugin ignored;
                var action=PluginActionRuntime.Resolve(pluginRequest,ImageConversationId,settings.AgentWorkspace,out ignored);
                if(!settings.AgentEnabled||SubscriptionBinding(true)!=null)throw new InvalidOperationException("Plugin actions require the native work agent.");
                workReference=workReference??new WorkReferenceBadge(action.title,"mcp");
            }
            // Operation completion must remain runnable after a host stops its UI dispatcher.
            var files=ChatAttachment.Snapshot(attachments);if(String.IsNullOrWhiteSpace(text) && files.Count>0)text=TextResources.Get("conversationSession.sendTextAsync.text");
            WorkPluginDraftSource attachedPluginDraft=null;
            var draftSource=WorkPluginSource;
            if(draftSource!=null&&(toolReference==WorkToolReference.PluginCreator||
                toolReference==WorkToolReference.None&&resumeTask!=null&&resumeTask.ToolReference==WorkToolReference.PluginCreator))
            {
                var attachedSource=files.FirstOrDefault(file=>file.Name==draftSource.AttachmentName&&file.SourcePath==null&&file.ImportedFile==null);
                if(attachedSource!=null&&attachedSource.Text==draftSource.Attachment().Text)attachedPluginDraft=draftSource;
            }

            text=UsesDeepSeekWeb?text??"":(text??"").Trim(); if(String.IsNullOrWhiteSpace(text) || text.Length>8000) throw new ApiException(TextResources.Get("conversationSession.sendTextAsync.text.alternativeB"));
            Operation op=Begin(settings,ConversationStage.Thinking,delegate
            {
                ValidateTextRoute(settings);
                if (UsesDeepSeekWeb && (files.Count != 0 || pluginRequest != null || toolReference != WorkToolReference.None))
                    throw new ApiException(TextResources.Get("deepSeekWeb.textOnly"));
                if(checkAdmission!=null)checkAdmission();
                if(resumeTask!=null&&!CanResumeAgentTask(resumeTask))
                    throw new InvalidOperationException(GoalTaskUnavailableNotice());
            });
            if (UsesDeepSeekWeb) op.WebReply = deepSeekWebReply;
            if(op.Snapshot.AgentEnabled&&pluginRequest==null)
            {
                if(toolReference==WorkToolReference.None&&resumeTask!=null)
                {
                    toolReference=resumeTask.ToolReference;
                    toolSkill=resumeTask.ToolSkill;
                }
                op.ToolReference=toolReference;
                op.ToolSkill=toolReference==WorkToolReference.Skill?toolSkill:null;
                op.PluginAuthoring|=toolReference==WorkToolReference.PluginCreator&&!op.Snapshot.AgentPlanMode;
                if(op.PluginAuthoring&&op.PluginDraftSource==null)op.PluginDraftSource=attachedPluginDraft;
                var visibleTool=op.PluginAuthoring&&op.ToolReference==WorkToolReference.None?WorkToolReference.PluginCreator:op.ToolReference;
                workReference=workReference??WorkToolReferences.Badge(visibleTool,op.ToolSkill);
            }
            op.WorkReference=op.Snapshot.AgentEnabled?workReference:null;
            op.PluginRequest=pluginRequest;op.AgentStarted=onAgentStarted;op.ImagePreprocessing=onImagePreprocessing;op.KernelInputId=kernelInputId;op.DeferredKernel=BeforeUserTurnAcceptedAsync!=null||files.Any(f=>f.IsImage)||op.History.Messages.Any(m=>m.Attachments!=null&&m.Attachments.Any(a=>a.IsImage))||(steeringContext!=null&&steeringContext.Any(m=>m.Attachments!=null&&m.Attachments.Any(a=>a.IsImage)))||(resumeTask!=null&&resumeTask.Guidance!=null&&resumeTask.Guidance.Any(g=>g.Attachments!=null&&g.Attachments.Any(a=>a.IsImage)));op.SteeringContext=steeringContext;op.GuidanceId=guidanceId;if(guidanceId!=null)op.Source="guide";
            op.Attachments=files;op.ResumeTask=resumeTask==null?null:resumeTask.Copy();
            if(relationshipCompanionId!=null)op.RelationshipCompanionId=relationshipCompanionId;
            if(!String.IsNullOrWhiteSpace(kernelInputId))op.RelationshipEventId="input-"+kernelInputId;
            if(op.ResumeTask!=null){op.RelationshipCompanionId=op.ResumeTask.RelationshipCompanionId;op.RelationshipEventId=op.ResumeTask.RelationshipEventId;op.RelationshipWork=true;op.RelationshipSucceeded=op.ResumeTask.RelationshipSucceeded;}
            op.RelationshipSucceeded|=op.History.RelationshipHasSucceeded(op.RelationshipEventId);
            try { if(!op.DeferredKernel)StartInputStep(op,text);await RequestReply(op,text,petName).ConfigureAwait(false); }
            catch(OperationCanceledException) { SetLocalizedNotice(TextResources.Message("conversationSession.sendTextAsync.lastNotice")); throw; }
            finally { FinishOperation(op); }
        }
        public void StartRecording(PetSettings settings)
        {
            ValidateVoice(settings); Operation op=Begin(settings,ConversationStage.Recording);
            try {
                op.Recorder=microphone();var failures=op.Recorder as IPcmMicrophone;
                if(failures!=null){op.RecordingFailure=message=>RecordingFailed(op,message);failures.Failed+=op.RecordingFailure;}
                op.Recorder.Start();
            }
            catch { End(op); throw; }
        }
        private void RecordingFailed(Operation op,string message)
        {
            lock(gate) {
                if(disposed || active!=op || op.Finishing || op.Ended!=0)return;
                op.Finishing=true;LastNotice=String.IsNullOrWhiteSpace(message)?TextResources.Get("conversationSession.recordingFailed.lastNoticeStringIsNullOrWhiteSpace"):message;
                op.Cancel.Cancel();
            }
            // A device may raise failure on its capture worker; disposing there can
            // deadlock when the recorder waits for that same worker to finish.
            Task.Run(delegate { End(op); });
        }
        private void ValidateVoice(PetSettings settings)
        {
            if (UsesDeepSeekWeb) throw new ApiException(TextResources.Get("deepSeekWeb.textOnly"));
            ValidateTextRoute(settings); var connection=settings.TranscriptionConnection(); ApiClient.ValidateConnection(connection,ApiClient.AsrPath(connection));
        }
        internal CodexWorkBinding SubscriptionBinding(bool work)
        {
            lock(gate)
            {
                var binding=kernelSession==null?null:work?kernelSession.Codex:kernelSession.CodexChat;
                return binding==null?null:binding.Copy();
            }
        }
        internal void ValidateTextRoute(PetSettings settings)
        {
            if (UsesDeepSeekWeb)
            {
                if (settings.AgentEnabled) throw new ApiException(TextResources.Get("deepSeekWeb.textOnly"));
                if (deepSeekWebReply == null) throw new ApiException(TextResources.Get("deepSeekWeb.unavailable"));
                return;
            }
            var subscription=SubscriptionBinding(settings.AgentEnabled);
            if(subscription!=null)
            {
#if PORTABLE
                throw new ApiException(TextResources.Get("codexWork.unsupportedHost"));
#else
                if(SelectedSubscription(settings,subscription)==null)
                    throw new ApiException(TextResources.Get("conversation.modelPicker.choose"));
                return;
#endif
            }
            ApiClient.ValidateConnection(settings.Text,ApiClient.ChatPath(settings.Text));
        }
        public async Task FinishRecordingAsync(string petName)
        {
            Operation op;
            lock(gate)
            {
                op=active;
                if(op==null || op.Recorder==null || op.Finishing) throw new InvalidOperationException(TextResources.Get("conversationSession.finishRecordingAsync.text"));
                op.Finishing=true;
            }
            try
            {
                SetStage(ConversationStage.Recognizing); byte[] wav=await op.Recorder.FinishAsync().ConfigureAwait(false);
                op.Cancel.Token.ThrowIfCancellationRequested();
                await RecognizeAndReply(op,wav,petName).ConfigureAwait(false);
            }
            catch(Exception)
            { if(op.Cancel.IsCancellationRequested) { SetLocalizedNotice(TextResources.Message("conversationSession.finishRecordingAsync.lastNotice")); throw new OperationCanceledException(op.Cancel.Token); } throw; }
            finally { FinishOperation(op); }
        }
        public async Task SendVoiceAsync(byte[] wav,PetSettings settings,string petName)
        {
            if(!WaveData.IsWave(wav)) throw new ApiException(TextResources.Get("conversationSession.sendVoiceAsync.text"));
            ValidateVoice(settings); Operation op=Begin(settings,ConversationStage.Recognizing);
            try { await RecognizeAndReply(op,wav,petName).ConfigureAwait(false); }
            catch(OperationCanceledException) { SetLocalizedNotice(TextResources.Message("conversationSession.sendVoiceAsync.lastNotice")); throw; }
            finally { FinishOperation(op); }
        }
        private async Task RecognizeAndReply(Operation op,byte[] wav,string petName)
        {
            string text;try{text=await api.TranscribeAsync(op.Snapshot.TranscriptionConnection(),wav,op.Cancel.Token).ConfigureAwait(false);}catch(ApiException e){throw new ApiException(TextResources.Format("conversationSession.recognizeAndReply.template",e.Message));}
            op.Cancel.Token.ThrowIfCancellationRequested();op.Source="asr";await RequestReply(op,text,petName).ConfigureAwait(false);
        }
        Task<string> RunAgentConversationAsync(Operation op,IAgentConversationApi agent,IList<ChatMessage> request,CancellationToken token)
        {
            return AgentTaskRunner.RunConversationAsync(agent,new AgentRunRequest{Model=op.Snapshot.Text,Messages=request,
                Workspace=op.Workspace,Text=delta=>AppendDelta(op,delta),Reasoning=delta=>AppendReasoning(op,delta),
                Tool=item=>AppendToolEvent(op,item),Stream=op.Snapshot.Text.StreamReplies},token);
        }
        private void StartInputStep(Operation op,string text){if(kernelSession==null)return;kernelSession.Enqueue(new AgentSessionInput{IdempotencyId=String.IsNullOrWhiteSpace(op.KernelInputId)?Guid.NewGuid().ToString("N"):op.KernelInputId,Kind=op.ResumeTask==null?"prompt":"resume",Text=text,Resume=op.ResumeTask!=null});kernelSession.DeliverNext();kernelSession.StartStep();op.KernelStarted=true;}
        private async Task RequestReply(Operation op,string text,string petName)
        {using(LanguageRequestScope.Enter(op.Language))await RequestReplyCore(op,text,petName).ConfigureAwait(false);}
        private async Task RequestReplyCore(Operation op,string text,string petName)
        {
            using(UsageTracking.BeginScope(op.Snapshot.AgentEnabled?"work":"chat",kernelSession==null?null:kernelSession.ConversationId,kernelSession==null?null:kernelSession.ProjectId,
                tokens=>PublishReportedContext(op,tokens,op.Snapshot.Text.ContextWindowTokens)))
            {
            CancellationToken token=op.Cancel.Token; token.ThrowIfCancellationRequested();
            List<ChatMessage> request = null;
            string toolInstruction = "";
            bool preprocessing = false;
            var search=op.Snapshot.WebSearch;
            bool harness=op.Snapshot.Text.Protocol==DeepSeekHarnessAuth.Protocol;
            // Harness chat has no tool loop. Work can use configured external search through its DeskPet tools.
            bool searchEnabled=search!=null && search.Enabled &&
                (!harness || op.Snapshot.AgentEnabled&&WebSearchProviders.IsExternal(search.Provider));
            if (op.WebReply == null)
            {
            string persona=PersonaProfiles.LocalizeDefaultPrompt(op.Snapshot.AgentEnabled?op.Snapshot.AgentSystemPrompt??PetSettings.DefaultAgentSystemPrompt:op.Snapshot.SystemPrompt??"",op.Language).Replace("{pet_name}",op.Snapshot.AgentEnabled?TextResources.Get("conversationSession.requestReply.text",op.Language):petName??TextResources.Get("app.displayName",op.Language));
            if(op.Snapshot.AgentEnabled)persona+="\n若最终交付本地文件，请在最终回复使用 [文件名](<文件完整绝对路径>) 链接，路径尽量使用正斜杠，便于用户打开交付卡片。只列明确交付的文件，不把所有改动或读取的文件当作附件，不虚构文件。";
            if(!op.Snapshot.AgentEnabled && op.Codex==null && searchEnabled)
                persona+="\n"+TextResources.Get("webSearch.conversationPrompt");
            else
            {
                if(!op.Snapshot.AgentEnabled)persona+="\n当前为纯对话模式，只能聊天和分析已提供的内容，没有文件、目录或其他 Agent 工具；不要声称已经操作电脑。";
            }
            if(op.Snapshot.AgentEnabled && !String.IsNullOrWhiteSpace(op.Snapshot.AgentGoal))persona+="\n用户设置的持续目标（在当前请求范围内推进，不能声称未完成的操作成功）：\n"+op.Snapshot.AgentGoal;
            if(op.Snapshot.AgentEnabled && op.Snapshot.AgentPlanMode)persona+="\n当前为计划模式：仅分析、阅读并提出计划，不执行写入或修改文件。";
            if(op.ResumeTask!=null)persona+="\n"+op.ResumeTask.CheckpointText();
            if(Relationships!=null){var context=await Task.Run(()=>Relationships.StageContext(op.RelationshipCompanionId)).ConfigureAwait(false);if(!String.IsNullOrEmpty(context))persona+="\n"+context;}
            if(op.PluginRequest!=null)persona+=PluginActionRuntime.Instructions(op.PluginRequest,ImageConversationId,op.Snapshot.AgentWorkspace);
            toolInstruction=op.Snapshot.AgentEnabled?
                WorkToolReferences.Instruction(op.ToolReference,op.ToolSkill,op.Codex!=null,op.Snapshot.AgentPlanMode):"";
            if(toolInstruction.Length>0&&op.Codex==null)persona+="\n"+toolInstruction;
            persona=ReplyLanguagePolicy.Apply(persona);
            request=op.Regenerating?op.History.ForRegeneration(op.ReplyId,persona):op.History.ForRequest(persona,text);
            if(!op.Regenerating)request.Last().SetAttachments(op.Attachments);
            var automaticRevisions=op.Snapshot.AgentEnabled?new Dictionary<string,string>():ProjectProactiveContext(request,op.PersonaId,op.Snapshot);
            if(op.SteeringContext!=null)request.InsertRange(request.Count-1,op.SteeringContext.Select(m=>m.Copy()));
            ConversationLog.BudgetRequest(request);
            // An interrupted guide turn is excluded from ordinary conversation
            // history. Recover its accepted inputs from the task, including media.
            if(op.ResumeTask!=null)foreach(var guide in op.ResumeTask.Guidance??new List<AgentGuidance>()){
                bool present=request.Any(m=>m.Role=="user" && m.Content==guide.Text && SameAttachments(m.Attachments,guide.Attachments));
                if(!present){var message=new ChatMessage("user",guide.Text);message.SetAttachments(guide.Attachments);request.Insert(request.Count-1,message);}
            }
            preprocessing=request.Any(m=>m.Attachments!=null&&m.Attachments.Any(a=>a.IsImage));if(preprocessing&&op.ImagePreprocessing!=null)op.ImagePreprocessing(true);
            if(op.Codex==null)
            {
                var automaticStore=ProactiveEvents;var projection=await ImageInput.PrepareAsync(ImageModelResolver.Resolve(op.Snapshot,null),request,token,(message,image,description)=>{if(automaticStore==null || !message.TurnId.StartsWith("proactive-",StringComparison.Ordinal))return false;string eventId=message.TurnId.Substring("proactive-".Length),revision;return automaticRevisions.TryGetValue(eventId,out revision) && automaticStore.TrySetDescription(eventId,op.PersonaId,revision,Convert.FromBase64String(image.Data),description);}).ConfigureAwait(false);
                if(!projection.Available)throw new ApiException(ImageInputFailure(projection.Notice),projection.Notice);
                request=projection.Messages.ToList();ConversationLog.BudgetRequest(request);
            }
            }
            token.ThrowIfCancellationRequested();
            var admission=BeforeUserTurnAcceptedAsync;
            bool admitted=!op.Regenerating&&op.GuidanceId==null&&(op.Source=="text"||op.Source=="asr")&&admission!=null;
            if(admitted)await admission().ConfigureAwait(false);
            lock(gate) {
                // Successful durable owner admission is the linearization point.
                // Cancellation during that transaction still records this real turn.
                if(!admitted){token.ThrowIfCancellationRequested();if(disposed)throw new OperationCanceledException(token);}
                if(op.DeferredKernel)StartInputStep(op,text);
                op.ProcessingTime.Restart();
                if(op.Regenerating){op.History.MarkAgentTurn(op.ReplyId,null,0);op.History.StartProcessing(op.ReplyId,op.Snapshot.AgentEnabled,skinId:op.Snapshot.SkinId);UpdateReply(op,"","pending",false);}
                else {ChatMessage user;var reply=op.GuidanceId==null?op.History.BeginTurn(text,op.Source,out user,op.WorkReference):op.History.BeginGuidance(op.GuidanceId,text,out user);op.History.Attach(user.Id,op.Attachments);user.SetAttachments(op.Attachments);op.ReplyId=reply.Id;reply=op.History.StartProcessing(reply.Id,op.Snapshot.AgentEnabled,skinId:op.Snapshot.SkinId);if(op.GuidanceId==null){Emit(user);Emit(reply);}else if(HistoryChanged!=null)HistoryChanged();}
                if(!op.Regenerating)op.History.BindRelationship(op.ReplyId,op.RelationshipCompanionId,op.RelationshipEventId,op.RelationshipWork,op.RelationshipSucceeded);
                Save(op.PersonaId,op.History);op.Checkpoint.Restart();op.ThinkingTime.Restart();if(preprocessing&&op.ImagePreprocessing!=null)op.ImagePreprocessing(false);
            }
            SetStage(ConversationStage.Thinking);string answer;
            try {
                token.ThrowIfCancellationRequested();
                var streaming=api as IStreamingConversationApi;
                var reasoning=api as IReasoningConversationApi;
                var agent=api as IAgentConversationApi;
                bool pluginFallback=op.PluginAuthoring&&op.Snapshot.AgentEnabled&&!op.Snapshot.AgentPlanMode&&op.Codex==null&&
                    (agent==null||!AgentCapabilityResolver.Resolve(op.Snapshot,null).SupportsTools);
                if(op.Snapshot.AgentEnabled && Environment.OSVersion.Platform==PlatformID.Win32NT && agent!=null){
                    var approval=TrackWorkApprovals(op);
                    op.Workspace=OpenAgentWorkspace(op.Snapshot,approval,McpConnections,text);
                    if(op.PluginRequest==null)op.Workspace.ConfigureGitHubConnectionRequest(GitHubConnectionRequest);
                    if(op.PluginRequest!=null)op.Workspace.ConfigurePlugin(op.PluginRequest);
                    var mail=InteractiveWorkMail;
                    if(mail!=null)op.Workspace.ConfigureWorkMail(mail);
                    if(op.PluginRequest==null&&WorkPluginLibrary!=null)
                        op.Workspace.ConfigureWorkPluginDraft((preview,ct)=>Task.FromResult(StagePluginCandidate(op,preview,ct)),op.PluginDraftSource);
                    op.Workspace.SetAttachmentScope(AttachmentDataRoot,request);
                    if(kernelSession==null&&(QuestionProvider!=null||ImageClient!=null))kernelSession=new AgentSessionModel(Guid.NewGuid().ToString("N"),"","local-"+Guid.NewGuid().ToString("N"));
                    op.Workspace.AttachKernelSession(kernelSession);
                    if(op.PluginRequest==null && kernelSession!=null && !String.IsNullOrEmpty(kernelSession.ProjectId) &&
                        kernelSession.ProjectId!=ProjectCatalogStore.UnassignedProjectId && kernelSession.ProjectId!=ProjectCatalogStore.QuickProjectId)
                        op.Workspace.GitHubProjectLinkRequest=GitHubProjectLinkRequest;
                    if(QuestionProvider!=null&&op.PluginRequest==null)
                    {
                        bool supportsWorkTools=AgentCapabilityResolver.Resolve(op.Snapshot,null).SupportsTools;
#if !PORTABLE
                        supportsWorkTools=supportsWorkTools||op.Codex!=null;
#endif
                        if(supportsWorkTools)op.Workspace.ConfigureWorkCompletion();
                        op.Workspace.ConfigureRepositoryTask(request.Where(message=>message.Role=="user"&&!message.SyntheticInput)
                            .Select(message=>message.Content),op.ResumeTask);
                    }
                    var state=op.ResumeTask??new AgentTaskState{PersonaId=op.PersonaId,Workspace=op.Workspace.Root,Goal=text,
                        ConversationGoal=op.ManagedGoal,
                        ConversationGoalRevision=op.GoalRevision,RelationshipCompanionId=op.RelationshipCompanionId,
                        RelationshipEventId=op.RelationshipEventId,RelationshipSucceeded=op.RelationshipSucceeded};
                    state.PluginRequest=op.PluginRequest;
                    state.ToolReference=op.ToolReference;
                    state.ToolSkill=op.ToolSkill;
                    if(op.PluginRequest!=null)state.PluginSource=op.PluginRequest.PluginId+" @ "+op.PluginRequest.Version+" / "+op.PluginRequest.ActionId;
                    if(state.PersonaId!=op.PersonaId)throw new InvalidOperationException(TextResources.Get("conversationSession.requestReply.text.alternativeA"));
                    op.History.LinkAgentTask(op.ReplyId,state.Id);op.Workspace.TaskChanged=task=>RecordAgentTask(op,task);op.Workspace.BeginTask(state);
                    lock(gate){if(!disposed&&active==op)BeginAgentTurnSegment(op,state.Id);}
                    op.Workspace.ReplyRetrying=attempt=>PublishReplyRetry(op,attempt);
                    await ConfigureJobToolsAsync(op,token).ConfigureAwait(false);ConfigureInteractiveTools(op);if(op.AgentStarted!=null)op.AgentStarted();op.Workspace.TakeGuidanceAsync=ct=>ApplyGuidance(op,ct);
                }
                if (op.WebReply != null)
                {
                    string webPersona=op.Snapshot.DeepSeekWebUsePersona ?
                        PersonaProfiles.LocalizeDefaultPrompt(op.Snapshot.SystemPrompt??"",op.Language)
                            .Replace("{pet_name}",petName??TextResources.Get("app.displayName",op.Language)).Trim() : "";
                    var webTurn=new DeepSeekWebTurn(text,webPersona,op.Language);
                    answer = await op.WebReply(webTurn,snapshot=>PublishWebReply(op,snapshot),token).ConfigureAwait(false);
                }
                else
                {
#if !PORTABLE
                if(op.Codex==null && op.Snapshot.AgentEnabled && CodexOAuth.IsCodex(op.Snapshot.Text))
                    op.Codex=BindDefaultCodex(op.Snapshot);
                if (op.Codex != null)
                    answer = op.Snapshot.AgentEnabled
                        ? await RunCodexWorkAsync(op,op.Codex,toolInstruction.Length==0?text:
                            text+"\n\n[DeskPet tool reference] "+toolInstruction,request,token).ConfigureAwait(false)
                        : await RunCodexChatAsync(op, request, token).ConfigureAwait(false);
                else if(AuthorizationCopilot.IsBound(op.Snapshot.Text))
                {
                    if(op.Snapshot.AgentEnabled)
                    {
                        if(op.Workspace==null)throw new ApiException(TextResources.Get("agentWorkspace.agentWorkspace.text"));
                        answer=await RunAgentConversationAsync(op,AuthorizationCopilot.Default,request,token).ConfigureAwait(false);
                    }
                    else
                    {
                        await PreparePlainContextAsync(op,request).ConfigureAwait(false);
                        answer=await AuthorizationCopilot.Default.ChatAsync(op.Snapshot.Text,request,delta=>AppendDelta(op,delta),token).ConfigureAwait(false);
                    }
                }
                else if(SubscriptionCli.IsCli(op.Snapshot.Text.Protocol))
                {
                    if(op.Workspace==null) await PreparePlainContextAsync(op,request).ConfigureAwait(false);
                    string directory=op.Workspace==null?SubscriptionCli.ChatDirectory():op.Workspace.Root;
                    var approvals=op.Workspace==null || op.Workspace.ReadOnly ? null : TrackWorkApprovals(op);
                    answer=(await SubscriptionCli.RunAsync(op.Snapshot.Text,request,delta=>AppendDelta(op,delta),directory,token,approval:approvals,taskId:op.Workspace==null?null:op.Workspace.TaskState.Id).ConfigureAwait(false))[0];
                }
                else
#endif
                {
                if(pluginFallback)
                    answer=await GenerateWorkPluginAsync(op,request,token).ConfigureAwait(false);
                else
                {
                var searchable=api as IWebSearchConversationApi;
                bool useSearch=searchEnabled && searchable!=null;
                if(useSearch)
                {
                    search.Validate(op.Snapshot.Text);
                    if(!AgentCapabilityResolver.Resolve(op.Snapshot,null).SupportsTools)throw new ApiException(TextResources.Get("webSearch.toolsUnsupported"));
                    if(op.Workspace!=null&&api is ApiClient)op.Workspace.SearchSession=new WebSearchSession((ApiClient)api,search,op.Snapshot.Text);
                }
                if(op.Workspace==null)await PreparePlainContextAsync(op,request).ConfigureAwait(false);
                if(op.Workspace!=null)answer=await RunAgentConversationAsync(op,agent,request,token).ConfigureAwait(false);
                else if(useSearch)answer=await searchable.ChatSearchAsync(op.Snapshot.Text,request,search,delta=>AppendDelta(op,delta),delta=>AppendReasoning(op,delta),item=>AppendToolEvent(op,item),op.Snapshot.Text.StreamReplies,token).ConfigureAwait(false);
                else answer=await RetryPlainReplyAsync(op,()=>
                    reasoning!=null?reasoning.ChatWithReasoningAsync(op.Snapshot.Text,request,delta=>AppendDelta(op,delta),delta=>AppendReasoning(op,delta),op.Snapshot.Text.StreamReplies,token):
                    streaming!=null && op.Snapshot.Text.StreamReplies?streaming.ChatStreamAsync(op.Snapshot.Text,request,delta=>AppendDelta(op,delta),token):
                    api.ChatAsync(op.Snapshot.Text,request,token),token).ConfigureAwait(false);
                }
                }
                }
                bool firstRelationshipSuccess=!op.RelationshipSucceeded;
                token.ThrowIfCancellationRequested();
                // Agent callbacks contain public narration from every round. Keep it
                // in the message body; the returned answer is only the final round.
                lock(gate){
                    string content=answer;
                    if(op.Workspace!=null && op.Partial.Length>0){content=op.Partial.ToString();if(!content.TrimEnd().EndsWith(answer.Trim(),StringComparison.Ordinal))content+="\n\n"+answer.Trim();}
                    bool generatedPlan=op.Snapshot.AgentEnabled&&op.Snapshot.AgentPlanMode&&!String.IsNullOrWhiteSpace(answer);
                    UpdateReply(op,content,"complete",true,true,generatedPlan);
                }
                if(firstRelationshipSuccess && Relationships!=null && op.Outcome=="complete" && !String.IsNullOrWhiteSpace(answer))await Relationships.Enqueue(op.RelationshipCompanionId,op.RelationshipWork?RelationshipEventType.SuccessfulWorkTask:RelationshipEventType.CompletedConversation,op.RelationshipEventId,RelationshipTime.Current()).ConfigureAwait(false);
                if(op.Workspace!=null && op.Outcome=="complete")op.Workspace.MarkRelationshipSucceeded();
                FinishAgentTask(op,"complete","");
            }
            catch(Exception e) {
                var apiError=e as ApiException;
                bool interrupted=apiError!=null&&apiError.Code==AgentWorkCompletion.InterruptedCode;
                FinishAgentTask(op,token.IsCancellationRequested || e is OperationCanceledException?"cancelled":interrupted?"interrupted":"error",e is ApiException?e.Message:TextResources.Get("conversationSession.requestReply.opWorkspaceFinishTask"));
                UpdateReply(op,op.Partial.ToString(),token.IsCancellationRequested || e is OperationCanceledException?"cancelled":interrupted?"interrupted":"error",true);
                if(apiError!=null)throw new ApiException(TextResources.Format("conversationSession.requestReply.template",e.Message),apiError.Code);throw;
            }
            var canRead=CanAutoReadReply;
            if(!op.SpeechCancel.IsCancellationRequested && (canRead==null||canRead(this)) &&
                op.Live.ReadReplies && op.Live.Volume>0 && !op.Live.QuietMode)
            {
                SetStage(ConversationStage.Speaking);
                try { await SpeakAudioAsync(op,MarkdownContent.PlainText(answer),op.Live.Copy()).ConfigureAwait(false); }
                catch(OperationCanceledException) { if(token.IsCancellationRequested) throw; SetLocalizedNotice(TextResources.Message("conversationSession.requestReply.lastNotice")); }
                catch(Exception e)
                { if(!(e is ApiException || e is InvalidOperationException || e is System.IO.IOException || e is UnauthorizedAccessException)) throw; SetLocalizedNotice(LocalizedMessage.Concat(TextResources.Message("conversationSession.requestReply.lastNotice.alternativeA"),(e is ApiException || e is InvalidOperationException ? (object)e.Message : TextResources.Message("conversationSession.requestReply.lastNotice.alternativeB")))); }
            }

            }
        }
        async Task<string> GenerateWorkPluginAsync(Operation op,IList<ChatMessage> request,CancellationToken token)
        {
            var service=new PluginDraftService(api);
            var context=request.Take(request.Count-1).ToList();
            string prompt=request.Last().Content;
            for(;;)
            {
                string question;
                try
                {
                    var candidate=await service.GenerateAsync(prompt,op.Snapshot.Text,token,
                        op.PluginDraftSource==null?null:op.PluginDraftSource.Target,context).ConfigureAwait(false);
                    try
                    {
                        if(!StagePluginCandidate(op,candidate,token))throw new OperationCanceledException(token);
                        candidate=null;
                        return TextResources.Get("plugins.work.ready");
                    }
                    finally{if(candidate!=null)candidate.Dispose();}
                }
                catch(PluginDraftQuestion needed){question=needed.Message;}
                var task=op.Workspace==null?null:op.Workspace.TaskState;
                var questions=op.Workspace==null?null:op.Workspace.QuestionProvider;
                if(task==null||questions==null||kernelSession==null)return question;
                string callId="plugin-question-"+Guid.NewGuid().ToString("N");
                var answer=await questions.AskAsync(new AgentQuestionRequest{
                    SessionId=kernelSession.SessionId,TaskId=task.Id,CallId=callId,Question=question
                },token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(answer==null||answer.Skipped)return question;
                context.Add(new ChatMessage("user",prompt));
                context.Add(new ChatMessage("assistant",question));
                prompt=answer.Text;
                op.Workspace.RecordGuidance(new[]{new AgentGuidance{Id=callId,Text=prompt}});
            }
        }
        async Task<IList<ChatMessage>> ApplyGuidance(Operation op,CancellationToken cancel)
        {
            var reader=GuidanceReader;var acknowledge=GuidanceApplied;var result=new List<ChatMessage>();if(reader==null || acknowledge==null)return result;cancel.ThrowIfCancellationRequested();var pending=reader(op.PersonaId,op.Workspace.Root);if(pending.Count==0)return result;
            var state=op.Workspace.TaskState;if(state.Guidance==null)state.Guidance=new List<AgentGuidance>();var fresh=new List<AgentGuidance>();var accepted=new List<AgentGuidance>();
            foreach(var guide in pending){
                if(state.Guidance.Any(g=>g.Id==guide.Id && g.Revision==guide.Revision)){accepted.Add(guide);continue;}
                var message=new ChatMessage("user",guide.Text);message.SetAttachments(guide.Attachments);
                if(op.Codex==null){var guidanceProjection=await ImageInput.PrepareAsync(ImageModelResolver.Resolve(op.Snapshot,null),new[]{message},cancel).ConfigureAwait(false);if(!guidanceProjection.Available)throw new ApiException(ImageInputFailure(guidanceProjection.Notice),guidanceProjection.Notice);message=guidanceProjection.Messages[0];}
                var proposed=result.Concat(new[]{message}).ToList();
                var candidate=state.Copy();candidate.Guidance.Add(guide.Copy());
                string blocked=!AgentTaskStore.FitsCheckpoint(candidate)?TextResources.Get("conversationSession.applyGuidance.blockedAgentTaskStoreFitsCheckpoint"):op.Workspace.GuidanceFits!=null && !op.Workspace.GuidanceFits(proposed)?TextResources.Get("conversationSession.applyGuidance.blockedAgentTaskStoreFitsCheckpoint.alternativeA"):null;
                if(blocked!=null){if(fresh.Count==0)throw new ApiException(blocked);LastNotice=blocked;break;}
                state=candidate;fresh.Add(guide);accepted.Add(guide);result.Add(message);
            }
            lock(gate){cancel.ThrowIfCancellationRequested();if(disposed || active!=op)return new List<ChatMessage>();
                foreach(var guide in fresh)PresentGuidance(op,guide.Id,guide.Text,guide.Attachments);
                if(fresh.Count>0){if(HistoryChanged!=null)HistoryChanged();Save(op.PersonaId,op.History);}
            }
            if(fresh.Count>0)op.Workspace.RecordGuidance(fresh);
            if(store!=null)await store.FlushAsync().ConfigureAwait(false);if(taskStore!=null)await taskStore.FlushAsync().ConfigureAwait(false);cancel.ThrowIfCancellationRequested();
            if(String.IsNullOrEmpty(HistoryWarning) && String.IsNullOrEmpty(AgentTaskWarning))try{acknowledge(op.PersonaId,accepted);}catch(Exception e){if(!(e is System.IO.IOException || e is UnauthorizedAccessException))throw;SetLocalizedNotice(TextResources.Message("conversationSession.applyGuidance.lastNotice"));}
            return result;
        }
        static bool SameAttachments(IList<ChatAttachment> a,IList<ChatAttachment> b)
        {var first=a??new List<ChatAttachment>();var second=b??new List<ChatAttachment>();return first.Count==second.Count && first.Zip(second,(x,y)=>x.Name==y.Name && x.MediaType==y.MediaType && x.Data==y.Data && x.Text==y.Text && (x.ImportedFile==null?null:x.ImportedFile.Id)==(y.ImportedFile==null?null:y.ImportedFile.Id)).All(equal=>equal);}
        async Task<string> RetryPlainReplyAsync(Operation op,Func<Task<string>> send,CancellationToken cancel)
        {
            for(int attempt=0;;attempt++)
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    string answer=await send().ConfigureAwait(false);
                    if(String.IsNullOrWhiteSpace(answer))
                        throw new ApiException(TextResources.Get("chatStream.readAsync.text.alternativeA"),"reply_incomplete");
                    return answer;
                }
                catch(ApiException error)
                {
                    if(!AgentWorkCompletion.IsReplyInterruption(error))throw;
                    cancel.ThrowIfCancellationRequested();
                    if(attempt==AgentWorkCompletion.MaximumContinuations)
                        throw new ApiException(error.Message,AgentWorkCompletion.InterruptedCode);
                }
                PublishReplyRetry(op,attempt+1);
                await AgentWorkCompletion.RetryDelayAsync(attempt+1,cancel).ConfigureAwait(false);
                lock(gate){op.Partial.Clear();op.Reasoning.Clear();}
            }
        }
        void PublishReplyRetry(Operation op,int attempt)
        {
            lock(gate)
            {
                if(disposed || active!=op || op.Cancel.IsCancellationRequested)return;
                op.ReplyRetryAttempt=attempt;
                UpdateReply(op,op.Partial.ToString(),"pending",false);
            }
        }
        private void AppendDelta(Operation op,string delta)
        {
            if(String.IsNullOrEmpty(delta))return;
            lock(gate) {
                if(disposed || active!=op || op.Cancel.IsCancellationRequested)return;
                // Native Agent parsing bounds each model round separately. Public
                // narration spans rounds, so its total must not use that round cap.
                if(op.Workspace==null&&op.Partial.Length+delta.Length>50000)throw new ApiException(TextResources.Get("conversationSession.appendDelta.text"));
                op.ThinkingTime.Stop();
                SetRuntimeAction(op,"review");
                op.ReplyRetryAttempt=0;
                op.Partial.Append(delta);
                var recording=ActiveAgentTurnRecording(op);
                if(recording!=null){recording.Text(delta);op.History.MarkAgentTurn(op.ReplyId,recording.StreamId,recording.Revision);}
                UpdateReply(op,op.Partial.ToString(),"pending",op.Checkpoint.ElapsedMilliseconds>=1000);
            }
        }
        private void PublishWebReply(Operation op,string snapshot)
        {
            if (String.IsNullOrEmpty(snapshot)) return;
            lock (gate)
            {
                if (disposed || active != op || op.Cancel.IsCancellationRequested) return;
                if (snapshot.Length > 50000) throw new ApiException(TextResources.Get("conversationSession.appendDelta.text"));
                if (op.Partial.ToString() == snapshot) return;
                op.ThinkingTime.Stop();
                op.Partial.Clear();
                op.Partial.Append(snapshot);
                UpdateReply(op,snapshot,"pending",op.Checkpoint.ElapsedMilliseconds>=1000);
            }
        }
        AgentApprovalTracking TrackWorkApprovals(Operation op)
        {
            var provider=ApprovalProvider;
            return provider==null?null:new AgentApprovalTracking(provider,action=>SetWorkAttention(op,WorkAttention.Approval,action=="waiting"));
        }

        void SetWorkAttention(Operation op,WorkAttention kind,bool waiting)
        {
            lock(gate)
            {
                if(disposed || active!=op || op.Cancel.IsCancellationRequested || op.ReplyId==null || op.Outcome.Length!=0)return;
                var previous=op.Attention;
                if(kind==WorkAttention.Approval)op.PendingApprovals=Math.Max(0,op.PendingApprovals+(waiting?1:-1));
                else op.PendingAnswers=Math.Max(0,op.PendingAnswers+(waiting?1:-1));
                if(previous==op.Attention)return;
                SetRuntimeAction(op,op.Attention==WorkAttention.None?"running":"waiting");
                UpdateReply(op,op.Partial.ToString(),"pending",false);
            }
        }

        private void UpdateReply(Operation op,string content,string status,bool persist,bool relationshipSuccess=false,bool generatedPlan=false)
        {
            lock(gate) {
                if(disposed || active!=op || op.ReplyId==null)return;
                if(status=="complete")op.Cancel.Token.ThrowIfCancellationRequested();
                if(status!="pending")
                {
                    op.Outcome=status;
                    op.ThinkingTime.Stop();op.ProcessingTime.Stop();
                    var unfinished=op.ToolEvents.Where(AgentTurnRecording.IsUnfinished).ToArray();
                    foreach(var item in unfinished)
                    {
                        item.Status=status=="cancelled" || status=="interrupted"?status:"error";
                        item.Summary+=(status=="cancelled"?TextResources.Get("conversationSession.updateReply.itemSummary"):TextResources.Get("conversationSession.updateReply.itemSummary.alternativeA"));
                        PlaceToolResult(op,item);
                    }
                    FinishAgentTurnSegment(op,content,status,true,unfinished,generatedPlan);
                }
                if(relationshipSuccess && status=="complete"){
                    // First completion consumes logical-input eligibility even if
                    // growth is disabled or its original event remains in the outbox.
                    op.History.BindRelationship(op.ReplyId,op.RelationshipCompanionId,op.RelationshipEventId,op.RelationshipWork,true);
                    op.History.MarkRelationshipSucceeded(op.RelationshipEventId);op.RelationshipSucceeded=true;
                }
                var updated=op.History.Update(op.ReplyId,content,status,op.Reasoning.ToString(),op.ThinkingTime.ElapsedMilliseconds,op.ToolEvents,op.ProcessingTime.ElapsedMilliseconds,generatedPlan,status=="pending"?op.ReplyRetryAttempt:0,
                    status=="pending"?op.Attention:WorkAttention.None);
                if(updated!=null && op.PersonaId==personaId && MessageUpdated!=null)MessageUpdated(updated);
                if(persist){Save(op.PersonaId,op.History);op.Checkpoint.Restart();}
            }
        }
        private void AppendReasoning(Operation op,string delta)
        {
            if(String.IsNullOrEmpty(delta))return;
            lock(gate){if(disposed || active!=op || op.Cancel.IsCancellationRequested)return;op.ReplyRetryAttempt=0;SetRuntimeAction(op,"running");if(op.Reasoning.Length>50000-delta.Length){if(!op.Snapshot.AgentEnabled)throw new ApiException(TextResources.Get("conversationSession.appendReasoning.text"));op.Reasoning.Remove(0,Math.Min(op.Reasoning.Length,op.Reasoning.Length+delta.Length-50000));}op.Reasoning.Append(delta.Length>50000?delta.Substring(delta.Length-50000):delta);UpdateReply(op,op.Partial.ToString(),"pending",op.Checkpoint.ElapsedMilliseconds>=1000);}
        }
        private void AppendToolEvent(Operation op,AgentToolEvent item)
        {
            lock(gate)
            {
                if(disposed || active!=op || op.Cancel.IsCancellationRequested)return;
                SetRuntimeAction(op,item.Status=="waiting_approval"?"waiting":item.Status=="error"?"failed":item.Status=="complete"?"review":"running");
                if(item.Status=="running")op.ThinkingTime.Start();
                int index=op.ToolEvents.FindIndex(e=>e.Id==item.Id);
                item=item.Copy();
                item.StartedAt=index>=0?op.ToolEvents[index].StartedAt:item.StartedAt;
                if(item.Status=="running" && !item.StartedAt.HasValue)item.StartedAt=DateTime.UtcNow;
                if(!AgentTurnRecording.IsUnfinished(item))
                {
                    if(index>=0 && op.ToolEvents[index].TranscriptOffset.HasValue)
                    {
                        item.TranscriptOffset=op.ToolEvents[index].TranscriptOffset;
                        item.TranscriptOrder=op.ToolEvents[index].TranscriptOrder;
                    }
                    else PlaceToolResult(op,item);
                }
                if(index>=0)op.ToolEvents[index]=item;
                else{op.ToolEvents.Add(item);if(op.ToolEvents.Count>100)op.ToolEvents.RemoveAt(0);}
                var recording=ActiveAgentTurnRecording(op);
                if(recording!=null){recording.Tool(item);op.History.MarkAgentTurn(op.ReplyId,recording.StreamId,recording.Revision);}
                UpdateReply(op,op.Partial.ToString(),"pending",op.Checkpoint.ElapsedMilliseconds>=1000);
            }
        }
        static void PlaceToolResult(Operation op,AgentToolEvent item)
        {
            item.TranscriptOffset=op.Partial.Length;
            item.TranscriptOrder=++op.ToolResultOrder;
        }
        internal static string EnsureDefaultWorkDirectory(string configured)
        {
            string path=System.IO.Path.GetFullPath(configured??"");
            string defaultPath=System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"data","agent-workspace"));
            if(!System.IO.Directory.Exists(path))
            {
                if(!String.Equals(path,defaultPath,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException(TextResources.Get("conversationSession.openAgentWorkspace.text"));
                for(var directory=new System.IO.DirectoryInfo(path);directory!=null;directory=directory.Parent)
                    if(directory.Exists && (directory.Attributes&System.IO.FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException(TextResources.Get("conversationSession.openAgentWorkspace.text.alternativeA"));
                System.IO.Directory.CreateDirectory(path);
            }
            return path;
        }
        public static AgentWorkspace OpenAgentWorkspace(PetSettings settings,IAgentApprovalProvider approval=null,McpConnectionManager mcp=null,string approvalIntent=null)
        {
            string path=EnsureDefaultWorkDirectory(settings.AgentWorkspace);
            try{var workspace=new AgentWorkspace(path,settings.AgentApprovalMode==AgentApprovalMode.Legacy&&!settings.AgentFullAccess){ReadOnly=settings.AgentPlanMode,BackupEnabled=settings.AgentBackupFiles,ContextTokenLimit=ModelContextCapacity.Budget(settings.Text,settings.AgentContextTokenLimit),CommandTimeoutSeconds=settings.AgentCommandTimeoutSeconds};workspace.ConfigureGitHubAutomation(settings);string kernelRoot=System.IO.Path.Combine(path,".deskpet-agent-kernel");workspace.ConfigureKernel(AgentPermissionRuntime.DefaultWorkspacePolicy(),new AgentAuditLog(kernelRoot),approval,new ExecutionClaimStore(kernelRoot),null);workspace.ConfigureAgentProfile(new AgentProfileRegistry().Get(settings.AgentPlanMode?"plan":"build"));workspace.ConfigureCapabilities(AgentCapabilityResolver.Resolve(settings,null));workspace.ConfigureInstructions(settings.AgentTrustProjectInstructions,settings.AgentGlobalInstructions,settings.AgentSkillsDirectory);workspace.ConfigureAccessPolicy(settings,approvalIntent);workspace.ConfigureWorkers(()=>new ApiClient(),settings.Text,LocalSubagent.Enabled(settings));workspace.ConfigureTerminal(settings.AgentTerminalPolicy);if(mcp!=null)foreach(var transport in mcp.ConnectedTransports())workspace.ConfigureMcp(transport);workspace.ConfigureDesktopSession();return workspace;}
            catch(Exception e){if(!(e is ArgumentException || e is UnauthorizedAccessException || e is System.IO.IOException || e is PlatformNotSupportedException))throw;throw new InvalidOperationException(TextResources.Get("conversationSession.openAgentWorkspace.text.alternativeB"));}
        }
        void RecordAgentTask(Operation op,AgentTaskState task)
        {
            if(op.Codex==null)
                PublishContextUsage(op,task.EstimatedContextTokens,op.Snapshot.Text.ContextWindowTokens,task.ContextInputBudget>0?task.ContextInputBudget:AgentContextPolicy.Resolve(ModelContextCapacity.Budget(op.Snapshot.Text,op.Snapshot.AgentContextTokenLimit)).InputBudget,task.ContextStatus,task.ContextCompactions);
            lock(gate){if(disposed || active!=op)return;agentTasks[op.PersonaId]=task.Copy();op.History.UpdateAgentTaskSummary(task);if(task.Status!="running")Save(op.PersonaId,op.History);}
            if(taskStore!=null)taskStore.SaveAsync(task);var changed=AgentTaskChanged;if(changed!=null)changed();
        }
        static void FinishAgentTask(Operation op,string status,string notice)
        {
            var workspace=op.Workspace;
            if(workspace==null || op.AgentTaskFinished || workspace.TaskState==null)return;
            op.AgentTaskFinished=true;
            bool needsReview = workspace.NeedsReconciliation;
#if !PORTABLE
            if (!needsReview && op.Snapshot.AgentEnabled && status != "complete") needsReview = workspace.CheckCodexRecovery();
#endif
            workspace.FinishTask(needsReview?"needs_reconciliation":status,notice);ComputerUseOperationOverlay.Finish();
        }
        public void LoadAgentTask(PetSettings settings)
        {using(Maintenance.EnterActivity()){
            if(taskStore==null || IsBusy)return;string id=PersonaId;string path;
            try{path=System.IO.Path.GetFullPath(settings.AgentWorkspace??"");}catch(ArgumentException){return;}
            var loaded=taskStore.Load(id,path);
            bool check=loaded!=null&&loaded.Status=="interrupted";
            if(check)loaded.Status="checking_recovery";
            lock(gate){if(active!=null || personaId!=id)return;if(loaded!=null)agentTasks[id]=loaded;else agentTasks.Remove(id);
                if(check)pendingReviewInspection=InspectLoadedReviewAsync(id,loaded,settings.Copy());}
            var changed=AgentTaskChanged;if(changed!=null)changed();
        }}
        public async Task<string> RestoreAgentFileAsync(string path,PetSettings settings)
        {
            var state=CurrentAgentTask;if(state==null)throw new InvalidOperationException(TextResources.Get("conversationSession.restoreAgentFileAsync.text"));ValidateTaskProject(state,settings);var op=Begin(settings,ConversationStage.Thinking);
            try{op.Workspace=OpenAgentWorkspace(op.Snapshot);op.Workspace.AttachKernelSession(kernelSession);op.History.LinkAgentTask(op.ReplyId,state.Id);op.Workspace.TaskChanged=task=>RecordAgentTask(op,task);op.Workspace.BeginTask(state);string result=await op.Workspace.ExecuteAsync("restore_file",new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new{path=path}),op.Cancel.Token);op.Workspace.FinishTask(TextResources.IsToolError(result)?"error":"complete",result);LastNotice=result;return result;}finally{End(op);}
        }
        public Task<AgentChangePreview> PreviewAgentChangeAsync(string path,PetSettings settings)
        {
            var state=CurrentAgentTask;if(state==null)throw new InvalidOperationException(TextResources.Get("conversationSession.previewAgentChangeAsync.text"));ValidateTaskProject(state,settings);var snapshot=settings.Copy();
            return Task.Run(delegate{using(var workspace=OpenAgentWorkspace(snapshot)){workspace.BeginTask(state);return workspace.PreviewChange(path,CancellationToken.None);}});
        }
        static void ValidateTaskProject(AgentTaskState task,PetSettings settings)
        {if(!String.Equals(System.IO.Path.GetFullPath(settings.AgentWorkspace).TrimEnd('\\','/'),System.IO.Path.GetFullPath(task.Workspace).TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException(TextResources.Get("conversationSession.validateTaskProject.text"));}
        public async Task ClearAgentTaskAsync(PetSettings settings)
        {
            string id=PersonaId;var op=Begin(settings,ConversationStage.Thinking);try{if(taskStore!=null){await taskStore.ClearAsync(id,settings.AgentWorkspace);if(taskStore.HasWarning(id,settings.AgentWorkspace))throw new InvalidOperationException(TextResources.Get("conversationSession.clearAgentTaskAsync.text"));}lock(gate)agentTasks.Remove(id);var changed=AgentTaskChanged;if(changed!=null)changed();}finally{End(op);}
        }
        public async Task RetryAgentTaskSaveAsync(){using(Maintenance.EnterActivity()){if(taskStore==null)return;await taskStore.RetryPendingAsync();if(!disposed && StateChanged!=null)StateChanged();}}
        public Task<string> GenerateTitleAsync(PetSettings settings,CancellationToken cancel)
        {return GenerateTitleForTurnAsync(settings,cancel,null);}
        internal async Task<string> GenerateTitleForTurnAsync(PetSettings settings,CancellationToken cancel,string turnId)
        {using(Maintenance.EnterActivity()){
            using(UsageTracking.BeginScope("title",kernelSession==null?null:kernelSession.ConversationId,kernelSession==null?null:kernelSession.ProjectId))
            {
            if(settings==null)throw new ArgumentNullException("settings");var source=History.Messages.Where(m=>(turnId==null||m.TurnId==turnId)&&(m.Role=="user"||m.Role=="assistant")).Take(2).ToList();if(source.Count==0)return TextResources.Get("conversationSession.generateTitleAsync.text");
            var request=new List<ChatMessage>{new ChatMessage("system",ReplyLanguagePolicy.Apply(""))};foreach(var message in source)request.Add(new ChatMessage(message.Role,message.Content));request.Add(new ChatMessage("user","请根据上面的对话生成一个简短会话标题。最多 24 个汉字或 12 个英文单词，不加引号、标点、前缀或解释，只输出标题。"));
            string raw=await api.ChatAsync(settings.Text.Copy(),request,cancel).ConfigureAwait(false);return NormalizeTitle(raw,source.FirstOrDefault(m=>m.Role=="user"));

            }
        }}
        static string NormalizeTitle(string raw,ChatMessage fallback)
        {
            string value=(raw??"").Split(new[]{"\r","\n"},StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??"";
            value=value.Trim().Trim('"','\'','“','”','「','」','【','】');value=System.Text.RegularExpressions.Regex.Replace(value,"^(标题|会话标题|对话标题)\\s*[:：]\\s*","",System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
            value=value.TrimEnd('：',':','，',',','。','.','！','!','？','?');if(value.Length>40)value=value.Substring(0,40).Trim();if(value.Length>0)return value;
            string fallbackText=(fallback==null?null:fallback.Content??"").Trim();if(fallbackText.Length>24)fallbackText=fallbackText.Substring(0,24).Trim();return fallbackText.Length>0?fallbackText:TextResources.Get("conversationSession.normalizeTitle.text");
        }
        public Task ResumeAgentTaskAsync(PetSettings settings,string name)
        {
            if(!settings.AgentEnabled)throw new InvalidOperationException(TextResources.Get("conversationSession.resumeAgentTaskAsync.text"));
            var state=CurrentAgentTask;if(state==null)throw new InvalidOperationException(TextResources.Get("conversationSession.resumeAgentTaskAsync.text.alternativeA"));
            if(!String.Equals(System.IO.Path.GetFullPath(settings.AgentWorkspace).TrimEnd('\\','/'),System.IO.Path.GetFullPath(state.Workspace).TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException(TextResources.Get("conversationSession.resumeAgentTaskAsync.text.alternativeB"));
            if(state.Status=="checking_recovery")return ResumeAfterInspectionAsync(settings,name,state.Id,pendingReviewInspection);
            if(state.Status=="needs_reconciliation"||state.Status=="review_ended")
                throw new InvalidOperationException(TextResources.Get("agentTaskState.beginTask.taskNotice"));
            string text=TextResources.Format("conversationSession.resumeAgentTaskAsync.textStateGoal",state.Goal);if(text.Length>8000)text=text.Substring(0,8000);
            return SendTextAsync(text,settings,name,resumeTask:state);
        }
        internal Func<ConversationWorkOptions> GoalOptions {get;set;}
        internal bool CanResumeAgentTask(AgentTaskState task)
        {
            if(task!=null&&(task.Status=="needs_reconciliation"||task.Status=="checking_recovery"||task.Status=="review_ended"))return false;
            if(task==null||String.IsNullOrEmpty(task.ConversationGoal))return true;
            var current=GoalOptions==null?null:GoalOptions();
            return current!=null&&current.Mode=="goal"&&!current.GoalPaused&&
                current.Goal==task.ConversationGoal&&current.GoalRevision==task.ConversationGoalRevision;
        }
        internal static string GoalTaskUnavailableNotice(){return TextResources.Get("workspaceGoal.staleTask");}
        internal string AttachmentDataRoot {get;set;}
        internal string AttachmentOwnerId {get;set;}
        internal bool AttachmentHistoryEnabled {get{return store!=null&&saveEnabled();}}
        public void ReportNotice(string message){LastNotice=message??"";if(!disposed && StateChanged!=null)StateChanged();}
        public void ReportNotice(LocalizedMessage message){if(message==null)throw new ArgumentNullException("message");SetLocalizedNotice(message);if(!disposed&&StateChanged!=null)StateChanged();}
        public async Task SpeakReplyAsync(string id,PetSettings settings)
        {
            ChatMessage reply;lock(gate)reply=History.Messages.FirstOrDefault(m=>m.Id==id && m.Role=="assistant");
            if(reply==null || String.IsNullOrWhiteSpace(reply.Content))throw new InvalidOperationException(TextResources.Get("conversationSession.speakReplyAsync.text"));
            Operation op=Begin(settings,ConversationStage.Speaking);
            try{await SpeakAudioAsync(op,MarkdownContent.PlainText(reply.Content),op.Snapshot).ConfigureAwait(false);}
            catch(OperationCanceledException){if(!op.SpeechCancel.IsCancellationRequested)throw;}
            finally{End(op);}
        }
        public async Task RegenerateAsync(string id,PetSettings settings,string petName)
        {
            Operation op=Begin(settings,ConversationStage.Thinking,delegate
            {
                ValidateTextRoute(settings);
                if (UsesDeepSeekWeb) throw new ApiException(TextResources.Get("deepSeekWeb.newTopic"));
                if(kernelSession!=null&&kernelSession.Codex!=null)throw new ApiException(TextResources.Get("codexWork.retryAsNewTurn"));
                History.ForRegeneration(id,"");
            });op.Regenerating=true;op.ReplyId=id;
            var original=op.History.Messages.First(m=>m.Id==id);op.RelationshipCompanionId=original.RelationshipCompanionId;op.RelationshipEventId=original.RelationshipEventId;op.RelationshipWork=original.RelationshipWork;op.RelationshipSucceeded=original.RelationshipSucceeded || op.History.RelationshipHasSucceeded(op.RelationshipEventId);
            try{await RequestReply(op,"",petName).ConfigureAwait(false);}catch(OperationCanceledException){SetLocalizedNotice(TextResources.Message("conversationSession.regenerateAsync.lastNotice"));throw;}finally{End(op);}
        }
        public async Task<bool> PreviewSpeechAsync(PetSettings settings,string name)
        {
            Operation op=Begin(settings,ConversationStage.Speaking);
            try
            {
                var voices=settings.ActiveVoiceRecommendations;
                var sample=voices!=null && !String.IsNullOrWhiteSpace(voices.SampleText)?voices.SampleText:TextResources.Format("conversationSession.previewSpeechAsync.speechSpeakAsync",name);
                await SpeakAudioAsync(op,sample,op.Snapshot).ConfigureAwait(false);
                SetLocalizedNotice(TextResources.Message("conversationSession.previewSpeechAsync.lastNotice"));return true;
            }
            catch(OperationCanceledException){if(op.SpeechCancel.IsCancellationRequested)return false;throw;}
            finally { FinishOperation(op); }
        }
        private async Task SpeakAudioAsync(Operation operation,string text,PetSettings settings)
        {
            using(var cancellation=CancellationTokenSource.CreateLinkedTokenSource(operation.Cancel.Token,operation.SpeechCancel.Token))
            {
                cancellation.Token.ThrowIfCancellationRequested();
                await speech.SpeakAsync(text,settings,cancellation.Token).ConfigureAwait(false);
            }
        }
        public void SetVolume(int volume) { lock(gate)if(active!=null)active.Live.Volume=Math.Max(0,Math.Min(100,volume));speech.SetVolume(volume); }
        public void StopSpeech()
        {
            CancellationTokenSource reading;
            lock(gate)reading=active==null?null:active.SpeechCancel;
            if(reading!=null)try{reading.Cancel();}catch(ObjectDisposedException){}
            speech.Stop();
        }
        public Task StopAsync(){return StopAsync(false);}
        internal Task StopGoalAsync(){return StopAsync(true);}

        async Task StopAsync(bool goalOnly)
        {
            Operation op;
            lock(gate)
            {
                op=active;
                if(goalOnly&&(op==null||String.IsNullOrWhiteSpace(op.Snapshot.AgentGoal)))return;
                CancelPredictions();
            }
            if(op==null) { speech.Stop();await FlushHistoryAsync();return; }
            try { op.Cancel.Cancel(); } catch(ObjectDisposedException) { return; }
            speech.Stop();
            if(op.Recorder!=null && !op.Finishing)
            { await Task.Run(delegate { op.Recorder.Dispose(); }); SetLocalizedNotice(TextResources.Message("conversationSession.stopAsync.lastNotice")); End(op); }
            await op.Complete.Task;
            await FlushHistoryAsync();
        }
        private void End(Operation op)
        {
            if(Interlocked.Exchange(ref op.Ended,1)!=0) return;
            if(op.Recorder!=null) {
                var failures=op.Recorder as IPcmMicrophone;
                if(failures!=null && op.RecordingFailure!=null)failures.Failed-=op.RecordingFailure;
                op.Recorder.Dispose();
            }
            lock(gate)
            {
                CloseAgentTurnRecording(op);
                if(Object.ReferenceEquals(active,op)){active=null;RuntimeAction=op.Outcome=="complete"?"review":op.Outcome=="error"?"failed":"idle";TerminalRevision++;}
            }
            if(op.Workspace!=null){op.Workspace.Dispose();op.Workspace=null;}op.Cancel.Dispose();op.SpeechCancel.Dispose();try{SetStage(ConversationStage.Idle);}finally{op.Complete.TrySetResult(true);if(op.Maintenance!=null)op.Maintenance.Dispose();}
        }
        static string ImageInputFailure(string code)
        {
            if(code=="description-timeout")return TextResources.Get("imageDescription.timeout");
            if(code=="description-network-error")return TextResources.Get("imageDescription.network");
            if(code=="description-invalid-result" || code=="description-failed")return TextResources.Get("imageDescription.failed");
            return TextResources.Get("imageDescription.unavailable");
        }
        public void Clear(){var ignored=ClearWithCompletion();}
        public Task<bool> ClearWithCompletion()
        {
            Task<bool> result;using(Maintenance.EnterActivity()){lock(gate){if(active!=null)throw new InvalidOperationException(TextResources.Get("conversationSession.clear.text"));History.Clear();if(imageInputRouter!=null)imageInputRouter.Clear();contextUsage.Remove(personaId);CancelPredictions();LastNotice="";bool kernelOk=true;
                if(resetDeepSeekWebTopic!=null)try{resetDeepSeekWebTopic(true);}catch(System.IO.IOException){kernelOk=false;}catch(UnauthorizedAccessException){kernelOk=false;}
                if(kernelSession!=null){kernelSession.Pending.Clear();kernelSession.Delivered.Clear();kernelSession.Events.Clear();kernelSession.Step=0;kernelSession.Sequence=0;kernelSession.RecoveryState="idle";}
                if(kernelStore!=null)try{kernelStore.Clear();kernelWarning="";kernelReadFailed=false;}catch(Exception e){if(!AgentSessionStore.StorageError(e))throw;kernelWarning=TextResources.Get("conversationSession.clear.kernelWarning");kernelOk=false;}
                if(store!=null){var cleared=History;bool accepted=kernelOk;result=store.ClearAsync(personaId).ContinueWith(t=>{bool historyOk=t.Status==TaskStatus.RanToCompletion&&String.IsNullOrEmpty(store.Warning);if(historyOk)cleared.ReconcileImageUsage();return historyOk&&accepted;});}else{History.ReconcileImageUsage();result=Task.FromResult(kernelOk);}
            }if(HistoryChanged!=null)HistoryChanged();}return result;
        }

        internal async Task SaveHistoryForCloseAsync()
        {using(Maintenance.EnterActivity()){
            await WaitForIdleAsync().ConfigureAwait(false);
            lock(gate)foreach(var entry in histories)Save(entry.Key,entry.Value);
            await FlushHistoryAsync().ConfigureAwait(false);
        }}
        public Task FlushHistoryAsync()
        {
            lock(gate){if(active!=null && active.ReplyId!=null)Save(active.PersonaId,active.History);return Task.WhenAll(imageRepairTail,store==null?Task.FromResult(0):store.FlushAsync(),taskStore==null?Task.FromResult(0):taskStore.FlushAsync());}
        }
        public string ExportHistory()
        {
            IList<ChatMessage> messages;string id;lock(gate){messages=History.Messages;id=personaId;}
            var result=new StringBuilder();result.Append(TextResources.Get("conversationSession.exportHistory.resultAppend")).Append(id).Append("\n\n");
            foreach(var message in messages)result.Append("## ").Append(message.Role=="user"?TextResources.Get("conversationSession.exportHistory.resultAppend.alternativeA"):TextResources.Get("conversationSession.exportHistory.resultAppend.alternativeB")).Append(" · ").Append(message.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")).Append(" · ").Append(message.Status).Append(" · ").Append(message.Source).Append("\n\n").Append(message.Content).Append("\n\n");
            return result.ToString();
        }
        public void Dispose()
        {
            FlushDraft();if(draftStore!=null)draftStore.WarningChanged-=OnWarningChanged;
            Operation op;
            lock(gate)
            {
                if(disposed)return;disposed=true;CancelPredictions();op=active;
                if(op!=null&&op.ReplyId!=null)
                {
                    var current=op.History.Messages.FirstOrDefault(m=>m.Id==op.ReplyId);
                    if(current!=null&&current.Status=="pending")
                    {
                        FinishAgentTurnSegment(op,current.Content,"interrupted",true,null);
                        op.History.Update(op.ReplyId,current.Content,"interrupted",processingMilliseconds:op.ProcessingTime.ElapsedMilliseconds);
                    }
                    CloseAgentTurnRecording(op);
                    Save(op.PersonaId,op.History);
                }
            }
            if(Relationships!=null)Relationships.Changed-=OnWarningChanged;
            if(store!=null)store.WarningChanged-=OnWarningChanged;
            if(op!=null)
            { try {op.Cancel.Cancel();}catch(ObjectDisposedException){} if(op.Recorder!=null) op.Recorder.Dispose(); if(!op.Finishing && Stage==ConversationStage.Recording) End(op); }
            DisposeOwnedProactiveEvents();if(imageInputRouter!=null)imageInputRouter.Clear();if(taskStore!=null)taskStore.WarningChanged-=OnWarningChanged;speech.Dispose(); api.Dispose();RetireMaintenanceRegistration();
            Task.WhenAll(store==null?Task.FromResult(0):store.FlushAsync(),op==null?Task.FromResult(true):op.Complete.Task).ContinueWith(t=>{
                lock(gate)
                {
                    foreach(var log in histories.Values)log.ReleaseImageUsage();
                    foreach(var candidate in workPluginCandidates.Values)candidate.Dispose();
                    workPluginCandidates.Clear();
                    if(WorkPluginSource!=null)WorkPluginSource.Dispose();
                }
            });
        }
    }
}
