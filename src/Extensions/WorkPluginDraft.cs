using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Dafeiyu
{
    internal sealed class WorkPluginDraftSource : IDisposable
    {
        const int ReadLength = 8000;
        internal readonly InstalledPlugin Target;
        internal readonly PluginPreview Snapshot;

        internal WorkPluginDraftSource(PluginLibrary library, InstalledPlugin selected)
        {
            Snapshot=library.SnapshotRevision(selected);
            Target=new InstalledPlugin {
                Id=selected.Id, Name=selected.Name, Version=selected.Version, Digest=selected.Digest,
                Generation=selected.Generation, DirectoryPath=Snapshot.DirectoryPath
            };
        }

        internal string AttachmentName {get{return Target.Id+"-source.txt";}}

        internal ChatAttachment Attachment()
        {
            var text=new StringBuilder().AppendLine(Target.Name+" ("+Target.Id+" @ "+Target.Version+")");
            foreach(var file in Snapshot.Files)
                text.AppendLine(file);
            int nextOffset;
            string manifest=ReadText("plugin.json",0,out nextOffset);
            if(manifest.Length>0)text.AppendLine().AppendLine("plugin.json").AppendLine(manifest);
            return ChatAttachment.FromText(AttachmentName,text.ToString());
        }

        internal string ReadText(string path,int offset,out int nextOffset)
        {
            if(offset<0||!Snapshot.Files.Contains(path,StringComparer.Ordinal)||
                Path.GetExtension(path).Equals(".png",StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose a text file from the selected plugin's source list.");
            string file=File.ReadAllText(PluginPackageReader.Reference(Snapshot.DirectoryPath,path));
            if(offset>file.Length)throw new ArgumentException("The source offset is outside the file.");
            int length=Math.Min(ReadLength,file.Length-offset);
            if(offset+length<file.Length&&length>0&&Char.IsHighSurrogate(file[offset+length-1]))length--;
            nextOffset=offset+length<file.Length?offset+length:-1;
            return file.Substring(offset,length);
        }

        public void Dispose(){Snapshot.Dispose();}
    }

    internal sealed class WorkPluginCandidate : IDisposable
    {
        internal readonly PluginPreview Preview;
        internal readonly InstalledPlugin Target;
        internal readonly string[] Changes;
        internal bool Installed {get;private set;}

        internal WorkPluginCandidate(PluginPreview preview,WorkPluginDraftSource source)
        {
            Preview=preview;
            Target=source==null?null:source.Target;
            Changes=source==null?preview.Files.Select(path=>"+ "+path).ToArray():preview.ChangesFrom(source.Snapshot);
        }

        internal void Install(PluginLibrary library)
        {
            if(Installed)return;
            if(Target==null)library.InstallNewDraft(Preview);
            else library.InstallRevision(Preview,Target);
            Installed=true;
        }

        public void Dispose(){Preview.Dispose();}
    }
}
