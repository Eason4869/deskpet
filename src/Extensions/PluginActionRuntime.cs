using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace Dafeiyu
{
    [DataContract] public sealed class PluginActionRequest
    {
        [DataMember] public string LibraryRoot,PluginId,Version,Generation,ActionId,ConversationId,Workspace,Input,DeliveryId;
        public PluginActionRequest Copy(){return (PluginActionRequest)MemberwiseClone();}
    }
    public static class PluginActionRuntime
    {
        public static PluginActionRequest Prepare(PluginLibrary library,string id,string actionId,string conversation,string workspace,string input,AgentTaskState delivery=null)
        {
            var plugin=library.Find(id);
            if(plugin==null||!plugin.Enabled||plugin.Error!=null)throw new InvalidOperationException("Plugin is not enabled.");
            var action=(plugin.Manifest.DeskPet.actions??new PluginAction[0]).FirstOrDefault(a=>a.id==actionId);
            if(action==null)throw new InvalidOperationException("Plugin action is unavailable.");
            string root=Path.GetFullPath(workspace);
            if(action.input=="delivery"){
                if(delivery==null||delivery.Status!="complete"||!String.Equals(Path.GetFullPath(delivery.Workspace),root,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Select a completed delivery from this project.");
                string files=String.Join("\n",delivery.Changes.Select(change=>RelativeFile(root,change.Path)+": "+change.Status));
                input="Delivery "+delivery.Id+" ("+delivery.Status+")\nFiles:\n"+files+"\n"+String.Join("\n",delivery.DeliveryRecords.Select(r=>r.Label+": "+r.Result()));
            }
            return new PluginActionRequest{LibraryRoot=library.DirectoryPath,PluginId=id,Version=plugin.Version,Generation=plugin.Generation,ActionId=actionId,ConversationId=conversation,Workspace=root,Input=input??"",DeliveryId=delivery==null?null:delivery.Id};
        }
        static string RelativeFile(string root,string path){if(Path.IsPathRooted(path)){AgentInstructions.RequireWithin(root,path);return path.Substring(root.TrimEnd('\\','/').Length+1).Replace('\\','/');}SkillRepositoryClient.SafePath(path.Replace('\\','/'));return path.Replace('\\','/');}
        public static PluginAction Resolve(PluginActionRequest request,string conversation,string workspace,out InstalledPlugin plugin)
        {
            if(request==null||request.ConversationId!=conversation||!String.Equals(request.Workspace,Path.GetFullPath(workspace),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Plugin request belongs to another conversation or project.");
            plugin=new PluginLibrary(request.LibraryRoot).Find(request.PluginId);
            if(plugin==null||!plugin.Enabled||plugin.Error!=null||plugin.Generation!=request.Generation||plugin.Version!=request.Version)throw new InvalidOperationException("Plugin request expired. Preview the action again.");
            var action=(plugin.Manifest.DeskPet.actions??new PluginAction[0]).FirstOrDefault(a=>a.id==request.ActionId);
            if(action==null)throw new InvalidOperationException("Plugin action is unavailable.");return action;
        }
        public static string Instructions(PluginActionRequest request,string conversation,string workspace)
        {
            InstalledPlugin plugin;var action=Resolve(request,conversation,workspace,out plugin);
            string template=action.template==null?"":"\nOutput template ("+action.template+"):\n"+
                File.ReadAllText(PluginPackageReader.Reference(plugin.DirectoryPath,action.template));
            return "\nPlugin: "+plugin.Name+" ("+plugin.Id+" @ "+plugin.Version+")\n"+File.ReadAllText(PluginPackageReader.Reference(plugin.DirectoryPath,action.preset))+template+"\nPlugin settings: "+PluginPackageReader.Json.Serialize(plugin.Settings)+"\nSelected input:\n"+request.Input;
        }
    }
}
