using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Threading;

namespace Dafeiyu.Maintenance
{
    public sealed class CacheCandidate
    {
        public string DirectoryPath {get;private set;}
        public string Category {get;private set;}
        public long Bytes {get;private set;}
        internal readonly string Fingerprint;
        internal string Retirement, LooseFile;
        internal bool KeepRoot,AfterUpdate;
        internal readonly List<CacheFile> Files;
        internal readonly List<string> Directories;
        internal CacheCandidate(string path,string category,long bytes,string fingerprint,List<CacheFile> files,List<string> directories){DirectoryPath=path;Category=category;Bytes=bytes;Fingerprint=fingerprint;Files=files;Directories=directories;}
    }
    internal sealed class CacheFile
    {
        internal string Path,Hash;internal long Bytes;
    }
    public sealed class CacheScan
    {
        public ReadOnlyCollection<CacheCandidate> Candidates {get;private set;}
        public long TotalBytes {get{return Candidates.Sum(x=>x.Bytes);}}
        public int ProtectedItems {get;internal set;}
        public int FailedItems {get;internal set;}
        internal readonly string Root;
        internal CacheScan(string root,List<CacheCandidate> items){Root=root;Candidates=items.AsReadOnly();}
    }
    public sealed class CacheCleanResult
    {
        public long FreedBytes {get;internal set;}
        public int DeletedItems {get;internal set;}
        public int SkippedItems {get;internal set;}
        public int FailedItems {get;internal set;}
    }
    public sealed class CacheMaintenanceService
    {
        internal const string RegenerableCategory="regenerable";
        static readonly Regex SkillSnapshotName=new Regex(@"\A[a-f0-9]{32}\.json\z",RegexOptions.CultureInvariant);
        static readonly Regex TemporaryReplyName=new Regex(@"\Areply-[a-f0-9]{32}\.wav\z",RegexOptions.CultureInvariant);
        readonly string root;
        readonly Func<string,string,CancellationToken,bool> verifyReplacement;
        public CacheMaintenanceService(string dataRoot):this(dataRoot,null){}
        internal CacheMaintenanceService(string dataRoot,Func<string,string,CancellationToken,bool> verifyReplacement){root=CachePaths.Normalize(dataRoot);this.verifyReplacement=verifyReplacement;}
        public Task<CacheScan> ScanAsync(){return Task.Run(()=>Scan(DateTime.UtcNow));}
        public Task<CacheCleanResult> CleanAsync(CacheScan scan){return Task.Run(()=>Clean(scan,DateTime.UtcNow));}
        public CacheScan Scan(DateTime utcNow)
        {return Scan(utcNow,false,CancellationToken.None);}
        internal CacheScan ScanPackHistory(DateTime utcNow,CancellationToken cancel)
        {return Scan(utcNow,true,cancel);}
        internal CacheScan ScanAfterUpdate(DateTime utcNow,CancellationToken cancel)
        {return Scan(utcNow,false,cancel,true);}
        CacheScan Scan(DateTime utcNow,bool historyOnly,CancellationToken cancel,bool afterUpdate=false)
        {
            var items=new List<CacheCandidate>();var result=new CacheScan(root,items);
            cancel.ThrowIfCancellationRequested();
            try{CachePaths.Check(root);}
            catch(Exception error){if(!CachePaths.StorageError(error))throw;result.FailedItems++;return result;}
            try{
                string retained=historyOnly?null:CacheUpdateRetirement.LatestPackage(root,cancel);
                foreach(string path in Resources(historyOnly))try{
                    cancel.ThrowIfCancellationRequested();if(historyOnly&&CachePaths.Category(root,path)!="pack-versions")continue;
                    if(!CacheResourceLease.Registered(root,path)){result.ProtectedItems++;continue;}
                    using(AcquireCandidate(path)){
                        var candidate=Read(path,utcNow,cancel,retained,afterUpdate);if(candidate==null)result.ProtectedItems++;else items.Add(candidate);
                    }
                }catch(Exception e){if(!CachePaths.StorageError(e))throw;result.ProtectedItems++;}
            }catch(Exception e){if(!CachePaths.StorageError(e))throw;result.FailedItems++;}
            if(!historyOnly&&!afterUpdate)ScanRegenerable(utcNow,items,result,cancel);
            return result;
        }

