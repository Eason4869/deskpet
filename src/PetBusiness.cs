using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;

namespace Dafeiyu
{
    public sealed class HoverInteraction
    {
        public bool Active {get;private set;}
        public bool Update(bool overBody,bool insideWindow,bool allowed)
        {
            if(!insideWindow){Active=false;return false;}
            if(Active || !overBody)return false;
            Active=true;return allowed;
        }
    }
    public sealed class GazeController
    {
        // Continuous clockwise direction, in sixteenths of a full turn.
        public double Direction { get; private set; }
        public void Reset(double direction) { Direction=(direction%16+16)%16; }
        public void Advance(double dx,double dy,double seconds)
        {
            if(Double.IsNaN(seconds) || Double.IsInfinity(seconds) || seconds<=0 || dx*dx+dy*dy<256) return;
            double target=(Math.Atan2(dx,-dy)*8/Math.PI+16)%16;
            double distance=(target-Direction+24)%16-8;
            Reset(Direction+distance*(1-Math.Exp(-12*seconds)));
        }
        public int Frame(int multiplier) { return (int)Math.Round(Direction*multiplier)%(16*multiplier); }
    }

    public sealed class AnimationPlayer
    {
        public static readonly string[] States = { "idle", "running-right", "running-left", "waving", "jumping", "failed", "waiting", "running", "review" };
        public static string[] Labels {get{return new[]{ TextResources.Get("petBusiness.labels.labels"), TextResources.Get("petBusiness.labels.labels.alternativeA"), TextResources.Get("petBusiness.labels.labels.alternativeB"), TextResources.Get("petBusiness.labels.labels.alternativeC"), TextResources.Get("petBusiness.labels.labels.alternativeD"), TextResources.Get("petBusiness.labels.labels.alternativeE"), TextResources.Get("petBusiness.labels.labels.alternativeF"), TextResources.Get("petBusiness.labels.labels.alternativeG"), TextResources.Get("petBusiness.labels.labels.alternativeH") };}}
        public static readonly int[] Counts = { 6, 8, 8, 4, 5, 8, 6, 6, 6 };
        private static readonly double[] Periods = { .17, .11, .11, .16, .13, .16, .19, .18, .18 };
        private double elapsed;
        private double duration;
        private double requestedDuration;
        private OutfitClipDefinition activeClip;
        public Func<string,OutfitClipDefinition> ClipOverride {get;set;}
        public void RefreshClip()
        {
            double previousElapsed=elapsed;
            string state=State;double requested=requestedDuration;Play(state,requested);
            elapsed=previousElapsed;
        }
        public double Elapsed {get{return elapsed;}}
        private readonly double runningFramePeriod;
        private readonly double[] naturalDurations;
        public int FrameMultiplier { get; private set; }
        public string State { get; private set; }
        public int Frame { get; private set; }
        public int Row { get { return Array.IndexOf(States, State); } }
        public AnimationPlayer(int frameMultiplier=1,double runningFramePeriod=.11,double[] naturalDurations=null)
        {
            if(frameMultiplier!=1 && frameMultiplier!=8) throw new ArgumentOutOfRangeException("frameMultiplier");
            if(runningFramePeriod<=0 || Double.IsNaN(runningFramePeriod) || Double.IsInfinity(runningFramePeriod)) throw new ArgumentOutOfRangeException("runningFramePeriod");
            this.runningFramePeriod=runningFramePeriod;
            if(naturalDurations!=null && (naturalDurations.Length!=States.Length || naturalDurations.Any(v=>v<0 || Double.IsNaN(v) || Double.IsInfinity(v))))throw new ArgumentException("Invalid action durations.");
            this.naturalDurations=naturalDurations==null?null:(double[])naturalDurations.Clone();
            FrameMultiplier=frameMultiplier; Play("idle", 0);
        }
        public void Play(string state, double seconds)
        {
            if (Array.IndexOf(States, state) < 0) throw new ArgumentException("Unknown animation state.");
            State = state; Frame = 0; elapsed = 0;requestedDuration=Math.Max(0,seconds);
            activeClip=ClipOverride==null?null:ClipOverride(state);
            duration=naturalDurations!=null && naturalDurations[Row]>0 ? naturalDurations[Row] : requestedDuration;
            if(activeClip!=null) {
                double cycle=activeClip.FrameCount/activeClip.Fps;
                duration=activeClip.Loop?(requestedDuration>0?Math.Max(1,Math.Ceiling(requestedDuration/cycle))*cycle:0):
                    (requestedDuration>0 || state=="jumping"?cycle:0);
            }
        }
        public void Advance(double seconds)
        {
            if (seconds < 0 || Double.IsNaN(seconds) || Double.IsInfinity(seconds)) return;
            elapsed += seconds;
            if (duration > 0 && elapsed >= duration) { Play("idle", 0); return; }
            if(activeClip!=null) {
                int sample=(int)Math.Floor((elapsed+1e-9)*activeClip.Fps);
                Frame=activeClip.Loop?sample%activeClip.FrameCount:Math.Min(activeClip.FrameCount-1,sample);return;
            }
            double period=Row==1 || Row==2 ? runningFramePeriod : Periods[Row];
            double phase=elapsed / period * FrameMultiplier;
            int count=Counts[Row]*FrameMultiplier;
            // A timed jump lands once. Its requested duration can extend beyond
            // the source cycle, so hold the landing pose until returning to idle.
            Frame = State=="jumping" && duration>0 ? (int)Math.Min(count-1,phase) : (int)(phase%count);
        }
    }

