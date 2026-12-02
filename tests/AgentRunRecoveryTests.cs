using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace Dafeiyu.Tests
{
    public static class AgentRunRecoveryTests
    {
        static int count;static void Check(bool ok,string why){if(!ok)throw new Exception(why);count++;Console.WriteLine("PASS "+why);}
        static AgentToolInvocation Invocation(string call, string task="task", string content="append", string tool="write_file", string session="session")
        {
            return new AgentToolInvocation(tool,new Dictionary<string,object>{{"path","file.txt"},{"content",content}},new AgentToolExecutionContext{CallId=call,SessionId=session,ProjectId="project",TaskId=task});
        }
        public static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("Agent run recovery tests: "+count+" passed");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
        static async Task Run(){string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"run-recovery-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);int effects=0;var journal=new AgentRunJournal(root);string result=await journal.ExecuteAsync(Invocation("done"),before=>{before();effects++;return Task.FromResult("written");});Check(result=="written"&&effects==1,"completed side effect recorded");journal=new AgentRunJournal(root);await journal.ExecuteAsync(Invocation("done"),before=>{effects++;return Task.FromResult("bad");});Check(effects==1,"reopen does not replay completed side effect");
            journal=new AgentRunJournal(root);journal.BeforeSave=r=>{if(r.State=="completed")throw new IOException("fixture storage failure");};bool failed=false;try{await journal.ExecuteAsync(Invocation("crash"),before=>{before();effects++;return Task.FromResult("written");});}catch(IOException){failed=true;}Check(failed&&effects==2&&journal.ReconciliationRequired,"post-effect completion-save failure is marked for reconciliation");
            journal=new AgentRunJournal(root);Check(journal.HasPending("task"),"restart detects interrupted side effect");try{await journal.ExecuteAsync(Invocation("crash"),before=>{effects++;return Task.FromResult("bad");});}catch(ApiException){}Check(effects==2,"interrupted call cannot blindly repeat");Confirm(journal);Check(!journal.HasPending("task"),"explicit user reconciliation clears pending gate");
            journal=new AgentRunJournal(root);journal.BeforeSave=r=>{throw new IOException("before-effect save failure");};try{await journal.ExecuteAsync(Invocation("before"),before=>{effects++;return Task.FromResult("bad");});}catch(IOException){}Check(effects==2,"intent-save failure prevents all effects");
            string[] files=Directory.GetFiles(root,"*.run",SearchOption.AllDirectories);Check(files.Length>0&&!Encoding.UTF8.GetString(File.ReadAllBytes(files[0])).Contains("written"),"execution journal is protected at rest");
            ExternalOperations(Path.Combine(root,"external"));
            await IndependentJudgments(Path.Combine(root,"individual"));
            await InterruptedMigration(Path.Combine(root,"interrupted"));
            await ConcurrentExecution(Path.Combine(root,"concurrent"));
            await BackgroundJobMigration(Path.Combine(root,"background-jobs"));
            if(Environment.OSVersion.Platform==PlatformID.Win32NT)
            {
                BackgroundJournalBlocksResume(root);
                await SessionReview(Path.Combine(root,"session-review"));
#if !NET10_0
                ReviewPaneNavigation(Path.Combine(root,"review-pane"));
#endif
            }
            await LegacyMigration(Path.Combine(root,"legacy"));
            Directory.Delete(IoPath(root),true);
        }

        static void ExternalOperations(string root)
        {
            var journal=new AgentRunJournal(root);
            journal.RecordExternalOperation("s","p","t","item-1","commandExecution","",false);
            journal.RecordExternalOperation("s","p","t","item-2","fileChange","file.txt",false);
            journal.RecordExternalOperation("s","p","t","item-2","fileChange","file.txt",false);
            Check(journal.ReadItems("t","s","p").Count==2,"external operation notifications are scoped and idempotent");
            journal.RecordExternalOperation("s","p","t","item-1","commandExecution","",true,true);
            var remaining=new AgentRunJournal(root).ReadItems("t","s","p").Single();
            Check(remaining.ExecutionId=="item-2"&&remaining.Target=="file.txt","a definitive external result only closes its own pending item");
            journal.RecordExternalOperation("s","p","t","item-1","commandExecution","",false);
            journal.SaveJudgment(remaining,"absent");
            journal.RecordExternalOperation("s","p","t","item-2","fileChange","file.txt",true);
            Check(!journal.HasPending("t"),"late external notifications preserve terminal receipts and user decisions");
        }

        static void Confirm(AgentRunJournal journal)
        {
            journal.SaveJudgment(journal.ReadItems("task","session","project").Single(),"occurred");
        }

        static async Task IndependentJudgments(string root)
        {
            WriteLegacy(root,Invocation("first"),"started");
            WriteLegacy(root,Invocation("second"),"prepared");
            var journal=new AgentRunJournal(root);
            var rows=journal.ReadItems("task","session","project");
            Check(rows.Count==2&&rows.All(r=>r.Tool=="write_file"&&String.IsNullOrEmpty(r.Target)),"two legacy operation identities survive without a target");
            var first=rows.Single(r=>r.CallId=="first");
            var second=rows.Single(r=>r.CallId=="second");
            journal.BeforeSave=r=>{if(r.Judgment=="occurred")throw new IOException("disk full");};
            bool failed=false;
            try{journal.SaveJudgment(first,"occurred");}catch(IOException){failed=true;}
            Check(failed&&journal.ReadItems("task","session","project").Count==2,"failed judgment write preserves both pending records");
            journal.BeforeSave=null;
            await Task.WhenAll(Task.Run(()=>journal.SaveJudgment(first,"occurred")),
                Task.Run(()=>new AgentRunJournal(root).SaveJudgment(first,"occurred")));
            Check(journal.ReadItems("task","session","project").Count==1,"two concurrent windows commit an identical judgment exactly once");
            journal.SaveJudgment(second,"unknown");
            var reopened=new AgentRunJournal(root);
            var pending=reopened.ReadItems("task","session","project").Single();
            Check(pending.ExecutionId==second.ExecutionId&&pending.Judgment=="unknown"&&reopened.HasPending("task"),"reopen preserves the individual unknown judgment and keeps the task blocked");
            reopened.SaveJudgment(first,"occurred");
            bool conflict=false;
            try{reopened.SaveJudgment(first,"absent");}catch(InvalidOperationException){conflict=true;}
            Check(conflict,"a stale second window cannot overwrite a saved judgment");
            bool wrong=false;
            try{reopened.ReadItems("task","different","project");}catch(InvalidOperationException){wrong=true;}
            Check(wrong,"another conversation cannot enumerate the operation");
            wrong=false;
            try{reopened.ReadItems("task","session","elsewhere");}catch(InvalidOperationException){wrong=true;}
            Check(wrong,"changing project target fails closed");
            reopened.SaveJudgment(second,"absent");
            Check(!reopened.HasPending("task"),"the final independent judgment releases the task gate");
            string receipt=await reopened.ExecuteAsync(Invocation("first"),UnexpectedEffect);
            Check(receipt!="written"&&await reopened.ExecuteAsync(Invocation("second"),UnexpectedEffect)==receipt,"neither user judgment replays an effect or a successful tool result");
            var invocation=Invocation("sensitive",content:"do not store this credential");
            reopened.BeforeSave=r=>{if(r.State=="completed")throw new IOException("crash");};
            try{await reopened.ExecuteAsync(invocation,before=>{before();return Task.FromResult("written");});}catch(IOException){}
            var evidence=reopened.ReadItems("task","session","project").Single();
            Check(evidence.Target=="file.txt"&&String.IsNullOrEmpty(evidence.RemoteEvidence),"recorded file target omits document contents and arguments");
            reopened.SaveJudgment(evidence,"absent");
            var remote=new AgentToolInvocation("github_comment",new Dictionary<string,object>{{"number",17},{"body","private contents"}},
                new AgentToolExecutionContext{SessionId="session",ProjectId="project",TaskId="task",CallId="remote"});
            try{await reopened.ExecuteAsync(remote,before=>{before();return Task.FromResult("posted");},repository:"original/repo");}catch(IOException){}
            var oldTarget=new AgentRunJournal(root).ReadItems("task","session","project").Single();
            Check(oldTarget.RemoteEvidence=="https://github.com/original/repo/issues/17"&&oldTarget.Target=="original/repo/issues/17",
                "remote evidence retains the original repository and issue identity without comment contents");
        }

        static string Hash(string value)
        {
            using(var hash=SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","");
        }

        static string RecordPath(string directory, AgentToolInvocation invocation)
        {
            return IoPath(Path.Combine(directory,Hash(invocation.Key)+".run"));
        }

        static string IoPath(string path)
        {
            return Environment.OSVersion.Platform==PlatformID.Win32NT?Maintenance.CachePaths.NativePath(path):path;
        }

        static string TaskDirectory(string root,string task,string state)
        {
            return Path.Combine(root,"tasks",Hash(task),state);
        }

        static string WriteLegacy(string directory, AgentToolInvocation invocation, string state, string result=null)
        {
            Directory.CreateDirectory(directory);
            var record=new AgentRunRecord
            {
                ExecutionId=Guid.NewGuid().ToString("N"),SessionId=invocation.SessionId,ProjectId=invocation.ProjectId,
                TaskId=invocation.TaskId,CallId=invocation.CallId,ToolName=invocation.ToolName,
                PayloadHash=invocation.PayloadHash,State=state,Result=result
            };
            string path=RecordPath(directory,invocation);
            File.WriteAllBytes(path,SecretProtection.Protect(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(record))));
            return path;
        }

        static Task<string> UnexpectedEffect(Action before)
        {
            throw new Exception("the journal repeated an effect");
        }

        static async Task LegacyMigration(string root)
        {
            for(int i=0;i<4100;i++)WriteLegacy(root,Invocation("old-"+i,"other"),"completed","written");
            var original=Invocation("done");
            string oldPath=WriteLegacy(root,original,"completed","old result");
            byte[] oldBytes=File.ReadAllBytes(oldPath);
            WriteLegacy(root,Invocation("uncertain","other"),"started");
            var journal=new AgentRunJournal(root);
            Check(!journal.HasPending("task")&&journal.HasPending("other"),"legacy history beyond 4096 records does not block another task");
            Check(Directory.GetFiles(root,"*.run").Length==0&&oldBytes.SequenceEqual(File.ReadAllBytes(RecordPath(TaskDirectory(root,"task","archive"),original))),"migration moves the encrypted version 1 record without rewriting it");
            Check(await journal.ExecuteAsync(original,UnexpectedEffect)=="old result","migrated terminal result replays under the same invocation key");
            bool mismatch=false;
            try{await journal.ExecuteAsync(Invocation("done",content:"different"),UnexpectedEffect);}
            catch(InvalidOperationException){mismatch=true;}
            Check(mismatch,"migrated invocation rejects a different payload under the same key");
            string damaged=RecordPath(TaskDirectory(root,"other","pending"),Invocation("unrelated","other"));
            File.WriteAllText(damaged,"damaged");
            journal.ReadItems("task","session","project");
            Check(!journal.HasPending("task"),"an unrelated task's damaged record cannot affect pending checks or acknowledgment");
            bool rejected=false;
            try{journal.HasPending("other");}
            catch(IOException){rejected=journal.ReconciliationRequired;}
            Check(rejected,"a damaged record marks its own task for reconciliation");
            rejected=false;
            try{journal.ReadItems("other","session","project");}
            catch(IOException){rejected=true;}
            Check(rejected&&File.ReadAllText(damaged)=="damaged","acknowledgment refuses to overwrite a damaged record");
        }

        static async Task InterruptedMigration(string root)
        {
            var completed=Invocation("moved");
            var uncertain=Invocation("uncertain");
            string completedPath=WriteLegacy(root,completed,"completed","saved result");
            string archive=TaskDirectory(root,"task","archive");
            Directory.CreateDirectory(archive);
            File.Move(completedPath,RecordPath(archive,completed));
            string pendingPath=WriteLegacy(root,uncertain,"started");
            var journal=new AgentRunJournal(root);
            Check(journal.HasPending("task")&&!File.Exists(pendingPath),"migration resumes after a subset of flat records moved");
            bool blocked=false;
            try{await journal.ExecuteAsync(uncertain,UnexpectedEffect);}
            catch(ApiException){blocked=true;}
            Check(blocked,"a migrated started call requires reconciliation");
            string conflictingSource=WriteLegacy(root,completed,"completed","different result");
            byte[] source=File.ReadAllBytes(conflictingSource);
            string conflictingDestination=RecordPath(archive,completed);
            byte[] destination=File.ReadAllBytes(conflictingDestination);
            bool rejected=false;
            try{await journal.ExecuteAsync(Invocation("new"),UnexpectedEffect);}
            catch(IOException){rejected=true;}
            Check(rejected&&source.SequenceEqual(File.ReadAllBytes(conflictingSource))&&destination.SequenceEqual(File.ReadAllBytes(conflictingDestination)),"a migration conflict preserves both records and blocks new effects");
            File.Delete(conflictingSource);
            Confirm(journal);
            Check(!journal.HasPending("task")&&await journal.ExecuteAsync(completed,UnexpectedEffect)=="saved result","acknowledgment archives uncertain calls and preserves previous results");
            var beforeMove=Invocation("durable-before-move");
            string beforeMovePath=WriteLegacy(TaskDirectory(root,"task","pending"),beforeMove,"completed","durable result");
            Check(!journal.HasPending("task")&&await journal.ExecuteAsync(beforeMove,UnexpectedEffect)=="durable result"&&
                !File.Exists(beforeMovePath)&&File.Exists(RecordPath(archive,beforeMove)),
                "a terminal record left pending by an interrupted move replays and archives without a second effect");
        }

        static async Task ConcurrentExecution(string root)
        {
            var invocation=Invocation("same");
            var proceed=new TaskCompletionSource<string>();
            var primary=new AgentRunJournal(root);
            var competing=new AgentRunJournal(root);
            Task<string> execution=primary.ExecuteAsync(invocation,before=>{before();return proceed.Task;});
            try
            {
                bool blocked=false;
                try{competing.ReadItems("task","session","project");}
                catch(IOException){blocked=true;}
                Check(blocked,"another journal cannot acknowledge a live execution");
                blocked=false;
                try{await competing.ExecuteAsync(Invocation("another",session:"other-session"),UnexpectedEffect);}
                catch(ApiException){blocked=true;}
                Check(blocked,"another conversation cannot start an effect on the task while its journal is active");
                Check(await competing.ExecuteAsync(Invocation("independent","other"),before=>{before();return Task.FromResult("independent result");})=="independent result","an unrelated task can execute concurrently");
            }
            finally{proceed.SetResult("saved");}
            await execution;
            Check(await competing.ExecuteAsync(invocation,UnexpectedEffect)=="saved","a competing journal replays the durable result after completion");
        }

        static async Task BackgroundJobMigration(string root)
        {
            var invocation=Invocation("stopped",tool:"stop_job");
            WriteLegacy(root,invocation,"started");
            var journal=new AgentRunJournal(root);
            Check(journal.HasPending("task")&&AgentJobTools.IsFailure(await journal.ExecuteAsync(invocation,UnexpectedEffect)),"background job migration preserves unresolved operations and job error format");
            Confirm(journal);
            Check(!journal.HasPending("task")&&AgentJobTools.IsFailure(await journal.ExecuteAsync(invocation,UnexpectedEffect)),"acknowledged background operations cannot run under their original key");
        }

#if !NET10_0
        static IEnumerable<T> Elements<T>(System.Windows.DependencyObject element) where T:System.Windows.DependencyObject
        {
            if(element is T)yield return (T)element;
            foreach(var child in System.Windows.LogicalTreeHelper.GetChildren(element).OfType<System.Windows.DependencyObject>())
                foreach(var match in Elements<T>(child))yield return match;
        }

        static void ReviewPaneNavigation(string root)
        {
            WriteLegacy(root,Invocation("ui-a"),"started");
            WriteLegacy(root,Invocation("ui-b"),"prepared");
            var journal=new AgentRunJournal(root);
            Exception failure=null;
            var thread=new Thread(delegate(){
                try
                {
                    int turns=0;
                    Func<List<AgentReconciliationItem>> read=()=>journal.ReadItems("task","session","project");
                    var pane=new AgentReconciliationPane(()=>Task.FromResult(read()),(item,decision)=>{
                        journal.SaveJudgment(item,decision);return Task.FromResult(read().Count);
                    },null,()=>{turns++;return Task.FromResult(true);},null,null);
                    pane.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.FrameworkElement.LoadedEvent));
                    var first=Elements<System.Windows.Controls.Expander>(pane).First();
                    Check(first.IsExpanded&&Elements<System.Windows.Controls.Expander>(pane).Count(x=>x.IsExpanded)==1,"the review pane initially expands exactly the first operation");
                    var evidence=Elements<System.Windows.Controls.Button>(first).Single(x=>x.Name=="OpenReconciliationEvidence");
                    var page=pane.Content;
                    Click(evidence);
                    Click(Elements<System.Windows.Controls.Button>(pane).Single(x=>x.Name=="BackToReconciliation"));
                    Check(Object.ReferenceEquals(page,pane.Content)&&first.IsExpanded,"returning from evidence restores the same review and expanded row");
                    for(int n=0;n<2;n++)
                    {
                        var row=Elements<System.Windows.Controls.Expander>(pane).First();
                        var select=Elements<System.Windows.Controls.ComboBox>(row).Single();
                        select.SelectedIndex=n==0?0:1;
                        Click(Elements<System.Windows.Controls.Button>(row).Single(x=>x.Name=="SaveReconciliationJudgment"));
                    }
                    Check(turns==0&&!journal.HasPending("task"),"saving judgments in the WPF pane never starts a turn");
                    Click(Elements<System.Windows.Controls.Button>(pane).Single(x=>x.Name=="ContinueReviewedTask"));
                    Check(turns==1,"explicit Continue starts exactly one turn");
                }
                catch(Exception e){failure=e;}
            });
            thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
            if(failure!=null)throw new Exception("review pane",failure);
        }

        static void Click(System.Windows.Controls.Button button)
        {
            if(!button.IsEnabled)throw new Exception("disabled: "+button.Name);
            button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        }
