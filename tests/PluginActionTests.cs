using System;
using System.IO;
using System.Linq;
using System.Threading;
namespace Dafeiyu.Tests
{
    public static class PluginActionTests
    {
        static int count;
        static void Check(bool ok,string message){if(!ok)throw new Exception(message);count++;Console.WriteLine("PASS "+message);}
        static bool Reject(Action action){try{action();return false;}catch(InvalidOperationException){return true;}}
        public static int Main(){try{
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"plugin-action-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);string source=Path.Combine(root,"source");Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source,"plugin.json"),"{\"name\":\"handoff\",\"version\":\"1.0.0\",\"description\":\"Handoff\",\"extensions\":{\"io.github.eason4869.deskpet\":{\"apiVersion\":1,\"displayName\":\"Handoff\",\"actions\":[{\"id\":\"handoff\",\"title\":\"Handoff\",\"input\":\"request\",\"type\":\"runAgentPreset\",\"preset\":\"preset.md\",\"tools\":[\"read_file\"]}]}}}");File.WriteAllText(Path.Combine(source,"preset.md"),"Summarize scope, changes and validation.");
            var library=new PluginLibrary(Path.Combine(root,"library"));using(var preview=new PluginPackageReader(root).Prepare(source,CancellationToken.None))library.Install(preview);
            var request=PluginActionRuntime.Prepare(library,"handoff","handoff","conversation-a",root,"selected input");InstalledPlugin installed;
            Check(PluginActionRuntime.Resolve(request,"conversation-a",root,out installed).id=="handoff","enabled binding resolves exact action");
            Check(Reject(()=>PluginActionRuntime.Resolve(request,"conversation-b",root,out installed)),"another conversation cannot execute binding");
            Check(Reject(()=>PluginActionRuntime.Resolve(request,"conversation-a",source,out installed)),"another project cannot execute binding");
            Check(PluginActionRuntime.Instructions(request,"conversation-a",root).Contains("selected input"),"preset receives selected input with source identity");
            using(var workspace=new AgentWorkspace(root,false)){
                workspace.ConfigurePlugin(request);Check(workspace.AvailableToolNames.Split(',').Select(x=>x.Trim()).All(x=>x=="read_file"),"tool schemas expose only declared tools");
                string result=workspace.ExecuteAsync("write_file","{\"path\":\"forbidden.txt\",\"content\":\"bad\"}",CancellationToken.None).GetAwaiter().GetResult();Check(!File.Exists(Path.Combine(root,"forbidden.txt"))&&result.Contains("permissions"),"actual dispatcher rejects undeclared write");
                library.SetEnabled("handoff",false);Check(Reject(()=>workspace.ExecuteAsync("read_file","{\"path\":\"preset.md\"}",CancellationToken.None).GetAwaiter().GetResult()),"disable revokes existing workspace binding");
            }
            Check(Reject(()=>PluginActionRuntime.Resolve(request,"conversation-a",root,out installed)),"disable revokes queued binding");library.SetEnabled("handoff",true);Check(Reject(()=>PluginActionRuntime.Resolve(request,"conversation-a",root,out installed)),"re-enable cannot resurrect prior binding");
            string manifest=Path.Combine(source,"plugin.json");
            File.WriteAllText(manifest,File.ReadAllText(manifest).Replace("1.0.0","1.1.0").Replace("request","delivery"));
            using(var preview=new PluginPackageReader(root).Prepare(source,CancellationToken.None))library.Install(preview);
            var task=new AgentTaskState{Id="selected-delivery",Status="complete",Workspace=root,Goal="private task intent",Notice="private runtime notice"};
            task.Changes.Add(new AgentChange{Path=Path.Combine(root,"src","example.cs"),Status="modified"});
            task.DeliveryRecords.Add(new AgentDeliveryRecord{Id="validation",Label="Build",IsValidation=true,ExitCode=0});
            var delivery=PluginActionRuntime.Prepare(library,"handoff","handoff","conversation-a",root,"",AgentReplyChangeSummary.FromTask(task).ToTask());
            Check(delivery.DeliveryId==task.Id&&delivery.Input.Contains("src/example.cs")&&delivery.Input.Contains("Build")&&!delivery.Input.Contains(root)&&!delivery.Input.Contains("private"),"delivery input contains selected task files and verification without workspace or private task intent");
            task.Status="running";
            Check(Reject(()=>PluginActionRuntime.Prepare(library,"handoff","handoff","conversation-a",root,"",task)),"unfinished task cannot be used as a delivery");
            Console.WriteLine("Plugin action tests: "+count+" passed");return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
    }
}
