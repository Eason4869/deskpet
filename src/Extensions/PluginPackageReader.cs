using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    public sealed class PluginCompanion { public string position {get;set;} public string image {get;set;} }
    public sealed class PluginAction
    {
        public string id {get;set;} public string title {get;set;} public string type {get;set;}
        public string input {get;set;} public string preset {get;set;} public string command {get;set;}
        public string description {get;set;}
        public string parameterHint {get;set;}
        public string template {get;set;}
        public bool deliveryCard {get;set;} public string[] tools {get;set;}
    }
    public sealed class PluginSetting
    {
        public string id {get;set;} public string title {get;set;} public string type {get;set;}
        public string value {get;set;} public string[] options {get;set;}
    }
    public sealed class PluginExtension
    {
        public int apiVersion {get;set;} public string displayName {get;set;}
        public PluginCompanion composerCompanion {get;set;}
        public PluginAction[] actions {get;set;} public PluginSetting[] settings {get;set;}
    }
    public sealed class PluginManifest
    {
        public string name {get;set;} public string version {get;set;} public string description {get;set;}
        public Dictionary<string,PluginExtension> extensions {get;set;}
        public PluginExtension DeskPet {get{return extensions[PluginPackageReader.ExtensionKey];}}
    }
    public sealed class PluginPreview : IDisposable
    {
        public string DirectoryPath {get;internal set;} public string Digest {get;internal set;}
        public PluginManifest Manifest {get;internal set;} public string[] Files {get;internal set;}
        internal Dictionary<string,string> FileDigests {get;set;}
        internal string[] ChangesFrom(PluginPreview previous)
        {
            return Files.Concat(previous.Files).Distinct(StringComparer.Ordinal)
                .OrderBy(path=>path,StringComparer.Ordinal)
                .Select(path=>{
                    string before,after;
                    if(!previous.FileDigests.TryGetValue(path,out before))return "+ "+path;
                    if(!FileDigests.TryGetValue(path,out after))return "- "+path;
                    return before==after?null:"~ "+path;
                }).Where(change=>change!=null).ToArray();
        }
        public void Dispose(){if(DirectoryPath!=null&&Directory.Exists(DirectoryPath)){AgentInstructions.RejectLinks(DirectoryPath);Directory.Delete(DirectoryPath,true);}DirectoryPath=null;}
    }
    public sealed class PluginPackageReader
    {
        public const string ExtensionKey="io.github.eason4869.deskpet";
        const long MaxBytes=16*1024*1024;
        internal static JavaScriptSerializer Json {get{return new JavaScriptSerializer{MaxJsonLength=1024*1024,RecursionLimit=32};}}
        readonly string stagingRoot;
        public PluginPackageReader(string stagingRoot=null){this.stagingRoot=stagingRoot??Path.GetTempPath();}
        public PluginPreview Prepare(string source,CancellationToken cancel)
        {
            string stage=Path.Combine(stagingRoot,"deskpet-plugin-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try{
                AgentInstructions.RejectLinks(source);long bytes=0;int count=0,entries=0;
                if(Directory.Exists(source)) CopyTree(Path.GetFullPath(source),Path.GetFullPath(source),stage,cancel,ref bytes,ref count,ref entries,0);
                else using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    if(input.Length>MaxBytes)throw new InvalidOperationException("Plugin archive exceeds 16 MB.");
                    using(var zip=new ZipArchive(input,ZipArchiveMode.Read)){
                        if(zip.Entries.Count>256)throw new InvalidOperationException("Too many plugin files.");
                        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach(var entry in zip.Entries){
                            cancel.ThrowIfCancellationRequested();string name=entry.FullName.TrimEnd('/');SkillRepositoryClient.SafePath(name);
                            if(!paths.Add(name)||((entry.ExternalAttributes>>16)&0xF000)==0xA000||(entry.ExternalAttributes&(int)FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("Duplicate path or link in plugin archive.");
                            if(entry.FullName.EndsWith("/"))continue;
                            using(var stream=entry.Open())CopyFile(stream,stage,name,cancel,ref bytes,ref count);
                        }
                    }
                }
                return Inspect(stage);
            }catch{Directory.Delete(stage,true);throw;}
        }
        static void CopyTree(string root,string current,string stage,CancellationToken cancel,ref long bytes,ref int count,ref int entries,int depth)
        {
            if(depth>16)throw new InvalidOperationException("Plugin directory nesting exceeds limit.");
            AgentInstructions.RejectLinks(current);
            foreach(string path in Directory.EnumerateFileSystemEntries(current)){
                cancel.ThrowIfCancellationRequested();if(++entries>512)throw new InvalidOperationException("Too many plugin entries.");AgentInstructions.RejectLinks(path);
                if(Directory.Exists(path))CopyTree(root,path,stage,cancel,ref bytes,ref count,ref entries,depth+1);
                else using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))CopyFile(stream,stage,path.Substring(root.TrimEnd('\\','/').Length+1).Replace('\\','/'),cancel,ref bytes,ref count);
            }
        }
        static void CopyFile(Stream input,string stage,string relative,CancellationToken cancel,ref long bytes,ref int count)
        {
            SkillRepositoryClient.SafePath(relative);
            string ext=Path.GetExtension(relative).ToLowerInvariant();
            if(!new[]{".json",".md",".txt",".png"}.Contains(ext)||++count>256)throw new InvalidOperationException("Unsupported plugin file or too many files: "+relative);
            string target=Path.Combine(stage,relative.Replace('/',Path.DirectorySeparatorChar));AgentInstructions.RequireWithin(stage,target);Directory.CreateDirectory(Path.GetDirectoryName(target));
            using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                byte[] buffer=new byte[8192];int n;while((n=input.Read(buffer,0,buffer.Length))>0){cancel.ThrowIfCancellationRequested();bytes+=n;if(bytes>MaxBytes)throw new InvalidOperationException("Plugin contents exceed 16 MB.");output.Write(buffer,0,n);}
            }
        }
        internal static PluginPreview Inspect(string directory)
        {
            AgentInstructions.RejectLinks(directory);
            string path=Path.Combine(directory,"plugin.json");AgentInstructions.RejectLinks(path);
            if(!File.Exists(path)||new FileInfo(path).Length>256*1024)throw new InvalidOperationException("Missing or oversized plugin.json.");
            var manifest=Json.Deserialize<PluginManifest>(File.ReadAllText(path));
            Version version;
            if(manifest==null||!ValidId(manifest.name)||!Version.TryParse(manifest.version,out version)||version.Build<0||manifest.extensions==null||manifest.extensions.Count!=1||!manifest.extensions.ContainsKey(ExtensionKey))throw new InvalidOperationException("Invalid plugin identity, version or extension.");
            var ext=manifest.DeskPet;
            if(ext==null||ext.apiVersion!=1||String.IsNullOrWhiteSpace(ext.displayName)||ext.displayName.Length>100||manifest.description==null||manifest.description.Length>1000)throw new InvalidOperationException("Invalid plugin display metadata or apiVersion.");
            if(ext.composerCompanion!=null){
                var companion=ext.composerCompanion;
                if(companion.position!="top-right"||!String.Equals(Path.GetExtension(companion.image),".png",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Unsupported composer companion.");
                string image=Reference(directory,companion.image);
                #if PORTABLE
                using(var stream=File.OpenRead(image)){byte[] header=new byte[24];if(stream.Read(header,0,24)!=24||!header.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))throw new InvalidOperationException("Invalid PNG.");long width=((uint)header[16]<<24)|((uint)header[17]<<16)|((uint)header[18]<<8)|header[19],height=((uint)header[20]<<24)|((uint)header[21]<<16)|((uint)header[22]<<8)|header[23];if(width<1||height<1||width>2048||height>2048)throw new InvalidOperationException("Invalid PNG dimensions.");}
#else
                using(var stream=File.OpenRead(image))using(var bitmap=System.Drawing.Image.FromStream(stream)){
                    if(bitmap.Width>2048||bitmap.Height>2048||bitmap.RawFormat.Guid!=System.Drawing.Imaging.ImageFormat.Png.Guid)throw new InvalidOperationException("Companion must be a PNG up to 2048 pixels.");
                }
#endif
            }
            var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var action in ext.actions??new PluginAction[0]){
                if(action==null||!ValidId(action.id)||!ids.Add(action.id)||String.IsNullOrWhiteSpace(action.title)||action.type!="runAgentPreset"||!new[]{"request","delivery"}.Contains(action.input))throw new InvalidOperationException("Invalid or duplicate plugin action.");
                if(action.command!=null&&!ValidId(action.command)||action.description!=null&&action.description.Length>512||
                    action.parameterHint!=null&&action.parameterHint.Length>512)
                    throw new InvalidOperationException("Invalid plugin command description or parameter hint.");
                if((action.tools??new string[0]).Any(t=>!new[]{"list_files","find_files","read_file"}.Contains(t)))throw new InvalidOperationException("Unsupported plugin tool.");
                ValidateActionText(directory,action.preset,true);
                if(action.template!=null)ValidateActionText(directory,action.template,false);
            }
            ids.Clear();foreach(var setting in ext.settings??new PluginSetting[0]){
                if(setting==null||!ValidId(setting.id)||!ids.Add(setting.id)||!new[]{"text","toggle","select"}.Contains(setting.type))throw new InvalidOperationException("Invalid plugin setting.");
                if(!ValidSetting(setting,setting.value))throw new InvalidOperationException("Invalid plugin setting default.");
            }
            if(ext.composerCompanion==null&&(ext.actions==null||ext.actions.Length==0))throw new InvalidOperationException("Plugin declares no supported contribution.");
            var checkedFiles=new List<string>();long totalBytes=0;int entries=0;CollectFiles(directory,directory,checkedFiles,ref totalBytes,ref entries,0);string[] files=checkedFiles.OrderBy(f=>f,StringComparer.Ordinal).ToArray();
            var fileDigests=new Dictionary<string,string>(StringComparer.Ordinal);
            using(var sha=SHA256.Create())using(var memory=new MemoryStream()){
                foreach(string file in files){string full=Reference(directory,file);byte[] name=Encoding.UTF8.GetBytes(file+"\n");memory.Write(name,0,name.Length);byte[] hash;using(var input=File.OpenRead(full))hash=sha.ComputeHash(input);memory.Write(hash,0,hash.Length);fileDigests.Add(file,Convert.ToBase64String(hash));}
                memory.Position=0;return new PluginPreview{DirectoryPath=directory,Manifest=manifest,Files=files,FileDigests=fileDigests,Digest=BitConverter.ToString(sha.ComputeHash(memory)).Replace("-","")};
            }
        }
        static void ValidateActionText(string directory,string relative,bool markdown)
        {
            string path=Reference(directory,relative);
            string extension=Path.GetExtension(path).ToLowerInvariant();
            if((extension!=".md"&&(markdown||extension!=".txt"))||new FileInfo(path).Length>64*1024)
                throw new InvalidOperationException("Invalid plugin action text: "+relative);
        }
        static void CollectFiles(string root,string current,List<string> files,ref long bytes,ref int entries,int depth)
        {
            AgentInstructions.RejectLinks(current);if(depth>16)throw new InvalidOperationException("Plugin directory nesting exceeds limit.");
            foreach(string path in Directory.EnumerateFileSystemEntries(current)){
                if(++entries>512)throw new InvalidOperationException("Too many plugin entries.");AgentInstructions.RequireWithin(root,path);
                if(Directory.Exists(path)){CollectFiles(root,path,files,ref bytes,ref entries,depth+1);continue;}
                string relative=path.Substring(root.TrimEnd('\\','/').Length+1).Replace('\\','/');SkillRepositoryClient.SafePath(relative);
                if(!new[]{".json",".md",".txt",".png"}.Contains(Path.GetExtension(path).ToLowerInvariant()))throw new InvalidOperationException("Unsupported plugin file.");
                bytes+=new FileInfo(path).Length;if(bytes>MaxBytes||files.Count>=256)throw new InvalidOperationException("Plugin contents exceed limit.");files.Add(relative);
            }
        }
        internal static bool ValidSetting(PluginSetting setting,string value){return value!=null&&value.Length<=4096&&(setting.type!="toggle"||value=="true"||value=="false")&&(setting.type!="select"||setting.options!=null&&setting.options.Contains(value));}
        internal static bool ValidId(string id){return id!=null&&Regex.IsMatch(id,@"\A[a-z][a-z0-9-]{0,63}\z");}
        internal static string Reference(string directory,string relative){SkillRepositoryClient.SafePath(relative);string path=Path.Combine(directory,relative.Replace('/',Path.DirectorySeparatorChar));AgentInstructions.RequireWithin(directory,path);if(!File.Exists(path))throw new InvalidOperationException("Missing plugin file: "+relative);return path;}
    }
}