        void ScanRegenerable(DateTime now,List<CacheCandidate> items,CacheScan result,CancellationToken cancel)
        {
            foreach(string folder in new[]{"skill-discovery","audio-cache","bundled-skins"}){
                string directory=Path.Combine(root,folder);
                try{
                    CachePaths.Check(directory);
                    if(!Directory.Exists(directory))continue;
                    if(folder=="bundled-skins"){
#if !PORTABLE
                        foreach(string path in Directory.EnumerateDirectories(directory).Where(BundledSkinCache.IsCacheGeneration)){
                            cancel.ThrowIfCancellationRequested();AddRegenerable(()=>ReadBundledGeneration(path,now,cancel),items,result);
                        }
#endif
                        continue;
                    }
                    var pattern=folder=="skill-discovery"?SkillSnapshotName:TemporaryReplyName;
                    foreach(string file in Directory.EnumerateFiles(directory).Where(path=>pattern.IsMatch(Path.GetFileName(path)))){
                        cancel.ThrowIfCancellationRequested();AddRegenerable(()=>ReadRegenerableFile(file,now),items,result);
                    }
                }catch(Exception error){if(!CachePaths.StorageError(error))throw;result.FailedItems++;}
            }
        }

        static void AddRegenerable(Func<CacheCandidate> read,List<CacheCandidate> items,CacheScan result)
        {
            try{
                var candidate=read();
                if(candidate==null)result.ProtectedItems++;else items.Add(candidate);
            }catch(Exception error){
                if(!CachePaths.StorageError(error))throw;
                result.ProtectedItems++;
            }
        }

        CacheCandidate ReadRegenerableFile(string path,DateTime now)
        {
            string directory=Path.GetDirectoryName(path),name=Path.GetFileName(path);
            bool snapshot=String.Equals(directory,Path.Combine(root,"skill-discovery"),CachePaths.Comparison)&&SkillSnapshotName.IsMatch(name);
            bool audio=String.Equals(directory,Path.Combine(root,"audio-cache"),CachePaths.Comparison)&&TemporaryReplyName.IsMatch(name);
            if(!snapshot&&!audio)return null;
            CachePaths.Check(path);
            var info=new FileInfo(path);
            if(!info.Exists||info.Length==0)return null;
            if(snapshot&&info.Length>SkillRepositoryCatalog.MaximumSnapshotBytes)return null;
            if(audio&&(info.Length>32*1024*1024||info.LastWriteTimeUtc>now.AddDays(-1)))return null;
            string identity=CachePaths.Identity(path);
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var sha=SHA256.Create()){
                if(stream.Length!=info.Length||CachePaths.Identity(path)!=identity)return null;
                if(snapshot){
                    try{SkillRepositoryClient.ValidateSnapshot(SkillStorage.ReadJson<SkillRepositorySnapshot>(path,SkillRepositoryCatalog.MaximumSnapshotBytes));}
                    catch(InvalidOperationException){return null;}
                    catch(ArgumentException){return null;}
#if PORTABLE
                    catch(System.Text.Json.JsonException){return null;}
#endif
                }else{
                    using(var reader=new BinaryReader(stream,Encoding.UTF8,true))
                        if(!WaveData.IsWave(reader.ReadBytes(44)))return null;
                    stream.Position=0;
                }
                var file=new CacheFile{Path=path,Bytes=stream.Length,Hash=Convert.ToBase64String(sha.ComputeHash(stream))};
                string fingerprint=identity+"|"+info.LastWriteTimeUtc.Ticks+"|"+file.Bytes+"|"+file.Hash;
                return new CacheCandidate(directory,RegenerableCategory,file.Bytes,fingerprint,new List<CacheFile>{file},new List<string>()){LooseFile=path,KeepRoot=true};
            }
        }

#if !PORTABLE
        CacheCandidate ReadBundledGeneration(string path,DateTime now,CancellationToken cancel)
        {
            if(Directory.GetLastWriteTimeUtc(path)>now.AddDays(-7))return null;
            if(!BundledSkinCache.CanRetireGeneration(root,path,cancel))return null;
            long bytes=0;var signature=new StringBuilder();var files=new List<CacheFile>();var directories=new List<string>();
            if(!Inventory(path,path,now.AddDays(-7),signature,ref bytes,files,directories,cancel)||bytes==0)return null;
            using(var sha=SHA256.Create()){
                var fingerprint=Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(signature.ToString())));
                return new CacheCandidate(path,RegenerableCategory,bytes,fingerprint,files,directories);
            }
        }
