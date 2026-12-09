using System;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;

namespace Dafeiyu
{
    [DataContract]
    internal enum WorkToolReference
    {
        [EnumMember] None,
        [EnumMember] PluginCreator,
        [EnumMember] AskUser,
        [EnumMember] FindFiles,
        [EnumMember] ReadRepository,
        [EnumMember] BuildProject,
        [EnumMember] TestProject,
        [EnumMember] GenerateImage,
        [EnumMember] Skill
    }

    [DataContract]
    internal sealed class WorkReferenceBadge
    {
        [DataMember] internal string Title {get;private set;}
        [DataMember] internal string Icon {get;private set;}
        internal WorkReferenceBadge(string title,string icon)
        {Title=AgentChildResult.Limit(title,180);Icon=icon;}
    }

    internal static class WorkToolReferences
    {
        internal static WorkReferenceBadge Badge(WorkToolReference reference,string skill)
        {
            switch(reference)
            {
                case WorkToolReference.PluginCreator:return new WorkReferenceBadge(TextResources.Get("plugins.work.tool"),"mcp");
                case WorkToolReference.AskUser:return new WorkReferenceBadge(TextResources.Get("workReference.ask"),"help");
                case WorkToolReference.FindFiles:return new WorkReferenceBadge(TextResources.Get("workReference.find"),"search");
                case WorkToolReference.ReadRepository:return new WorkReferenceBadge(TextResources.Get("workReference.repository"),"github");
                case WorkToolReference.BuildProject:return new WorkReferenceBadge(TextResources.Get("workReference.build"),"terminal");
                case WorkToolReference.TestProject:return new WorkReferenceBadge(TextResources.Get("workReference.test"),"list");
                case WorkToolReference.GenerateImage:return new WorkReferenceBadge(TextResources.Get("imageWorkspacePage.imageWorkspacePage.text.alternativeK"),"image");
                case WorkToolReference.Skill:return new WorkReferenceBadge(skill,"book");
                default:return null;
            }
        }

        internal static string Instruction(WorkToolReference reference, string skill, bool codex, bool readOnly)
        {
            string prefix=codex?AgentDevelopmentTools.CodexPrefix:"";
            switch(reference)
            {
                case WorkToolReference.PluginCreator:
                    return readOnly?"":"The user selected Plugin Creator for this message. If the request describes a plugin to create, use "+prefix+AgentPluginDraftTool.Name+" to return a draft. Ask through "+prefix+"ask_user if an essential requirement is missing.";
                case WorkToolReference.AskUser:
                    return "The user selected Ask First for this message. Use "+prefix+"ask_user for the first meaningful question before performing work that depends on the answer. If this task already has a relevant answer, use it and continue.";
                case WorkToolReference.FindFiles:
                    return "The user selected project file search. Use "+prefix+"find_files to locate filenames or "+prefix+"search_files for matching file content in the authorized workspace.";
                case WorkToolReference.ReadRepository:
                    return "The user selected read-only GitHub repository access. Use "+prefix+AgentRepositoryTools.Resolve+" to verify the selected repository and reference. Only inspect source via "+prefix+AgentRepositoryTools.List+" and "+prefix+AgentRepositoryTools.Read+" as needed.";
                case WorkToolReference.BuildProject:
                    return readOnly?"":"The user selected a project build. Confirm the applicable project entry, then use "+prefix+"build_project within its existing approval and workspace rules.";
                case WorkToolReference.TestProject:
                    return readOnly?"":"The user selected project testing. Confirm the applicable test entry, then use "+prefix+"test_project within its existing approval and workspace rules.";
                case WorkToolReference.GenerateImage:
                    return readOnly||codex?"":"The user selected image generation for this message. Use generate_image when the prompt defines the desired image; ask if a material preference is missing.";
                case WorkToolReference.Skill:
                    return Regex.IsMatch(skill??"",@"\A[a-z0-9][a-z0-9_-]{0,63}\z")?
                        "The user selected the installed skill \""+skill+"\" for this message. Call "+prefix+"load_skill with that exact name and apply the returned guidance only within the user's task scope and existing permissions.":"";
                default:return "";
            }
        }
    }
}