    [DataContract]
    public sealed class AgentReplyChangeSummary
    {
        [DataMember] public string TaskId,Workspace,Status;
        [DataMember(EmitDefaultValue=false)] public string PluginSource;
        [DataMember] public List<AgentChange> Changes=new List<AgentChange>();
        [DataMember(EmitDefaultValue=false)] public List<AgentDeliveryRecord> DeliveryRecords;
        [DataMember(EmitDefaultValue=false)] public List<AgentPlanStep> PendingSteps;
        internal bool HasDelivery{get{return (Changes!=null&&Changes.Count>0)||(DeliveryRecords!=null&&DeliveryRecords.Count>0)||(PendingSteps!=null&&PendingSteps.Count>0);}}
        static List<AgentPlanStep> Pending(IEnumerable<AgentPlanStep> steps)
        {return (steps??Enumerable.Empty<AgentPlanStep>()).Where(s=>s!=null&&s.Status!="complete"&&!String.IsNullOrWhiteSpace(s.Text)).Select(s=>s.Copy()).ToList();}
        public AgentReplyChangeSummary Copy()
        { return new AgentReplyChangeSummary{TaskId=TaskId,Workspace=Workspace,Status=Status,PluginSource=PluginSource,Changes=CopyChanges(Changes),DeliveryRecords=AgentDeliveryRecord.CopyRecords(DeliveryRecords),PendingSteps=Pending(PendingSteps)}; }
        public static AgentReplyChangeSummary FromTask(AgentTaskState task)
        { return task==null?null:new AgentReplyChangeSummary{TaskId=task.Id,Workspace=task.Workspace,Status=task.Status,PluginSource=task.PluginSource,Changes=CopyChanges(task.Changes),DeliveryRecords=AgentDeliveryRecord.FromTask(task),PendingSteps=Pending(task.Plan)}; }
        public AgentTaskState ToTask()
        { return new AgentTaskState{Id=TaskId,Workspace=Workspace,Status=Status,PluginSource=PluginSource,Changes=CopyChanges(Changes),DeliveryRecords=AgentDeliveryRecord.CopyRecords(DeliveryRecords),Plan=Pending(PendingSteps)}; }
        static List<AgentChange> CopyChanges(IEnumerable<AgentChange> changes)
        { return changes==null?new List<AgentChange>():changes.Where(c=>c!=null).Select(c=>c.Copy()).ToList(); }
    }

