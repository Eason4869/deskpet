using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Dafeiyu.Maintenance;

namespace Dafeiyu
{
    // Bundled companions never enter data/skins, which belongs to user imports.
    internal static class BundledSkinCache
    {
        static readonly Regex GenerationName=new Regex(@"\A(?<role>xiaobei|gugugaga)-(?<digest>[a-f0-9]{24})(?:-repair-[a-f0-9]{32})?\z",RegexOptions.CultureInvariant);
        [System.Runtime.Serialization.DataContract] sealed class Registration
        {
            [System.Runtime.Serialization.DataMember(Name="id")]public string Id {get;set;}
            [System.Runtime.Serialization.DataMember(Name="resource_prefix")]public string Prefix {get;set;}
        }
        static Registration[] ReadRegistrations()
        {
            Registration[] entries;
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Dafeiyu.Bundled.Catalog")) {
                if(stream==null)return new Registration[0];
                if(stream.Length>65536)throw new InvalidOperationException(TextResources.Get("bundledSkinCache.registered.text"));
                entries=(Registration[])new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(Registration[])).ReadObject(stream);
            }
            if(entries==null || entries.Length>32)throw new InvalidOperationException(TextResources.Get("bundledSkinCache.registered.text.alternativeA"));
            return entries;
        }
        internal static IEnumerable<SkinDefinition> Registered(string dataDirectory)
        {
            foreach(var entry in ReadRegistrations()) {
                SkinDefinition skin=null;
                try {
                    if(entry==null || !CompanionPackStorage.ValidId(entry.Id) || entry.Prefix==null || !entry.Prefix.StartsWith("Dafeiyu.Bundled.",StringComparison.Ordinal) || !entry.Prefix.EndsWith(".",StringComparison.Ordinal))continue;
                    skin=Load(dataDirectory,entry.Id,entry.Prefix);
                } catch(Exception e) {
                    if(!(e is IOException || e is UnauthorizedAccessException || e is System.Runtime.Serialization.SerializationException || e is ArgumentException || e is InvalidOperationException))throw;
                    System.Diagnostics.Trace.WriteLine("Bundled companion could not be loaded: "+e.GetType().Name);
                }
                if(skin!=null)yield return skin;
            }
        }
        sealed class Entry
        {
            public string Relative,Resource;
            public long Length;
            public byte[] Hash;
        }
        internal static SkinDefinition Load(string dataDirectory,string id,string prefix)
        {
            var assembly=Assembly.GetExecutingAssembly();SkinManifest manifest;
            using(var stream=assembly.GetManifestResourceStream(prefix+"pet.json")) {
                // Older/test builds without the optional bundle retain their existing catalog.
                if(stream==null)return null;
                manifest=SkinCatalog.ReadManifest(stream);
            }
            if(manifest.Version!=2 || manifest.Animations==null || manifest.Gaze==null)
                throw new InvalidOperationException(TextResources.Get("bundledSkinCache.load.text"));
            var paths=IllustratedPack.Files(manifest);paths.Add("pet.json");
            var entries=new List<Entry>();var resourceNames=new HashSet<string>(StringComparer.Ordinal);long total=0;
            foreach(string relative in paths.OrderBy(p=>p,StringComparer.Ordinal)) {
                CheckRelative(relative);
                string resource=prefix+relative.Replace('/','.');
                if(!resourceNames.Add(resource))throw new InvalidOperationException(TextResources.Get("bundledSkinCache.load.text.alternativeA"));
                using(var stream=assembly.GetManifestResourceStream(resource)) {
                    if(stream==null)throw new InvalidOperationException(TextResources.Format("bundledSkinCache.load.template",id,relative));
                    long max=relative=="pet.json" ? 65536 : 25L*1024*1024;
                    total+=stream.Length;
                    if(stream.Length>max || total>256L*1024*1024)throw new InvalidOperationException(TextResources.Get("bundledSkinCache.load.text.alternativeB"));
                    using(var sha=SHA256.Create())entries.Add(new Entry{Relative=relative,Resource=resource,Length=stream.Length,Hash=sha.ComputeHash(stream)});
                }
            }
            string version=VersionOf(entries);
            string root=Path.GetFullPath(Path.Combine(dataDirectory,"bundled-skins"));
            Directory.CreateDirectory(root);CheckDirectory(root);
            // Keep paths short for .NET Framework installations; full hashes still verify every file.
            string name=id+"-"+version.Substring(0,24),destination=Path.Combine(root,name);
            // A damaged cache is left intact. A verified repair is reused on later launches.
            var candidates=new List<string>{destination};
            candidates.AddRange(Directory.GetDirectories(root,name+"-repair-*").OrderBy(p=>p,StringComparer.Ordinal));
            foreach(string candidate in candidates)if(Matches(candidate,entries)) {
                IllustratedPack.Validate(candidate,manifest,false);
                return new SkinDefinition(CompanionPackStorage.Identity(dataDirectory,id),candidate,manifest){Bundled=true,BuiltinCharacterId=id};
            }
            string staging=Path.Combine(root,".staging-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(staging);
            try {
                foreach(var entry in entries) {
                    string target=Path.Combine(staging,entry.Relative.Replace('/',Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using(var input=assembly.GetManifestResourceStream(entry.Resource))using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None))input.CopyTo(output);
                }
                IllustratedPack.Validate(staging,manifest,true);
                if(Directory.Exists(destination))destination+="-repair-"+Guid.NewGuid().ToString("N");
                try {Directory.Move(staging,destination);}
                catch(IOException) {
                    // Concurrent first launches may have published the same immutable bundle.
                    if(!Matches(destination,entries))throw;
                }
                return new SkinDefinition(CompanionPackStorage.Identity(dataDirectory,id),destination,manifest){Bundled=true,BuiltinCharacterId=id};
            } finally {
                // Only this invocation's new, contained staging directory can be removed.
                if(Directory.Exists(staging))Directory.Delete(staging,true);
            }
        }
        static string VersionOf(IEnumerable<Entry> entries)
        {
            using(var bytes=new MemoryStream()) {
                using(var writer=new BinaryWriter(bytes,Encoding.UTF8,true))
                    foreach(var entry in entries){writer.Write(entry.Relative);writer.Write(entry.Length);writer.Write(entry.Hash);}
                bytes.Position=0;
                using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            }
        }
        internal static bool IsCacheGeneration(string path)
        {
            return !String.IsNullOrEmpty(path)&&
                String.Equals(Path.GetFileName(Path.GetDirectoryName(path)),"bundled-skins",CachePaths.Comparison)&&
                GenerationName.IsMatch(Path.GetFileName(path));
        }
        internal static bool CanRetireGeneration(string dataRoot,string path,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            try {
                path=CachePaths.Normalize(path);
                string root=CachePaths.Normalize(Path.Combine(dataRoot,"bundled-skins"));
                if(!String.Equals(Path.GetDirectoryName(path),root,CachePaths.Comparison)||!IsCacheGeneration(path))return false;
                CachePaths.Check(path);
                var match=GenerationName.Match(Path.GetFileName(path));
                string role=match.Groups["role"].Value,digest=match.Groups["digest"].Value;
                // Embedded catalogs and the offline fallback may keep these assets open.
                if(ReadRegistrations().Any(entry=>entry!=null&&entry.Id==role)||
                    OfficialCompanionLegacy.BundledCacheName(role)==role+"-"+digest)return false;

                string manifestFile=Path.Combine(path,"pet.json");
                CachePaths.Check(manifestFile);
                SkinManifest manifest;
                using(var stream=File.OpenRead(manifestFile))manifest=SkinCatalog.ReadManifest(stream);
                if(manifest.Version!=2||manifest.Format!="illustrated-atlases-v1"||manifest.CellWidth!=480||manifest.CellHeight!=520||
                    manifest.Gaze==null||manifest.Animations==null||!IllustratedPack.Actions.All(manifest.Animations.ContainsKey)||
                    (!String.IsNullOrEmpty(manifest.PackageId)&&manifest.PackageId!=role))return false;
                var relatives=IllustratedPack.Files(manifest);relatives.Add("pet.json");
                var entries=new List<Entry>();
                var files=new HashSet<string>(StringComparer.Ordinal);
                var directories=new HashSet<string>(StringComparer.Ordinal){path};
                long total=0;
                foreach(string relative in relatives.OrderBy(value=>value,StringComparer.Ordinal)){
                    cancel.ThrowIfCancellationRequested();
                    CheckRelative(relative);
                    string file=CompanionPackStorage.AssetPath(path,relative);
                    CachePaths.Check(file);
                    using(var stream=File.OpenRead(file))using(var sha=SHA256.Create()){
                        long length=stream.Length;
                        total+=length;
                        if(length<1||length>(relative=="pet.json"?65536:25L*1024*1024)||total>256L*1024*1024)return false;
                        entries.Add(new Entry{Relative=relative,Length=length,Hash=sha.ComputeHash(stream)});
                    }
                    files.Add(file);
                    for(string parent=Path.GetDirectoryName(file);parent!=path;parent=Path.GetDirectoryName(parent))
                        directories.Add(parent);
                }
                if(!VersionOf(entries).StartsWith(digest,StringComparison.Ordinal))return false;
                // Every item must be part of the generated manifest inventory. Never
                // sweep up a note or any unrelated file placed in this directory.
                foreach(string directory in directories) {
                    CachePaths.Check(directory);
                    foreach(string item in Directory.EnumerateFileSystemEntries(directory)) {
                        cancel.ThrowIfCancellationRequested();
                        CachePaths.Check(item);
                        if(!directories.Contains(item)&&!files.Remove(item))return false;
                    }
                }
                return files.Count==0;
            }catch(Exception error){
                if(!CachePaths.StorageError(error)&&!(error is SerializationException||error is InvalidOperationException||error is ArgumentException||error is NotSupportedException))throw;
                return false;
            }
        }
        static void CheckRelative(string relative)
        {
            if(String.IsNullOrWhiteSpace(relative) || (relative!="pet.json" && !relative.EndsWith(".png",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException(TextResources.Get("bundledSkinCache.checkRelative.text"));
            try {CompanionPackStorage.CheckRelative(relative);}
            catch(InvalidDataException error){throw new InvalidOperationException(error.Message,error);}
        }
        static void CheckDirectory(string path)
        {if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException(TextResources.Get("bundledSkinCache.checkDirectory.text"));}
        static bool Matches(string folder,IEnumerable<Entry> entries)
        {
            if(!Directory.Exists(folder))return false;
            try {
                CheckDirectory(folder);
                foreach(var entry in entries) {
                    string path=entry.Relative=="pet.json" ? Path.Combine(folder,"pet.json") : IllustratedPack.AssetPath(folder,entry.Relative);
                    if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return false;
                    using(var stream=File.OpenRead(path))using(var sha=SHA256.Create())
                        if(stream.Length!=entry.Length || !sha.ComputeHash(stream).SequenceEqual(entry.Hash))return false;
                }
                return true;
            } catch(Exception e) {
                if(!(e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException))throw;
                return false;
            }
        }
    }
}
