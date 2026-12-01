using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
namespace Dafeiyu
{
    internal sealed class AgentTerminalRecord {public string ExecutionId,PayloadHash,State,TaskId;public AgentCommandResult Result;}
    internal sealed class AgentTerminalJournal
    {
        readonly string directory;
        internal AgentTerminalJournal(string directory){this.directory=directory;}
        internal static string KeyFor(AgentToolInvocation invocation){using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(invocation.Key))).Replace("-","");}
        string PathFor(AgentToolInvocation invocation){return Path.Combine(directory,KeyFor(invocation)+".bin");}
        internal string ArchivedOutput(string taskId,AgentDeliveryRecord evidence)
        {
            if(evidence==null||String.IsNullOrWhiteSpace(taskId)||String.IsNullOrEmpty(evidence.JournalKey)||
                !System.Text.RegularExpressions.Regex.IsMatch(evidence.JournalKey,@"\A[A-F0-9]{64}\z"))return null;
            var path=Path.Combine(directory,evidence.JournalKey+".bin");AgentInstructions.RejectLinks(path);
            var record=ReadPath(path);
            return record!=null&&record.TaskId==taskId&&record.ExecutionId==evidence.Id&&record.Result!=null?record.Result.Output:null;
        }
        internal AgentTerminalRecord Read(AgentToolInvocation invocation)
        {return ReadPath(PathFor(invocation));}
        AgentTerminalRecord ReadPath(string path)
        {if(!File.Exists(path))return null;if(new FileInfo(path).Length>2*1024*1024)throw new IOException(TextResources.Get("agentTerminalJournal.read.text"));var bytes=File.ReadAllBytes(path);if(bytes.Length>2*1024*1024)throw new IOException(TextResources.Get("agentTerminalJournal.read.text"));return new JavaScriptSerializer{MaxJsonLength=2*1024*1024}.Deserialize<AgentTerminalRecord>(Encoding.UTF8.GetString(SecretProtection.Unprotect(bytes)));}
        internal void Save(AgentToolInvocation invocation,AgentTerminalRecord record)
        {
            Directory.CreateDirectory(directory);string path=PathFor(invocation),temporary=Path.Combine(directory,Guid.NewGuid().ToString("N")+".tmp");
            try{var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer{MaxJsonLength=2*1024*1024}.Serialize(record));File.WriteAllBytes(temporary,SecretProtection.Protect(bytes));AtomicFile.Commit(temporary,path);}finally{if(File.Exists(temporary))File.Delete(temporary);}
        }
    }
}
