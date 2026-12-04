using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace Dafeiyu.Tests
{
    public static class PluginDraftTests
    {
        static int count;
        static void Check(bool ok,string message){if(!ok)throw new Exception(message);count++;Console.WriteLine("PASS "+message);}
        static bool Reject(Action action){try{action();return false;}catch(InvalidOperationException){return true;}catch(ArgumentException){return true;}}
        static void CheckConversationTool(string root,string package,PluginLibrary library)
        {
            var json=new JavaScriptSerializer();
            string name=AgentPluginDraftTool.Name;
            string project=Directory.CreateDirectory(Path.Combine(root,"workspace")).FullName;
            using(var work=new AgentWorkspace(project)){
                work.ConfigureDesktopSession();
                var options=json.Deserialize<Dictionary<string,object>>(package);
                var cancel=CancellationToken.None;
                Check(!work.HasWorkPluginDraftTool&&TextResources.IsToolError(work.ExecuteAsync(name,package,cancel).GetAwaiter().GetResult()),
                    "plain desktop and background workspaces cannot use the interactive plugin tool");
                var received=new List<PluginPreview>();string discarded=null;bool accepted=true;
                CancellationTokenSource interrupt=null;
                work.ConfigureWorkPluginDraft((draft,token)=>{
                    if(interrupt!=null){discarded=draft.DirectoryPath;interrupt.Cancel();token.ThrowIfCancellationRequested();}
                    if(accepted)received.Add(draft);else discarded=draft.DirectoryPath;
                    return Task.FromResult(accepted);
                });
                try{
                    Check(work.HasWorkPluginDraftTool&&json.Serialize(work.OpenAITools).Contains(name)&&json.Serialize(work.AnthropicTools).Contains(name)&&
                        work.PluginDraftGuidance(false).Contains(name)&&work.PluginDraftGuidance(false).Contains("user's active request"),
                        "interactive build mode publishes native schemas and user-intent routing guidance");
                    Check(json.Serialize(work.DevelopmentToolsForCodex()).Contains("deskpet_"+name)&&work.PluginDraftGuidance(true).Contains("deskpet_"+name)&&
                        CodexWorkRun.ToolsetVersionFor(work)>CodexWorkRun.ToolsetVersion,
                        "Codex publishes the tool and refreshes older retained toolsets");
                    string native=work.ExecuteAsync(name,package,"native-draft",cancel).GetAwaiter().GetResult();
                    string repeat=work.ExecuteAsync(name,package,"native-draft",cancel).GetAwaiter().GetResult();
                    Check(native.Contains("awaiting_install_confirmation")&&repeat==native&&received.Count==1&&
                        received[0].Manifest.name=="my-companion"&&library.List().Count==1,
                        "native tool validates, stages and publishes exactly one uninstalled preview for a retried call");
                    var codex=new CodexWorkRun(work,null,null,null,null,new PetSettings(),text=>{},item=>{},(used,capacity)=>{});
                    var handler=typeof(CodexWorkRun).GetMethod("AnswerDevelopmentToolAsync",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
                    var call=new Dictionary<string,object>{{"tool","deskpet_"+name},{"callId","create-plugin"},{"arguments",options}};
                    var response=((Task<object>)handler.Invoke(codex,new object[]{call,cancel})).GetAwaiter().GetResult();
                    Check(json.Serialize(response).Contains("\"success\":true")&&received.Count==2&&library.List().Count==1,
                        "Codex RPC routes to the same preview and leaves the plugin uninstalled");
                    Check(TextResources.IsToolError(work.ExecuteAsync(name,package.Replace("gugugaga.png","../wrong.png"),cancel).GetAwaiter().GetResult())&&
                        TextResources.IsToolError(work.ExecuteAsync(name,"{\"files\":{},\"install\":true}",cancel).GetAwaiter().GetResult())&&received.Count==2,
                        "invalid package paths and automatic-install arguments are rejected");
                    accepted=false;
                    Check(TextResources.IsToolError(work.ExecuteAsync(name,package,cancel).GetAwaiter().GetResult())&&discarded!=null&&!Directory.Exists(discarded),
                        "a rejected or stale UI host releases its staged preview");
                    using(var cancellation=new CancellationTokenSource()){
                        interrupt=cancellation;discarded=null;
                        bool cancelled=false;
                        try{work.ExecuteAsync(name,package,cancellation.Token).GetAwaiter().GetResult();}catch(OperationCanceledException){cancelled=true;}
                        Check(cancelled&&discarded!=null&&!Directory.Exists(discarded)&&received.Count==2,
                            "cancellation while waiting for the UI neither publishes nor leaks the draft");
                    }
                    interrupt=null;
                    work.PlanMode=true;
                    Check(!work.HasWorkPluginDraftTool&&!json.Serialize(work.OpenAITools).Contains(name)&&!json.Serialize(work.DevelopmentToolsForCodex()).Contains(name)&&
                        TextResources.IsToolError(work.ExecuteCodexProjectToolAsync(name,options,"blocked-plan",cancel).GetAwaiter().GetResult()),
                        "plan mode removes the draft tool and rejects a forged Codex call");
                    work.PlanMode=false;work.ConfigureAgentProfile(new AgentProfileRegistry().Get("explore"));
                    Check(!json.Serialize(work.OpenAITools).Contains(name)&&TextResources.IsToolError(work.ExecuteAsync(name,package,cancel).GetAwaiter().GetResult()),
                        "the draft callback cannot grant the tool to a subagent profile");
                }
                finally { foreach(var draft in received)draft.Dispose(); }
            }
        }
        public static int Main(){try{
            string manifest="{\"name\":\"my-companion\",\"version\":\"1.0.0\",\"description\":\"My companion\",\"extensions\":{\"io.github.eason4869.deskpet\":{\"apiVersion\":1,\"displayName\":\"My companion\",\"composerCompanion\":{\"position\":\"top-right\",\"image\":\"gugugaga.png\"}}}}";
            var json=new JavaScriptSerializer();string answer=json.Serialize(new{files=new Dictionary<string,string>{{"plugin.json",manifest}},asset="deskpet.companion.gugugaga"});
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"plugin-draft-"+Guid.NewGuid().ToString("N"));var library=new PluginLibrary(root);PluginAssets.Register(library);
            CheckConversationTool(Path.Combine(root,"fixture"),answer,library);
            using(var preview=PluginDraftService.Parse(answer,CancellationToken.None)){
                Check(preview.Manifest.name=="my-companion"&&File.Exists(Path.Combine(preview.DirectoryPath,"gugugaga.png")),"model asset reference is materialized into portable PNG");
                Check(library.List().Count==1&&!library.List()[0].Enabled,"draft preview leaves installed state unchanged");
            }
            Check(library.List().Count==1&&library.GetComposerCompanion()==null,"cancelled preview never installs");
            using(var preview=PluginDraftService.Parse(answer,CancellationToken.None))library.Install(preview,"ai");Check(library.List().Count==2&&library.GetComposerCompanion().Id=="my-companion","confirmed AI draft installs alongside disabled sample");
            using(var preview=PluginDraftService.Parse(answer.Replace("1.0.0","1.1.0"),CancellationToken.None))
                Check(Reject(()=>library.InstallNewDraft(preview))&&library.Find("my-companion").Version=="1.0.0",
                    "new-plugin confirmation atomically rejects an ID that is already installed");
            string zip=Path.Combine(root,"export.zip");library.Export("my-companion",zip);using(var preview=new PluginPackageReader().Prepare(zip,CancellationToken.None)){Check(preview.Manifest.name=="my-companion","AI package roundtrips through local ZIP installer");}
            Check(Reject(()=>library.SetEnabled("deskpet-composer-companion",true)),"occupied companion slot rejects enabling a second plugin");
            library.SetEnabled("my-companion",false);Check(new PluginLibrary(root).GetComposerCompanion()==null,"disable persists and withdraws companion");
            Check(Reject(()=>PluginDraftService.Parse(answer.Replace("deskpet.companion.gugugaga","unknown.asset"),CancellationToken.None)),"unknown model asset rejected");
            Check(Reject(()=>PluginDraftService.Parse("not json",CancellationToken.None)),"invalid model JSON rejected");
            Check(Reject(()=>PluginDraftService.Parse(answer.Replace("my-companion","deskpet-composer-companion"),CancellationToken.None)),"generated new plugin cannot replace bundled identity");
            string custom=Path.Combine(root,"image-source");Directory.CreateDirectory(Path.Combine(custom,"art"));
            byte[] image=File.ReadAllBytes(Path.Combine(library.List().Single(p=>p.Id=="my-companion").DirectoryPath,"gugugaga.png"));
            File.WriteAllBytes(Path.Combine(custom,"art","local.png"),image);
            string customManifest=manifest.Replace("my-companion","local-companion").Replace("gugugaga.png","art/local.png");
            File.WriteAllText(Path.Combine(custom,"plugin.json"),customManifest);
            File.WriteAllText(Path.Combine(custom,"notes.txt"),"Keep this supplied source.");
            using(var preview=new PluginPackageReader().Prepare(custom,CancellationToken.None))library.Install(preview);
            var previous=library.List().Single(p=>p.Id=="local-companion");
            string revision=json.Serialize(new{files=new Dictionary<string,string>{{"plugin.json",customManifest.Replace("1.0.0","1.1.0")}}});
            using(var preview=PluginDraftService.Parse(revision,CancellationToken.None,previous)){
                Check(File.ReadAllBytes(Path.Combine(preview.DirectoryPath,"art","local.png")).SequenceEqual(image),
                    "revising a local plugin preserves its exact PNG without requesting image data from the model");
                Check(File.Exists(Path.Combine(preview.DirectoryPath,"notes.txt"))&&File.ReadAllText(Path.Combine(preview.DirectoryPath,"notes.txt"))=="Keep this supplied source.",
                    "revision applies submitted files over the snapshot and retains untouched text");
                Check(library.List().Single(p=>p.Id=="local-companion").Version=="1.0.0","revision remains a draft until confirmation");
                library.SetEnabled(previous.Id,false);
                Check(Reject(()=>library.InstallRevision(preview,previous))&&library.Find(previous.Id).Version=="1.0.0",
                    "changing the target after preview rejects the stale confirmation under the install lock");
                var current=library.Find(previous.Id);
                Check(library.InstallRevision(preview,current).Version=="1.1.0"&&!library.Find(previous.Id).Enabled,
                    "confirming against a fresh identity preserves the disabled state");

            }
            Console.WriteLine("Plugin draft tests: "+count+" passed");return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
    }
}