    [DataContract]
    public sealed class ChatMessage
    {
        [DataMember] public string Id { get; private set; }
        [DataMember] public string TurnId { get; private set; }
        [DataMember] public string Role { get; private set; }
        [DataMember] public string Content { get; private set; }
        [DataMember] public string Reasoning { get; private set; }
        [DataMember] public long ReasoningMilliseconds { get; private set; }
        [DataMember] public bool WorkMode { get; private set; }
        [DataMember(EmitDefaultValue=false)] public string CompanionSkinId { get; private set; }
        [DataMember(EmitDefaultValue=false)] public string RelationshipCompanionId {get;internal set;}
        [DataMember(EmitDefaultValue=false)] public string RelationshipEventId {get;internal set;}
        [DataMember] public bool RelationshipWork {get;internal set;}
        [DataMember] public bool RelationshipSucceeded {get;internal set;}
        [DataMember] public string AgentTaskId { get; internal set; }
        [DataMember(EmitDefaultValue=false)] internal bool IsGeneratedPlan { get; set; }
        [DataMember(EmitDefaultValue=false)] internal string AgentTurnStreamId { get; set; }
        [DataMember(EmitDefaultValue=false)] internal long AgentTurnRevision { get; set; }
        [DataMember(EmitDefaultValue=false)] public AgentReplyChangeSummary ChangeSummary { get; set; }
        [DataMember(EmitDefaultValue=false)] internal List<AgentChildResult> AgentChildren { get; set; }
        [DataMember] public DateTime? ProcessingStartedAt { get; private set; }
        [DataMember] public long ProcessingMilliseconds { get; private set; }
        [DataMember] public List<ChatAttachment> Attachments { get; private set; }
        [DataMember(EmitDefaultValue=false)] public List<GeneratedImage> GeneratedImages { get; private set; }
        [DataMember(EmitDefaultValue=false)] public List<string> ImageGenerationTaskIds { get; set; }
        [DataMember] public List<AgentToolEvent> ToolEvents { get; private set; }
        [DataMember] public string Status { get; private set; }
        [DataMember] public string Source { get; private set; }
        [DataMember(EmitDefaultValue=false)] internal WorkReferenceBadge WorkReference {get;set;}
        [DataMember(EmitDefaultValue=false)] public bool SyntheticInput {get;internal set;}
        [DataMember(EmitDefaultValue=false)] public string QuestionPrompt { get; internal set; }
        [DataMember(EmitDefaultValue=false)] internal string QuestionReplyId { get; set; }
        [DataMember(EmitDefaultValue=false)] internal string QuestionCallId { get; set; }
        [DataMember(EmitDefaultValue=false)] internal int? QuestionTranscriptOffset { get; set; }
        [DataMember(EmitDefaultValue=false)] internal long QuestionTranscriptOrder { get; set; }
        public int ReplyRetryAttempt { get; internal set; }
        internal WorkAttention ReplyAttention { get; set; }
        [DataMember] public DateTime Timestamp { get; private set; }
        public ChatMessage(string role, string content) : this(role,content,Guid.NewGuid().ToString("N"),"complete","text") { }
        public ChatMessage(string role,string content,string turnId,string status,string source)
        { Id=Guid.NewGuid().ToString("N");TurnId=turnId;Role=role;Content=content??"";Status=status;Source=source;Timestamp=DateTime.UtcNow; }
        internal static string QuestionAnswerPreview(string text)
        {
            const int PreviewLength=100;
            var elements=System.Globalization.StringInfo.ParseCombiningCharacters(text);
            int end=elements.Length>PreviewLength?elements[PreviewLength]:text.Length;
            int firstBreak=text.IndexOf('\n');
            if(firstBreak>=0)
            {
                int secondBreak=text.IndexOf('\n',firstBreak+1);
                if(secondBreak>=0)end=Math.Min(end,secondBreak);
            }
            return end<text.Length?text.Substring(0,end).TrimEnd():null;
        }
        public ChatMessage Copy() { return Copy(true); }
        internal ChatMessage Copy(bool includeAgentChildren)
        {
            var copy=(ChatMessage)MemberwiseClone();copy.SetAttachments(Attachments);copy.SetTools(ToolEvents);copy.SetGeneratedImages(GeneratedImages);copy.ImageGenerationTaskIds=ImageGenerationTaskIds==null?null:new List<string>(ImageGenerationTaskIds);copy.ChangeSummary=ChangeSummary==null?null:ChangeSummary.Copy();
            copy.AgentChildren=includeAgentChildren&&AgentChildren!=null?AgentChildren.Where(child=>child!=null).Select(child=>child.Copy()).ToList():null;
            return copy;
        }
        internal void SetGeneratedImages(IEnumerable<GeneratedImage> images) { GeneratedImages=images==null?null:images.Where(i=>i!=null).Take(20).Select(i=>i.Copy()).ToList(); }
        internal void SetTools(IEnumerable<AgentToolEvent> tools) { ToolEvents=tools==null?null:tools.Select(t=>t.Copy()).ToList(); }
        internal void SetAttachments(IEnumerable<ChatAttachment> files) { Attachments=files==null?null:files.Select(f=>f.Copy()).ToList(); }
        internal void SetReasoning(string text,long milliseconds) { Reasoning=text??"";ReasoningMilliseconds=milliseconds; }
        internal void StartProcessing(bool workMode,DateTime? startedAt=null,string skinId=null) { WorkMode=workMode;ProcessingStartedAt=startedAt??DateTime.UtcNow;ProcessingMilliseconds=0;if(!String.IsNullOrWhiteSpace(skinId))CompanionSkinId=skinId; }
        internal void SetProcessingTime(long milliseconds) { ProcessingMilliseconds=Math.Max(0,milliseconds); }
        public string ProcessingLabel(DateTime now)
        {
            long milliseconds=Status=="pending" && ProcessingStartedAt.HasValue?Math.Max(ProcessingMilliseconds,(long)(now.ToUniversalTime()-ProcessingStartedAt.Value).TotalMilliseconds):ProcessingMilliseconds;
            long seconds=Math.Max(0,milliseconds/1000);
            string duration=seconds>=3600?TextResources.Format("petBusiness.processingLabel.durationSeconds",(seconds/3600),(seconds%3600/60),(seconds%60)):seconds>=60?TextResources.Format("petBusiness.processingLabel.durationSeconds.alternativeA",(seconds/60),(seconds%60)):TextResources.Format("petBusiness.processingLabel.durationSeconds.alternativeB",seconds);
            return (WorkMode?TextResources.Get("petBusiness.processingLabel.text"):TextResources.Get("petBusiness.processingLabel.text.alternativeA"))+duration;
        }
        internal void Update(string content,string status) { Content=content??"";Status=status; }
        internal void Normalize()
        {
            Id=String.IsNullOrEmpty(Id)?Guid.NewGuid().ToString("N"):Id;
            TurnId=String.IsNullOrEmpty(TurnId)?Id:TurnId;Content=Content??"";Source=Source??"text";
            if(Status=="pending")Status="interrupted";
            if(ToolEvents!=null)foreach(var item in ToolEvents.Where(t=>t!=null && t.Status=="running")){item.Status="error";item.Summary+=TextResources.Get("petBusiness.normalize.itemSummary");}
            if(AgentChildren!=null)foreach(var child in AgentChildren)child.RecoverInterrupted();
            if(Status!="complete" && Status!="interrupted" && Status!="cancelled" && Status!="error")Status="interrupted";
        }
    }
    public sealed class ConversationLog
    {
        const int MaximumStoredSubagents=128;
        private readonly List<ChatMessage> messages = new List<ChatMessage>();
        private readonly HashSet<string> retainedImageReplies=new HashSet<string>();
        private readonly object gate=new object();
        ImageAssetUsageRegistry imageUsage;
        readonly Dictionary<string,IDisposable> imageLeases=new Dictionary<string,IDisposable>(StringComparer.Ordinal);
        public void ConfigureImageUsage(ImageAssetUsageRegistry usage){lock(gate){if(imageUsage!=null&&!Object.ReferenceEquals(imageUsage,usage))throw new InvalidOperationException(TextResources.Get("petBusiness.configureImageUsage.text"));imageUsage=usage;LeaseImageKeys(ImageAssetUsageRegistry.ReferenceKeys(messages));}}
        void LeaseImageKeys(IEnumerable<string> keys){if(imageUsage==null)return;foreach(string key in keys)if(!imageLeases.ContainsKey(key))imageLeases.Add(key,imageUsage.Acquire(key,"memory-history"));}
        internal void ReconcileImageUsage(){lock(gate){var current=new HashSet<string>(ImageAssetUsageRegistry.ReferenceKeys(messages),StringComparer.Ordinal);foreach(string key in imageLeases.Keys.Where(k=>!current.Contains(k)).ToArray()){imageLeases[key].Dispose();imageLeases.Remove(key);}}}
        public void ReleaseImageUsage(){lock(gate){foreach(var lease in imageLeases.Values)lease.Dispose();imageLeases.Clear();}}
        public IList<ChatMessage> Messages { get { lock(gate)return messages.Select(m=>m.Copy()).ToList().AsReadOnly(); } }
        internal ChatMessage LatestGeneratedPlan
        {
            get
            {
                lock(gate)
                {
                    var plan=messages.FindLast(message=>message.Role=="assistant"&&message.IsGeneratedPlan&&message.Status=="complete"&&!String.IsNullOrWhiteSpace(message.Content));
                    return plan==null?null:plan.Copy(false);
                }
            }
        }
        public void Commit(string user, string assistant)
        {
            Commit(user,assistant,"text");
        }
        public void Commit(string user,string assistant,string source)
        {
            lock(gate) { string turn=Guid.NewGuid().ToString("N");messages.Add(new ChatMessage("user",user,turn,"complete",source));messages.Add(new ChatMessage("assistant",assistant,turn,"complete",source));Trim(); }
        }
        public ChatMessage RegisterProactive(string eventId,string text)
        {
            if(String.IsNullOrWhiteSpace(eventId) || String.IsNullOrWhiteSpace(text))throw new ArgumentException("A proactive event and text are required.");
            lock(gate){string turn="proactive-"+eventId;var existing=messages.Find(m=>m.TurnId==turn && m.Role=="assistant" && m.Source=="proactive");if(existing!=null)return existing.Copy();var message=new ChatMessage("assistant",text,turn,"complete","proactive");messages.Add(message);Trim();return message.Copy();}
        }
        public ChatMessage BeginTurn(string text,string source,out ChatMessage user)
        {return BeginTurn(text,source,out user,null);}

