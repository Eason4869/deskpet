using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
namespace Dafeiyu.Tests
{
    public static class PluginPackageTests
    {
        static int count;
        static void Check(bool ok,string message){if(!ok)throw new Exception(message);count++;Console.WriteLine("PASS "+message);}
        static bool Reject(Action action){try{action();return false;}catch(InvalidOperationException){return true;}catch(UnauthorizedAccessException){return true;}catch(IOException){return true;}catch(ArgumentException){return true;}}
        static string Package(string root,string id,string version){string path=Path.Combine(root,id+"-"+version);Directory.CreateDirectory(path);File.WriteAllText(Path.Combine(path,"plugin.json"),"{\"name\":\""+id+"\",\"version\":\""+version+"\",\"description\":\"Fixture\",\"extensions\":{\"io.github.eason4869.deskpet\":{\"apiVersion\":1,\"displayName\":\"Fixture\",\"actions\":[{\"id\":\"handoff\",\"title\":\"Handoff\",\"type\":\"runAgentPreset\",\"input\":\"request\",\"preset\":\"preset.md\",\"tools\":[\"read_file\"]}],\"settings\":[{\"id\":\"style\",\"type\":\"text\",\"value\":\"brief\"}]}}}");File.WriteAllText(Path.Combine(path,"preset.md"),"Write a concise handoff.");return path;}
        public static int Main(){try{
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"plugin-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var reader=new PluginPackageReader();string source=Package(root,"sample","1.0.0"),zip=Path.Combine(root,"sample.zip");ZipFile.CreateFromDirectory(source,zip);
            using(var folder=reader.Prepare(source,CancellationToken.None))using(var archive=reader.Prepare(zip,CancellationToken.None)){
                Check(folder.Digest==archive.Digest&&folder.Manifest.name=="sample","folder and zip have identical validated previews");
                File.WriteAllText(Path.Combine(source,"preset.md"),"source changed");Check(File.ReadAllText(Path.Combine(folder.DirectoryPath,"preset.md"))!="source changed","preview isolates original source changes");
            }
            string bad=Package(root,"bad","1.0.0");File.WriteAllText(Path.Combine(bad,"evil.exe"),"x");Check(Reject(()=>reader.Prepare(bad,CancellationToken.None)),"executable files rejected");
            File.Delete(Path.Combine(bad,"evil.exe"));string manifest=Path.Combine(bad,"plugin.json"),original=File.ReadAllText(manifest);File.WriteAllText(manifest,original.Replace("preset.md","../preset.md"));Check(Reject(()=>reader.Prepare(bad,CancellationToken.None)),"escaping preset rejected");
            File.WriteAllText(manifest,original.Replace("read_file","run_command"));Check(Reject(()=>reader.Prepare(bad,CancellationToken.None)),"unknown tools rejected");
            File.WriteAllText(manifest,original.Replace("runAgentPreset","executeScript"));Check(Reject(()=>reader.Prepare(bad,CancellationToken.None)),"unknown action rejected");
            string evilZip=Path.Combine(root,"evil.zip");using(var z=ZipFile.Open(evilZip,ZipArchiveMode.Create)){using(var w=new StreamWriter(z.CreateEntry("../escape.txt").Open()))w.Write("bad");}Check(Reject(()=>reader.Prepare(evilZip,CancellationToken.None)),"zip traversal rejected");
            string linkedZip=Path.Combine(root,"linked.zip");
            using(var archive=ZipFile.Open(linkedZip,ZipArchiveMode.Create)){
                var link=archive.CreateEntry("linked.txt");
                link.ExternalAttributes=unchecked((int)0xA0000000);
                using(var writer=new StreamWriter(link.Open()))writer.Write("outside.txt");
            }
            Check(Reject(()=>reader.Prepare(linkedZip,CancellationToken.None)),"ZIP link entries are rejected before extraction");
            string large=Path.Combine(source,"oversized.txt");
            using(var output=File.Create(large))output.SetLength(16L*1024*1024+1);
            Check(Reject(()=>reader.Prepare(source,CancellationToken.None)),"expanded package contents are bounded");
            File.Delete(large);
            var invalid=PluginPackageReader.Json.Deserialize<PluginManifest>(original);
            var duplicate=invalid.DeskPet.actions[0];
            invalid.DeskPet.actions=new[]{duplicate,duplicate};
            File.WriteAllText(manifest,PluginPackageReader.Json.Serialize(invalid));
            Check(Reject(()=>reader.Prepare(bad,CancellationToken.None)),"duplicate action IDs rejected");
            var cts=new CancellationTokenSource();cts.Cancel();bool cancelled=false;try{reader.Prepare(source,cts.Token);}catch(OperationCanceledException){cancelled=true;}Check(cancelled,"cancelled preparation yields no preview");
            var library=new PluginLibrary(Path.Combine(root,"library"));
            using(var preview=reader.Prepare(source,CancellationToken.None)){
                library.RegisterBundled(preview);Check(library.List().Count==1&&!library.List()[0].Enabled,"bundled sample starts disabled");
                library.SetEnabled("sample",true);library.RegisterBundled(preview);Check(new PluginLibrary(Path.Combine(root,"library")).List()[0].Enabled,"registration preserves explicit enabled state across reopening");
                library.SetEnabled("sample",false);Check(!library.List()[0].Enabled,"disable persists");
                library.Remove("sample");library.RegisterBundled(preview);Check(library.List().Count==0,"uninstalled bundled sample is not resurrected");
                library.Install(preview);Check(library.List()[0].Enabled,"explicit installation enables plugin");
                Check(library.Install(preview).Id=="sample"&&library.List().Count==1,"identical installation is idempotent");
                File.AppendAllText(Path.Combine(preview.DirectoryPath,"preset.md"),"tamper");Check(Reject(()=>library.Install(preview)),"confirmation rejects changed preview");
            }
            library.SaveSettings("sample",new System.Collections.Generic.Dictionary<string,string>{{"style","detailed"}});library.SetEnabled("sample",false);
            string previous=library.List()[0].DirectoryPath;
            string v2=Package(root,"sample","1.1.0");using(var next=reader.Prepare(v2,CancellationToken.None)){library.Install(next);Check(!library.List()[0].Enabled&&library.List()[0].Settings["style"]=="detailed","update preserves disabled state and valid settings");}
            Check(!Directory.Exists(previous),"successful update removes superseded package copy");
            using(var originalVersion=reader.Prepare(source,CancellationToken.None))
            using(var proposed=reader.Prepare(v2,CancellationToken.None)){
                Check(proposed.ChangesFrom(originalVersion).SequenceEqual(new[]{"~ plugin.json","~ preset.md"}),
                    "update preview lists changed files using validated package contents");
            }
            string prior=library.List()[0].Generation;
            string v3=Package(root,"sample","1.2.0");using(var next=reader.Prepare(v3,CancellationToken.None))using(var held=new FileStream(Path.Combine(root,"library","registry.json"),FileMode.Open,FileAccess.Read,FileShare.Read)){Check(Reject(()=>library.Install(next)),"blocked registry commit fails update");Check(library.List()[0].Generation==prior&&library.List()[0].Version=="1.1.0","failed update preserves prior version");}
            File.AppendAllText(Path.Combine(library.List()[0].DirectoryPath,"preset.md"),"tamper");Check(library.List()[0].Error!=null&&!library.List()[0].Enabled,"tampered installed package remains visible but inactive");
            using(var repair=reader.Prepare(v2,CancellationToken.None)){
                library.Install(repair);Check(library.List()[0].Error==null&&!library.List()[0].Enabled,"same package repairs altered installation and preserves disabled state");
            }
            string export=Path.Combine(root,"export.zip");File.WriteAllText(export,"replaced");
            library.Export("sample",export);
            using(var exported=reader.Prepare(export,CancellationToken.None))Check(exported.Digest==library.List()[0].Digest,"export atomically replaces an existing ZIP with the selected package");
            string registered=library.List()[0].DirectoryPath;
            using(var held=new FileStream(Path.Combine(root,"library","registry.json"),FileMode.Open,FileAccess.Read,FileShare.Read))Check(Reject(()=>library.Remove("sample")),"blocked registry commit fails uninstall");
            Check(Directory.Exists(registered)&&library.List().Single().Error==null,"failed uninstall restores the registered package");
            Console.WriteLine("Plugin package tests: "+count+" passed");return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
    }
}
