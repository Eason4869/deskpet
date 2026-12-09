using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Dafeiyu.Tests
{
    public static class AgentQuestionUiSmoke
    {
        static int count;
        static void Check(bool ok,string message){if(!ok)throw new Exception(message);count++;Console.WriteLine("PASS "+message);}
        static IEnumerable<T> All<T>(DependencyObject node) where T:DependencyObject{if(node is T)yield return (T)node;for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)foreach(var item in All<T>(VisualTreeHelper.GetChild(node,i)))yield return item;}
        static void Until(Func<bool> done,string state="UI operation completes"){var end=DateTime.UtcNow.AddSeconds(5);while(!done()&&DateTime.UtcNow<end){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));Thread.Sleep(5);}Check(done(),state);}
        static AgentQuestionRequest Request(string session,string call){return new AgentQuestionRequest{SessionId=session,TaskId="task",CallId=call,Question="需要修改哪个项目？",Options=new[]{"当前工作区","另一个项目"},AllowFreeInput=true};}
        static void Capture(Window owner,string name){owner.UpdateLayout();var image=new RenderTargetBitmap((int)owner.ActualWidth,(int)owner.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(owner);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));Directory.CreateDirectory("work/question-evidence");using(var file=File.Create("work/question-evidence/"+name))encoder.Save(file);}
        static void CheckPlaceholder(Window host,string inputName,string hintName)
        {
            host.UpdateLayout();
            var input=All<TextBox>(host).Single(box=>box.Name==inputName);
            var hint=All<TextBlock>(host).Single(text=>text.Name==hintName);
            input.Focus();
            Until(()=>input.IsKeyboardFocusWithin);
            host.UpdateLayout();
            var caret=input.GetRectFromCharacterIndex(0);
            var insertion=input.TranslatePoint(caret.TopLeft,host);
            var placeholder=hint.TranslatePoint(new Point(0,0),host);
            Check(!caret.IsEmpty && Math.Abs(insertion.X-placeholder.X)<1 && Math.Abs(insertion.Y-placeholder.Y)<1,
                inputName+" aligns its empty caret with the placeholder");
        }
        static void CheckSubmittedAnswer(Window owner)
        {
            var question="Choose a format?";
            var answer="First line\nSecond line\n"+new string('x',150);
            var log=new ConversationLog();ChatMessage input;
            var reply=log.BeginTurn("Start","text",out input);
            var entry=log.InsertQuestionAnswer(reply.Id,"pick",question,answer);
            var host=new Window{Owner=owner,Width=480,Height=300,Content=ChatUi.UserBubble(ChatQuestionAnswerBubble.Create(entry),false)};
            try
            {
                host.Show();host.UpdateLayout();
                var toggle=All<ToggleButton>(host).Single();
                var prompt=All<TextBlock>(host).Single(text=>text.Name=="SubmittedQuestion");
                var response=All<TextBlock>(host).Single(text=>text.Name=="SubmittedAnswer");
                Check(prompt.Text==question && prompt.OpacityMask==null && response.Text.EndsWith("......") &&
                    response.OpacityMask!=null,"short question is visible and long answer is truncated and faded");
                toggle.IsChecked=true;
                Check(response.Text==answer && response.OpacityMask==null,"expansion restores the full response");
                toggle.IsChecked=false;
                Check(response.Text.EndsWith("......"),"the expanded bubble can be collapsed");
            }
            finally{host.Close();}
        }
        static void CheckAnswersInTranscript()
        {
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"inline-answers-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var settings=new PetSettings{AgentEnabled=true,AgentWorkspace=root,AutoUpdate=false,GreetingEnabled=false,
                ReadReplies=false,SaveChatHistory=false,ShowPredictedMessages=false,ThemeMode="dark"};
            settings.Text.BaseUrl="http://127.0.0.1:1/v1";
            settings.Text.Model="fixture";
            settings.Text.ApiKey="fixture-key";
            settings.Text.ToolSupport=CapabilitySupport.Supported;
            foreach(string key in settings.Hotkeys.Keys.ToArray())settings.Hotkeys[key]="";
            string oldTemp=Environment.GetEnvironmentVariable("TEMP"),oldTmp=Environment.GetEnvironmentVariable("TMP");
            Environment.SetEnvironmentVariable("TEMP",root);
            Environment.SetEnvironmentVariable("TMP",root);
            var pet=new PetWindow(null,settings,new SettingsStore(Path.Combine(root,"settings.json")),null);
            var api=new InlineQuestionApi();
            using(var session=new ConversationSession(api,new SilentSpeech(),()=>null))
            {
                session.SelectPersona(pet.Skin.Id);
                session.QuestionProvider=pet.QuestionController;
                typeof(PetWindow).GetField("conversation",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(pet,session);
                var chat=new ChatWindow(pet);
                var quick=new QuickChatWindow(pet);
                try
                {
                    chat.Show();quick.Show();
                    var sending=session.SendTextAsync("请分两次确认。",settings,"fixture");
                    foreach(string expected in new[]{"first","second"})
                    {
                        Until(()=>sending.IsCompleted||pet.QuestionController.Requests.Any(question=>question.CallId==expected),
                            "the tool asks question "+expected);
                        if(sending.IsCompleted)sending.GetAwaiter().GetResult();
                        var pending=pet.QuestionController.Requests.Single(question=>question.CallId==expected);
                        Check(pet.QuestionController.Submit(pending.SessionId,pending.TaskId,pending.CallId,
                            new AgentQuestionAnswer{OptionIndex=0}),"submits the answer for "+expected);
                    }
                    Until(()=>sending.IsCompleted);
                    sending.GetAwaiter().GetResult();
                    foreach(Window window in new Window[]{chat,quick})CheckInlineAnswerOrder(window);
                    Capture(chat,"question-answer-inline-dark.png");
                    chat.ReloadHistory();
                    CheckInlineAnswerOrder(chat);
                }
                finally
                {
                    quick.Close();chat.Close();pet.Close();
                    Environment.SetEnvironmentVariable("TEMP",oldTemp);
                    Environment.SetEnvironmentVariable("TMP",oldTmp);
                }
            }
        }
        static void CheckInlineAnswerOrder(Window window)
        {
            window.UpdateLayout();
            var transcript=All<StackPanel>(window).Single(panel=>panel.Name=="ReplyTranscript");
            Until(()=>All<MarkdownView>(transcript).Any(markdown=>markdown.Text=="确认完成。"),
                "the final streamed text reaches the transcript in "+window.GetType().Name);
            var visible=transcript.Children.OfType<FrameworkElement>().Where(child=>child.Visibility==Visibility.Visible)
                .Select(child=>child is MarkdownView?((MarkdownView)child).Text:
                    All<TextBlock>(child).Where(line=>line.Name=="SubmittedAnswer"||line.Name=="TranscriptToolSummary")
                    .Select(line=>line.Text).SingleOrDefault()).ToArray();
            Check(visible.SequenceEqual(new[]{"先确认版本。","已读取版本","Windows","接下来确认格式。","ZIP","确认完成。"}),
                "answers are inserted between the original narration and the continuation in "+window.GetType().Name+
                " (observed: "+String.Join(" | ",visible)+")");
            Check(All<TextBlock>(window).Count(line=>line.Name=="SubmittedAnswer")==2,"each submitted answer appears once");
        }
        sealed class InlineQuestionApi : IConversationApi, IAgentConversationApi
        {
            public async Task<string> ChatAgentAsync(ConnectionSettings connection,IList<ChatMessage> messages,AgentWorkspace workspace,
                Action<string> delta,Action<string> reasoning,Action<AgentToolEvent> tool,bool stream,CancellationToken cancel)
            {
                delta("先确认版本。");
                tool(new AgentToolEvent{Id="read",Name="read_file",Summary="已读取版本",Status="complete"});
                await Ask("first","使用哪个系统？","Windows",workspace,cancel);
                delta("接下来确认格式。");
                await Ask("second","使用哪个格式？","ZIP",workspace,cancel);
                delta("确认完成。");
                return "先确认版本。接下来确认格式。确认完成。";
            }
            static Task<string> Ask(string id,string question,string option,AgentWorkspace workspace,CancellationToken cancel)
            {
                string arguments=new System.Web.Script.Serialization.JavaScriptSerializer()
                    .Serialize(new{question=question,options=new[]{option,"其他"}});
                return workspace.ExecuteAsync("ask_user",arguments,id,cancel);
            }
            public Task<string> ChatAsync(ConnectionSettings connection,IList<ChatMessage> messages,CancellationToken cancel){throw new NotSupportedException();}
            public Task<string> TranscribeAsync(ConnectionSettings connection,byte[] bytes,CancellationToken cancel){throw new NotSupportedException();}
            public Task<byte[]> SpeechAsync(ConnectionSettings connection,string voice,string text,CancellationToken cancel){throw new NotSupportedException();}
            public void Dispose(){}
        }
        sealed class SilentSpeech : IReplySpeech
        {
            public Task SpeakAsync(string text,PetSettings settings,CancellationToken cancel){return Task.FromResult(0);}
            public void Stop(){}
            public void SetVolume(int value){}
            public void Dispose(){}
        }
        static void CheckProjectRepositoryLink(PetWindow pet,ChatWindow chat,ConversationWorkspace workspace,AgentTaskState task)
        {
            foreach(int selected in new[]{-1,1,0})
            {
                var request=new AgentQuestionRequest
                {
                    SessionId=workspace.KernelSession.SessionId,TaskId=task.Id,CallId="link-fixture-"+selected
                };
                var pending=pet.LinkWorkGitHubRepositoryAsync(workspace,"fixture/sample",request,pet.QuestionController,CancellationToken.None);
                Until(()=>All<AgentQuestionCard>(chat).Any(item=>item.IsVisible&&Equals(item.Tag,request.CallId)));
                var card=All<AgentQuestionCard>(chat).Single(item=>item.IsVisible&&Equals(item.Tag,request.CallId));
                Check(request.Question.Contains(workspace.Project.Name)&&request.Question.Contains("fixture/sample")&&
                    request.Options.SequenceEqual(new[]{"是","否"})&&!request.AllowFreeInput,
                    "the repository confirmation names the current project and exact GitHub repository");
                Check(String.IsNullOrEmpty(pet.ProjectStore.Load().Projects.Single().GitHubRepositoryLink),
                    "the repository is not saved while the actual confirmation card is waiting");
                if(selected>=0)
                    All<Button>(card).Single(button=>button.Name=="AgentQuestionOption"+selected).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                string action=selected<0?"SkipAgentQuestion":"SubmitAgentQuestion";
                All<Button>(card).Single(button=>button.Name==action).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(()=>pending.IsCompleted);
                string result=pending.GetAwaiter().GetResult();
                string expected=selected==0?"fixture/sample":"";
                Check((result??"")==expected&&workspace.EffectiveSettings().GitHubRepository==expected&&
                    (pet.ProjectStore.Load().Projects.Single().GitHubRepositoryLink??"")==expected,
                    "the current conversation and saved project agree after explicit repository confirmation");
            }
        }
        static Window ActiveNotice(string name)
        {
            return Application.Current.Windows.Cast<Window>().FirstOrDefault(window=>window.IsVisible&&window.Name==name);
        }
        static void CaptureReview(Window window,string name)
        {
            var directory=Environment.GetEnvironmentVariable("DESKPET_REVIEW_MEDIA");
            if(String.IsNullOrWhiteSpace(directory))return;
            window.UpdateLayout();
            var image=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth),(int)Math.Ceiling(window.ActualHeight),96,96,PixelFormats.Pbgra32);
            image.Render(window);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
            Directory.CreateDirectory(directory);
            using(var file=File.Create(Path.Combine(directory,name)))encoder.Save(file);
        }
        static void Press(Window window,string button)
        {All<Button>(window).Single(element=>element.Name==button&&element.IsVisible).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        static void CheckBackgroundPrompts(PetWindow pet,ChatWindow chat,ConversationWorkspace origin,AgentTaskState task)
        {
            pet.Show();
            pet.ShowChat();
            chat.Activate();
            var ready=DateTime.UtcNow.AddMilliseconds(350);
            while(DateTime.UtcNow<ready){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));Thread.Sleep(10);}
            typeof(PetWindow).GetMethod("CloseBackgroundChatNotice",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(pet,null);
            using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45)))
            {
                var foreground=new Window{Width=300,Height=170,Title="DeskPet QA"};
                try
                {
                    foreground.Show();foreground.Activate();
                    Until(()=>foreground.IsActive&&!chat.IsActive&&pet.IsPetVisible);
                    var approvals=(AgentApprovalController)origin.Session.ApprovalProvider;
                    var approval=approvals.ApproveAsync(new AgentApprovalRequest
                    {
                        SessionId=origin.Session.KernelSession.SessionId,TaskId=task.Id,CallId="background-review",
                        ToolName="exec_command",Action="shell",Resource="本地验收工作区",Arguments="{\"command\":\"git status --short\"}"
                    },timeout.Token);
                    Func<Window> bubble=()=>Application.Current.Windows.OfType<GreetingBubbleWindow>()
                        .FirstOrDefault(window=>window.IsVisible&&All<Button>(window).Any(button=>button.Name=="BackgroundChatNoticeSecondaryAction"&&button.IsVisible));
                    Until(()=>bubble()!=null,"unfocused approval shows the companion bubble with two actions");
                    Check(foreground.IsActive&&!approval.IsCompleted&&ActiveNotice("AgentApprovalWindow")==null,
                        "an unfocused approval leaves the foreground window and operation untouched");
                    CaptureReview(bubble(),"pending-approval-bubble.png");
                    Press(bubble(),"BackgroundChatNoticeSecondaryAction");
                    Until(()=>ActiveNotice("AgentApprovalWindow")!=null);
                    var floating=ActiveNotice("AgentApprovalWindow");
                    CaptureReview(floating,"pending-approval-popup.png");
                    Check(floating.Owner==null&&!approval.IsCompleted,"opening the review popup never makes the approval decision");
                    floating.Close();
                    Check(!approval.IsCompleted,"closing the independent review popup leaves its exact approval pending");
                    floating=AgentApprovalSurface.ShowStandalone(approvals,approvals.Requests.Single(),pet);
                    Press(floating,"AllowAgentOperation");
                    Until(()=>approval.IsCompleted);
                    Check(approval.Result,"only explicit Allow in the detached popup resolves the approval");

                    pet.HidePet();
                    foreground.Activate();
                    var question=pet.QuestionController.AskAsync(new AgentQuestionRequest
                    {
                        SessionId=origin.Session.KernelSession.SessionId,TaskId=task.Id,CallId="background-answer",
                        Question="预览版测试报告需要保留哪些内容？",
                        Options=new[]{"仅保留验证摘要","保留验证摘要与详细清单"},AllowFreeInput=true
                    },timeout.Token);
                    Until(()=>ActiveNotice("TrayNotification")!=null,"hidden companion sends the pending question to a tray alert");
                    chat.Close();
                    Until(()=>!chat.IsVisible);
                    Check(!question.IsCompleted,"closing the main chat preserves the pending question");
                    var tray=ActiveNotice("TrayNotification");
                    CaptureReview(tray,"pending-question-tray.png");
                    Press(tray,"TrayNotificationSecondaryAction");
                    Until(()=>ActiveNotice("BackgroundAgentQuestionWindow")!=null);
                    var questionWindow=ActiveNotice("BackgroundAgentQuestionWindow");
                    CaptureReview(questionWindow,"pending-question-popup.png");
                    Press(questionWindow,"AgentQuestionOption1");
                    Check(!question.IsCompleted,"selecting a popup option waits for explicit submission");
                    Press(questionWindow,"SubmitAgentQuestion");
                    Until(()=>question.IsCompleted&&ActiveNotice("BackgroundAgentQuestionWindow")==null);
                    Check(question.Result.OptionIndex==1,"the popup submits to its original question");

                    var reopen=pet.QuestionController.AskAsync(new AgentQuestionRequest
                    {
                        SessionId=origin.Session.KernelSession.SessionId,TaskId=task.Id,CallId="background-reopen",
                        Question="还需要补充一条验收备注吗？",Options=new[]{"需要","不用"}
                    },timeout.Token);
                    Until(()=>ActiveNotice("TrayNotification")!=null);
                    Press(ActiveNotice("TrayNotification"),"OpenTrayNotification");
                    Func<ChatWindow> current=()=>Application.Current.Windows.OfType<ChatWindow>()
                        .FirstOrDefault(window=>window.IsVisible&&window.ConversationId==origin.Id);
                    Until(()=>current()!=null&&All<AgentQuestionCard>(current()).Any(card=>card.IsVisible));
                    CaptureReview(current(),"pending-question-return.png");
                    Check(!reopen.IsCompleted,"returning via a tray alert opens the original question and does not answer it");
                    Press(current(),"SkipAgentQuestion");
                    Until(()=>reopen.IsCompleted);
                    current().Close();
                }
                finally{foreground.Close();}
            }
        }

        static void CaptureWorkConversation()
        {
            string root=Path.Combine(Directory.GetCurrentDirectory(),"work","question-evidence","fixture-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            string oldTemp=Environment.GetEnvironmentVariable("TEMP"),oldTmp=Environment.GetEnvironmentVariable("TMP");
            Environment.SetEnvironmentVariable("TEMP",root);
            Environment.SetEnvironmentVariable("TMP",root);
            var settings=new PetSettings{AgentEnabled=true,AgentWorkspace=root,UiLanguage="zh_CN",AutoUpdate=false,GreetingEnabled=false,ReadReplies=false,ShowProjectSidebar=true,OnboardingState="completed"};
            foreach(string key in settings.Hotkeys.Keys.ToArray())settings.Hotkeys[key]="";
            PetWindow pet=null;
            ChatWindow chat=null;
            try
            {
                pet=new PetWindow(null,settings,new SettingsStore(Path.Combine(root,"settings.json")),null);
                var project=ProjectCatalogStore.CreateProject(pet.Projects,"游戏原型",root);
                var first=project.Conversations[0];
                first.Mode="work";first.Name="确认贪吃蛇开发方向和第一版游戏功能范围";first.Status="running";
                var second=ProjectCatalogStore.CreateConversation(pet.Projects,project.Id,"整理项目说明");
                second.Mode="work";
                pet.Projects.SidebarExpansion[project.Id]=true;
                pet.ProjectStore.Save(pet.Projects);
                var origin=pet.Workspaces.CreateWorkspace(project,first);
                var other=pet.Workspaces.CreateWorkspace(project,second);
                origin.Session.History.Commit("我想做一个贪吃蛇的 Windows exe。请先确认玩法，再开始开发。","第一版的玩法会影响开发范围。我先确认你想做哪一种。");
                other.Session.History.Commit("帮我整理项目说明。","已确认说明页的结构，下一步补上运行方法。");
                var task=new AgentTaskState{Id="question-fixture-task",PersonaId=origin.Session.PersonaId,Workspace=root,Goal="确认贪吃蛇开发方向",Status="complete"};
                string firstReply=origin.Session.History.Messages.Last().Id;
                origin.Session.History.LinkAgentTask(firstReply,task.Id);
                var store=(AgentTaskStore)typeof(ConversationSession).GetField("taskStore",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(origin.Session);
                store.SaveAsync(task).GetAwaiter().GetResult();
                chat=new ChatWindow(pet,origin){MinWidth=1180,Width=1180,Height=790};
                chat.Show();
                Until(()=>chat.IsVisible&&origin.Session.CurrentAgentTask!=null);
                var editor=All<MarkdownEditor>(chat).Single(item=>item.Name=="MessageInput");
                editor.Text="这段工作草稿必须保留";
                editor.CaretIndex=4;
                chat.ReplacePendingAttachments(new[]{ChatAttachment.FromText("draft-context.txt","草稿补充说明")});
                Func<bool> editorRestored=()=>editor.IsVisible&&All<FrameworkElement>(chat).Any(item=>item.Name=="ComposerFooter"&&item.IsVisible)&&
                    All<Button>(chat).Any(button=>button.Name=="SendMessage"&&button.IsVisible);
                Func<int,bool> draftUnchanged=caret=>editor.Text=="这段工作草稿必须保留"&&editor.CaretIndex==caret&&
                    chat.SnapshotPendingAttachments(origin.Session).Single().Name=="draft-context.txt";

                var pending=pet.QuestionController.AskAsync(new AgentQuestionRequest{
                    SessionId=origin.Session.KernelSession.SessionId,TaskId=task.Id,CallId="choose-mode",
                    Question="第一版贪吃蛇，你想做成哪种玩法？",
                    Options=new[]{"经典单人版","闯关版，加上障碍和关卡目标","本地双人对战版"},
                    RecommendedOptionIndex=0,AllowFreeInput=true
                },CancellationToken.None);
                Until(()=>All<AgentQuestionCard>(chat).Any(card=>card.IsVisible));
                chat.UpdateLayout();
                Check(!editor.IsVisible&&!All<FrameworkElement>(chat).Any(item=>(item.Name=="ComposerFooter"||
                    item.Name=="TextModelPicker"||item.Name=="AddAttachment"||item.Name=="SendMessage")&&item.IsVisible),
                    "expanded question takes over the composer without the ordinary toolbar and footer");
                Check(All<FrameworkElement>(chat).Any(item=>item.Name=="ConversationProjectHeader"&&item.IsVisible)&&
                    !All<Button>(chat).Any(button=>button.Name=="StopQuestionTask"),
                    "expanded question keeps the project without a duplicate stop action");
                Capture(chat,"question-composer-takeover-no-stop.png");

                using(var cancel=new CancellationTokenSource())
                {
                    var head=All<AgentQuestionCard>(chat).Single(card=>Equals(card.Tag,"choose-mode"));
                    All<TextBox>(head).Single(box=>box.Name=="AgentQuestionAnswer").Text="希望用关卡模式";
                    var queued=pet.QuestionController.AskAsync(new AgentQuestionRequest{
                        SessionId=origin.Session.KernelSession.SessionId,TaskId=task.Id,CallId="queued",
                        Question="还需要加入计时器吗？",Options=new[]{"需要","暂时不加"}
                    },cancel.Token);
                    chat.UpdateLayout();
                    Func<string,Button> reopen=id=>All<Button>(chat).SingleOrDefault(button=>button.Name=="ReopenInlineAgentQuestion"&&Equals(button.Tag,id)&&button.IsVisible);
                    Check(All<AgentQuestionCard>(chat).Count(card=>card.IsVisible)==1&&reopen("queued")!=null&&!queued.IsCompleted,
                        "another question remains available at the assistant reply while the composer is occupied");
                    All<Button>(head).Single(button=>button.Name=="CollapseAgentQuestion").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Until(editorRestored);
                    Check(!All<AgentQuestionSurface>(chat).Single().IsVisible&&
                        All<ChatMessageView>(chat).Where(reply=>Equals(reply.Tag,firstReply))
                            .SelectMany(reply=>All<Button>(reply)).Count(button=>button.Name=="ReopenInlineAgentQuestion"&&button.IsVisible)==2,
                        "folded questions leave the composer entirely and stay attached to their assistant reply");
                    Check(draftUnchanged(4)&&!pending.IsCompleted&&!queued.IsCompleted,
                        "folding the card restores the same editor, caret and attachment without answering either question");
                    Capture(chat,"question-composer-restored-inline.png");
                    origin.Session.History.Commit("继续整理实现步骤。","我会按当前范围整理实现步骤。");
                    string laterReply=origin.Session.History.Messages.Last().Id;
                    origin.Session.History.LinkAgentTask(laterReply,task.Id);
                    chat.ReloadHistory();
                    Check(!All<ChatMessageView>(chat).Where(reply=>Equals(reply.Tag,laterReply))
                            .SelectMany(reply=>All<Button>(reply)).Any(button=>button.Name=="ReopenInlineAgentQuestion"),
                        "a newer reply for the same task does not take existing questions");
                    reopen("choose-mode").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Until(()=>!editor.IsVisible);
                    chat.UpdateLayout();
                    Check(All<TextBox>(chat).Single(box=>box.Name=="AgentQuestionAnswer"&&box.IsVisible).Text=="希望用关卡模式"&&
                        All<AgentQuestionCard>(chat).Single(card=>card.IsVisible).Tag as string=="choose-mode",
                        "the inline anchor opens the original question and retains the typed answer");
                    cancel.Cancel();
                    Until(()=>queued.IsCanceled);
                }
                chat.SwitchWorkspace(other);
                Until(()=>All<Button>(chat).Any(button=>button.Name=="ConversationNeedsInput_"+first.Id&&button.IsVisible));
                var sidebar=All<ProjectSidebar>(chat).Single();
                Func<Border> title=()=>All<Border>(sidebar).First(item=>item.Name=="PendingQuestionTitle_"+first.Id&&item.IsVisible);
                Check(title().OpacityMask is LinearGradientBrush&&Equals(title().ToolTip,first.Name),
                    "long background title fades next to the badge and preserves the full tooltip");
                Capture(chat,"question-sidebar.png");
                first.Name="确认贪吃蛇开发";
                sidebar.RefreshIfNeeded();chat.UpdateLayout();
                Check(title().OpacityMask==null,"a short title keeps full opacity when it fits");
                double originalWidth=sidebar.Width;
                sidebar.Width=164;chat.UpdateLayout();
                Check(title().OpacityMask is LinearGradientBrush,"narrowing the sidebar fades the title within its remaining width");
                sidebar.Width=originalWidth;chat.UpdateLayout();
                Check(title().OpacityMask==null,"restoring the sidebar width restores the short title");
                Check(chat.ConversationId==second.Id&&!pending.IsCompleted,"background question leaves the active conversation in place");
                pet.Projects.SidebarExpansion[project.Id]=false;
                sidebar.RefreshIfNeeded();
                Until(()=>All<Button>(chat).Any(button=>button.Name=="ProjectNeedsInput_"+project.Id&&button.IsVisible));
                All<Button>(chat).Single(button=>button.Name=="ProjectNeedsInput_"+project.Id&&button.IsVisible)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(()=>chat.ConversationId==first.Id&&All<AgentQuestionCard>(chat).Any(card=>card.IsVisible));
                Check(!pending.IsCompleted,"collapsed project hint opens the original pending card");
                All<Button>(chat).Single(button=>button.Name=="SkipAgentQuestion"&&button.IsVisible)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(()=>pending.IsCompleted);
                Check(pending.Result.Skipped&&pending.Result.Text==null,"skipping a required question does not submit a recommended answer");
                Until(editorRestored);
                Check(editor.Text=="这段工作草稿必须保留"&&chat.SnapshotPendingAttachments(origin.Session).Single().Name=="draft-context.txt",
                    "answering or skipping restores the original conversation's draft and attachment");
                CheckProjectRepositoryLink(pet,chat,origin,task);
                CheckBackgroundPrompts(pet,chat,origin,task);
            }
            finally
            {
                if(chat!=null&&chat.IsVisible)chat.Close();
                if(pet!=null)pet.Close();
                Environment.SetEnvironmentVariable("TEMP",oldTemp);
                Environment.SetEnvironmentVariable("TMP",oldTmp);
            }
        }
        [STAThread] public static int Main()
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};var owner=new Window{Width=600,Height=440,Title="任务信息",Background=ThemeManager.Surface};AgentQuestionSurface first=null,other=null;
            using(var controller=new AgentQuestionController())try
            {
                first=new AgentQuestionSurface(controller,r=>r.SessionId=="first");other=new AgentQuestionSurface(controller,r=>r.SessionId=="other");var body=new StackPanel{Margin=new Thickness(24)};body.Children.Add(first);body.Children.Add(other);owner.Content=body;owner.Show();
                var answer=controller.AskAsync(Request("first","choice"),CancellationToken.None);Until(()=>first.IsVisible);Check(!other.IsVisible&&app.Windows.Count==1,"question remains in its own conversation");Check(!All<FrameworkElement>(owner).Any(e=>e.Name=="AllowAgentOperation"),"question card contains no approval action");
                owner.UpdateLayout();
                CheckPlaceholder(owner,"AgentQuestionAnswer","AgentQuestionPlaceholder");
                var project=new NewProjectDialog{Owner=owner};
                try{project.Show();CheckPlaceholder(project,"NewProjectName","NewProjectNamePlaceholder");}
                finally{project.Close();}
                CheckSubmittedAnswer(owner);
                owner.Activate();
                Check(All<Button>(first).Single(b=>b.Name=="SkipAgentQuestion").IsVisible,"required questions have a visible Skip action");
                var icon=All<Border>(first).Single(b=>b.Name=="AgentQuestionHeadingIcon");
                var title=All<TextBlock>(first).Single(b=>b.Name=="AgentQuestionHeadingText");
                double iconCenter=icon.TranslatePoint(new Point(0,icon.ActualHeight/2),first).Y;
                double titleCenter=title.TranslatePoint(new Point(0,title.ActualHeight/2),first).Y;
                Check(Math.Abs(iconCenter-titleCenter)<1,"question header icon and title share a vertical center");
                ThemeManager.Apply("light");Capture(owner,"question-light.png");ThemeManager.Apply("dark");Capture(owner,"question-dark.png");owner.Width=390;Capture(owner,"question-dark-narrow.png");
                All<Button>(first).Single(b=>b.Name=="AgentQuestionOption1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!answer.IsCompleted,"choosing an option waits for explicit submit");
                All<Button>(first).Single(b=>b.Name=="SubmitAgentQuestion").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Until(()=>answer.IsCompleted);Check(answer.Result.Text=="另一个项目"&&answer.Result.OptionIndex==1,"choice click resumes original call");Until(()=>!first.IsVisible);
                var pendingOther=controller.AskAsync(Request("other","free"),CancellationToken.None);Until(()=>other.IsVisible);owner.UpdateLayout();All<TextBox>(other).Single(t=>t.Name=="AgentQuestionAnswer").Text="指定自定义目录";
                All<Button>(other).Single(b=>b.Name=="CollapseAgentQuestion").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var unrelated=controller.AskAsync(Request("first","unrelated"),CancellationToken.None);
                Check(!pendingOther.IsCompleted,"collapsing a question leaves the original call waiting");
                other.FocusQuestion(Request("other","free"));
                owner.UpdateLayout();
                Check(All<TextBox>(other).Single(t=>t.Name=="AgentQuestionAnswer").Text=="指定自定义目录","question draft survives background changes and collapse");
                controller.CancelSession("first");Until(()=>unrelated.IsCanceled);
                All<Button>(other).Single(b=>b.Name=="SubmitAgentQuestion").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Until(()=>pendingOther.IsCompleted);Check(pendingOther.Result.Text=="指定自定义目录","free answer resumes matching session");
                using(var cancel=new CancellationTokenSource()){var pending=controller.AskAsync(Request("first","cancel"),cancel.Token);Until(()=>first.IsVisible);cancel.Cancel();Until(()=>pending.IsCanceled&&!first.IsVisible);}
                var github=new AgentQuestionRequest { SessionId="first",TaskId="task",CallId="github",GitHubDeviceCode="TEST-2345",AllowFreeInput=false };
                var githubAnswer=controller.AskAsync(github,CancellationToken.None);
                Until(()=>first.IsVisible);owner.UpdateLayout();
                Check(!other.IsVisible && All<Button>(first).Any(button=>button.Name=="OpenWorkGitHubAuthorization") &&
                    All<TextBlock>(first).Any(label=>label.Text.Contains("TEST-2345")) && !All<TextBox>(first).Any(),
                    "the requesting chat displays a trusted GitHub browser action and code without a free input field");
                var actions=All<WrapPanel>(first).Single(panel=>panel.Children.OfType<Button>().Any(button=>button.Name=="OpenWorkGitHubAuthorization"));
                var buttons=actions.Children.OfType<Button>().ToArray();
                Check(buttons.Length==4 && buttons.All(button=>button.Margin.Right>=8 && button.Margin.Bottom>=8),
                    "the device card keeps room between buttons and wrapped rows");
                Capture(owner,"github-device-narrow.png");
                All<Button>(first).Single(button=>button.Name=="CancelWorkGitHubAuthorization").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(()=>githubAnswer.IsCompleted&&!first.IsVisible);
                Check(githubAnswer.Result.Skipped,"the GitHub card dismisses only its pending authorization");
                var closing=controller.AskAsync(Request("first","closing"),CancellationToken.None);Until(()=>first.IsVisible);owner.Close();controller.Dispose();Until(()=>closing.IsCanceled);Check(controller.Requests.Count==0,"closing owner cancels all pending question waits");
                CheckAnswersInTranscript();
                ThemeManager.Apply("light");CaptureWorkConversation();Console.WriteLine("AgentQuestionUiSmoke: "+count+" passed");return 0;
            }
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally{if(first!=null)first.Dispose();if(other!=null)other.Dispose();foreach(var window in app.Windows.OfType<Window>().ToArray())window.Close();app.Shutdown();}
        }
    }
}
