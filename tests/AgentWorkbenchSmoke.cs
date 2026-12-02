using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Dafeiyu.Tests
{
    public static class AgentWorkbenchSmoke
    {
        static int checks;static void Check(bool ok,string why){if(!ok)throw new Exception(why);checks++;Console.WriteLine("PASS "+why);}
        [STAThread]public static int Main(string[] args)
        {
            if(args.Length>0 && args[0]=="--command-fixture"){Console.WriteLine("verified by fixture");return 0;}
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};PetWindow pet=null;ChatWindow chat=null;
            try{
                string output=Path.Combine(Directory.GetCurrentDirectory(),"work","agent-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(output);string project=Path.Combine(output,"project");Directory.CreateDirectory(project);File.WriteAllText(Path.Combine(project,"one.txt"),"before",new UTF8Encoding(false));
                var cfg=new PetSettings{AgentEnabled=true,AgentWorkspace=project,AgentCommandsEnabled=true,ReadReplies=false,GreetingEnabled=false,AutoUpdate=false};foreach(string key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";cfg.Text.BaseUrl="http://127.0.0.1:1";cfg.Text.Model="fixture";cfg.Text.ToolSupport=CapabilitySupport.Supported;
                cfg.AgentCommandRecipes=new JavaScriptSerializer().Serialize(new[]{new AgentCommand{Id="check",Executable=Assembly.GetExecutingAssembly().Location,Arguments=new[]{"--command-fixture"},Workspace=project}});
                pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(output,"data","settings.json")),null);
                var model=new Model();var session=new ConversationSession(model,new Speech(),()=>null,new HistoryStore(Path.Combine(output,"data","history")));
                session.SelectPersona(pet.Skin.Id);typeof(PetWindow).GetField("conversation",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(pet,session);
                var panelType=typeof(PetWindow).Assembly.GetType("Dafeiyu.AgentTaskPanel");Check(panelType!=null,"new task controls are available without replacing the chat layout");
                chat=new ChatWindow(pet);chat.Show();Pump();Check(All<Expander>(chat).Any(p=>p.Name=="AgentTaskDetails"),"full chat mounts the additive task panel");
                var send=session.SendTextAsync("修改 one.txt 并执行检查",cfg,pet.Skin.Name);Wait(()=>All<TextBlock>(chat).Any(t=>t.Name=="ContextCompactionLabel" && t.Text=="正在压缩，请稍后"));
                var taskRail=All<WorkTaskStatus>(chat).Single();
                Check(taskRail.IsVisible&&taskRail.VisibleTaskCount==1,"running work has a task marker beside the conversation");
                taskRail.ShowPreview(session.CurrentAgentTask.Id);
                var taskAction=taskRail.PreviewAction;
                Check((string)taskAction.Content=="查看任务","the running work preview exposes the task detail action");
                model.Release.TrySetResult(true);Wait(()=>send.IsCompleted);send.GetAwaiter().GetResult();Pump();
                taskRail.ShowPreview(session.CurrentAgentTask.Id);
                Check((string)taskAction.Content=="查看交付","completion updates the original marker's action");
                var completedTask=session.CurrentAgentTask;var taskButton=All<Button>(chat).Single(b=>b.Name=="WorkspaceTaskDetails");
                pet.Settings.AgentWorkspace=Path.Combine(output,"other-project");Pump();
                Check(session.CurrentAgentTask.Id==completedTask.Id && completedTask.Workspace==project && All<TextBlock>(taskButton).Any(t=>t.Text==completedTask.Goal) && !All<Button>(chat).Any(b=>b.Name=="WorkspaceProject"),"sidebar keeps the completed task attached to its actual project");
                pet.Settings.AgentWorkspace=project;Pump();
                var panel=All<Expander>(chat).Single(p=>p.Name=="AgentTaskDetails");panel.IsExpanded=true;Pump();
                Check(All<TextBlock>(panel).Any(t=>t.Name=="AgentTaskRequestCount" && t.Text.Contains("2")),"task details show the primary model request count");
                Check(All<TextBlock>(panel).Any(t=>t.Name=="AgentTaskTokenEstimate" && t.Text.Contains("1234")),"task details label the recorded token estimate");
                Check(File.ReadAllText(Path.Combine(project,"one.txt"))=="after","model-selected tool modifies the real fixture file");
                Check(All<TextBlock>(panel).Any(t=>t.Text.Contains("one.txt")),"actual changed file appears in task details");
                Check(session.CurrentAgentTask.Commands.Count==0,"removed command grants cannot execute or produce a successful command record");
                Check(All<Button>(panel).Any(b=>b.Name=="ContinueAgentTask"),"checkpoint continuation is an explicit action");
                var summary=All<Border>(chat).Single(b=>b.Name=="AgentChangeSummary");Check(All<Button>(summary).Count(b=>b.Name=="SummaryChangedFile")==3,"completed change card initially shows three real files");All<Button>(summary).Single(b=>b.Name=="ExpandChangeSummary").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(All<Button>(summary).Count(b=>b.Name=="SummaryChangedFile")==4,"completed change card expands remaining files");All<Button>(summary).Single(b=>b.Name=="ExpandChangeSummary").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(All<TextBlock>(chat).Any(t=>t.Text=="上下文已自动压缩" && t.IsVisible),"actual compaction state produces a quiet inline notice");
                var duplicate=session.CurrentAgentTask.Copy();duplicate.Changes.Insert(0,new AgentChange{Path=duplicate.Changes[0].Path,Status="restored"});((AgentChangeSummaryCard)summary).Refresh(duplicate);
                Check(All<TextBlock>(summary).Any(t=>t.Text=="已编辑 4 个文件") && All<Button>(summary).Count(b=>b.Name=="SummaryChangedFile")==3,"restore and re-edit records count each path once in the summary");((AgentChangeSummaryCard)summary).Refresh(session.CurrentAgentTask);
                Save(chat,Path.Combine(output,"chat-700.png"));chat.Width=520;chat.Height=720;Pump();Save(chat,Path.Combine(output,"chat-520.png"));
                var input=All<MarkdownEditor>(chat).Single(t=>t.Name=="MessageInput");input.Text="keep this draft";
                chat.Width=1000;Pump();Check(All<FrameworkElement>(chat).Any(e=>e.Name=="AgentWorkspaceSidebar" && e.IsVisible) && All<FrameworkElement>(chat).Any(e=>e.Name=="ProjectLabelsScroll"),"manually widened normal window reveals scrollable project navigation");Save(chat,Path.Combine(output,"chat-1000.png"));
                // A hosted desktop may be narrower than 1400 DIPs; force the fixture minimum
                // so Windows does not clamp the requested normal-window size to its monitor.
                chat.MinWidth=1400;chat.Width=1400;Pump();Console.WriteLine("Wide fixture: actual="+chat.ActualWidth+" desktop="+SystemParameters.WorkArea.Width);Check(All<FrameworkElement>(chat).Any(e=>e.Name=="AgentWorkspaceInspector" && e.IsVisible),"manually widened window also reveals task inspector");Save(chat,Path.Combine(output,"chat-1400.png"));
                Check(!All<Button>(chat).Any(b=>b.Name=="ChatSettings") && All<Button>(chat).Single(b=>b.Name=="ShellSettings").IsVisible,"wide layout keeps settings only in the persistent icon rail");
                chat.MinWidth=520;chat.Width=520;Pump();Check(!All<FrameworkElement>(chat).Any(e=>e.Name=="AgentWorkspaceSidebar" && e.IsVisible),"narrowing normal window restores compact layout without losing draft");
                Check(All<Button>(chat).Single(b=>b.Name=="ShellSettings").IsVisible,"compact layout retains an accessible settings entry");
                chat.WindowState=WindowState.Maximized;Pump();Check(All<FrameworkElement>(chat).Any(e=>e.Name=="AgentWorkspaceSidebar" && e.IsVisible),"maximized chat reveals functional project and task navigation");
                Check(All<FrameworkElement>(chat).Any(e=>e.Name=="AgentWorkspaceInspector" && e.IsVisible)==(chat.ActualWidth>=1280) && All<Expander>(chat).Count(e=>e.Name=="AgentTaskDetails")==1,"maximized layout respects available width and reuses the same live task controls");Save(chat,Path.Combine(output,"chat-maximized.png"));
                panel.IsExpanded=false;All<Button>(chat).Single(b=>b.Name=="WorkspaceTaskDetails").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(panel.IsExpanded,"sidebar task navigation expands the actual inspector");
                var conversation=All<Button>(chat).Single(b=>b.Name=="WorkspaceConversation");var conversationLabel=(TextBlock)((Grid)conversation.Content).Children.OfType<TextBlock>().Single();Check(conversationLabel.Text=="新建对话","sidebar conversation action creates a new conversation");conversation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Check(app.Windows.OfType<ChatWindow>().Count(w=>w.IsVisible)==1 && Object.ReferenceEquals(chat,app.Windows.OfType<ChatWindow>().Single(w=>w.IsVisible)),"new conversation switches within one visible chat window");chat.SwitchWorkspace(null);Check(input.Text=="keep this draft","switching back restores the original conversation draft");panel=All<Expander>(chat).Single(p=>p.Name=="AgentTaskDetails");panel.IsExpanded=true;
                pet.ShowWorkSettings();Pump();var preferences=All<SettingsPage>(chat).Single();Check(All<WorkSettingsPanel>(preferences).Any(p=>p.IsVisible),"sidebar project action opens the real work settings section");
                for(int section=0;section<3;section++){var workScroll=All<ScrollViewer>(preferences).Single(b=>b.Name=="WorkSettingsScroll");workScroll.ScrollToVerticalOffset(section*600);Pump();Check(All<Button>(preferences).Single(b=>b.Name=="SaveWorkSettings").IsVisible,"work settings save remains visible on section "+section);Save(chat,Path.Combine(output,"work-settings-"+section+".png"));}chat.ShowHomePage();

                chat.WindowState=WindowState.Normal;Pump();var finalPanel=All<Expander>(chat).SingleOrDefault(e=>e.Name=="AgentTaskDetails");Check(!All<FrameworkElement>(chat).Any(e=>e.Name=="AgentWorkspaceSidebar" && e.IsVisible) && input.Text=="keep this draft" && Object.ReferenceEquals(finalPanel,panel),"restoring normal size keeps draft and original compact task layout: input="+input.Text+" panel="+((finalPanel==null)?"missing":Object.ReferenceEquals(finalPanel,panel).ToString()));Save(chat,Path.Combine(output,"chat-restored.png"));
                var diff=All<Button>(panel).First(b=>b.Name=="ShowAgentDiff");diff.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                // PreviewAgentChangeAsync reads the checkpoint and backup on a
                // worker. One fixed 80 ms pump can expire before its continuation
                // mounts the new tab, especially on the first cold invocation.
                Wait(()=>All<PreviewWorkspace>(chat).Any(area=>area.Selected!=null&&All<AgentDiffView>(area.Selected).Any()) || app.Windows.OfType<Window>().Any(w=>w.Name=="AgentChangePreview"));
                var previewArea=All<PreviewWorkspace>(chat).SingleOrDefault(area=>area.Selected!=null&&All<AgentDiffView>(area.Selected).Any());
                Check(previewArea!=null&&!app.Windows.OfType<Window>().Any(w=>w.Name=="AgentChangePreview"),"change details open actual before/current content in the same-window preview tab");
                var detail=previewArea.Selected;chat.UpdateLayout();Pump();
                Check(All<FrameworkElement>(detail).Any(e=>e.Name=="AgentDiffView"&&e.IsVisible),"change preview defaults to a real line diff");
                Check(All<FrameworkElement>(detail).Any(e=>e.Name=="AgentDiffAdded") && All<FrameworkElement>(detail).Any(e=>e.Name=="AgentDiffRemoved"),"line diff renders added and removed rows");
                var originals=All<Expander>(detail).Single(e=>e.Header as string=="原文对照");originals.IsExpanded=true;chat.UpdateLayout();Pump();
                Check(All<TextBox>(originals).Any(box=>box.Text=="before")&&All<TextBox>(originals).Any(box=>box.Text=="after"),"change detail tab retains actual original backup and current file text");
                Save(chat,Path.Combine(output,"change.png"));previewArea.Close(detail);
                session.FlushHistoryAsync().GetAwaiter().GetResult();string checkpoint=Directory.GetFiles(Path.Combine(output,"data","history","agent-tasks"),"*.task").Single();
                using(var held=new FileStream(checkpoint,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    var restore=All<Button>(panel).First(b=>b.Name=="RestoreAgentFile");restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Wait(()=>!session.IsBusy && File.ReadAllText(Path.Combine(project,"one.txt"))=="before");session.FlushHistoryAsync().GetAwaiter().GetResult();
                }
                session.LoadAgentTask(cfg);Pump();Check(session.CurrentAgentTask.Changes.Any(c=>c.Status=="restored") && session.AgentTaskWarning.Length>0,"UI reload preserves unsaved restore state and its warning");
                All<Button>(panel).Single(b=>b.Name=="RetryAgentCheckpoint").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Wait(()=>session.AgentTaskWarning.Length==0);session.FlushHistoryAsync().GetAwaiter().GetResult();
                Check(new AgentTaskStore(Path.GetDirectoryName(checkpoint)).Load(pet.Skin.Id,project).Changes.Any(c=>c.Status=="restored"),"explicit restore persists after storage becomes writable");
                var repeatInput=All<MarkdownEditor>(chat).Single(t=>t.Name=="MessageInput");repeatInput.Text="第二次任务";var repeatSend=All<Button>(chat).Single(b=>b.Name=="SendMessage");Check(repeatSend.IsEnabled,"completed work task leaves the send action enabled");repeatSend.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Wait(()=>session.History.Messages.Any(m=>m.Role=="user"&&m.Content=="第二次任务"));Wait(()=>!session.IsBusy);Pump();Check(session.History.Messages.Count(m=>m.Role=="user")==2 && session.History.Messages.Any(m=>m.Role=="assistant"&&m.Content=="第二次完成"),"a second work conversation sends after the first task completes");repeatInput.Clear();Console.WriteLine("Agent workbench smoke: "+checks+" passed; screenshots="+output);return 0;
            }catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}finally{if(chat!=null)chat.Close();if(pet!=null)pet.Close();app.Shutdown();}
        }
        static IEnumerable<T> All<T>(DependencyObject root)where T:DependencyObject{foreach(var item in Walk(root,new HashSet<DependencyObject>()))if(item is T)yield return(T)item;}static IEnumerable<DependencyObject> Walk(DependencyObject root,HashSet<DependencyObject> seen){if(root==null||!seen.Add(root))yield break;yield return root;if(root is Visual){for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var item in Walk(VisualTreeHelper.GetChild(root,i),seen))yield return item;}foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())foreach(var item in Walk(child,seen))yield return item;}
        static void Pump(){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
        static void Wait(Func<bool> done){var deadline=DateTime.UtcNow.AddSeconds(15);while(!done() && DateTime.UtcNow<deadline)Pump();if(!done())throw new Exception("fixture timed out");}
        static void Save(Window w,string path){w.UpdateLayout();var image=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(w);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using(var stream=File.Create(path))encoder.Save(stream);}
        sealed class Model:IConversationApi,IAgentConversationApi
        {
            public readonly TaskCompletionSource<bool> Release=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            public async Task<string> ChatAgentAsync(ConnectionSettings c,IList<ChatMessage> m,AgentWorkspace w,Action<string>d,Action<string>r,Action<AgentToolEvent>t,bool stream,CancellationToken token){if(m.Any(x=>x.Role=="user"&&x.Content=="第二次任务")){d("第二次完成");return "第二次完成";}
                w.RecordModelRequest();w.RecordModelUsage(1234);w.RecordModelRequest();
                var serializer=new JavaScriptSerializer();await w.ExecuteAsync("update_plan",serializer.Serialize(new{steps=new[]{new{text="修改文件并验证",status="in_progress"}}}),token);
                await w.ExecuteAsync("read_file","{\"path\":\"one.txt\"}",token);await w.ExecuteAsync("apply_patch",serializer.Serialize(new{edits=new[]{new{path="one.txt",old_text="before",new_text="after"}}}),token);
                await w.ExecuteAsync("apply_patch",serializer.Serialize(new{edits=new[]{new{path="two.txt",content="second"},new{path="three.txt",content="third"},new{path="four.txt",content="fourth"}}}),token);w.ContextProgress("compacting");await AgentAuthorizationService.AwaitCancellation(Release.Task,token);w.RecordCompaction(8123,"Fixture retained task facts");
                Check((await w.ExecuteAsync("run_command","{\"command_id\":\"check\"}",token)).StartsWith("错误："),"legacy command is refused by the application workspace");await w.ExecuteAsync("update_plan",serializer.Serialize(new{steps=new[]{new{text="修改文件并验证",status="complete"}}}),token);d("文件已修改，项目命令未执行。");return "文件已修改，项目命令未执行。";
            }
            public Task<string> ChatAsync(ConnectionSettings c,IList<ChatMessage>m,CancellationToken t){throw new NotSupportedException();}public Task<string> TranscribeAsync(ConnectionSettings c,byte[]w,CancellationToken t){throw new NotSupportedException();}public Task<byte[]> SpeechAsync(ConnectionSettings c,string v,string x,CancellationToken t){throw new NotSupportedException();}public void Dispose(){}
        }
        sealed class Speech:IReplySpeech{public Task SpeakAsync(string t,PetSettings s,CancellationToken c){return Task.FromResult(0);}public void SetVolume(int n){}public void Stop(){}public void Dispose(){}}
    }
}
