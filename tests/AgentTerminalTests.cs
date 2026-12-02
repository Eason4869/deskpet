using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace Dafeiyu.Tests
{
    public static class AgentTerminalTests
    {
        static int count;static void Check(bool value,string why){if(!value)throw new Exception(why);count++;Console.WriteLine("PASS "+why);}
        const int CompletionTimeoutSeconds=20;
        static bool delayedExitFixture,fragmentedExitFixture;
        static string ExitDiagnostic(AgentWorkspace workspace,string result)
        {
            var commands=workspace.CommandResults;var last=commands.Count==0?null:commands[commands.Count-1];
            return "budgetSeconds="+CompletionTimeoutSeconds+" delayed="+delayedExitFixture+" exit7="+result.Contains("\"ExitCode\":7")+" unicode="+result.Contains("中文测试")+" stdout="+result.Contains("[stdout]")+" stderr="+result.Contains("[stderr]")+" "+(last==null?"no process result":"exit="+last.ExitCode+" timeout="+last.TimedOut+" cancelled="+last.Cancelled+" elapsedMs="+last.ElapsedMilliseconds)+" response="+result.Substring(0,Math.Min(result.Length,2000));
        }
        sealed class Approval:IAgentApprovalProvider {public bool Allow;public AgentApprovalRequest Last;public Task<bool> ApproveAsync(AgentApprovalRequest r){Last=r;return Task.FromResult(Allow);}}
        static string Args(string command,string root,int timeout){return new JavaScriptSerializer().Serialize(new{command,working_directory=root,timeout_seconds=timeout});}
        static AgentWorkspace Workspace(string root,Approval approval,AgentTerminalPolicy policy){var w=new AgentWorkspace(root);w.CommandTimeoutSeconds=CompletionTimeoutSeconds;w.ConfigureKernel(AgentPermissionRuntime.DefaultWorkspacePolicy(),null,approval,null,"terminal-task");w.ConfigureTerminal(policy);w.ConfigureDesktopSession();return w;}
        public static int Main(string[] args){if(args.Length>1 || args.Length==1&&args[0]!="--delayed-exit-fixture"&&args[0]!="--fragmented-exit-fixture")return 2;delayedExitFixture=args.Length==1&&args[0]=="--delayed-exit-fixture";fragmentedExitFixture=args.Length==1&&args[0]=="--fragmented-exit-fixture";try{Run().GetAwaiter().GetResult();Console.WriteLine("Agent terminal tests: "+count+" passed");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
        static async Task Run()
        {
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"terminal 中文 "+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var approval=new Approval();
            using(var w=Workspace(root,approval,AgentTerminalPolicy.Disabled)){Check(!w.AvailableToolNames.Contains("exec_command"),"terminal disabled removes schema");Check((await w.ExecuteAsync("exec_command",Args("Set-Content blocked.txt no",root,3),"disabled",CancellationToken.None)).StartsWith("错误：")&&!File.Exists(Path.Combine(root,"blocked.txt")),"disabled direct invocation cannot start process");}
            using(var w=Workspace(root,approval,AgentTerminalPolicy.ConfirmEach)){
                Check(w.AvailableToolNames.Contains("exec_command"),"confirm-each publishes real terminal");string denied=await w.ExecuteAsync("exec_command",Args("Set-Content denied.txt no",root,3),"denied",CancellationToken.None);Check(denied.StartsWith("错误：")&&!File.Exists(Path.Combine(root,"denied.txt")),"rejection never starts fixture process");
                // These assertions test results, not cold PowerShell startup speed. Deadline behavior has its own 1s case.
                var refusedCheck=new JavaScriptSerializer().Serialize(new{command="exit 0",working_directory=root,timeout_seconds=CompletionTimeoutSeconds,is_validation=true});
                await w.ExecuteAsync("exec_command",refusedCheck,"refused-check",CancellationToken.None);
                Check(w.TaskState.DeliveryRecords.Exists(r=>r.IsValidation&&r.NotRun&&!r.ExitCode.HasValue&&!r.Passed),"validation refused before start records not run with no exit code");
                string write=fragmentedExitFixture?"[Console]::Write('中文'); Start-Sleep -Milliseconds 250; [Console]::WriteLine('测试'); ":"Write-Output '中文测试'; ";
                approval.Allow=true;string result=await w.ExecuteAsync("exec_command",Args((delayedExitFixture?"Start-Sleep -Milliseconds 3500; ":"")+write+"[Console]::Error.WriteLine('stderr'); exit 7",root,CompletionTimeoutSeconds),"exit7",CancellationToken.None);
                string diagnostic=ExitDiagnostic(w,result);Console.WriteLine("Terminal exit fixture: "+diagnostic);
                Check(result.Contains("\"ExitCode\":7") && result.Contains("中文测试")&&result.Contains("[stdout]")&&result.Contains("[stderr]")&&result.Contains("\"TimedOut\":false")&&result.Contains("\"Cancelled\":false"),"terminal returns Unicode, stream labels and actual exit 7; "+diagnostic);
                Check(approval.Last.Resource==root && approval.Last.Arguments.Contains("working_directory"),"approval shows exact execution directory");
                Check(!AgentDeliveryRecord.FromTask(w.TaskState).Exists(r=>r.IsValidation&&!r.NotRun),"ordinary terminal executions are never promoted to checks");
                const string checkCommand="Write-Output 'fixture verification output'; exit 0";
                var selected=new JavaScriptSerializer().Serialize(new{command=checkCommand,working_directory=root,timeout_seconds=CompletionTimeoutSeconds,is_validation=true});
                await w.ExecuteAsync("exec_command",selected,"validation",CancellationToken.None);
                var check=w.TaskState.DeliveryRecords.Find(r=>r.Label==checkCommand);
                Check(check!=null&&check.Passed&&check.FinishedUtc.HasValue,"explicitly selected successful terminal validation retains its own exit code and finish time");
                var journal=new AgentTerminalJournal(Path.Combine(root,".deskpet-agent-kernel","executions"));
                Check(journal.ArchivedOutput("terminal-task",check).Contains("fixture verification output")&&journal.ArchivedOutput("other-task",check)==null,"historical log opens the encrypted original output only for its source task");
                await w.ExecuteAsync("exec_command",selected,"validation",CancellationToken.None);
                Check(w.TaskState.DeliveryRecords.FindAll(r=>r.Id==check.Id).Count==1,"duplicate selected command results create one validation record");
                result=await w.ExecuteAsync("exec_command",Args("[Console]::Write(('x' * 400000))",root,CompletionTimeoutSeconds),"large",CancellationToken.None);Check(result.Contains("\"Truncated\":true")&&result.Length<14000,"large terminal output is bounded and explicitly truncated");
                string outputId=w.CommandResults[w.CommandResults.Count-1].CommandId;string page=await w.ExecuteAsync("read_output",new JavaScriptSerializer().Serialize(new{output_id=outputId,offset=20000,limit=100}),"page",CancellationToken.None);Check(page.Contains("xxxxxxxxxx"),"terminal output can be read by output ID beyond initial preview");
                result=await w.ExecuteAsync("exec_command",Args("Start-Sleep -Seconds 20",root,1),"timeout",CancellationToken.None);Check(result.Contains("\"TimedOut\":true"),"timeout returns explicit terminal status");
                using(var cancel=new CancellationTokenSource()){var run=w.ExecuteAsync("exec_command",Args("Start-Sleep -Seconds 20",root,10),"cancel",cancel.Token);await Task.Delay(250);cancel.Cancel();try{result=await run;}catch(OperationCanceledException){result="cancelled";}Check(result=="cancelled" || result.Contains("\"Cancelled\":true"),"stop terminates active terminal");}
                string sentinel="fixture-secret-"+Guid.NewGuid().ToString("N");Environment.SetEnvironmentVariable("DESKPET_FIXTURE_SECRET",sentinel);try{result=await w.ExecuteAsync("exec_command",Args("Write-Output ('key=' + $env:DESKPET_FIXTURE_SECRET)",root,CompletionTimeoutSeconds),"env",CancellationToken.None);Check(!result.Contains(sentinel),"terminal child receives only approved environment variables");}finally{Environment.SetEnvironmentVariable("DESKPET_FIXTURE_SECRET",null);}
                result=await w.ExecuteAsync("exec_command",Args("Add-Content once.txt x",root,CompletionTimeoutSeconds),"once",CancellationToken.None);await w.ExecuteAsync("exec_command",Args("Add-Content once.txt x",root,CompletionTimeoutSeconds),"once",CancellationToken.None);Check(File.ReadAllLines(Path.Combine(root,"once.txt")).Length==1,"same call ID cannot repeat terminal effects");
            }
            using(var restored=Workspace(root,approval,AgentTerminalPolicy.ConfirmEach)){await restored.ExecuteAsync("exec_command",Args("Add-Content once.txt x",root,CompletionTimeoutSeconds),"once",CancellationToken.None);Check(File.ReadAllLines(Path.Combine(root,"once.txt")).Length==1,"persisted completed call does not repeat after reopen");}
            using(var sandbox=Workspace(root,approval,AgentTerminalPolicy.Sandboxed)){Check(!sandbox.AvailableToolNames.Contains("exec_command"),"unavailable sandbox never falls back to current account");}
        }
    }
}