#endif

        sealed class Offline : IConversationApi,IReplySpeech
        {
            public Task<string> ChatAsync(ConnectionSettings settings,IList<ChatMessage> messages,CancellationToken cancel){throw new Exception("unexpected model turn");}
            public Task<string> TranscribeAsync(ConnectionSettings settings,byte[] wav,CancellationToken cancel){throw new Exception("unexpected audio");}
            public Task<byte[]> SpeechAsync(ConnectionSettings settings,string voice,string content,CancellationToken cancel){throw new Exception("unexpected audio");}
            public Task SpeakAsync(string reply,PetSettings settings,CancellationToken cancel){throw new Exception("unexpected audio");}
            public void SetVolume(int volume){}public void Stop(){}public void Dispose(){}
        }

        static async Task SessionReview(string root)
        {
            string project=Path.Combine(root,"project"),historyPath=Path.Combine(root,"history");
            Directory.CreateDirectory(project);
            var store=new AgentTaskStore(Path.Combine(historyPath,"agent-tasks"));
            var state=new AgentTaskState{Id="task",Workspace=project,Status="running"};
            await store.SaveAsync(state);
            var settings=new PetSettings{AgentEnabled=true,AgentWorkspace=project,AgentFullAccess=true};
            var journal=new AgentRunJournal(AgentWorkspace.RunJournalPath(project));
            journal.RecordExternalOperation("owner","project","task","one","fileChange","a.txt",false);
            journal.RecordExternalOperation("owner","project","task","two","fileChange","b.txt",false);
            using(var session=new ConversationSession(new Offline(),new Offline(),()=>null,new HistoryStore(historyPath)))
            {
                session.ConfigureKernelSession(new AgentSessionModel("owner","project","conversation"),null);
                session.LoadAgentTask(settings);
                bool blocked=false;
                try{await session.ResumeAgentTaskAsync(settings,"fixture");}
                catch(InvalidOperationException){blocked=true;}
                var task=session.CurrentAgentTask;
                Check(blocked&&task.Status=="needs_reconciliation","restarting an interrupted checkpoint detects unresolved effects before allowing a new turn");
                var rows=await session.ReadAgentReconciliationAsync(settings,task);
                long revision=session.ReconciliationRevision;
                Check(await session.SaveAgentJudgmentAsync(settings,task,rows[0],"occurred")==1&&session.ReconciliationRevision>revision,
                    "the first judgment refreshes the pending count and keeps the session blocked");
                Check(await session.SaveAgentJudgmentAsync(settings,task,rows[1],"unknown")==1&&!session.CanResumeAgentTask(session.CurrentAgentTask),"an unknown outcome cannot continue a conversation");
                var moved=settings.Copy();moved.AgentWorkspace=root;
                bool stale=false;
                try{await session.SaveAgentJudgmentAsync(moved,task,rows[1],"absent");}catch(InvalidOperationException){stale=true;}
                Check(stale&&journal.HasPending("task"),"an old project button cannot save against a changed workspace");
                session.ConfigureKernelSession(new AgentSessionModel("other","project","different"),null);
                stale=false;
                try{await session.SaveAgentJudgmentAsync(settings,task,rows[1],"absent");}catch(InvalidOperationException){stale=true;}
                Check(stale&&journal.HasPending("task"),"a button captured in session A cannot write session B records");
            }
            using(var session=new ConversationSession(new Offline(),new Offline(),()=>null,new HistoryStore(historyPath)))
            {
                session.ConfigureKernelSession(new AgentSessionModel("owner","project","conversation"),null);
                session.LoadAgentTask(settings);
                for(int i=0;i<500&&session.CurrentAgentTask.Status=="checking_recovery";i++)await Task.Delay(20);
                var task=session.CurrentAgentTask;
                var item=(await session.ReadAgentReconciliationAsync(settings,task)).Single();
                Check(item.Judgment=="unknown"&&await session.SaveAgentJudgmentAsync(settings,task,item,"absent")==0,"reopening restores the exact remaining decision");
                Check(session.CurrentAgentTask.Status=="interrupted"&&session.History.Messages.Count==0&&session.CanResumeAgentTask(session.CurrentAgentTask),"saving the last decision enables explicit continuation without issuing a model turn");
                Check(await session.SaveAgentJudgmentAsync(settings,task,item,"absent")==0,"repeating the final save after the checkpoint transition is idempotent");
            }
        }

        static void BackgroundJournalBlocksResume(string root)
        {
            string project=Path.Combine(root,new string('w',Math.Max(30,154-root.Length)));
            Directory.CreateDirectory(project);
            var state=new AgentTaskState{Id="task",Workspace=project};
            var invocation=Invocation("background-only",tool:"stop_job");
            string journal=AgentWorkspace.JobRunJournalPath(project);
            WriteLegacy(journal,invocation,"started");
            using(var workspace=new AgentWorkspace(project))
            {
                workspace.ConfigureDesktopSession();
                string observed=Path.Combine(project,"observed.txt");
                File.WriteAllText(observed,"before");
                string firstHash=workspace.ReviewFileHash(observed);
                File.WriteAllText(observed,"later manual change");
                Check(!String.Equals(firstHash,workspace.ReviewFileHash(observed),StringComparison.OrdinalIgnoreCase)&&
                    workspace.ReviewFileHash(Path.Combine(project,"unavailable.txt"))==null,"file evidence observes changed and missing targets without mutating them");
                bool blocked=false;
                try{workspace.BeginTask(state);}
                catch(ApiException){blocked=true;}
                Check(blocked&&workspace.NeedsReconciliation&&workspace.TaskState.Status=="needs_reconciliation",
                    "background-only pending execution preserves reconciliation state in a deep Windows workspace");
                var item=workspace.ReadReconciliation(state.Id,"session","project","session").Single();
                workspace.SaveReconciliation(item,"occurred",state.Id,"session","project","session");
                workspace.BeginTask(state);
                Check(!workspace.NeedsReconciliation&&workspace.TaskState.Status=="running",
                    "acknowledging the background journal allows the task to resume");
            }
        }
    }
}
