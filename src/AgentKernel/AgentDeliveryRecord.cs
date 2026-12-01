using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace Dafeiyu
{
    [DataContract]
    public sealed class AgentDeliveryRecord
    {
        [DataMember] public string Id,Label;
        [DataMember(EmitDefaultValue=false)] public string JournalKey;
        [DataMember] public bool IsValidation,Cancelled,TimedOut,NotRun;
        [DataMember(EmitDefaultValue=false)] public int? ExitCode;
        [DataMember(EmitDefaultValue=false)] public DateTime? FinishedUtc;

        public AgentDeliveryRecord Copy(){return (AgentDeliveryRecord)MemberwiseClone();}
        internal bool Passed{get{return IsValidation&&!NotRun&&!Cancelled&&!TimedOut&&ExitCode==0;}}
        internal string Result()
        {
            if(NotRun)return TextResources.Get("delivery.notRun");
            if(Cancelled)return TextResources.Get("agentTaskPanel.refresh.labelCommandCommandId.alternativeA");
            if(TimedOut)return TextResources.Get("agentTaskPanel.refresh.labelCommandCommandId.alternativeB");
            if(!ExitCode.HasValue)return TextResources.Get("delivery.unknown");
            if(IsValidation)return Passed?TextResources.Get("delivery.passed"):TextResources.Get("delivery.failed");
            return TextResources.Format("agentTaskPanel.refresh.labelCommandCommandId",ExitCode.Value);
        }
        internal static List<AgentDeliveryRecord> CopyRecords(IEnumerable<AgentDeliveryRecord> records)
        {
            return (records??Enumerable.Empty<AgentDeliveryRecord>()).Where(r=>r!=null&&!String.IsNullOrWhiteSpace(r.Id)).Select(r=>r.Copy()).ToList();
        }
        internal static List<AgentDeliveryRecord> FromTask(AgentTaskState task)
        {
            var records=CopyRecords(task.DeliveryRecords);
            var ids=new HashSet<string>(records.Select(r=>r.Id),StringComparer.Ordinal);
            foreach(var command in task.Commands??Enumerable.Empty<CommandResult>())
            {
                if(command==null)continue;
                string id=String.IsNullOrWhiteSpace(command.ExecutionId)?command.CommandId:command.ExecutionId;
                if(String.IsNullOrWhiteSpace(id)||!ids.Add(id))continue;
                records.Add(new AgentDeliveryRecord{Id=id,Label=String.IsNullOrWhiteSpace(command.CommandText)?command.CommandId:command.CommandText,JournalKey=command.JournalKey,ExitCode=command.ExitCode,TimedOut=command.TimedOut,Cancelled=command.Cancelled});
            }
            return records;
        }
    }
}
