using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
namespace Dafeiyu
{
    internal sealed class ContextUsageSnapshot
    {
        internal string Model="",Endpoint="",Protocol="",ProviderId="",RegistrationId="",Status="";
        internal int Tokens,Capacity,Budget,Compactions;
        internal bool Reported;
        internal ContextUsageSnapshot Copy(){return (ContextUsageSnapshot)MemberwiseClone();}
        internal bool Matches(PetSettings settings,CodexWorkBinding subscription)
        {
            if(subscription!=null)
                return Protocol=="codex-oauth"&&Model==subscription.Model&&ProviderId==subscription.ProviderId&&RegistrationId==subscription.RegistrationId;
            return settings.Text!=null&&Protocol==settings.Text.Protocol&&ProviderId==settings.ActiveTextProviderId&&
                Model==settings.Text.Model&&Endpoint==settings.Text.BaseUrl;
        }
        internal static bool TryReadCount(object number,out int count)
        {
            if(number is int){count=(int)number;return count>=0;}
            if(number is long&&(long)number>=0&&(long)number<=Int32.MaxValue){count=(int)(long)number;return true;}
            count=0;return false;
        }
        // Published defaults are for display. Runtime and model metadata take precedence.
        internal static int PublishedCapacity(string model,string endpoint,bool subscription)
        {
            if(subscription)return model=="gpt-6.1-sol"?500000:0;
            Uri uri;
            if(!Uri.TryCreate(endpoint,UriKind.Absolute,out uri)||uri.Scheme!="https"||uri.Host!="api.openai.com"||!uri.IsDefaultPort)return 0;
            switch(model)
            {
                case "gpt-6.1-sol": case "gpt-6.2-sol": case "gpt-6.2-astra": case "gpt-6.1-terra": case "gpt-6-luna": return 1050000;
                default: return 0;
            }
        }
    }
    public sealed partial class ConversationSession
    {
        readonly Dictionary<string,ContextUsageSnapshot> contextUsage=new Dictionary<string,ContextUsageSnapshot>();
        internal event Action ContextUsageChanged;
        internal ContextUsageSnapshot CurrentContextUsage{get{lock(gate){ContextUsageSnapshot value;return contextUsage.TryGetValue(personaId,out value)?value.Copy():null;}}}
        void PublishContextUsage(Operation op,int tokens,int capacity,int budget,string status,int compactions,bool reported=false)
        {
            lock(gate)
            {
                if(disposed||active!=op)return;
                var subscription=op.Codex;
                var model=op.Snapshot.Text;
                ContextUsageSnapshot previous;
                if(contextUsage.TryGetValue(op.PersonaId,out previous)&&previous.Matches(op.Snapshot,subscription))
                {
                    if(!reported&&op.ReportedContext){tokens=previous.Tokens;capacity=previous.Capacity;}
                    else if(reported)
                    {
                        if(capacity<=0)capacity=previous.Capacity;
                        status=previous.Status;budget=previous.Budget;compactions=previous.Compactions;
                    }
                }
                op.ReportedContext|=reported;
                contextUsage[op.PersonaId]=new ContextUsageSnapshot
                {
                    Model=subscription==null?model.Model:subscription.Model,
                    Endpoint=subscription==null?model.BaseUrl:"",
                    Protocol=subscription==null?model.Protocol:"codex-oauth",
                    ProviderId=subscription==null?op.Snapshot.ActiveTextProviderId:subscription.ProviderId,
                    RegistrationId=subscription==null?"":subscription.RegistrationId,
                    Tokens=tokens,Capacity=capacity,Budget=budget,Status=status,Compactions=compactions,Reported=op.ReportedContext
                };
            }
            var changed=ContextUsageChanged;if(changed!=null)changed();
        }
        void PublishReportedContext(Operation op,int tokens,int capacity)
        {PublishContextUsage(op,tokens,capacity,0,"",0,true);}
        async Task PreparePlainContextAsync(Operation op,List<ChatMessage> request)
        {
            bool anthropic=op.Snapshot.Text.Protocol=="anthropic";string system=anthropic?String.Join("\n",request.Where(m=>m.Role=="system").Select(m=>m.Content)).Trim():"";var included=request.Where(m=>!anthropic||m.Role!="system").ToList();var history=included.Select(m=>(object)new Dictionary<string,object>{{"role",m.Role},{"content",ChatAttachment.Content(m,anthropic)}}).ToList();
            var plainOriginals=new Dictionary<object,ChatMessage>();for(int i=0;i<history.Count;i++)plainOriginals[history[i]]=included[i];
            var protectedMessages=new List<object>();for(int i=0;i+1<included.Count;i++){var user=included[i];var assistant=included[i+1];if(user.Role=="user" && user.Source=="proactive-context" && assistant.Role=="assistant" && assistant.Source=="proactive" && user.TurnId==assistant.TurnId){protectedMessages.Add(history[i]);protectedMessages.Add(history[i+1]);break;}}
            int budget=ModelContextCapacity.Budget(op.Snapshot.Text,op.Snapshot.AgentContextTokenLimit);
            var context=AgentWorkspace.ForContextBudget(budget);context.BeginTask(new AgentTaskState{Workspace=context.Root,Goal=request.Last().Content});
            context.TaskChanged=task=>PublishContextUsage(op,task.EstimatedContextTokens,op.Snapshot.Text.ContextWindowTokens,AgentContextPolicy.Resolve(budget).InputBudget,task.ContextStatus,task.ContextCompactions);
            bool compacted=await AgentContextBudget.PrepareAsync(history,anthropic,context,async (prior,ct)=>{using(UsageTracking.BeginScope("compaction"))return await api.ChatAsync(op.Snapshot.Text,new[]{new ChatMessage("system",ReplyLanguagePolicy.Apply(TextResources.Get("conversationContextUsage.preparePlainContextAsync.apiChatAsync"))),new ChatMessage("user",prior)},ct).ConfigureAwait(false);},op.Cancel.Token,items=>AgentContextBudget.FitsWireBytes(ApiClient.PlainRequestBody(op.Snapshot.Text,items,system,op.Snapshot.Text.StreamReplies)),AgentContextBudget.EstimateTokens(new object[]{ApiClient.PlainRequestBody(op.Snapshot.Text,new List<object>(),system,false)}),protectedMessages).ConfigureAwait(false);
            if(compacted){request.Clear();if(anthropic&&!String.IsNullOrEmpty(system))request.Add(new ChatMessage("system",system));foreach(Dictionary<string,object> item in history){string role=(string)item["role"];object content=item["content"];if(content is string)request.Add(new ChatMessage(role,(string)content));else{ChatMessage retained; if(!plainOriginals.TryGetValue(item,out retained))throw new InvalidOperationException(TextResources.Get("conversationContextUsage.preparePlainContextAsync.text"));request.Add(retained.Copy());}}}
            PublishContextUsage(op,AgentContextBudget.EstimateTokens(history),op.Snapshot.Text.ContextWindowTokens,AgentContextPolicy.Resolve(budget).InputBudget,context.TaskState.ContextStatus,context.TaskState.ContextCompactions);
        }
    }
}