        internal ChatMessage BeginTurn(string text,string source,out ChatMessage user,WorkReferenceBadge workReference)
        {
            lock(gate) { string turn=Guid.NewGuid().ToString("N");var u=new ChatMessage("user",text,turn,"complete",source){WorkReference=workReference};var a=new ChatMessage("assistant","",turn,"pending",source);messages.Add(u);messages.Add(a);Trim();user=u.Copy();return a.Copy(); }
        }
        internal ChatMessage MarkSyntheticInput(string id){lock(gate){var message=messages.Find(m=>m.Id==id && m.Role=="user");if(message==null)return null;message.SyntheticInput=true;return message.Copy();}}
        // Show accepted guidance immediately; its stable turn ID lets delivery reuse
        // this receipt without sending an unpaired user message in normal history.
        public ChatMessage RegisterGuidance(string id,string text,IEnumerable<ChatAttachment> attachments)
        {
            lock(gate){string turn="guide-"+id;var user=messages.Find(m=>m.TurnId==turn && m.Role=="user");if(user==null){user=new ChatMessage("user",text,turn,"complete","guide");messages.Add(user);}else user.Update(text,"complete");user.SetAttachments(attachments);Trim();return user.Copy();}
        }
        public ChatMessage BeginGuidance(string id,string text,out ChatMessage user)
        {
            lock(gate){string turn="guide-"+id;var u=messages.Find(m=>m.TurnId==turn && m.Role=="user");if(u==null){u=new ChatMessage("user",text,turn,"complete","guide");messages.Add(u);}var reply=messages.Find(m=>m.TurnId==turn && m.Role=="assistant");if(reply==null){reply=new ChatMessage("assistant","",turn,"pending","guide");messages.Insert(messages.IndexOf(u)+1,reply);}else{reply.Update("","pending");reply.AgentTurnStreamId=null;reply.AgentTurnRevision=0;}Trim();user=u.Copy();return reply.Copy();}
        }
        public ChatMessage StartProcessing(string id,bool workMode,DateTime? startedAt=null,string skinId=null) { lock(gate){var message=messages.Find(m=>m.Id==id);if(message==null)return null;message.StartProcessing(workMode,startedAt,skinId);return message.Copy();} }
        internal void MarkAgentTurn(string id,string streamId,long revision)
        {
            lock(gate)
            {
                var reply=messages.Find(m=>m.Id==id&&m.Role=="assistant");
                if(reply==null)return;
                reply.AgentTurnStreamId=streamId;
                reply.AgentTurnRevision=revision;
            }
        }
        internal void RetainImageReply(string id,bool retain){lock(gate){if(retain)retainedImageReplies.Add(id);else retainedImageReplies.Remove(id);}}
        internal void RemoveEmptyReply(string id)
        {
            lock(gate)
            {
                if(messages.Any(m=>m.QuestionReplyId==id))return;
                messages.RemoveAll(m=>m.Id==id&&!retainedImageReplies.Contains(id)&&m.Role=="assistant"&&String.IsNullOrEmpty(m.Content)&&String.IsNullOrEmpty(m.Reasoning)&&(m.ImageGenerationTaskIds==null||m.ImageGenerationTaskIds.Count==0)&&(m.GeneratedImages==null||m.GeneratedImages.Count==0)&&(m.ToolEvents==null||m.ToolEvents.Count==0)&&(m.AgentChildren==null||m.AgentChildren.Count==0));
            }
        }
        internal void PersistGeneratedImages(GeneratedImageStore assets)
        {
            lock(gate)foreach(var message in messages.Where(m=>m.GeneratedImages!=null&&m.GeneratedImages.Any(i=>i.Temporary)))
            {if(assets==null)throw new System.IO.IOException(TextResources.Get("petBusiness.persistGeneratedImages.text"));message.SetGeneratedImages(message.GeneratedImages.Select(i=>i.Temporary?assets.Promote(i.Id):i));}
        }
        internal void LinkAgentTask(string id,string taskId){lock(gate){var message=messages.Find(m=>m.Id==id);if(message!=null){if(message.AgentTaskId!=taskId)message.ChangeSummary=null;message.AgentTaskId=taskId;}}}
        internal void UpdateAgentTaskSummary(AgentTaskState task)
        {
            if(task==null || String.IsNullOrEmpty(task.Id))return;
            lock(gate)
            {
                var linked=messages.Where(m=>m.Role=="assistant"&&m.AgentTaskId==task.Id).ToArray();
                foreach(var message in linked)message.ChangeSummary=AgentReplyChangeSummary.FromTask(task);
                if(linked.Length==0||task.Children==null||task.Children.Count==0)return;
                var reply=linked[linked.Length-1];
                reply.AgentChildren=MergeChildRows(task.Children,reply.AgentChildren).Select(child=>child.ArchiveCopy()).ToList();
                PruneAgentChildren();
            }
        }

