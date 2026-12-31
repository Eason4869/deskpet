using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal static class AgentDevelopmentTools
    {
        internal const string Action = "host_development";
        internal const string CodexPrefix = "deskpet_";
        internal static readonly string[] GameKeys={"Up","Down","Left","Right","W","A","S","D","Space","Enter","Escape"};
        internal static readonly string[] KeyNames={"Backspace","Tab","Enter","Shift","Control","Alt","Pause","CapsLock","Escape","Space","PageUp","PageDown","End","Home","Left","Up","Right","Down","Insert","Delete","0","1","2","3","4","5","6","7","8","9","A","B","C","D","E","F","G","H","I","J","K","L","M","N","O","P","Q","R","S","T","U","V","W","X","Y","Z","F1","F2","F3","F4","F5","F6","F7","F8","F9","F10","F11","F12"};
        static readonly string[] Names = { "inspect_dev_tools", "build_project", "test_project", "git_initialize", "git_branch", "git_commit",
            "install_dev_tool", "list_apps", "attach_app", "launch_app", "inspect_app", "interact_app", "activate_app", "capture_app", "capture_screen", "play_app_keys", "key_app", "type_app_text", "click_app", "simulate_mouse_click", "scroll_app", "drag_app" };
        static readonly string[] CodexWorkspaceNames = { "list_files", "find_files", "search_files", "read_file", "create_directory", "write_file", "edit_file" };
        internal static bool Contains(string name) { return Array.IndexOf(Names,name)>=0; }
        internal static bool IsCodexWorkspaceTool(string name) { return Array.IndexOf(CodexWorkspaceNames,name)>=0; }
        internal static bool IsCodexWorkServiceTool(string name)
        {return name=="ask_user"||name=="load_skill"||AgentWorkspace.IsGitHubAutomationTool(name)||name==AgentWorkCompletion.Tool||AgentRepositoryTools.Contains(name)||AgentWorkspace.IsChildTool(name);}
        internal static bool ProducesImage(string name) { return name=="capture_app"||name=="capture_screen"; }
        internal static bool IsComputerUseTool(string name) { return IsApp(name)||name=="capture_screen"; }
        internal static bool IsInputTool(string name) { return name=="interact_app"||name=="play_app_keys"||name=="key_app"||name=="type_app_text"||name=="click_app"||name=="simulate_mouse_click"||name=="scroll_app"||name=="drag_app"; }
        internal static bool Writes(string name) { return Contains(name)&&name!="inspect_dev_tools"&&name!="inspect_app"&&name!="list_apps"&&!ProducesImage(name); }
        internal static bool RequiresApproval(string name) { return Writes(name)||name=="capture_screen"; }
        internal static bool HasWindowGrant(string name)
        {return name=="capture_app"||name=="play_app_keys"||name=="key_app"||name=="type_app_text"||name=="click_app"||name=="simulate_mouse_click"||name=="scroll_app"||name=="drag_app"||name=="activate_app";}
        internal static bool IsApp(string name)
        {return name=="launch_app"||name=="attach_app"||name=="inspect_app"||name=="interact_app"||name=="activate_app"||HasWindowGrant(name);}
        internal static bool RequiresNativeWindowSupport(string name) {return IsApp(name)||name=="capture_screen"; }
        internal static AgentToolDefinition[] Definitions()
        {
            var stringProperty=new { type="string" };
            var stringArray=new { type="array", items=stringProperty, maxItems=32 };
            var path=new Dictionary<string,object>{{"path",stringProperty}};
            var branch=new Dictionary<string,object>{{"path",stringProperty},{"branch",stringProperty}};
            var app=new Dictionary<string,object>{{"app_handle",stringProperty}};
            var configuration=new {type="string",@enum=new[]{"Debug","Release"}};
            var position=new {type="integer",minimum=0,maximum=1000};
            return new[]
            {
                Tool("inspect_dev_tools", TextResources.Get("workDevice.development.inspect"), path),
                Tool("build_project", TextResources.Get("workDevice.development.build"), new Dictionary<string,object>{
                    {"path",stringProperty},{"configuration",configuration},{"output_directory",stringProperty},
                    {"run_on_host",new {type="boolean"}},{"timeout_seconds",new {type="integer",minimum=1,maximum=600}}}),
                Tool("test_project", TextResources.Get("workDevice.development.test"), new Dictionary<string,object>{
                    {"path",stringProperty},{"configuration",configuration},{"run_on_host",new {type="boolean"}},
                    {"timeout_seconds",new {type="integer",minimum=1,maximum=600}}}),
                Tool("git_initialize", TextResources.Get("workDevice.development.gitInitialize"), branch),
                Tool("git_branch", TextResources.Get("workDevice.development.gitBranch"), branch,"branch"),
                Tool("git_commit", TextResources.Get("workDevice.development.gitCommit"), new Dictionary<string,object>{
                    {"path",stringProperty},{"paths",stringArray},{"message",stringProperty}},"paths","message"),
                Tool("install_dev_tool", TextResources.Get("workDevice.development.install"), new Dictionary<string,object>{{"package",stringProperty}},"package"),
                Tool("list_apps", TextResources.Get("computerUse.listApps"), new Dictionary<string,object>()),
                Tool("attach_app", TextResources.Get("computerUse.attachApp"), new Dictionary<string,object>{{"app_id",stringProperty}},"app_id"),
                Tool("launch_app", TextResources.Get("workDevice.development.launch"), new Dictionary<string,object>{
                    {"path",stringProperty},{"arguments",stringArray},{"playtest",new{type="boolean",description=TextResources.Get("workDevice.development.playtestPermission")}}},"path"),
                Tool("inspect_app", TextResources.Get("workDevice.development.inspectApp"), app,"app_handle"),
                Tool("interact_app", TextResources.Get("workDevice.development.interact"), new Dictionary<string,object>{
                    {"app_handle",stringProperty},{"control_id",stringProperty},{"action",new {type="string",@enum=new[]{"invoke","click","toggle","select","set_value"}}},
                    {"value",stringProperty}},"app_handle","control_id","action"),
                Tool("capture_app", TextResources.Get("workDevice.development.captureApp"),app,"app_handle"),
                Tool("activate_app", TextResources.Get("computerUse.activateApp"), app,"app_handle"),
                Tool("capture_screen", TextResources.Get("workDevice.development.captureScreen"),new Dictionary<string,object>()),
                Tool("play_app_keys", TextResources.Get("workDevice.development.playKeys"), new Dictionary<string,object>{
                    {"app_handle",stringProperty},{"keys",new {type="array",items=new {type="string",@enum=GameKeys},minItems=1,maxItems=12}},
                    {"interval_ms",new {type="integer",minimum=0,maximum=1000}}},"app_handle","keys"),
                Tool("type_app_text", TextResources.Get("workDevice.development.typeApp"), new Dictionary<string,object>{
                    {"app_handle",stringProperty},{"text",stringProperty}},"app_handle","text"),
                Tool("click_app", TextResources.Get("workDevice.development.clickApp"), new Dictionary<string,object>{
                    {"app_handle",stringProperty},{"x",position},{"y",position}},"app_handle","x","y"),
                Tool("simulate_mouse_click", TextResources.Get("computerUse.simulateMouseClick"), new Dictionary<string,object>{
                    {"app_handle",stringProperty},{"x",position},{"y",position}},"app_handle","x","y"),
                Tool("key_app", TextResources.Get("computerUse.keyApp"), new Dictionary<string,object>{
                    {"app_handle",stringProperty},{"key",new {type="string",@enum=KeyNames}}},"app_handle","key"),
                Tool("scroll_app", TextResources.Get("computerUse.scrollApp"), new Dictionary<string,object>{
                    {"app_handle",stringProperty},{"x",position},{"y",position},{"delta",new {type="integer",minimum=-120,maximum=120}}},"app_handle","x","y","delta"),
                Tool("drag_app", TextResources.Get("computerUse.dragApp"), new Dictionary<string,object>{
                    {"app_handle",stringProperty},{"start_x",position},{"start_y",position},{"end_x",position},{"end_y",position}},"app_handle","start_x","start_y","end_x","end_y")
            };
        }
        static AgentToolDefinition Tool(string name,string description,Dictionary<string,object> properties,params string[] required)
        {return new AgentToolDefinition{Name=name,Description=description,Properties=properties,Required=required,ReadOnly=!Writes(name)};}
    }

    public sealed partial class AgentWorkspace
    {
        sealed class DevelopmentApp
        {
            internal AgentApplicationTarget Target;
            internal bool Playtest;
        }
        readonly Dictionary<string,DevelopmentApp> developmentApps=new Dictionary<string,DevelopmentApp>(StringComparer.Ordinal);
        IAgentApprovalProvider developmentApproval;
        ComputerUseSettings computerUseSettings=new ComputerUseSettings();
        internal IDesktopObservationCapture WorkScreenCapture {get;set;}

        void ConfigureDevelopmentTools()
        {
            dynamicTools.RemoveAll(tool=>AgentDevelopmentTools.Contains(tool.Name));
            if(!WindowsCommandRunner.IsWindowsHost||!desktopSession||(kernelProfile!=null&&kernelProfile.Mode!="primary"))return;
            kernelPermissions.Add(new AgentPermissionRule{Action=AgentDevelopmentTools.Action,Resource="**",Effect=AgentPermissionEffect.Ask});
            dynamicTools.AddRange(AgentDevelopmentTools.Definitions().Where(tool=>!AgentDevelopmentTools.IsComputerUseTool(tool.Name)||(computerUseSettings!=null&&computerUseSettings.Enabled)));
        }

        bool SupportsDevelopmentImages(bool codexProjectTool)
        {
            // App Server takes image content directly, independently of the selected API connection.
            return codexProjectTool||providerCapabilities==null||providerCapabilities.SupportsImages;
        }

        bool DevelopmentToolAvailable(string name,bool codexProjectTool=false)
        {
            return desktopSession&&dynamicTools.Any(tool=>tool.Name==name)&&(!AgentDevelopmentTools.IsComputerUseTool(name)||(computerUseSettings!=null&&computerUseSettings.Enabled&&!ComputerUseOperationOverlay.Stopped))&&
                (!AgentDevelopmentTools.IsInputTool(name)||(computerUseSettings!=null&&computerUseSettings.BackgroundInput))&&(!(name=="activate_app")||(computerUseSettings!=null&&computerUseSettings.AllowForeground))&&
                (!AgentDevelopmentTools.RequiresNativeWindowSupport(name)||AgentApplicationTarget.Supported)&&
                (!AgentDevelopmentTools.ProducesImage(name)||SupportsDevelopmentImages(codexProjectTool))&&
                (!AgentDevelopmentTools.RequiresApproval(name)||!readOnly&&developmentApproval!=null);
        }

        internal object[] DevelopmentToolsForCodex()
        {
            if(!desktopSession||!WindowsCommandRunner.IsWindowsHost)return new object[0];
            return AgentToolCatalog.Definitions.Where(tool=>AgentDevelopmentTools.IsCodexWorkspaceTool(tool.Name)||
                    tool.Name=="ask_user"&&QuestionProvider!=null||CodexGitHubToolAvailable(tool.Name))
                .Concat(dynamicTools.Where(tool=>AgentDevelopmentTools.Contains(tool.Name)&&
                (!AgentDevelopmentTools.RequiresNativeWindowSupport(tool.Name)||AgentApplicationTarget.Supported)&&
                (!AgentDevelopmentTools.RequiresApproval(tool.Name)||developmentApproval!=null)))
                .Concat(dynamicTools.Where(tool=>AgentMailTools.Contains(tool.Name)&&HasWorkMailTools))
                .Concat(dynamicTools.Where(tool=>tool.Name==AgentPluginDraftTool.Name&&HasWorkPluginDraftTool))
                .Concat(dynamicTools.Where(tool=>tool.Name==AgentWorkCompletion.Tool&&HasWorkCompletion))
                .Concat(dynamicTools.Where(tool=>tool.Name=="load_skill"&&HasWorkSkills))
                .Concat(dynamicTools.Where(tool=>AgentRepositoryTools.Contains(tool.Name)&&RepositoryToolAvailable(tool.Name)))
                .Concat(LocalSubagentMask==0?Enumerable.Empty<AgentToolDefinition>():
                    dynamicTools.Where(tool=>IsChildTool(tool.Name)&&(tool.ReadOnly||!readOnly)).Concat(AgentToolCatalog.Definitions.Where(tool=>tool.Name=="interrupt_subagent")))
                .Select(tool=>(object)new {name=AgentDevelopmentTools.CodexPrefix+tool.Name,description=tool.Description,
                    inputSchema=new {type="object",properties=tool.Properties,required=tool.Required,additionalProperties=false}}).ToArray();
        }

        internal bool HasWorkSkills {get{return PluginAllows("load_skill")&&dynamicTools.Any(tool=>tool.Name=="load_skill");}}

        internal string DevelopmentExecutionGuidance(bool codexProjectTool)
        {
            if(codexProjectTool)
            {
                if(!desktopSession||developmentApproval==null||!dynamicTools.Any(tool=>tool.Name=="test_project"))return "";
            }
            else if(!DevelopmentToolAvailable("test_project")||providerCapabilities!=null&&!providerCapabilities.SupportsTools)return "";

            string prefix=codexProjectTool?AgentDevelopmentTools.CodexPrefix:"";
            return "\n\nFor repeated or latency-sensitive actions, compare the target's timing with model round trips. " +
                "When the task benefits from a local loop, inspect the target and use "+prefix+"inspect_dev_tools to check available runtimes and test entries. " +
                "Create a task-specific local program in the workspace to observe state, decide and act at the needed pace. " +
                "In execution mode, run it via "+prefix+"test_project using a project test entry. Request host execution approval if it needs access to the desktop. " +
                "Bind it to the approved application, set a deadline and base the completion report on its observed result.";
        }

        internal Task<string> ExecuteCodexProjectToolAsync(string name,Dictionary<string,object> args,string callId,CancellationToken cancel,string activeCodexTurn=null)
        {
            if(name=="load_skill"&&!HasWorkSkills)
                return Task.FromResult(DevelopmentError(TextResources.Get("workDevice.development.unavailable")));
            if(IsChildTool(name)&&(LocalSubagentMask==0||name=="spawn_subagent"))
                return Task.FromResult(DevelopmentError(TextResources.Get("workDevice.development.unavailable")));
            if(AgentDevelopmentTools.IsCodexWorkspaceTool(name))
                args["path"]=DevelopmentPath(GetString(args,"path","."));
            else if(!AgentDevelopmentTools.Contains(name)&&!AgentMailTools.Contains(name)&&name!=AgentPluginDraftTool.Name&&
                !AgentDevelopmentTools.IsCodexWorkServiceTool(name))
                return Task.FromResult(DevelopmentError(TextResources.Get("workDevice.development.unavailable")));
            return ExecuteWithParentAsync(name,new JavaScriptSerializer().Serialize(args),callId,cancel,activeCodexTurn,true);
        }

        string DevelopmentPath(string requested)
        {
            string path=Resolve(requested);
            AgentInstructions.RequireWithin(Root,path);
            if(path.Split(Path.DirectorySeparatorChar).Any(part=>part.Equals(".deskpet-agent-kernel",StringComparison.OrdinalIgnoreCase)||
                part.Equals(".deskpet-agent-backups",StringComparison.OrdinalIgnoreCase)||part.Equals(".git",StringComparison.OrdinalIgnoreCase)))
                throw new UnauthorizedAccessException(TextResources.Get("workDevice.development.invalidTarget"));
            return path;
        }

        string PrepareDevelopmentTool(string name,Dictionary<string,object> args,CancellationToken cancel,bool codexProjectTool)
        {
            if(!DevelopmentToolAvailable(name,codexProjectTool))throw new ArgumentException(TextResources.Get("workDevice.development.unavailable"));
            if(name=="list_apps")
            {
                if(args.Count!=0)throw new ArgumentException(TextResources.Get("workDevice.development.invalidArguments"));
                return "computer-use-apps";
            }
            if(name=="capture_screen")
            {
                if(args.Count!=0)throw new ArgumentException(TextResources.Get("workDevice.development.invalidArguments"));
                return TextResources.Get("workDevice.development.screenPermission");
            }
            if(name=="attach_app")
            {
                var application=ComputerUseApplicationCatalog.Find(GetString(args,"app_id",""));
                args["app_id"]=application.Id;
                args["process_id"]=application.ProcessId;
                args["approval_scope"]=TextResources.Get("computerUse.applicationPermission");
                return DevelopmentApplicationResource(application);
            }
            if(AgentDevelopmentTools.IsApp(name)&&name!="launch_app")
            {
                var app=FindDevelopmentApp(args,AgentDevelopmentTools.HasWindowGrant(name)).Target;
                return DevelopmentAppResource(app);
            }

            string path=DevelopmentPath(GetString(args,"path",Root));
            args["path"]=path;
            if(name=="launch_app")
            {
                ValidateDevelopmentExecutable(path);
                DevelopmentStrings(args,"arguments",32,2048,true);
                args["sha256"]=DevelopmentFingerprint(path);
                if(DevelopmentFlag(args,"playtest"))args["approval_scope"]=TextResources.Get("workDevice.development.playtestPermission");
                return path;
            }
            if(!Directory.Exists(path))throw new ArgumentException(TextResources.Get("workDevice.development.invalidTarget"));
            AgentSandboxDirectories.Validate(path);
            if(name=="build_project"||name=="test_project")
            {
                string selectedOutput=GetString(args,"output_directory","");
                if(!String.IsNullOrWhiteSpace(selectedOutput))
                {
                    selectedOutput=DevelopmentPath(Path.IsPathRooted(selectedOutput)?selectedOutput:Path.Combine(path,selectedOutput));
                    args["output_directory"]=selectedOutput;
                }
                var config=args.ContainsKey("configuration")?GetString(args,"configuration",null):null;
                var build=name=="build_project"?AgentDevelopmentCommands.Build(path,config,String.IsNullOrWhiteSpace(selectedOutput)?null:selectedOutput):null;
                var command=build==null?AgentDevelopmentCommands.Test(path,config):build.Command;
                args["command"]=command.Executable;
                args["command_arguments"]=command.Arguments;
                string entry=build==null?DevelopmentTestInput(command):build.BuildInputPath;
                if(entry!=null)args["input_sha256"]=DevelopmentFingerprint(entry);
                args["isolation"]=SandboxDevelopmentBuild(args)?"AppContainer":"current account";
                args["timeout_seconds"]=GetInt(args,"timeout_seconds",CommandTimeoutSeconds,1,Math.Min(600,CommandTimeoutSeconds));
                return path+" :: "+command.Executable;
            }
            if(name=="install_dev_tool")
            {
                var install=AgentDevelopmentCommands.Install(path,GetString(args,"package",""));
                args["command"]=install.Executable;
                args["command_arguments"]=install.Arguments;
                args["isolation"]="current account";
                return install.Executable+" :: "+GetString(args,"package","");
            }
            if(name=="git_branch"||name=="git_commit")
            {
                path=AgentGitTools.FindRoot(path,Root,true,cancel);
                args["path"]=path;
                args["git_identity"]=DevelopmentGitIdentity(path,cancel);
            }
            if(name=="git_commit")DevelopmentStrings(args,"paths",32,240,false);
            return path;
        }

        bool SandboxDevelopmentBuild(Dictionary<string,object> args)
        {
            return accessPolicy!=null&&accessPolicy.Sandbox&&!DevelopmentFlag(args,"run_on_host");
        }
        static bool DevelopmentFlag(Dictionary<string,object> args,string key)
        {object value;return args.TryGetValue(key,out value)&&Equals(value,true);}

        async Task<string> ExecuteDevelopmentToolAsync(AgentToolInvocation invocation,CancellationToken token,Action beforeEffect,bool codexProjectTool)
        {
            if(!DevelopmentToolAvailable(invocation.ToolName,codexProjectTool))return DevelopmentError(TextResources.Get("workDevice.development.unavailable"));
            bool savedAllow=computerUseSettings!=null&&computerUseSettings.IsAllowed(invocation.Resource);
            bool savedDeny=computerUseSettings!=null&&computerUseSettings.IsDenied(invocation.Resource);
            if(savedDeny)return DevelopmentError(TextResources.Get("workDevice.development.declined"));
            if(AgentDevelopmentTools.HasWindowGrant(invocation.ToolName))
            {
                if(kernelPermissions.Decide(invocation.Action,invocation.Resource).Effect==AgentPermissionEffect.Deny)
                    return DevelopmentError(TextResources.Get("workDevice.development.declined"));
            }
            else if(!savedAllow)
            {
                var decision=await new AgentAuthorizationService(kernelPermissions,developmentApproval).AuthorizeAsync(invocation,token).ConfigureAwait(false);
                if(decision.Effect!=AgentPermissionEffect.Allow)
                    return DevelopmentError(TextResources.Get("workDevice.development.declined"));
            }
            return await Task.Run(()=>
            {
                gate.Wait(token);
                try
                {
                    token.ThrowIfCancellationRequested();
                    var args=invocation.ReadArguments();
                    return RunDevelopmentTool(invocation,args,token,beforeEffect??delegate{},codexProjectTool);
                }
                catch(GitHubAppGitException error){return GitHubToolError(error.LocalizedMessage());}
                catch(ArgumentException error){return DevelopmentError(error.Message);}
                catch(UnauthorizedAccessException error){return DevelopmentError(error.Message);}
                catch(InvalidOperationException error){return DevelopmentError(error.Message);}
                catch(IOException error){return DevelopmentError(error.Message);}
                catch(PlatformNotSupportedException error){return DevelopmentError(error.Message);}
                catch(System.ComponentModel.Win32Exception error){return DevelopmentError(error.Message);}
                finally{gate.Release();}
            },token).ConfigureAwait(false);
        }

        string RunDevelopmentTool(AgentToolInvocation invocation,Dictionary<string,object> args,CancellationToken token,Action beforeEffect,bool codexProjectTool)
        {
            var serializer=new JavaScriptSerializer();
            string name=invocation.ToolName;
            if(name=="list_apps")return serializer.Serialize(ComputerUseApplicationCatalog.Discover());
            if(name=="capture_screen")return CaptureWorkScreen(invocation.CallId,token);
            if(name=="inspect_app"){var inspectTarget=FindDevelopmentApp(args,false).Target;using(ComputerUseOperationOverlay.Enter(inspectTarget.OverlayHandle,delegate{return inspectTarget.Capture(token);}))return serializer.Serialize(inspectTarget.Inspect());}
            if(AgentDevelopmentTools.HasWindowGrant(name))
                return RunApprovedWindowTool(invocation,args,token,beforeEffect);
            if(name=="interact_app")
            {
                var app=FindDevelopmentApp(args,false).Target;
                string control=GetString(args,"control_id",""),action=GetString(args,"action",""),value=GetString(args,"value","");
                if(control.Length==0||control.Length>120||value.Length>2000||
                    !new[]{"invoke","click","toggle","select","set_value"}.Contains(action))
                    throw new ArgumentException(TextResources.Get("workDevice.development.invalidArguments"));
                beforeEffect();
                using(ComputerUseOperationOverlay.Enter(app.OverlayHandle,delegate{return app.Capture(token);}))return serializer.Serialize(app.Interact(control,action,value));
            }

            if(name=="attach_app")
            {
                var application=ComputerUseApplicationCatalog.Find(GetString(args,"app_id",""));
                var target=AgentApplicationTarget.Attach(application.ProcessId);
                string handle=Guid.NewGuid().ToString("N");
                beforeEffect();
                lock(developmentApps)
                {
                    if(disposed){target.Dispose();throw new OperationCanceledException(token);}
                    developmentApps.Add(handle,new DevelopmentApp{Target=target,Playtest=true});
                }
                return serializer.Serialize(new {app_handle=handle,process_id=target.ProcessId,app_id=application.Id,path=target.Executable,playtest=true});
            }
            string path=DevelopmentPath(GetString(args,"path",Root));
            if(name=="launch_app")
            {
                ValidateDevelopmentExecutable(path);
                lock(developmentApps)
                {
                    foreach(string stopped in developmentApps.Where(entry=>!entry.Value.Target.IsRunning).Select(entry=>entry.Key).ToArray())
                    {
                        developmentApps[stopped].Target.Dispose();
                        developmentApps.Remove(stopped);
                    }
                    if(developmentApps.Count>=4)throw new ArgumentException(TextResources.Get("workDevice.development.applicationLimit"));
                }
                AgentApplicationTarget target;
                using(var executable=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                using(var hash=SHA256.Create())
                {
                    if(BitConverter.ToString(hash.ComputeHash(executable))!=GetString(args,"sha256",null))
                        throw new ArgumentException(TextResources.Get("workDevice.development.changed"));
                    beforeEffect();
                    target=AgentApplicationTarget.Launch(path,DevelopmentStrings(args,"arguments",32,2048,true),Path.GetDirectoryName(path));
                }
                string handle=Guid.NewGuid().ToString("N");
                bool playtest=DevelopmentFlag(args,"playtest");
                lock(developmentApps)
                {
                    if(disposed){target.Dispose();throw new OperationCanceledException(token);}
                    developmentApps.Add(handle,new DevelopmentApp{Target=target,Playtest=playtest});
                }
                bool snapshotIncluded=playtest&&(computerUseSettings==null||computerUseSettings.ShowLaunchPreview)&&SupportsDevelopmentImages(codexProjectTool)&&
                    kernelPermissions.Decide("read",DevelopmentAppResource(target)).Effect!=AgentPermissionEffect.Deny&&
                    TryCaptureStartupWindow(target,invocation.CallId,token);
                return serializer.Serialize(new {app_handle=handle,process_id=target.ProcessId,path,playtest,snapshot_included=snapshotIncluded});
            }
            if(name=="inspect_dev_tools")return serializer.Serialize(AgentDevelopmentCommands.Inspect(path));
            if(name=="build_project"||name=="test_project"||name=="install_dev_tool")
            {
                bool buildProject=name=="build_project";
                bool testProject=name=="test_project",install=name=="install_dev_tool";
                string config=args.ContainsKey("configuration")?GetString(args,"configuration",null):null;
                string outputDirectory=GetString(args,"output_directory","");
                var build=buildProject?AgentDevelopmentCommands.Build(path,config,String.IsNullOrWhiteSpace(outputDirectory)?null:outputDirectory):null;
                var command=buildProject?build.Command:testProject?AgentDevelopmentCommands.Test(path,config):AgentDevelopmentCommands.Install(path,GetString(args,"package",""));
                var approvedArguments=DevelopmentStrings(args,"command_arguments",64,4096,true);
                string entry=buildProject?build.BuildInputPath:testProject?DevelopmentTestInput(command):null;
                if(command.Executable!=GetString(args,"command",null)||!command.Arguments.SequenceEqual(approvedArguments)||
                    entry!=null&&DevelopmentFingerprint(entry)!=GetString(args,"input_sha256",null))
                    throw new ArgumentException(TextResources.Get("workDevice.development.changed"));
                int timeout=install?600:GetInt(args,"timeout_seconds",CommandTimeoutSeconds,1,Math.Min(600,CommandTimeoutSeconds));
                beforeEffect();
                var result=!install&&SandboxDevelopmentBuild(args)?
                    WindowsCommandRunner.RunSandboxedWithTools(command,timeout,token,Root,sandboxReadDirectories):
                    WindowsCommandRunner.Run(command,timeout,token,true);
                result.CommandText=String.Join(" ",new[]{command.Executable}.Concat(command.Arguments).Select(WindowsCommandRunner.Quote));
                lock(commandResults){commandResults.Add(result);if(commandResults.Count>8)commandResults.RemoveAt(0);}
                if(testProject)RecordDeliveryCommand(new AgentDeliveryRecord{Id=result.CommandId,Label=result.CommandText,
                    IsValidation=true,ExitCode=result.ExitCode,TimedOut=result.TimedOut,Cancelled=result.Cancelled,FinishedUtc=DateTime.UtcNow});
                else PublishTask();
                string output=result.Output??"";
                var artifacts=new string[0];
                string directory=build==null?null:build.OutputDirectory??path;
                if(result.ExitCode==0&&!result.TimedOut&&!result.Cancelled&&directory!=null&&Directory.Exists(directory))
                {
                    DevelopmentPath(directory);
                    artifacts=DevelopmentArtifacts(directory,token).Take(24).ToArray();
                }
                string json=serializer.Serialize(new {result.CommandId,result.ExitCode,result.TimedOut,result.Cancelled,output_directory=directory,
                    artifacts,output=output.Length>12000?output.Substring(output.Length-12000):output,truncated=result.Truncated||output.Length>12000});
                return result.ExitCode==0&&!result.TimedOut&&!result.Cancelled?json:DevelopmentError(json);
            }
            var git=new GitHubAgentLocal(path,beforeEffect);
            if(name=="git_initialize")return serializer.Serialize(new {branch=git.Initialize(GetString(args,"branch","main"),token)});
            if(DevelopmentGitIdentity(path,token)!=GetString(args,"git_identity",null))
                throw new ArgumentException(TextResources.Get("workDevice.development.changed"));
            if(name=="git_branch")return serializer.Serialize(new {branch=git.CreateBranch(GetString(args,"branch",""),token)});
            return serializer.Serialize(new {commit=git.CommitSelected(DevelopmentStrings(args,"paths",32,240,false),GetString(args,"message",""),token)});
        }

        static string[] DevelopmentStrings(Dictionary<string,object> args,string key,int limit,int length,bool optional)
        {
            object value;
            if(!args.TryGetValue(key,out value)&&optional)return new string[0];
            var values=value as object[];
            if(values==null||values.Length>limit||(!optional&&values.Length==0)||values.Any(item=>!(item is string)||
                ((string)item).Length>length||((string)item).IndexOf('\0')>=0))
                throw new ArgumentException(TextResources.Get("workDevice.development.invalidArguments"));
            return values.Cast<string>().ToArray();
        }

        string RunApprovedWindowTool(AgentToolInvocation invocation,Dictionary<string,object> args,CancellationToken token,Action beforeEffect)
        {
            var app=FindDevelopmentApp(args,true).Target;
            using(ComputerUseOperationOverlay.Enter(app.OverlayHandle,delegate{return app.Capture(token);}))
            {
            string name=invocation.ToolName;
            bool systemInput=(computerUseSettings!=null&&computerUseSettings.AllowForeground)||app.BrowserTarget;
            if(name=="activate_app")
            {
                beforeEffect();
                app.Activate();
                return new JavaScriptSerializer().Serialize(new {activated=true});
            }
            if(name=="capture_app")
                return StoreWorkSnapshot(invocation.CallId,"target-window.png",app.Capture(token),token);
            if(name=="key_app")
            {
                string key=GetString(args,"key","");
                if(!AgentDevelopmentTools.KeyNames.Contains(key,StringComparer.OrdinalIgnoreCase))
                    throw new ArgumentException(TextResources.Get("agentApplicationTarget.invalidKeys"));
                beforeEffect();
                app.SendKeys(new[]{key},systemInput);
                return new JavaScriptSerializer().Serialize(new {keys_sent=1});
            }
            if(name=="simulate_mouse_click")
            {
                int clickX=DevelopmentCoordinate(args,"x"),clickY=DevelopmentCoordinate(args,"y");
                if(!systemInput)throw new UnauthorizedAccessException(TextResources.Get("computerUse.systemInputRequired"));
                beforeEffect();
                app.SimulateClickAt(clickX,clickY);
                return new JavaScriptSerializer().Serialize(new {simulated_mouse_click=true,x=clickX,y=clickY});
            }
            if(name=="scroll_app")
            {
                int scrollX=DevelopmentCoordinate(args,"x"),scrollY=DevelopmentCoordinate(args,"y"),delta=GetInt(args,"delta",0,-120,120);
                if(delta==0)throw new ArgumentException(TextResources.Get("computerUse.invalidScroll"));
                beforeEffect();
                app.ScrollAt(scrollX,scrollY,delta,systemInput);
                return new JavaScriptSerializer().Serialize(new {scrolled=true,x=scrollX,y=scrollY,delta});
            }
            if(name=="drag_app")
            {
                int startX=DevelopmentCoordinate(args,"start_x"),startY=DevelopmentCoordinate(args,"start_y");
                int endX=DevelopmentCoordinate(args,"end_x"),endY=DevelopmentCoordinate(args,"end_y");
                beforeEffect();
                app.DragAt(startX,startY,endX,endY,systemInput);
                return new JavaScriptSerializer().Serialize(new {dragged=true,start_x=startX,start_y=startY,end_x=endX,end_y=endY});
            }
            if(name=="play_app_keys")
            {
                string[] keys=DevelopmentStrings(args,"keys",12,10,false);
                if(keys.Any(key=>!AgentDevelopmentTools.GameKeys.Contains(key,StringComparer.OrdinalIgnoreCase)))
                    throw new ArgumentException(TextResources.Get("agentApplicationTarget.invalidKeys"));
                int interval=GetInt(args,"interval_ms",100,0,1000);
                beforeEffect();
                for(int i=0;i<keys.Length;i++)
                {
                    token.ThrowIfCancellationRequested();
                    if(i>0&&interval>0&&token.WaitHandle.WaitOne(interval))token.ThrowIfCancellationRequested();
                    app.SendKeys(new[]{keys[i]},systemInput);
                }
                return new JavaScriptSerializer().Serialize(new {keys_sent=keys.Length});
            }
            if(name=="type_app_text")
            {
                string text=GetString(args,"text","");
                if(text.Length==0||text.Length>2000||text.IndexOf('\0')>=0)
                    throw new ArgumentException(TextResources.Get("agentApplicationTarget.invalidText"));
                beforeEffect();
                app.TypeText(text,systemInput);
                return new JavaScriptSerializer().Serialize(new {characters_typed=text.Length});
            }
            int x=DevelopmentCoordinate(args,"x"),y=DevelopmentCoordinate(args,"y");
            beforeEffect();
            app.ClickAt(x,y,systemInput);
            return new JavaScriptSerializer().Serialize(new {clicked=true,x,y});
            }
        }

        static string DevelopmentAppResource(AgentApplicationTarget app)
        {return app.Executable;}
        static string DevelopmentApplicationResource(ComputerUseApplicationInfo app)
        {return String.IsNullOrWhiteSpace(app.Executable)?app.Id:app.Executable;}

        bool TryCaptureStartupWindow(AgentApplicationTarget target,string callId,CancellationToken token)
        {
            const int startupCaptureTimeoutMilliseconds = 5000;
            try
            {
                if(!target.WaitForMainWindow(token))return false;
                using(ComputerUseOperationOverlay.Enter(target.OverlayHandle,delegate{return target.Capture(token,startupCaptureTimeoutMilliseconds);}))StoreWorkSnapshot(callId,"target-window.png",target.Capture(token,startupCaptureTimeoutMilliseconds),token);
                return true;
            }
            catch(InvalidOperationException){return false;}
            catch(ArgumentException){return false;}
            catch(System.ComponentModel.Win32Exception){return false;}
        }

        string CaptureWorkScreen(string callId,CancellationToken token)
        {
#if PORTABLE
            return DevelopmentError(TextResources.Get("workDevice.development.unavailable"));
#else
            var capture=WorkScreenCapture??new WindowsDesktopObservationCapture();
            var options=new DesktopCaptureOptions(null,DesktopObservationCaptureScope.FullScreen);
            try
            {
                using(var frame=capture.CaptureForegroundAsync(options,token).GetAwaiter().GetResult())
                {
                    if(frame!=null&&capture.IsCurrent(frame))
                        return StoreWorkSnapshot(callId,"desktop.png",(byte[])frame.EncodedPng.Clone(),token);
                }
            }
            catch(TimeoutException){}
            return DevelopmentError(TextResources.Get("agentApplicationTarget.captureUnavailable"));
#endif
        }

        string StoreWorkSnapshot(string callId,string name,byte[] png,CancellationToken token)
        {
            var image=AgentImageInspection.Parse(name,png,"");
            ComputerUsePreview.Publish(image);
            token.ThrowIfCancellationRequested();
            lock(inspectionResults)
            {
                if(inspectionResults.Count>=4)throw new ArgumentException(TextResources.Get("agentProjectTools.inspectImage.text.alternativeB"));
                inspectionResults[callId]=image;
            }
            return image.Summary();
        }

        static int DevelopmentCoordinate(Dictionary<string,object> args,string name)
        {
            object value;int coordinate;
            if(!args.TryGetValue(name,out value)||!ContextUsageSnapshot.TryReadCount(value,out coordinate)||coordinate>1000)
                throw new ArgumentException(TextResources.Get("agentApplicationTarget.invalidPoint"));
            return coordinate;
        }

        static string DevelopmentTestInput(AgentCommand command)
        {
            if(command.Arguments.Length>=3 && command.Arguments[1]=="run" && command.Arguments[2]=="test")
                return Path.Combine(command.Workspace,"package.json");
            for(int i=0;i+1<command.Arguments.Length;i++)
                if(command.Arguments[i]=="-File"||command.Arguments[i]=="test")return command.Arguments[i+1];
            return null;
        }

        static string DevelopmentGitIdentity(string directory,CancellationToken token)
        {
            var options=AgentGitTools.ReadOnlyArguments(directory);
            var branch=AgentGitTools.RunCommand(options.Concat(new[]{"symbolic-ref","-q","HEAD"}).ToArray(),directory,15,token,true);
            var revision=AgentGitTools.RunCommand(options.Concat(new[]{"rev-parse","--verify","--quiet","HEAD"}).ToArray(),directory,15,token,true);
            if(branch.Truncated||revision.Truncated)
                throw new ArgumentException(TextResources.Get("workDevice.development.invalidTarget"));
            return branch.Output.Trim()+" @ "+revision.Output.Trim();
        }

        static IEnumerable<string> DevelopmentArtifacts(string directory,CancellationToken token)
        {
            var pending=new Stack<string>();pending.Push(directory);
            int entries=0;
            while(pending.Count!=0&&entries<2048)
            {
                token.ThrowIfCancellationRequested();
                string current=pending.Pop();
                AgentInstructions.RejectLinks(current);
                foreach(string path in Directory.EnumerateFileSystemEntries(current))
                {
                    token.ThrowIfCancellationRequested();
                    if(++entries>2048)yield break;
                    var attributes=File.GetAttributes(path);
                    if((attributes&FileAttributes.ReparsePoint)!=0)continue;
                    if((attributes&FileAttributes.Directory)!=0)
                    {
                        string folder=Path.GetFileName(path);
                        if(!folder.StartsWith(".",StringComparison.Ordinal)&&!folder.Equals("obj",StringComparison.OrdinalIgnoreCase)&&
                            !folder.Equals("node_modules",StringComparison.OrdinalIgnoreCase))pending.Push(path);
                    }
                    else if(Path.GetExtension(path).Equals(".exe",StringComparison.OrdinalIgnoreCase))yield return path;
                }
            }
        }

        static void ValidateDevelopmentExecutable(string path)
        {
            if(!File.Exists(path)||!String.Equals(Path.GetExtension(path),".exe",StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(TextResources.Get("workDevice.development.invalidTarget"));
            AgentSandboxDirectories.ValidateFile(path);
        }

        static string DevelopmentFingerprint(string path)
        {using(var file=File.OpenRead(path))using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(file));}

        DevelopmentApp FindDevelopmentApp(Dictionary<string,object> args,bool needsGrant)
        {
            DevelopmentApp app;
            lock(developmentApps)
                if(!developmentApps.TryGetValue(GetString(args,"app_handle",""),out app))
                    throw new ArgumentException(TextResources.Get("workDevice.development.unknownApp"));
            if(needsGrant&&!app.Playtest)throw new UnauthorizedAccessException(TextResources.Get("workDevice.development.playtestNotApproved"));
            return app;
        }

        void DisposeDevelopmentApps()
        {
            lock(developmentApps){foreach(var app in developmentApps.Values)app.Target.Dispose();developmentApps.Clear();}
        }

        static string DevelopmentError(string message){return TextResources.Format("agentWorkspace.executeAsync.taskFromResult",message);}
    }
}
