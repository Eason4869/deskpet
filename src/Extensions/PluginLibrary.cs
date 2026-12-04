using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace Dafeiyu
{
    public sealed class InstalledPlugin
    {
        public string Id,Name,Description,Version,DirectoryPath,Digest,Generation,Error,Origin;
        public bool Enabled;
        public PluginManifest Manifest;
        public Dictionary<string,string> Settings;
    }
    public sealed class PluginLibrary
    {
        public sealed class Entry
        {
            public string Id {get;set;} public string Version {get;set;} public string Folder {get;set;}
            public string Digest {get;set;} public string Generation {get;set;} public string Name {get;set;}
            public string Description {get;set;} public string Origin {get;set;}
            public bool Enabled {get;set;} public Dictionary<string,string> Settings {get;set;}
        }
        public sealed class Registry
        {
            public List<Entry> Plugins {get;set;} public List<string> Bundled {get;set;}
        }
        static readonly object Gate=new object();
        readonly string root;
        public string DirectoryPath {get{return root;}}
        public event Action Changed;
        public PluginLibrary(string directory){root=Path.GetFullPath(directory);AgentInstructions.RejectLinks(root);}
        Registry Read()
        {
            string path=Path.Combine(root,"registry.json");AgentInstructions.RejectLinks(path);
            if(!File.Exists(path))return new Registry{Plugins=new List<Entry>(),Bundled=new List<string>()};
            if(new FileInfo(path).Length>1024*1024)throw new InvalidOperationException("Plugin registry exceeds limit.");
            var state=PluginPackageReader.Json.Deserialize<Registry>(File.ReadAllText(path));
            if(state==null||state.Plugins==null||state.Bundled==null||state.Plugins.Count>128||state.Plugins.Any(p=>p==null||!PluginPackageReader.ValidId(p.Id))||state.Plugins.Select(p=>p.Id).Distinct().Count()!=state.Plugins.Count)throw new InvalidOperationException("Invalid plugin registry.");
            return state;
        }
        void Save(Registry state)
        {
            Directory.CreateDirectory(root);AgentInstructions.RejectLinks(root);
            string path=Path.Combine(root,"registry.json"),temporary=Path.Combine(root,".registry-"+Guid.NewGuid().ToString("N"));
            AgentInstructions.RejectLinks(path);
            try{using(var writer=new StreamWriter(new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))){writer.Write(PluginPackageReader.Json.Serialize(state));writer.Flush();((FileStream)writer.BaseStream).Flush(true);}if(File.Exists(path))File.Replace(temporary,path,null);else File.Move(temporary,path);}
            finally{if(File.Exists(temporary))File.Delete(temporary);}
        }
        string Folder(Entry entry){SkillRepositoryClient.SafePath(entry.Folder);string result=Path.Combine(root,entry.Folder);AgentInstructions.RequireWithin(root,result);return result;}
        InstalledPlugin Info(Entry entry)
        {
            var result=new InstalledPlugin{Id=entry.Id,Name=entry.Name,Description=entry.Description,Version=entry.Version,Enabled=entry.Enabled,Digest=entry.Digest,Generation=entry.Generation,Origin=entry.Origin,Settings=new Dictionary<string,string>(entry.Settings??new Dictionary<string,string>())};
            try{result.DirectoryPath=Folder(entry);var preview=PluginPackageReader.Inspect(result.DirectoryPath);if(preview.Digest!=entry.Digest||preview.Manifest.name!=entry.Id)throw new InvalidOperationException("Plugin files changed; reinstall this plugin.");result.Manifest=preview.Manifest;}
            catch(Exception e){if(!(e is IOException||e is UnauthorizedAccessException||e is InvalidOperationException||e is ArgumentException))throw;result.Error=e.Message;result.Enabled=false;}
            return result;
        }
        public IList<InstalledPlugin> List(){lock(Gate)return Read().Plugins.Select(Info).OrderBy(p=>p.Name,StringComparer.Ordinal).ThenBy(p=>p.Id,StringComparer.Ordinal).ToArray();}
        internal InstalledPlugin Find(string id)
        {
            lock(Gate){
                var entry=Read().Plugins.FirstOrDefault(item=>item.Id==id);
                return entry==null?null:Info(entry);
            }
        }
        public InstalledPlugin Install(PluginPreview preview){return Commit(preview,false,"local");}
        public InstalledPlugin Install(PluginPreview preview,string origin){return Commit(preview,false,origin);}
        internal InstalledPlugin InstallNewDraft(PluginPreview preview){return Commit(preview,false,"ai",true);}
        internal InstalledPlugin InstallRevision(PluginPreview preview, InstalledPlugin expected)
        {
            if(expected==null)throw new ArgumentNullException("expected");
            return Commit(preview,false,"ai",false,expected);
        }
        internal InstalledPlugin InstallFromPreview(PluginPreview preview, InstalledPlugin expected)
        {
            return Commit(preview,false,"local",expected==null,expected);
        }
        internal PluginPreview SnapshotRevision(InstalledPlugin selected)
        {
            lock(Gate)
            {
                var existing=Read().Plugins.FirstOrDefault(plugin=>plugin.Id==selected.Id);
                RequireRevision(existing,selected);
                return PluginDraftService.Snapshot(Info(existing),CancellationToken.None);
            }
        }
        static void RequireRevision(Entry current, InstalledPlugin expected)
        {
            if(current==null||current.Id!=expected.Id||current.Generation!=expected.Generation||
                current.Digest!=expected.Digest||current.Version!=expected.Version)
                throw new InvalidOperationException("The selected plugin changed. Preview it again.");
        }
        public void RegisterBundled(PluginPreview preview){Commit(preview,true,"bundled");}
        InstalledPlugin Commit(PluginPreview preview,bool bundled,string origin,bool requireNew=false,InstalledPlugin expected=null)
        {
            InstalledPlugin result;
            string previousFolder=null;
            lock(Gate){
                if(preview==null||preview.DirectoryPath==null)throw new InvalidOperationException("Plugin preview is no longer available.");
                var verified=PluginPackageReader.Inspect(preview.DirectoryPath);
                if(verified.Digest!=preview.Digest)throw new InvalidOperationException("Plugin preview changed; preview again.");
                var state=Read();string id=verified.Manifest.name;
                if(bundled&&state.Bundled.Contains(id))return state.Plugins.Any(p=>p.Id==id)?Info(state.Plugins.First(p=>p.Id==id)):null;
                var existing=state.Plugins.FirstOrDefault(p=>p.Id==id);
                if(expected!=null)
                {
                    RequireRevision(existing,expected);
                    if(origin=="ai"&&Info(existing).Error!=null)throw new InvalidOperationException("The selected plugin files changed. Preview it again.");
                    if(origin=="ai"&&new Version(verified.Manifest.version)<=new Version(expected.Version))
                        throw new InvalidOperationException("A newer version is required.");
                }
                if(requireNew&&existing!=null)throw new InvalidOperationException("A plugin with this ID is already installed. Use a new plugin ID.");
                if(existing!=null){int order=new Version(verified.Manifest.version).CompareTo(new Version(existing.Version));bool samePackage=order==0&&existing.Digest==verified.Digest;if(samePackage){var installed=Info(existing);if(installed.Error==null)return installed;}if(order<=0&&!samePackage)throw new InvalidOperationException("A newer version is required; conflicting package already installed.");}
                if(existing==null&&state.Plugins.Count>=128)throw new InvalidOperationException("Plugin library is full.");
                bool enabled=existing!=null?existing.Enabled:!bundled;
                if(enabled&&verified.Manifest.DeskPet.composerCompanion!=null&&state.Plugins.Where(p=>p.Id!=id).Select(Info).Any(p=>p.Enabled&&p.Manifest!=null&&p.Manifest.DeskPet.composerCompanion!=null))throw new InvalidOperationException("Disable the current input companion before enabling another.");
                Directory.CreateDirectory(root);
                string folder="packages/"+id+"-"+Guid.NewGuid().ToString("N"),destination=Path.Combine(root,folder.Replace('/',Path.DirectorySeparatorChar));AgentInstructions.RequireWithin(root,destination);
                using(var copy=new PluginPackageReader(root).Prepare(preview.DirectoryPath,CancellationToken.None)){
                    if(copy.Digest!=preview.Digest)throw new InvalidOperationException("Plugin changed during installation.");
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));Directory.Move(copy.DirectoryPath,destination);copy.DirectoryPath=null;
                }
                var settings=new Dictionary<string,string>();foreach(var setting in verified.Manifest.DeskPet.settings??new PluginSetting[0]){string value;settings[setting.id]=existing!=null&&existing.Settings!=null&&existing.Settings.TryGetValue(setting.id,out value)&&PluginPackageReader.ValidSetting(setting,value)?value:setting.value;}
                var entry=new Entry{Id=id,Name=verified.Manifest.DeskPet.displayName,Description=verified.Manifest.description,Version=verified.Manifest.version,Folder=folder,Digest=verified.Digest,Generation=Guid.NewGuid().ToString("N"),Enabled=enabled,Settings=settings,Origin=origin};
                if(existing!=null){previousFolder=Folder(existing);state.Plugins.Remove(existing);}state.Plugins.Add(entry);if(bundled)state.Bundled.Add(id);
                try{Save(state);}catch{Directory.Delete(destination,true);throw;}
                result=Info(entry);
            }
            Notify();DeletePackage(previousFolder);return result;
        }
        public void SetEnabled(string id,bool enabled)
        {
            lock(Gate){var state=Read();var entry=state.Plugins.First(p=>p.Id==id);var info=Info(entry);if(enabled&&info.Error!=null)throw new InvalidOperationException(info.Error);
                if(enabled&&info.Manifest.DeskPet.composerCompanion!=null&&state.Plugins.Where(p=>p.Id!=id).Select(Info).Any(p=>p.Enabled&&p.Manifest!=null&&p.Manifest.DeskPet.composerCompanion!=null))throw new InvalidOperationException("Disable the current input companion before enabling another.");
                entry.Enabled=enabled;entry.Generation=Guid.NewGuid().ToString("N");Save(state);
            }Notify();
        }
        public void SaveSettings(string id,Dictionary<string,string> values)
        {
            lock(Gate){var state=Read();var entry=state.Plugins.First(p=>p.Id==id);var info=Info(entry);if(info.Error!=null)throw new InvalidOperationException(info.Error);var result=new Dictionary<string,string>();foreach(var definition in info.Manifest.DeskPet.settings??new PluginSetting[0]){string value;if(!values.TryGetValue(definition.id,out value)||!PluginPackageReader.ValidSetting(definition,value))throw new InvalidOperationException("Invalid setting: "+definition.id);result.Add(definition.id,value);}entry.Settings=result;entry.Generation=Guid.NewGuid().ToString("N");Save(state);}Notify();
        }
        public void Remove(string id)
        {
            string removed=null;
            lock(Gate){var state=Read();var entry=state.Plugins.First(p=>p.Id==id);string folder=Folder(entry);
                if(Directory.Exists(folder)){removed=Path.Combine(root,".removed-"+Guid.NewGuid().ToString("N"));Directory.Move(folder,removed);}
                state.Plugins.Remove(entry);try{Save(state);}catch{if(removed!=null)Directory.Move(removed,folder);throw;}}
            Notify();
            DeletePackage(removed);

        }
        void DeletePackage(string path)
        {
            if(path==null)return;
            try{AgentInstructions.RequireWithin(root,path);if(Directory.Exists(path))Directory.Delete(path,true);}
            catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidOperationException){}
        }
        public InstalledPlugin GetComposerCompanion(){return List().FirstOrDefault(p=>p.Enabled&&p.Manifest!=null&&p.Manifest.DeskPet.composerCompanion!=null);}
        public void Export(string id,string destination){lock(Gate){var plugin=List().First(p=>p.Id==id);if(plugin.Error!=null)throw new InvalidOperationException(plugin.Error);ExportDirectory(plugin.DirectoryPath,destination);}}
        internal static void ExportDirectory(string directory,string destination)
        {
            destination=Path.GetFullPath(destination);
            AgentInstructions.RejectLinks(destination);
            string temporary=Path.Combine(Path.GetDirectoryName(destination),".deskpet-export-"+Guid.NewGuid().ToString("N")+".zip");
            try{
                ZipFile.CreateFromDirectory(directory,temporary);
                if(File.Exists(destination))File.Replace(temporary,destination,null);
                else File.Move(temporary,destination);
            }
            finally{if(File.Exists(temporary))File.Delete(temporary);}
        }
        void Notify(){var handler=Changed;if(handler!=null)handler();}
    }
}
