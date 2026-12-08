using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Dafeiyu
{
    public sealed partial class PetWindow
    {
        internal async Task<string> LinkWorkGitHubRepositoryAsync(ConversationWorkspace workspace,string repository,
            AgentQuestionRequest request,IAgentQuestionProvider provider,CancellationToken cancel)
        {
            if(!Dispatcher.CheckAccess())
                return await Dispatcher.InvokeAsync(
                    ()=>LinkWorkGitHubRepositoryAsync(workspace,repository,request,provider,cancel),
                    DispatcherPriority.Normal,cancel).Task.Unwrap().ConfigureAwait(false);

            string projectId=workspace.ProjectId;
            var project=WorkGitHubLinkOwner(workspace,projectId);
            if(project==null)return null;
            if(!String.IsNullOrWhiteSpace(project.GitHubRepositoryLink))
                return WorkSummaryRepository.Normalize(project.GitHubRepositoryLink);

            request.Question=TextResources.Format("workSummary.gitHub.confirmProjectLink",project.Name,repository);
            request.Options=new[]{TextResources.Get("workSummary.gitHub.linkProjectYes"),TextResources.Get("workSummary.gitHub.linkProjectNo")};
            request.AllowFreeInput=false;
            var answer=await provider.AskAsync(request,cancel);
            cancel.ThrowIfCancellationRequested();
            if(answer==null || answer.Skipped || answer.OptionIndex!=0)return null;

            project=WorkGitHubLinkOwner(workspace,projectId);
            if(project==null)throw new InvalidOperationException(TextResources.Get("workSummary.gitHub.changed"));
            if(!String.IsNullOrWhiteSpace(project.GitHubRepositoryLink))
                return WorkSummaryRepository.Normalize(project.GitHubRepositoryLink);

            using(DataMaintenance.EnterActivity())
            using(var publication=await ProjectStore.SaveProjectRepositoryLinkAsync(
                ProjectCatalogStore.ConfigurationSnapshot(project),workspace.Id,repository,cancel))
            {
                var current=WorkGitHubLinkOwner(workspace,projectId);
                if(current==null)throw new InvalidOperationException(TextResources.Get("workSummary.gitHub.changed"));
                publication.Publish(current);
                foreach(var owner in Workspaces.OpenWorkspaces.Where(owner=>owner.ProjectId==projectId && !ReferenceEquals(owner.Project,current)))
                    owner.FollowProject(current);
                NotifyProjectsChanged();
                return WorkSummaryRepository.Normalize(workspace.EffectiveSettings().GitHubRepository);
            }
        }

        ProjectDefinition WorkGitHubLinkOwner(ConversationWorkspace workspace,string projectId)
        {
            if(closing || workspace.ProjectId!=projectId || !Workspaces.OpenWorkspaces.Contains(workspace))return null;
            return Projects.Projects.FirstOrDefault(project=>project.Id==projectId && !project.Archived &&
                project.Conversations.Any(conversation=>conversation.Id==workspace.Id &&
                    (String.IsNullOrEmpty(conversation.Mode)||conversation.Mode=="work")));
        }
    }
}
