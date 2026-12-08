using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu.Tests
{
    public static class ProjectConfigurationSaveTests
    {
        static int checks;
        static void Check(bool value,string name){if(!value)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
        public static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("Project configuration saves: "+checks+" passed");return 0;}catch(Exception error){Console.Error.WriteLine(error);return 1;}}
        static async Task Run()
        {
            string root=Path.GetFullPath(Path.Combine("work","project-config-"+Guid.NewGuid().ToString("N")));Directory.CreateDirectory(root);string path=Path.Combine(root,"projects.json");
            var store=new ProjectCatalogStore(path);var catalog=new ProjectCatalog();var project=ProjectCatalogStore.CreateProject(catalog,"original",root);store.Save(catalog);
            var staleHost=catalog.Copy();var changed=project.Copy();changed.Goal="saved-goal";changed.Name="saved-name";
            string additional=Directory.CreateDirectory(Path.Combine(root,"additional")).FullName;
            ProjectCatalogStore.SetWorkDirectories(changed,new[]{root,additional});
            var entered=new ManualResetEventSlim();var release=new ManualResetEventSlim();
            store.BeforeConfigurationWrite=()=>{entered.Set();if(!release.Wait(10000))throw new IOException("fixture release timeout");};
            var saving=store.SaveProjectConfigurationAsync(project,changed);Check(entered.Wait(5000)&&!saving.IsCompleted,"project configuration I/O runs on a held worker");
            ProjectCatalogStore.CreateConversation(catalog,ProjectCatalogStore.QuickProjectId,"concurrent quick chat");store.Save(catalog);release.Set();
            using(var publication=await saving){
                Check(project.Goal!="saved-goal"&&store.Load().Projects.Single().Goal=="saved-goal","project configuration commits before UI publication");
                Check(store.Load().QuickConversations.Count==1,"scoped configuration commit preserves metadata written before it");
                ProjectCatalogStore.CreateConversation(staleHost,ProjectCatalogStore.UnassignedProjectId,"later ordinary chat");new ProjectCatalogStore(path).Save(staleHost);
                var persisted=store.Load();
                Check(persisted.Projects.Single().Goal=="saved-goal"&&persisted.Projects.Single().Name=="saved-name"&&
                    ProjectCatalogStore.WorkDirectories(persisted.Projects.Single()).SequenceEqual(new[]{root,additional}),
                    "stale synchronous host cannot undo unpublished project configuration or directory order");
                staleHost.Projects.Single().Name="newer-user-name";new ProjectCatalogStore(path).Save(staleHost);
                Check(store.Load().Projects.Single().Name=="newer-user-name","newer explicit metadata edit wins its changed field");
                publication.Publish(project);
                Check(project.Goal=="saved-goal"&&project.Name=="newer-user-name"&&
                    ProjectCatalogStore.WorkDirectories(project).SequenceEqual(new[]{root,additional}),
                    "publication resolves concurrent field edits without replacing project identity or directory order");
            }
            store.BeforeConfigurationWrite=null;var before=File.ReadAllBytes(path);changed=project.Copy();changed.Goal="failed-goal";
            store.BeforeConfigurationCommit=()=>{throw new IOException("fixture disk failure");};bool failed=false;
            try{using(await store.SaveProjectConfigurationAsync(project,changed)){} }catch(IOException){failed=true;}
            Check(failed&&File.ReadAllBytes(path).SequenceEqual(before)&&project.Goal=="saved-goal","failed project write preserves durable and live configuration");
            Check(!Directory.GetFiles(root,"*.configuration-*.tmp").Any(),"failed project transaction cleans only its owned temporary file");
            store.BeforeConfigurationCommit=null;var latest=store.Load();latest.Projects.Single().Goal="normal-after-failure";store.Save(latest);
            Check(store.Load().Projects.Single().Goal=="normal-after-failure","failed configuration leaves no publication fence behind");
            var currentCatalog=store.Load();var owner=currentCatalog.Projects.Single();
            var work=owner.Conversations.Single();work.Mode="work";store.Save(currentCatalog);
            using(var cancel=new CancellationTokenSource())
            {
                store.BeforeConfigurationCommit=cancel.Cancel;
                bool cancelled=false;
                try{using(await store.SaveProjectRepositoryLinkAsync(owner,work.Id,"fixture/sample",cancel.Token)){}}
                catch(OperationCanceledException){cancelled=true;}
                Check(cancelled&&String.IsNullOrEmpty(store.Load().Projects.Single().GitHubRepositoryLink),
                    "cancelled association leaves the persisted project unlinked");
            }
            store.BeforeConfigurationCommit=null;
            using(var publication=await store.SaveProjectRepositoryLinkAsync(owner,work.Id,"fixture/sample",CancellationToken.None))
                publication.Publish(owner);
            Check(owner.GitHubRepositoryLink=="fixture/sample"&&store.Load().Projects.Single().GitHubRepositoryLink=="fixture/sample",
                "association is published to the current project and persisted");
            bool rejected=false;
            try{using(await store.SaveProjectRepositoryLinkAsync(owner,work.Id,"fixture/other",CancellationToken.None)){}}
            catch(InvalidOperationException){rejected=true;}
            Check(rejected&&store.Load().Projects.Single().GitHubRepositoryLink=="fixture/sample",
                "association never replaces a repository already set for the project");
            File.WriteAllText(path,"{invalid");bool invalid=false;try{using(await store.SaveProjectConfigurationAsync(project,changed)){} }catch(Exception){invalid=true;}
            Check(invalid&&File.ReadAllText(path)=="{invalid","unreadable project catalog is never replaced with defaults");
        }
    }
}