        internal IReadOnlyList<AgentChildResult> Subagents(AgentTaskState current)
        {
            lock(gate)
            {
                var rows=new List<AgentChildResult>();
                var seen=new HashSet<string>(StringComparer.Ordinal);
                bool includedCurrent=false;
                for(int index=messages.Count-1;index>=0;index--)
                {
                    var message=messages[index];
                    if(message.Role!="assistant")continue;
                    if(!includedCurrent&&current!=null&&!String.IsNullOrEmpty(current.Id)&&message.AgentTaskId==current.Id)
                    {
                        AddChildRows(MergeChildRows(current.Children,message.AgentChildren),rows,seen);
                        includedCurrent=true;
                    }
                    else AddChildRows(message.AgentChildren,rows,seen);
                }
                return rows.AsReadOnly();
            }
        }

        static bool HasChildId(AgentChildResult child) { return child!=null&&!String.IsNullOrEmpty(child.Id); }

        static IEnumerable<AgentChildResult> MergeChildRows(IEnumerable<AgentChildResult> latest,IEnumerable<AgentChildResult> previous)
        {
            return (latest??Enumerable.Empty<AgentChildResult>()).Concat(previous??Enumerable.Empty<AgentChildResult>())
                .Where(HasChildId).GroupBy(child=>child.Id,StringComparer.Ordinal)
                .Select(group=>group.OrderBy(child=>child.IsInProgress).ThenByDescending(child=>child.FinishedUtc.HasValue).First())
                .OrderByDescending(child=>child.CreatedUtc);
        }

