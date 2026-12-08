using System;
using System.Runtime.Serialization;

namespace Dafeiyu
{
    [DataContract]
    public sealed class GitHubWriteTarget
    {
        [DataMember] public string Tool,Repository,Branch,Commit,BaseBranch;
        [DataMember(EmitDefaultValue=false)] public bool? Private;

        internal GitHubWriteTarget Copy() { return (GitHubWriteTarget)MemberwiseClone(); }

        internal bool IsValid
        {
            get
            {
                if(String.IsNullOrEmpty(Repository) || !GitHubUpdates.IsRepositorySlug(Repository))return false;
                if(Tool=="github_create_repository")return Private.HasValue;
                if(!AgentRepositoryTools.ValidReference(Branch) || !AgentRepositoryTools.ValidCommit(Commit))return false;
                return Tool=="github_push" || Tool=="git_push" ||
                    Tool=="github_create_pull_request" && AgentRepositoryTools.ValidReference(BaseBranch) && Branch!=BaseBranch;
            }
        }

        internal string Display
        {
            get { return Repository+(String.IsNullOrEmpty(Branch)?"":" · "+Branch+" @ "+Commit); }
        }

        internal string RepositoryPage {get{return IsValid?"https://github.com/"+Repository:null;}}

        internal static bool IsRemoteWrite(string name)
        {
            return name=="git_push" || name=="github_push" || name=="github_create_repository" || name=="github_create_pull_request";
        }
    }
}
