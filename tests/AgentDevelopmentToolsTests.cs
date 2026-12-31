using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu.Tests
{
    public static class AgentDevelopmentToolsTests
    {
        sealed class Approval : IAgentApprovalProvider
        {
            internal bool Allow;
            internal int Calls;
            internal AgentApprovalRequest Last;
            public Task<bool> ApproveAsync(AgentApprovalRequest request)
            {
                Calls++;
                Last=request;
                return Task.FromResult(Allow);
            }
        }

        sealed class DesktopFixture : IDesktopObservationCapture
        {
            internal byte[] Png;
            internal int Calls;
            public DesktopCaptureStatus GetStatus(DesktopCaptureOptions options) {return DesktopCaptureStatus.Ready;}
            public Task<DesktopObservationFrame> CaptureForegroundAsync(DesktopCaptureOptions options,CancellationToken cancel)
            {
                cancel.ThrowIfCancellationRequested();
                Check(options.Scope==DesktopObservationCaptureScope.FullScreen,"approved screen tool requests one whole-desktop frame");
                Calls++;
                var identity=new DesktopObservationIdentity(0,0,0,0,"","","",0,0,400,300,options.Scope);
                return Task.FromResult(new DesktopObservationFrame((byte[])Png.Clone(),DateTimeOffset.UtcNow,identity));
            }
            public bool IsCurrent(DesktopObservationFrame frame) {return frame!=null&&!frame.IsDisposed;}
        }

        public static int Main()
        {
            try { Run().GetAwaiter().GetResult(); Console.WriteLine("Agent development tools: passed"); return 0; }
            catch(Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        static async Task Run()
        {
            string root=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"devtools-"+Guid.NewGuid().ToString("N"))).FullName;
            string output=Path.Combine(root,"built.txt");
            File.WriteAllText(Path.Combine(root,"Build.ps1"),"Set-Content -LiteralPath (Join-Path $PSScriptRoot 'built.txt') -Value 'compiled'; exit 0");
            var approval=new Approval();
            await TestWorkMail(root);
            using(var workspace=new AgentWorkspace(root))
            {
                workspace.ConfigureKernel(AgentPermissionRuntime.DefaultWorkspacePolicy(),null,approval,null,"development-fixture");
                var settings=new PetSettings{AgentWorkspace=root,AgentApprovalMode=AgentApprovalMode.Full,DesktopObservationEnabled=false};
                settings.Text.ToolSupport=CapabilitySupport.Supported;
                settings.Text.ImageSupport=CapabilitySupport.Unsupported;
                workspace.ConfigureAccessPolicy(settings);
                workspace.ConfigureCapabilities(AgentCapabilityResolver.Resolve(settings,null));
                workspace.ConfigureTerminal(AgentTerminalPolicy.Disabled);
                workspace.ConfigureDesktopSession();
                Check(workspace.AvailableToolNames.Contains("build_project")&&workspace.AvailableToolNames.Contains("git_commit")&&
                    workspace.AvailableToolNames.Contains("install_dev_tool")&&workspace.AvailableToolNames.Contains("launch_app")&&
                    !workspace.AvailableToolNames.Contains("exec_command"),"structured development tools are available with the free-form terminal disabled");
                var report=await workspace.ExecuteAsync("inspect_dev_tools","{}",CancellationToken.None);
                Check(report.Contains("Build.ps1")&&approval.Calls==0,"tool discovery finds the project's script without executing it");
                Check(report.Contains("\"local_runtimes\"")&&report.Contains("\"powershell\":true"),"local runtime discovery works before a project has a test entry");
                var denied=await workspace.ExecuteAsync("build_project","{}",CancellationToken.None);
                Check(TextResources.IsToolError(denied)&&!File.Exists(output)&&approval.Calls==1&&
                    approval.Last.Arguments.Contains("Build.ps1"),"build approval rejected the resolved command in Full mode: "+denied+" (approval calls: "+approval.Calls+")");
                approval.Allow=true;
                var result=await workspace.ExecuteAsync("build_project","{}",CancellationToken.None);
                Check(!TextResources.IsToolError(result)&&result.Contains("\"ExitCode\":0")&&File.ReadAllText(output).Trim()=="compiled",
                    "approved structured build runs the real project script and reports its exit code");
                int before=approval.Calls;
                var unrelated=await workspace.ExecuteAsync("inspect_app","{\"app_handle\":\"1\"}",CancellationToken.None);
                var unknown=await workspace.ExecuteAsync("install_dev_tool","{\"package\":\"https://example.invalid/setup.exe\"}",CancellationToken.None);
                Check(TextResources.IsToolError(unrelated)&&TextResources.IsToolError(unknown)&&approval.Calls==before,
                    "arbitrary process IDs and arbitrary installer URLs never reach approval or execution");
                await TestGit(approval);
                await TestSnake(workspace,approval,root);
            }
        }

        static async Task TestWorkMail(string root)
        {
            string project=Directory.CreateDirectory(Path.Combine(root,"mail-project")).FullName;
            File.WriteAllText(Path.Combine(project,"report.txt"),"the approved snapshot");
            File.WriteAllText(Path.Combine(root,"outside-mail-project.txt"),"outside the active project");
            using(var workspace=new AgentWorkspace(project,false))
            {
                var serializer=new JavaScriptSerializer();
                var cancel=CancellationToken.None;
                workspace.ConfigureDesktopSession();
                Check(!workspace.AvailableToolNames.Contains("list_mail")&&
                    CodexWorkRun.ToolsetVersionFor(workspace)<CodexWorkRun.ToolsetVersion&&
                    TextResources.IsToolError(await workspace.ExecuteAsync("list_mailboxes","{}",cancel)),
                    "an ordinary or background workspace has no mailbox route even when it can run desktop tools");

                int dispatches=0,sendStarts=0;
                bool uncertain=false;
                workspace.ConfigureWorkMail((tool,args,beforeEffect,token)=>
                {
                    dispatches++;
                    if(tool=="send_mail")
                    {
                        var files=(AgentMailAttachment[])args["attachments"];
                        Check(files.Length==1&&files[0].Name=="report.txt"&&
                            System.Text.Encoding.UTF8.GetString(files[0].Content)=="the approved snapshot",
                            "send reviews bytes from a checked project file with only its filename");
                        Check(beforeEffect!=null,"send receives a durable callback before external delivery");
                        beforeEffect();sendStarts++;
                        if(uncertain)throw new ApiException(TextResources.Get("mailSend.error.unknown"));
                    }
                    return Task.FromResult("{\"ok\":true}");
                });
                workspace.BeginTask(new AgentTaskState{Workspace=project});
                Check(serializer.Serialize(workspace.OpenAITools).Contains("send_mail")&&
                    serializer.Serialize(workspace.AnthropicTools).Contains("read_mail")&&
                    CodexWorkRun.ToolsetVersionFor(workspace)==CodexWorkRun.ToolsetVersion&&
                    serializer.Serialize(workspace.DevelopmentToolsForCodex()).Contains("deskpet_send_mail"),
                    "API and Codex expose the same interactive mailbox tools");
                var response=await workspace.ExecuteCodexProjectToolAsync("list_mailboxes",new Dictionary<string,object>(),"codex-mailboxes",cancel);
                Check(response=="{\"ok\":true}"&&dispatches==1,"Codex dispatches mailbox reads through the scoped host");
                workspace.RecordTool(new AgentToolEvent{Id="private-mail",Name="read_mail"},"private mailbox content");
                Check(!workspace.TaskState.Outputs.ContainsKey("private-mail"),"mail contents are not kept in saved tool output");

                var bad=await workspace.ExecuteAsync("list_mail","{\"provider\":\"qq\",\"max_results\":26}",cancel);
                var unexpected=await workspace.ExecuteAsync("list_mailboxes","{\"authorization_code\":\"fixture\"}",cancel);
                Check(TextResources.IsToolError(bad)&&TextResources.IsToolError(unexpected)&&dispatches==1,
                    "unknown fields and out-of-range mailbox requests stay outside the host");
                var send="{\"provider\":\"qq\",\"to\":[\"example@example.test\"],\"subject\":\"Report\",\"body\":\"See attachment.\",\"attachments\":[\"report.txt\"]}";
                var escaped=await workspace.ExecuteAsync("send_mail",send.Replace("report.txt","../outside-mail-project.txt"),cancel);
                Check(TextResources.IsToolError(escaped)&&dispatches==1&&!workspace.NeedsReconciliation,
                    "even full workspace access does not let a mail attachment cross the active project boundary");

                workspace.ReadOnly=true;
                Check(!workspace.AvailableToolNames.Contains("send_mail")&&
                    TextResources.IsToolError(await workspace.ExecuteAsync("send_mail",send,cancel))&&
                    TextResources.IsToolError(await workspace.ExecuteCodexProjectToolAsync("send_mail",serializer.Deserialize<Dictionary<string,object>>(send),"codex-plan-sending",cancel))&&dispatches==1,
                    "plan mode rejects sends in either backend without changing a Codex thread's registered tools");
                workspace.ReadOnly=false;
                var sent=await workspace.ExecuteAsync("send_mail",send,"send-once",cancel);
                var duplicate=await workspace.ExecuteAsync("send_mail",send,"send-once",cancel);
                Check(sent==duplicate&&sendStarts==1,"repeated tool call IDs do not send the same message again");

                uncertain=true;
                try { await workspace.ExecuteAsync("send_mail",send,"send-unknown",cancel); }
                catch(ApiException) { }
                Check(sendStarts==2&&workspace.NeedsReconciliation,
                    "uncertain delivery after the approval boundary remains pending for reconciliation");
            }
        }

        static async Task TestGit(Approval approval)
        {
            string repo=Directory.CreateDirectory(Path.Combine(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","..","..")),"deskpet-devtools-git-"+Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                using(var workspace=new AgentWorkspace(repo,false))
                {
                    workspace.ConfigureKernel(AgentPermissionRuntime.DefaultWorkspacePolicy(),null,approval,null,"git-fixture");
                    workspace.ConfigureDesktopSession();
                    await CheckGitCommands(workspace,repo);
                }
            }
            finally
            {
                foreach(string file in Directory.GetFiles(repo,"*",SearchOption.AllDirectories))
                    File.SetAttributes(file,File.GetAttributes(file)&~FileAttributes.ReadOnly);
                Directory.Delete(repo,true);
            }
        }

        static async Task CheckGitCommands(AgentWorkspace workspace,string repo)
        {
            File.WriteAllText(Path.Combine(repo,"selected.txt"),"selected change");
            File.WriteAllText(Path.Combine(repo,"other.txt"),"leave untracked");
            var init=await workspace.ExecuteAsync("git_initialize","{}",CancellationToken.None);
            Check(!TextResources.IsToolError(init)&&Directory.Exists(Path.Combine(repo,".git")),"structured Git initializes the selected project: "+init);
            File.AppendAllText(Path.Combine(repo,".git","config"),"\n[user]\n\tname = DeskPet Fixture\n\temail = deskpet@example.invalid\n");
            var commit=await workspace.ExecuteAsync("git_commit","{\"paths\":[\"selected.txt\"],\"message\":\"Add selected file\"}",CancellationToken.None);
            var branch=await workspace.ExecuteAsync("git_branch","{\"branch\":\"fixture-branch\"}",CancellationToken.None);
            var status=await workspace.ExecuteAsync("git_status","{}",CancellationToken.None);
            Check(!TextResources.IsToolError(commit)&&branch.Contains("fixture-branch")&&status.Contains("other.txt")&&!status.Contains("selected.txt"),
                "structured Git commits the selected path and creates the requested branch: "+commit+" "+branch+" "+status);
            var details=GitHubAppGit.RunWindows(repo,new[]{"log","-1","--format=%an <%ae>%n%B"},false,CancellationToken.None);
            Check(details.ExitCode==0&&details.Output.Replace("\r\n","\n").TrimEnd()==
                "DeskPet Fixture <deskpet@example.invalid>\nAdd selected file\n\n"+
                "Co-authored-by: DeskPetEbao <366286002+DeskPetEbao@users.noreply.github.com>",
                "structured Git keeps the user's author identity and records DeskPetEbao once as a co-author");
        }

        static async Task TestSnake(AgentWorkspace workspace,Approval approval,string root)
        {
            var serializer=new JavaScriptSerializer();
            var session=new AgentSessionModel("codex-development-fixture","project","conversation");
            workspace.AttachKernelSession(session);
            var task=new AgentTaskState{Workspace=workspace.Root};
            workspace.BeginTask(task);
            const string turn="fixture-current-codex-turn";
            workspace.RecordCodexOperation(session,task.Id,turn,"codex.turn",null,false);
            Func<string,string,Task<string>> execute=(name,json)=>workspace.ExecuteCodexProjectToolAsync(name,
                serializer.Deserialize<Dictionary<string,object>>(json),Guid.NewGuid().ToString("N"),CancellationToken.None,turn);
            string game=Directory.CreateDirectory(Path.Combine(root,"snake")).FullName;
            var project=serializer.Serialize(new {path="snake"});
            string source=Path.Combine(game,"Snake.cs");
            string sourceText;
            using(var resource=typeof(AgentDevelopmentToolsTests).Assembly.GetManifestResourceStream("Dafeiyu.Tests.DevelopmentSnake"))
            using(var reader=new StreamReader(resource))sourceText=reader.ReadToEnd();

            string compiler=Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(),"csc.exe").Replace("'","''");
            string buildScript="Set-Location -LiteralPath $PSScriptRoot\n& '"+compiler+"' /nologo /target:winexe /out:Snake.exe /r:System.Drawing.dll /r:System.Windows.Forms.dll Snake.cs\nexit $LASTEXITCODE";
            const string testScript="$game = Start-Process -FilePath (Join-Path $PSScriptRoot 'Snake.exe') -ArgumentList '--check' -WindowStyle Hidden -Wait -PassThru\nexit $game.ExitCode";
            Check(serializer.Serialize(workspace.DevelopmentToolsForCodex()).Contains("deskpet_write_file"),"Codex registers the native workspace writer");
            Check(workspace.DevelopmentExecutionGuidance(true).Contains("via deskpet_test_project"),"Codex Work points to its own local testing tool");
            var blockedPath=serializer.Serialize(new {path="snake/blocked.cs",content=""});
            bool unrelatedBlocked=false;
            workspace.RecordCodexOperation(session,task.Id,"unresolved-external-file","codex.fileChange","old.cs",false);
            try{await execute("write_file",blockedPath);}catch(ApiException){unrelatedBlocked=true;}
            Check(unrelatedBlocked&&!File.Exists(Path.Combine(game,"blocked.cs")),"an unresolved sibling operation still blocks new writes");
            workspace.RecordCodexOperation(session,task.Id,"unresolved-external-file","codex.fileChange","old.cs",true,true);
            Check(workspace.HasCodexPending(task.Id),"the live parent stays durably pending during its child operations");
            workspace.PlanMode=true;
            Check(workspace.DevelopmentExecutionGuidance(false).Length==0,"plan-only API turns omit instructions for local execution");
            var planned=await execute("write_file",blockedPath);
            Check(TextResources.IsToolError(planned)&&!File.Exists(Path.Combine(game,"blocked.cs")),"the Codex workspace bridge respects plan-only permissions");
            workspace.PlanMode=false;
            foreach(var file in new Dictionary<string,string>{{"Snake.cs",sourceText},{"Build.ps1",buildScript},{"Test.ps1",testScript}})
            {
                var args=new Dictionary<string,object>{{"path","snake/"+file.Key},{"content",file.Value}};
                var written=await execute("write_file",serializer.Serialize(args));
                Check(!TextResources.IsToolError(written)&&File.Exists(Path.Combine(game,file.Key)),"the Codex bridge writes "+file.Key+" in the empty project: "+written);
            }

            var build=await execute("build_project",project);
            Check(!TextResources.IsToolError(build)&&build.Contains("Snake.exe")&&File.Exists(Path.Combine(game,"Snake.exe")),
                "a project script builds and locates an actual Snake EXE: "+build);
            var failed=await execute("test_project",project);
            Check(TextResources.IsToolError(failed)&&failed.Contains("\"ExitCode\":2"),"project testing reports the original game logic failure: "+failed);
            var edit=await execute("edit_file",serializer.Serialize(new {path="snake/Snake.cs",
                old_text="const int FoodNeeded = 4;",new_text="const int FoodNeeded = 3;"}));
            Check(!TextResources.IsToolError(edit)&&File.ReadAllText(source).Contains("FoodNeeded = 3;"),"the Agent file tool corrects the game logic: "+edit);
            build=await execute("build_project",project);
            var passed=await execute("test_project",project);
            Check(!TextResources.IsToolError(build)&&!TextResources.IsToolError(passed)&&passed.Contains("\"ExitCode\":0"),
                "the repaired EXE rebuilds and passes validation: "+build+" "+passed);
            var validations=workspace.TaskState.DeliveryRecords.FindAll(item=>item.IsValidation);
            Check(validations.Count==2&&!validations[0].Passed&&validations[1].Passed,"delivery retains both validation outcomes");

            int before=approval.Calls;
            string launchCallId="snake-launch";
            var launch=await workspace.ExecuteCodexProjectToolAsync("launch_app",new Dictionary<string,object>{{"path","snake/Snake.exe"},{"playtest",true}},
                launchCallId,CancellationToken.None,turn);
            Check(!TextResources.IsToolError(launch)&&approval.Calls==before+1&&approval.Last.Arguments.Contains("approval_scope"),
                "the approval binds the playtest scope to the executable: "+launch);
            var app=serializer.DeserializeObject(launch) as System.Collections.Generic.Dictionary<string,object>;
            using(var process=Process.GetProcessById((int)app["process_id"]))
            {
                try
                {
                    string handle=(string)app["app_handle"];
                    var target=serializer.Serialize(new {app_handle=handle});
                    string capture=await workspace.ExecuteCodexProjectToolAsync("capture_app",new Dictionary<string,object>{{"app_handle",handle}},
                        "snake-capture",CancellationToken.None,turn);
                    var image=workspace.TakeInspectionResult("snake-capture");
                    Check(!TextResources.IsToolError(capture)&&image!=null&&image.DataUri.StartsWith("data:image/png;base64,",StringComparison.Ordinal),
                        "Codex receives the authorized window even with pet observation off and a text-only API model selected: "+capture);
                    Check(!workspace.AvailableToolNames.Contains("capture_app")&&TextResources.IsToolError(await workspace.ExecuteAsync("capture_app",target,CancellationToken.None)),
                        "the text-only API model cannot request a window image");
                    var initial=workspace.TakeInspectionResult(launchCallId);
                    Check(initial!=null&&launch.Contains("\"snapshot_included\":true"),"an approved playtest launch automatically sends the first frame");
                    string inspected="";
                    for(int i=0;i<30;i++)
                    {
                        inspected=await workspace.ExecuteAsync("inspect_app",target,CancellationToken.None);
                        if(!TextResources.IsToolError(inspected))break;
                        await Task.Delay(100);
                    }
                    Check(inspected.Contains("click board to begin"),"the running game is recognized from its programmatic window details: "+inspected);

                    var clicked=await execute("click_app",serializer.Serialize(new {app_handle=handle,x=500,y=500}));
                    var played=await execute("play_app_keys",serializer.Serialize(new {app_handle=handle,keys=new[]{"Right","Down","Left"}}));
                    Check(!TextResources.IsToolError(clicked)&&!TextResources.IsToolError(played),"the click and directional keys reached the approved game: "+clicked+" "+played);
                    string marker=Path.Combine(game,"won.txt");
                    for(int i=0;i<30&&!File.Exists(marker);i++)await Task.Delay(100);
                    var finished=await workspace.ExecuteAsync("inspect_app",target,CancellationToken.None);
                    Check(File.Exists(marker)&&File.ReadAllText(marker)=="3"&&finished.Contains("Snake fixture - won")&&approval.Calls==before+1,
                        "the game reached its win condition under one target grant: "+finished);
                    await TestScreenSnapshot(workspace,approval,initial,turn);
                }
                finally
                {
                    if(!process.HasExited){process.CloseMainWindow();if(!process.WaitForExit(3000))process.Kill();}
                }
            }
            workspace.RecordCodexOperation(session,task.Id,turn,"codex.turn",null,true);
            Check(!workspace.HasCodexPending(task.Id),"completing a real Codex build leaves no stale reconciliation record");
        }

        static async Task TestScreenSnapshot(AgentWorkspace workspace,Approval approval,AgentImageInspection sample,string turn)
        {
            var fixture=new DesktopFixture{Png=Convert.FromBase64String(sample.DataUri.Substring(sample.DataUri.IndexOf(',')+1))};
            workspace.WorkScreenCapture=fixture;
            Func<string,Task<string>> capture=id=>workspace.ExecuteCodexProjectToolAsync("capture_screen",new Dictionary<string,object>(),
                id,CancellationToken.None,turn);
            Check(new JavaScriptSerializer().Serialize(workspace.DevelopmentToolsForCodex()).Contains("deskpet_capture_screen")&&
                !workspace.AvailableToolNames.Contains("capture_screen"),"screen capture is advertised to Codex and hidden from a text-only API model");
            int before=approval.Calls;
            approval.Allow=false;
            Check(TextResources.IsToolError(await capture("screen-denied"))&&fixture.Calls==0&&approval.Calls==before+1&&workspace.TakeInspectionResult("screen-denied")==null,
                "declining a screen snapshot never acquires or sends pixels");
            approval.Allow=true;
            var result=await capture("screen-approved");
            var image=workspace.TakeInspectionResult("screen-approved");
            Check(!TextResources.IsToolError(result)&&image!=null&&image.DataUri==sample.DataUri&&fixture.Calls==1&&approval.Calls==before+2,
                "a separate approval sends the screen frame to the active model without pet observation");
            approval.Allow=false;
            Check(TextResources.IsToolError(await capture("screen-again"))&&fixture.Calls==1&&approval.Calls==before+3,
                "screen approvals apply to a single capture");
            approval.Allow=true;
            var settings=new PetSettings{DesktopObservationEnabled=false};
            settings.Text.ToolSupport=CapabilitySupport.Supported;
            settings.Text.ImageSupport=CapabilitySupport.Supported;
            workspace.ConfigureCapabilities(AgentCapabilityResolver.Resolve(settings,null));
            result=await workspace.ExecuteAsync("capture_screen","{}","screen-api",CancellationToken.None);
            image=workspace.TakeInspectionResult("screen-api");
            Check(!TextResources.IsToolError(result)&&image!=null&&fixture.Calls==2&&approval.Calls==before+4,
                "the vision-capable API work path also supplies a separately approved snapshot");
        }

        static void Check(bool condition,string reason)
        {
            if(!condition)throw new Exception(reason);
            Console.WriteLine("PASS "+reason);
        }
    }
}