        static void AddChildRows(IEnumerable<AgentChildResult> children,List<AgentChildResult> rows,HashSet<string> seen)
        {
            if(children==null)return;
            foreach(var child in children.Where(HasChildId).OrderByDescending(child=>child.CreatedUtc))
                if(rows.Count<MaximumStoredSubagents&&seen.Add(child.Id))rows.Add(child.Copy());
        }

        void PruneAgentChildren()
        {
            var kept=new HashSet<string>(StringComparer.Ordinal);
            for(int index=messages.Count-1;index>=0;index--)
            {
                var message=messages[index];
                if(message.AgentChildren==null)continue;
                message.AgentChildren.RemoveAll(child=>!HasChildId(child)||kept.Count>=MaximumStoredSubagents||!kept.Add(child.Id));
                if(message.AgentChildren.Count==0)message.AgentChildren=null;
            }
        }
        public ChatMessage Update(string id,string content,string status,string reasoning=null,long reasoningMilliseconds=0,IEnumerable<AgentToolEvent> tools=null,long? processingMilliseconds=null)
        {
            return Update(id,content,status,reasoning,reasoningMilliseconds,tools,processingMilliseconds,false);
        }
        internal ChatMessage Update(string id,string content,string status,string reasoning,long reasoningMilliseconds,IEnumerable<AgentToolEvent> tools,long? processingMilliseconds,bool generatedPlan,int retryAttempt=0,WorkAttention replyAttention=WorkAttention.None)
        {
            lock(gate) { var message=messages.Find(m=>m.Id==id);if(message==null)return null;if(message.Source=="proactive")return message.Copy();message.Update(content,status);message.IsGeneratedPlan=generatedPlan;message.ReplyRetryAttempt=retryAttempt;message.ReplyAttention=replyAttention;if(reasoning!=null)message.SetReasoning(reasoning,reasoningMilliseconds);if(tools!=null)message.SetTools(tools);if(processingMilliseconds.HasValue)message.SetProcessingTime(processingMilliseconds.Value);Trim();return message.Copy(); }
        }
        internal IList<ChatMessage> QuestionAnswersFor(string replyId)
        {
            lock(gate)return messages.Where(message=>message.QuestionReplyId==replyId).Select(message=>message.Copy()).ToArray();
        }
        internal ChatMessage InsertQuestionAnswer(string replyId,string callId,string question,string answer,int? transcriptOffset=null,long transcriptOrder=0)
        {
            lock(gate)
            {
                int index=messages.FindIndex(m=>m.Id==replyId && m.Role=="assistant" &&
                    (m.Status=="pending" || transcriptOffset.HasValue && m.Status=="complete"));
                if(index<0 || String.IsNullOrWhiteSpace(question) || String.IsNullOrWhiteSpace(answer) ||
                    messages.Any(m=>m.QuestionReplyId==replyId && m.QuestionCallId==callId))return null;
                var entry=new ChatMessage("user",answer,messages[index].TurnId,"complete","question-answer")
                {
                    QuestionPrompt=question,QuestionReplyId=replyId,QuestionCallId=callId,SyntheticInput=true,
                    QuestionTranscriptOffset=transcriptOffset,QuestionTranscriptOrder=transcriptOrder
                };
                messages.Insert(index,entry);
                Trim();
                return messages.Contains(entry)?entry.Copy():null;
            }
        }
        public void Attach(string id,IEnumerable<ChatAttachment> files) { lock(gate){var message=messages.Find(m=>m.Id==id);if(message!=null)message.SetAttachments(files);} }
        public ChatMessage AttachImageTask(string id,string taskId)
        {lock(gate){var message=messages.Find(m=>m.Id==id&&m.Role=="assistant");if(message==null)return null;LeaseImageKeys(new[]{"job:"+taskId});if(message.ImageGenerationTaskIds==null)message.ImageGenerationTaskIds=new List<string>();if(!message.ImageGenerationTaskIds.Contains(taskId))message.ImageGenerationTaskIds.Add(taskId);return message.Copy();}}
        public ChatMessage AttachGeneratedImage(string id,GeneratedImage image)
        {
            if(image==null)throw new ArgumentNullException("image");
            lock(gate){var message=messages.Find(m=>m.Id==id&&m.Role=="assistant");if(message==null)return null;var images=message.GeneratedImages??new List<GeneratedImage>();if(images.Any(i=>i.Id==image.Id))return message.Copy();if(images.Count>=20)throw new InvalidOperationException(TextResources.Get("petBusiness.attachGeneratedImage.text"));LeaseImageKeys(String.IsNullOrEmpty(image.ReferenceImageId)?new[]{image.Id}:new[]{image.Id,image.ReferenceImageId});message.SetGeneratedImages(images.Concat(new[]{image}));return message.Copy();}
        }
        public void Replace(IList<ChatMessage> restored)
        { lock(gate) { if(restored!=null)LeaseImageKeys(ImageAssetUsageRegistry.ReferenceKeys(restored));messages.Clear();if(restored!=null)foreach(var m in restored){if(m==null || (m.Role!="user" && m.Role!="assistant"))continue;var copy=m.Copy();copy.Normalize();messages.Add(copy);}PruneAgentChildren();Trim(); } }
        private void Trim()
        {
            while(messages.Count>0 && (messages.Select(m=>m.TurnId).Distinct().Count()>200 || messages.Sum(m=>(long)Encoding.UTF8.GetByteCount(m.Content)+Encoding.UTF8.GetByteCount(m.Reasoning??"")+Encoding.UTF8.GetByteCount(m.QuestionPrompt??"")+ChatAttachment.StoredSize(m.Attachments)+512)>8*1024*1024))
            { string turn=messages[0].TurnId;messages.RemoveAll(m=>m.TurnId==turn); }
        }
        public List<ChatMessage> ForRequest(string persona, string user)
        {
            var result = new List<ChatMessage>();
            if (!String.IsNullOrWhiteSpace(persona)) result.Add(new ChatMessage("system", persona));
            lock(gate) {
                var pairs=new List<ChatMessage>();
                for(int i=0;i<messages.Count;i++) { var u=messages[i];if(u.Role=="assistant" && u.Source=="proactive" && u.Status=="complete" && u.TurnId.StartsWith("proactive-",StringComparison.Ordinal)){pairs.Add(new ChatMessage("user","Context: the assistant previously initiated the following conversation. Text-only continuation; no visual evidence is attached. Do not assume a current view of the desktop.",u.TurnId,"complete","proactive-context"));var proactive=u.Copy(false);proactive.ChangeSummary=null;pairs.Add(proactive);continue;}if(u.Role!="user" || u.QuestionPrompt!=null || u.Status!="complete")continue;
                    int end=i+1;
                    while(end<messages.Count && messages[end].TurnId==u.TurnId && messages[end].QuestionPrompt!=null)end++;
                    if(end==messages.Count)continue;
                    var a=messages[end];
                    if(a.Role!="assistant" || a.TurnId!=u.TurnId || a.Status!="complete")continue;
                    var userCopy=u.Copy(false);userCopy.ChangeSummary=null;pairs.Add(userCopy);
                    for(int q=i+1;q<end;q++)
                    {
                        var entry=messages[q];
                        pairs.Add(new ChatMessage("assistant",entry.QuestionPrompt,u.TurnId,"complete","question-context"));
                        pairs.Add(entry.Copy(false));
                    }
                    var assistantCopy=a.Copy(false);assistantCopy.ChangeSummary=null;pairs.Add(assistantCopy);i=end;
                }
                result.AddRange(pairs);
            }
            result.Add(new ChatMessage("user", user)); return result;
        }
        internal bool RelationshipHasSucceeded(string eventId)
        {lock(gate)return !String.IsNullOrWhiteSpace(eventId) && messages.Any(m=>m.RelationshipEventId==eventId && m.RelationshipSucceeded);}
        internal void MarkRelationshipSucceeded(string eventId)
        {lock(gate){if(String.IsNullOrWhiteSpace(eventId))return;foreach(var message in messages.Where(m=>m.RelationshipEventId==eventId))message.RelationshipSucceeded=true;}}
        internal void BindRelationship(string replyId,string companionId,string eventId,bool work,bool succeeded=false)
        {lock(gate){var reply=messages.FirstOrDefault(m=>m.Id==replyId);if(reply==null)return;foreach(var message in messages.Where(m=>m.TurnId==reply.TurnId)){message.RelationshipCompanionId=companionId;message.RelationshipEventId=eventId;message.RelationshipWork=work;message.RelationshipSucceeded|=succeeded;}}}
        public List<ChatMessage> ForRegeneration(string replyId,string persona)
        {
            lock(gate)
            {
                int index=messages.FindIndex(m=>m.Id==replyId && m.Role=="assistant");if(index<1 || messages[index].Source=="proactive")throw new InvalidOperationException(TextResources.Get("petBusiness.forRegeneration.text"));
                int input=index-1;
                while(input>0 && messages[input].QuestionReplyId==replyId)input--;
                var user=messages[input];if(user.Role!="user" || user.TurnId!=messages[index].TurnId)throw new InvalidOperationException(TextResources.Get("petBusiness.forRegeneration.text.alternativeA"));
                var previous=new ConversationLog();previous.Replace(messages.Take(input).ToList());var request=previous.ForRequest(persona,user.Content);request.Last().SetAttachments(user.Attachments);return request;
            }
        }
        // Reserve space for schemas, protocol envelopes and observations. The
        // current user message is never trimmed; only whole prior turns leave.
        public static void BudgetRequest(List<ChatMessage> request)
        {
            Func<ChatMessage,long> size=m=>Encoding.UTF8.GetByteCount(m.Content??"")+ChatAttachment.StoredSize(m.Attachments)+1024;
            var current=request.LastOrDefault(m=>m.Role=="user");
            if(request.Where(m=>m.Role=="system"||Object.ReferenceEquals(m,current)).Sum(size)>7L*1024*1024)throw new ApiException(TextResources.Get("petBusiness.budgetRequest.text"));
        }
        public void Clear() { lock(gate)messages.Clear(); }
    }
}
