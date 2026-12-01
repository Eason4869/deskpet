using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    public sealed class PluginDraftService
    {
        public sealed class Reply { public Dictionary<string,string> files {get;set;} public string asset {get;set;} public string question {get;set;} }
        readonly IConversationApi api;
        public PluginDraftService(IConversationApi api){this.api=api;}
        public async Task<PluginPreview> GenerateAsync(string request,ConnectionSettings model,CancellationToken cancellation,InstalledPlugin editing=null)
        {
            if(String.IsNullOrWhiteSpace(request))throw new ArgumentException("Describe the plugin to create.");
            string instructions="Create a declarative DeskPet plugin. Return ONLY JSON {files:{relativePath:text},asset:optionalAssetId}. No scripts, HTML, executables or external URLs. Ask {question:...} if unsupported. "
                +"Required files: plugin.json. The plugin.json text has {name:unique-lowercase-id,version:1.0.0,description:...,extensions:{'io.github.eason4869.deskpet':{apiVersion:1,displayName:...,composerCompanion:{position:'top-right',image:'gugugaga.png'}}}}. Use double quotes in JSON. "
                +"The only image asset is deskpet.companion.gugugaga. Return asset:'deskpet.companion.gugugaga' and the host adds gugugaga.png; never include image data in files. "
                +"Optional extensions actions array: {id,title,type:'runAgentPreset',input:'request' or 'delivery',preset:'skills/handoff/SKILL.md',command:'handoff',deliveryCard:true,tools:['list_files','find_files','read_file']}. Tools may be empty; no other tools. Include each preset Markdown in files. "
                +"Optional settings array: {id,title,type:'text' or 'toggle' or 'select',value:string,options:array for select}. Toggle value is 'true' or 'false'. New plugins must never use reserved name deskpet-composer-companion. Match user language. ";
            if(editing!=null){
                using(var source=new PluginPackageReader().Prepare(editing.DirectoryPath,cancellation)){
                    if(source.Digest!=editing.Digest)throw new InvalidOperationException("Plugin files changed. Open the plugin again.");
                    instructions+="Update the supplied plugin, keep its name/id and increase version. Existing package:\n";
                    foreach(string file in source.Files.Where(p=>!p.EndsWith(".png",StringComparison.OrdinalIgnoreCase)))
                        instructions+=file+"\n"+File.ReadAllText(PluginPackageReader.Reference(source.DirectoryPath,file))+"\n";
                }
            }
            string answer;
            using(UsageTracking.BeginScope("plugin-draft"))answer=await api.ChatAsync(model,new[]{new ChatMessage("system",instructions),new ChatMessage("user",request)},cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();return Parse(answer,cancellation,editing);
        }
        public static PluginPreview Parse(string answer,CancellationToken cancellation,InstalledPlugin editing=null)
        {
            cancellation.ThrowIfCancellationRequested();var reply=PluginPackageReader.Json.Deserialize<Reply>(answer);
            if(reply==null||reply.files==null||reply.files.Count==0||reply.files.Count>64)throw new InvalidOperationException(reply!=null&&reply.question!=null?reply.question:"Model returned no valid plugin files.");
            if(reply.asset!=null&&reply.asset!="deskpet.companion.gugugaga")throw new InvalidOperationException("Unknown companion asset.");
            string source=Path.Combine(Path.GetTempPath(),"deskpet-draft-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(source);
            try{
                foreach(var file in reply.files){cancellation.ThrowIfCancellationRequested();SkillRepositoryClient.SafePath(file.Key);if(!new[]{".json",".md",".txt"}.Contains(Path.GetExtension(file.Key))||file.Value==null||file.Value.Length>256*1024)throw new InvalidOperationException("Invalid model file: "+file.Key);string target=Path.Combine(source,file.Key.Replace('/',Path.DirectorySeparatorChar));AgentInstructions.RequireWithin(source,target);Directory.CreateDirectory(Path.GetDirectoryName(target));File.WriteAllText(target,file.Value);}
                if(reply.asset!=null)PluginAssets.Copy("gugugaga.png",Path.Combine(source,"gugugaga.png"));
                var preview=new PluginPackageReader().Prepare(source,cancellation);
                if(editing==null&&preview.Manifest.name=="deskpet-composer-companion"||editing!=null&&(preview.Manifest.name!=editing.Id||new Version(preview.Manifest.version)<=new Version(editing.Version))){preview.Dispose();throw new InvalidOperationException("Generated plugin must have a new identity or a newer version of the selected plugin.");}
                return preview;
            }finally{Directory.Delete(source,true);}
        }
    }
    internal static class PluginAssets
    {
        internal static void Copy(string name,string target){using(var input=typeof(PluginAssets).Assembly.GetManifestResourceStream("Dafeiyu.PluginSample."+name)){if(input==null)throw new InvalidOperationException("Bundled plugin asset missing.");using(var output=File.Create(target))input.CopyTo(output);}}
        internal static void Register(PluginLibrary library)
        {
            string source=Path.Combine(Path.GetTempPath(),"deskpet-bundled-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(source);
            try{Copy("plugin.json",Path.Combine(source,"plugin.json"));Copy("gugugaga.png",Path.Combine(source,"gugugaga.png"));using(var preview=new PluginPackageReader().Prepare(source,CancellationToken.None))library.RegisterBundled(preview);}finally{Directory.Delete(source,true);}
        }
    }
}