#endif

        bool CleanRegenerable(CacheCandidate candidate,DateTime now,CancellationToken cancel,CacheCleanResult result)
        {
            if(candidate.LooseFile!=null){
                lock(SkillRepositoryCatalog.SnapshotFilesGate){
                    using(var pins=CacheDirectoryPins.OpenDirectory(candidate.DirectoryPath)){
                        var current=ReadRegenerableFile(candidate.LooseFile,now);
                        if(current==null||current.Fingerprint!=candidate.Fingerprint)return false;
                        pins.DeleteFile(current.Files[0]);
                        result.FreedBytes+=current.Bytes;
                        return true;
                    }
                }
            }
#if !PORTABLE
            using(var pins=CacheDirectoryPins.Open(candidate.DirectoryPath)){
                var current=ReadBundledGeneration(candidate.DirectoryPath,now,cancel);
                if(current==null||current.Fingerprint!=candidate.Fingerprint)return false;
                foreach(var file in current.Files){cancel.ThrowIfCancellationRequested();pins.DeleteFile(file);result.FreedBytes+=file.Bytes;}
                foreach(string directory in current.Directories.OrderByDescending(path=>path.Length))pins.DeleteDirectory(directory);
                pins.DeleteDirectory(current.DirectoryPath);
                return true;
            }
#else
            return false;
#endif
        }
        IEnumerable<string> Resources(bool historyOnly)
        {
            if(!historyOnly){string updates=Path.Combine(root,"updates");CachePaths.Check(updates);
            if(Directory.Exists(updates))foreach(string path in Directory.EnumerateDirectories(updates))if(CachePaths.Category(root,path)!=null)yield return path;}
            string official=Path.Combine(root,"official-companions");CachePaths.Check(official);
            foreach(string id in new[]{"e-bao","dafeiyu","marfu","xiaobei","gugugaga"}){
                string parent=Path.Combine(official,id);CachePaths.Check(parent);
                if(Directory.Exists(parent))foreach(string path in Directory.EnumerateDirectories(parent))if(CachePaths.Category(root,path)!=null||Path.GetFileName(path).StartsWith("v-",StringComparison.Ordinal))yield return path;
            }
        }
        public CacheCleanResult Clean(CacheScan scan,DateTime utcNow)
        {return Clean(scan,utcNow,CancellationToken.None);}
        internal CacheCleanResult Clean(CacheScan scan,DateTime utcNow,CancellationToken cancel)
        {
            if(scan==null||!String.Equals(root,scan.Root,CachePaths.Comparison))throw new ArgumentException("Cache scan belongs to another data directory.");
            var result=new CacheCleanResult();
            int remaining=scan.Candidates.Count;
            string retained=scan.Candidates.Any(candidate=>candidate.Category=="updates")?CacheUpdateRetirement.LatestPackage(root,cancel):null;
            foreach(var candidate in scan.Candidates){
                if(cancel.IsCancellationRequested){result.SkippedItems+=remaining;break;}remaining--;
                try{
                    CachePaths.Check(candidate.DirectoryPath);
                    if(candidate.Category==RegenerableCategory){
                        if(CleanRegenerable(candidate,utcNow,cancel,result))result.DeletedItems++;else result.SkippedItems++;
                        continue;
                    }
                    using(AcquireCandidate(candidate.DirectoryPath)){
                        var current=Read(candidate.DirectoryPath,utcNow,cancel,retained,candidate.AfterUpdate);
                        if(current==null||current.Fingerprint!=candidate.Fingerprint){result.SkippedItems++;continue;}
                        // No recursive delete: every file and directory is independently checked.
                        // Cooperative download/worker users cannot enter until this lease closes.
                        using(var pins=CacheDirectoryPins.Open(candidate.DirectoryPath)){
                            current=Read(candidate.DirectoryPath,utcNow,cancel,retained,candidate.AfterUpdate);
                            if(current==null||current.Fingerprint!=candidate.Fingerprint){result.SkippedItems++;continue;}
                            if(current.Category=="updates")CacheUpdateRetirement.BeginRetirement(root,current.DirectoryPath);
                            // Delete only the validated inventory. A file appearing after this
                            // snapshot is never swept up by a fresh recursive enumeration.
                            foreach(var file in current.Files){CachePaths.Check(file.Path);pins.DeleteFile(file,action=>CommitDelete(current,action));result.FreedBytes+=file.Bytes;}
                            foreach(string directory in current.Directories.OrderByDescending(x=>x.Length)){CachePaths.Check(directory);CommitDelete(current,()=>pins.DeleteDirectory(directory));}
                            if(!current.KeepRoot)CommitDelete(current,()=>pins.DeleteDirectory(candidate.DirectoryPath));result.DeletedItems++;
                        }
                    }
                }catch(OperationCanceledException){result.SkippedItems+=remaining+1;break;}
                catch(Exception e){if(!CachePaths.StorageError(e))throw;if(e is UnauthorizedAccessException)result.FailedItems++;else result.SkippedItems++;}
            }
            return result;
        }
        IDisposable AcquireCandidate(string path)
        {
            using(OfficialCompanionMaintenance.LockCandidate(root,path)){
                if(CachePaths.Category(root,path)=="pack-versions"&&OfficialCompanionMaintenance.RetirementToken(path)==null)throw new IOException("Current or uncertain companion is protected.");
                return CacheResourceLease.TryExclusive(root,path);
            }
        }
        void CommitDelete(CacheCandidate candidate,Action action)
        {
            using(OfficialCompanionMaintenance.LockCandidate(root,candidate.DirectoryPath)){
                if(candidate.Category=="pack-versions"&&candidate.Retirement!=OfficialCompanionMaintenance.RetirementToken(candidate.DirectoryPath))throw new IOException("Companion lifecycle changed before deletion.");
                action();
            }
        }
        CacheCandidate Read(string path,DateTime now,CancellationToken cancel,string retained,bool afterUpdate)
        {
            CachePaths.Check(path);string category=CachePaths.Category(root,path);
            if(category==null||!Directory.Exists(path)||!CacheResourceLease.Registered(root,path))return null;
            string proof=null;if(category=="pack-versions"){proof=OfficialCompanionMaintenance.RetirementProof(root,path,now,cancel,verifyReplacement);if(proof==null)return null;}
            // A completion proof additionally binds the job, successful receipt and installed
            // target version. Unknown old jobs and needed/failed rollback remain protected.
            bool completed=category=="updates"&&(CacheUpdateRetirement.IsCompleted(root,path)||CacheUpdateRetirement.IsRetired(root,path));
            if(category=="downloads"&&(File.Exists(Path.Combine(Path.GetDirectoryName(path),"version-transaction.json"))||File.Exists(Path.Combine(Path.GetDirectoryName(path),"bundle-transaction.json"))))return null;
            if(category=="updates"&&!completed)foreach(string marker in new[]{"job.json","ready","staging","backup","installer-backup"})if(File.Exists(Path.Combine(path,marker))||Directory.Exists(Path.Combine(path,marker)))return null;
            var signature=new StringBuilder(proof??"");long bytes=0;var files=new List<CacheFile>();var directories=new List<string>();if(!Inventory(path,path,category=="pack-versions"||afterUpdate?DateTime.MaxValue:now.AddDays(-7),signature,ref bytes,files,directories,cancel))return null;
            bool keep=retained!=null&&String.Equals(Path.GetDirectoryName(retained),path,CachePaths.Comparison);
            if(keep){
                files.RemoveAll(f=>String.Equals(f.Path,retained,CachePaths.Comparison)||String.Equals(f.Path,Path.Combine(path,"job.json"),CachePaths.Comparison)||String.Equals(f.Path,Path.Combine(path,"result.json"),CachePaths.Comparison));
                bytes=files.Sum(f=>f.Bytes);if(files.Count==0&&directories.Count==0)return null;
            }
            signature.Append("|retained|").Append(keep?retained:"");
            using(var hash=SHA256.Create())return new CacheCandidate(path,category,bytes,Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(signature.ToString()))),files,directories){Retirement=proof,KeepRoot=keep,AfterUpdate=afterUpdate};
        }
        static bool Inventory(string root,string path,DateTime cutoff,StringBuilder signature,ref long bytes,List<CacheFile> files,List<string> directories,CancellationToken cancel)
        {
            CachePaths.Check(path);var directory=new DirectoryInfo(path);
            if(directory.LastWriteTimeUtc>cutoff)return false;
            signature.Append("D|").Append(path.Substring(root.Length)).Append('|').Append(CachePaths.Identity(path)).Append('|').Append(directory.CreationTimeUtc.Ticks).Append('|').Append(directory.LastWriteTimeUtc.Ticks).Append('\n');
            foreach(string entry in Directory.GetFileSystemEntries(path).OrderBy(x=>x,StringComparer.Ordinal)){
                cancel.ThrowIfCancellationRequested();CachePaths.Check(entry);
                if(Directory.Exists(entry)){directories.Add(entry);if(!Inventory(root,entry,cutoff,signature,ref bytes,files,directories,cancel))return false;}
                else{
                    var file=new FileInfo(entry);if(file.LastWriteTimeUtc>cutoff)return false;
                    using(var stream=new FileStream(entry,FileMode.Open,FileAccess.Read,FileShare.Read))using(var hash=SHA256.Create()){
                        string digest=Convert.ToBase64String(hash.ComputeHash(stream));files.Add(new CacheFile{Path=entry,Hash=digest,Bytes=stream.Length});
                        bytes=checked(bytes+stream.Length);signature.Append("F|").Append(entry.Substring(root.Length)).Append('|').Append(CachePaths.Identity(entry)).Append('|').Append(file.CreationTimeUtc.Ticks).Append('|').Append(file.LastWriteTimeUtc.Ticks).Append('|').Append(stream.Length).Append('|').Append(digest).Append('\n');
                    }
                }
            }
            return true;
        }
    }
}
