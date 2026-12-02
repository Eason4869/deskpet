using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Web.Script.Serialization;
namespace Dafeiyu.Tests
{
    public static class PluginDraftTests
    {
        static int count;
        static void Check(bool ok,string message){if(!ok)throw new Exception(message);count++;Console.WriteLine("PASS "+message);}
        static bool Reject(Action action){try{action();return false;}catch(InvalidOperationException){return true;}catch(ArgumentException){return true;}}
        public static int Main(){try{
            string manifest="{\"name\":\"my-companion\",\"version\":\"1.0.0\",\"description\":\"My companion\",\"extensions\":{\"io.github.eason4869.deskpet\":{\"apiVersion\":1,\"displayName\":\"My companion\",\"composerCompanion\":{\"position\":\"top-right\",\"image\":\"gugugaga.png\"}}}}";
            var json=new JavaScriptSerializer();string answer=json.Serialize(new{files=new Dictionary<string,string>{{"plugin.json",manifest}},asset="deskpet.companion.gugugaga"});
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"plugin-draft-"+Guid.NewGuid().ToString("N"));var library=new PluginLibrary(root);PluginAssets.Register(library);
            using(var preview=PluginDraftService.Parse(answer,CancellationToken.None)){
                Check(preview.Manifest.name=="my-companion"&&File.Exists(Path.Combine(preview.DirectoryPath,"gugugaga.png")),"model asset reference is materialized into portable PNG");
                Check(library.List().Count==1&&!library.List()[0].Enabled,"draft preview leaves installed state unchanged");
            }
            Check(library.List().Count==1&&library.GetComposerCompanion()==null,"cancelled preview never installs");
            using(var preview=PluginDraftService.Parse(answer,CancellationToken.None))library.Install(preview,"ai");Check(library.List().Count==2&&library.GetComposerCompanion().Id=="my-companion","confirmed AI draft installs alongside disabled sample");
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
            using(var preview=new PluginPackageReader().Prepare(custom,CancellationToken.None))library.Install(preview);
            var previous=library.List().Single(p=>p.Id=="local-companion");
            string revision=json.Serialize(new{files=new Dictionary<string,string>{{"plugin.json",customManifest.Replace("1.0.0","1.1.0")}}});
            using(var preview=PluginDraftService.Parse(revision,CancellationToken.None,previous)){
                Check(File.ReadAllBytes(Path.Combine(preview.DirectoryPath,"art","local.png")).SequenceEqual(image),
                    "revising a local plugin preserves its exact PNG without requesting image data from the model");
                Check(library.List().Single(p=>p.Id=="local-companion").Version=="1.0.0","revision remains a draft until confirmation");
            }
            Console.WriteLine("Plugin draft tests: "+count+" passed");return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
    }
}
