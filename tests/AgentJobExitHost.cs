using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
namespace Dafeiyu.Tests
{
    // Independent real WPF host. No live model or updater executable is invoked.
    internal static class AgentJobExitHost
    {
        sealed class Clock : IAgentJobClock
        {readonly Stopwatch elapsed=Stopwatch.StartNew();public DateTime UtcNow{get{return DateTime.UtcNow;}}public long ElapsedMilliseconds{get{return elapsed.ElapsedMilliseconds;}}}
        sealed class Lease : IDisposable {public void Dispose(){}}
        sealed class Approval : IAgentAuthorizationService
        {public Task<AgentPermissionDecision> AuthorizeAsync(AgentToolInvocation invocation,CancellationToken token){return Task.FromResult(new AgentPermissionDecision{Effect=AgentPermissionEffect.Allow});}}
        sealed class HeldFactory : IAgentJobProcessFactory
        {
            readonly WindowsAgentJobProcessFactory native;readonly string release;
            internal HeldFactory(IAgentJobClock clock,string release){native=new WindowsAgentJobProcessFactory(clock);this.release=release;}
            public async Task<IAgentJobProcess> PrepareAsync(AgentJobSpec spec,AgentJobPolicySnapshot policy,Action<AgentJobOutputChunk> output,CancellationToken token)
            {return new HeldProcess(await native.PrepareAsync(spec,policy,output,token).ConfigureAwait(false),release);}
        }
        sealed class HeldProcess : IAgentJobProcess
        {
            readonly IAgentJobProcess native;readonly string release;
            readonly TaskCompletionSource<AgentJobCleanupResult> blocked=new TaskCompletionSource<AgentJobCleanupResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal HeldProcess(IAgentJobProcess native,string release){this.native=native;this.release=release;}
            public AgentJobProcessExit Status{get{return native.Status;}}
            public Task<AgentJobProcessExit> Completion{get{return native.Completion;}}
            public void Resume(){native.Resume();}
            public Task<AgentJobCleanupResult> StopAsync(CancellationToken token)
            {return File.Exists(release)?native.StopAsync(token):blocked.Task;}
            public void Dispose(){blocked.TrySetResult(new AgentJobCleanupResult(false,"fixture_disposed"));native.Dispose();}
        }
        static string Quote(string text){return "'"+text.Replace("'","''")+"'";}
        internal static async Task WaitAsync(Func<bool> condition,int milliseconds,string description)
        {
            var watch=Stopwatch.StartNew();
            while(!condition()){if(watch.ElapsedMilliseconds>milliseconds)throw new TimeoutException(description);await Task.Delay(25);}
        }
        internal static PetWindow CreateFixturePet(string root)
        {
            var settings=new PetSettings{AutoUpdate=false,GreetingEnabled=false,SaveChatHistory=false,ReadReplies=false,FollowCursor=false,Wander=false,HideOnFullscreen=false,OnboardingState="completed"};
            foreach(string key in settings.Hotkeys.Keys.ToArray())settings.Hotkeys[key]="";
            var pet=new PetWindow(null,settings,new SettingsStore(Path.Combine(root,"settings.json")),null);
            pet.Skin.FixtureEmbedded=true;
            // This host owns only its synthetic local companion and agent tree.
            // Match the established catalog-fixture binding before Show: neither
            // first-frame maintenance nor selected-role upgrade belongs to it.
            foreach(string field in new[]{"officialStartupStarted","officialFirstFrameRendered"})
                typeof(PetWindow).GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(pet,true);
            return pet;
        }
        internal static async Task VerifyFixtureSourceAsync(PetWindow pet)
        {
            // Exercise both production callbacks, not a timing-dependent network
            // outcome. The queued maintenance callback must also have drained.
            foreach(string method in new[]{"CompanionFirstFrameRendered","TryStartOfficialStartup"})
                typeof(PetWindow).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(pet,null);
            await pet.Dispatcher.InvokeAsync(new Action(()=>{}),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if(typeof(PetWindow).GetField("officialDownloads",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(pet)!=null)
                throw new Exception("Synthetic exit fixture initiated unrelated official companion work");
        }
        internal static int RunTreeLeaf(int rootPid)
        {
            // The operating system sets the leaf's working directory to the test
            // project. Publish readiness only after the descendant is running.
            string ready=Path.Combine(Environment.CurrentDirectory,"owned.pids");
            using(var self=Process.GetCurrentProcess())
                File.WriteAllLines(ready+".tmp",new[]{rootPid.ToString(),self.Id.ToString()});
            File.Move(ready+".tmp",ready);
            Thread.Sleep(TimeSpan.FromMinutes(2));
            return 0;
        }

        static async Task RunAsync(string mode,string root)
        {
            var pet=CreateFixturePet(root);pet.Show();pet.SetPaused(true);
            await VerifyFixtureSourceAsync(pet);
            var field=typeof(PetWindow).GetField("agentJobServices",BindingFlags.Instance|BindingFlags.NonPublic);
            var services=(AgentJobApplicationService)field.GetValue(pet);
            if(mode=="held")
            {
                await services.InitializeAsync();await services.StopAllForExitAsync(CancellationToken.None);services.Dispose();
                services=new AgentJobApplicationService(root,clock=>new HeldFactory(clock,Path.Combine(root,"cleanup.allow")),new Clock());field.SetValue(pet,services);
            }
            typeof(PetWindow).GetField("AgentJobExitNotice",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(pet,(Action<string>)(message=>File.WriteAllText(Path.Combine(root,"exit.held"),message)));
            if(!await services.InitializeAsync())throw new Exception("Host lease initialization failed");
            string pids=Path.Combine(root,"owned.pids");
            string executable=Assembly.GetExecutingAssembly().Location;
            string command="$ErrorActionPreference='Stop'; "+
                "$start=[Diagnostics.ProcessStartInfo]::new("+Quote(executable)+",('--exit-tree-leaf '+$PID)); "+
                "$start.UseShellExecute=$false; $start.CreateNoWindow=$true; $start.WorkingDirectory="+Quote(root)+"; "+
                "$child=[Diagnostics.Process]::Start($start); $child.WaitForExit(); exit $child.ExitCode";
            var spec=new AgentJobSpec(command,"Independent job exit fixture",root,1800);
            var owner=new AgentJobOwner("host-project","host-conversation","primary");
            var invocation=new AgentToolInvocation("start_job",new Dictionary<string,object>{{"command",spec.Command},{"title",spec.Title},{"working_directory",spec.WorkingDirectory},{"timeout_seconds",spec.TimeoutSeconds}},new AgentToolExecutionContext{ProjectId=owner.ProjectId,AgentId="primary",TaskId="host-task",CallId="host-start"});
            var context=new AgentJobStartContext(owner,invocation,new Approval(),()=>new AgentJobPolicySnapshot(root,"fixture-directory",1,1800,true,false,false,AgentApprovalMode.Full,null),()=>new Lease(),()=>{});
            var job=await services.Manager.StartAsync(context,spec,CancellationToken.None);
            Exception readinessFailure=null;
            try
            {
                // Startup includes cold-loading the native job shell and leaf. Exit
                // latency is measured separately, after the parent owns both handles.
                await WaitAsync(()=>File.Exists(pids)||!services.Manager.HasActiveJobs,45000,"Native host tree readiness");
                if(!File.Exists(pids)||File.ReadAllLines(pids).Length!=2)throw new IOException("The native job did not publish both process IDs.");
            }
            catch(Exception error){readinessFailure=error;}
            if(readinessFailure!=null)
            {
                var page=await services.Manager.GetAsync(owner,job.Id,null,4096,CancellationToken.None);
                throw new InvalidOperationException("Native host tree readiness ("+page.Snapshot.State+"): "+String.Join("",page.Records.Select(record=>record.Text)),readinessFailure);
            }
            File.WriteAllText(Path.Combine(root,"job.id"),job.Id);
            File.WriteAllText(Path.Combine(root,"ready.tmp"),File.ReadAllText(pids));File.Move(Path.Combine(root,"ready.tmp"),Path.Combine(root,"host.ready"));
            await WaitAsync(()=>File.Exists(Path.Combine(root,"exit.request")),30000,"Parent exit request");
            if(mode=="update")await pet.PrepareUpdateAsync();
            if(mode=="tray")
            {
                var menu=(TrayContextMenu)typeof(PetWindow).GetField("trayMenu",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(pet);
                menu.Items.OfType<MenuItem>().Single(item=>item.Name=="TrayExit").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            else if(mode=="direct")
            {
                var previous=SynchronizationContext.Current;SynchronizationContext.SetSynchronizationContext(null);
                try{pet.Close();}finally{SynchronizationContext.SetSynchronizationContext(previous);}
            }
            else pet.Close();
            if(mode=="held")
            {
                await WaitAsync(()=>File.Exists(Path.Combine(root,"exit.held")),5000,"Held-exit notice");
                if(!pet.IsVisible||services.Manager==null)throw new Exception("Unconfirmed cleanup discarded its window or process owner");
                await WaitAsync(()=>File.Exists(Path.Combine(root,"cleanup.allow")),15000,"Parent cleanup retry");pet.Close();
            }
            await WaitAsync(()=>!pet.IsVisible&&services.Manager==null,10000,"Confirmed WPF exit");
            File.WriteAllText(Path.Combine(root,"exit.complete"),"confirmed");
        }
        internal static int Run(string mode,string root)
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};int result=1;
            app.Dispatcher.BeginInvoke(new Action(async delegate
            {
                try{await RunAsync(mode,root);result=0;}
                catch(Exception error){File.WriteAllText(Path.Combine(root,"fixture.error"),error.ToString());Console.Error.WriteLine(error);}
                finally{app.Shutdown();}
            }));
            app.Run();return result;
        }
    }
}
