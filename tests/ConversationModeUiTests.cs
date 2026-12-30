using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Dafeiyu.Tests
{
    public static class ConversationModeUiTests
    {
        static int passed,failed;
        static readonly BindingFlags hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static IEnumerable<T> All<T>(DependencyObject root)where T:DependencyObject{if(root is T)yield return(T)root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var x in All<T>(VisualTreeHelper.GetChild(root,i)))yield return x;}
        static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
        static void Pump(){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate{}));}
        static void Run(string name,Action<PetWindow> test,bool work)
        {
            var cfg=new PetSettings{AgentEnabled=work,ReadReplies=false,GreetingEnabled=false,AutoUpdate=false,OnboardingState="completed"};foreach(var key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";
            var pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"mode-ui-"+Guid.NewGuid().ToString("N"),"settings.json")),null);
            try{test(pet);passed++;Console.WriteLine("PASS "+name);}catch(Exception e){failed++;Console.WriteLine("FAIL "+name+": "+e);}finally{foreach(var chat in Application.Current.Windows.OfType<ChatWindow>().ToArray())chat.Close();pet.Close();Pump();}
        }
        static ChatWindow Open(PetWindow pet){pet.ShowChat();Pump();return Application.Current.Windows.OfType<ChatWindow>().Single();}
        static bool Picker(ChatWindow chat){return All<Button>(chat).Any(b=>b.Name=="ConversationProjectPicker"&&b.IsVisible&&b.IsEnabled);}
        static void Mode(ChatWindow chat,bool work){chat.SwitchEntry(work);Pump();}

        static void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}

        static void WithDirectoryDialog<T>(Action open,Action<T> verify) where T:Window
        {
            bool visited=false;
            Exception failure=null;
            var existing=new HashSet<Window>(Application.Current.Windows.OfType<Window>());
            var watchdog=new DispatcherTimer(DispatcherPriority.ApplicationIdle){Interval=TimeSpan.FromSeconds(8)};
            watchdog.Tick+=delegate
            {
                watchdog.Stop();
                failure=new TimeoutException("The work directory action left an unexpected modal window open.");
                foreach(var window in Application.Current.Windows.OfType<Window>().Where(item=>item.IsVisible&&!existing.Contains(item)).ToArray())window.Close();
            };
            var edit=Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var dialog=Application.Current.Windows.OfType<T>().SingleOrDefault(item=>item.IsVisible&&!existing.Contains(item));
                if(dialog==null)return;
                visited=true;
                try{verify(dialog);}
                catch(Exception error){failure=error;}
                finally{if(dialog.IsVisible)dialog.Close();}
            }));
            watchdog.Start();
            try{open();}
            finally{watchdog.Stop();edit.Abort();}
            Pump();
            if(failure!=null)throw failure;
            Check(visited,"the directory action opens "+typeof(T).Name);
        }

        static IEnumerable<Button> PopupButtons(string name)
        {
            return PresentationSource.CurrentSources.Cast<PresentationSource>().Where(source=>source.RootVisual!=null)
                .SelectMany(source=>All<Button>(source.RootVisual)).Where(button=>button.Name==name&&button.IsVisible);
        }

        static void CaptureDirectories(Window dialog,string name)
        {
            dialog.UpdateLayout();
            var size=dialog.RenderSize;
            var frame=new RenderTargetBitmap((int)Math.Ceiling(size.Width),(int)Math.Ceiling(size.Height),96,96,PixelFormats.Pbgra32);
            frame.Render(dialog);
            var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(frame));
            string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"work-directory-ui-evidence");
            Directory.CreateDirectory(folder);
            using(var output=File.Create(Path.Combine(folder,name+".png")))encoder.Save(output);
        }

        static void VerifyProjectPickerAppearance(PetWindow pet)
        {
            var chat=Open(pet);
            chat.MinWidth=1070;chat.Width=1070;chat.Height=700;
            ThemeManager.Apply("light");
            var root=Directory.CreateDirectory(Path.Combine(pet.Store.DirectoryPath,"work-picker-fixture")).FullName;
            var project=ProjectCatalogStore.CreateProject(pet.Projects,"界面开发",root);
            Action<Brush> checkBrush=expected=>
            {
                chat.UpdateLayout();
                var picker=All<Button>(chat).Single(button=>button.Name=="ConversationProjectPicker");
                var content=(StackPanel)picker.Content;
                var folder=All<System.Windows.Shapes.Path>(content).Single();
                Check(ReferenceEquals(content.Children.OfType<TextBlock>().Single().Foreground,expected)&&
                    ReferenceEquals(folder.Stroke,expected),"folder icon and name must use the same project-state ink");
            };
            checkBrush(AgentUi.Muted);
            CaptureDirectories(chat,"project-picker-unassigned");
            Click(All<Button>(chat).Single(button=>button.Name=="ConversationProjectPicker"));
            Click(PopupButtons("SelectConversationProject").Single(button=>Equals(button.Tag,project.Id)));
            checkBrush(AgentUi.Ink);
            CaptureDirectories(chat,"project-picker-selected");
            Click(All<Button>(chat).Single(button=>button.Name=="ConversationProjectPicker"));
            Click(PopupButtons("SelectNoProject").Single());
            checkBrush(AgentUi.Muted);
            var active=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);
            pet.PrepareConversationSubmission(active);pet.FinishConversationSubmission(active);
            chat.RefreshAppearance();Pump();
            checkBrush(AgentUi.Muted);
            CaptureDirectories(chat,"project-picker-no-project");
        }

        static void VerifyWorkDirectoryEntries(PetWindow pet)
        {
            string root=Directory.CreateDirectory(Path.Combine(pet.Store.DirectoryPath,"work-directory-ui")).FullName;
            string primary=Directory.CreateDirectory(Path.Combine(root,"primary")).FullName;
            string second=Directory.CreateDirectory(Path.Combine(root,"second")).FullName;
            string third=Directory.CreateDirectory(Path.Combine(root,"third")).FullName;
            string defaultFolder=Directory.CreateDirectory(Path.Combine(root,"default")).FullName;
            pet.Settings.AgentWorkspace=root;
            var project=ProjectCatalogStore.CreateProject(pet.Projects,"Directory fixture",primary);
            ProjectCatalogStore.SetWorkDirectories(project,new[]{primary,second});
            var first=project.Conversations[0];first.Mode="work";
            var sibling=ProjectCatalogStore.CreateConversation(pet.Projects,project.Id,"Other conversation");sibling.Mode="work";
            pet.ProjectStore.Save(pet.Projects);

            var chat=Open(pet);chat.Width=1200;chat.Height=800;Pump();
            var draft=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);
            Check(draft.IsDraft&&draft.ProjectId==ProjectCatalogStore.UnassignedProjectId,"an unassigned Work draft exposes the picker without registering a conversation");

            var sidebar=All<ProjectSidebar>(chat).Single();
            var conversation=All<Button>(sidebar).Single(button=>button.Name=="WorkspaceConversation_"+first.Id);
            var conversationEdit=conversation.ContextMenu.Items.OfType<MenuItem>().Single(item=>item.Name=="EditConversationDirectory");
            Check(Equals(conversationEdit.Header,TextResources.Get("workDirectories.title")),"the conversation menu labels the action Work directory");
            WithDirectoryDialog<WorkConversationDirectoryDialog>(()=>conversationEdit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)),dialog=>
            {
                var choices=All<ComboBox>(dialog).Single(box=>box.Name=="SavedWorkDirectories");
                Check(choices.Items.Contains(primary)&&choices.Items.Contains(second),"the conversation editor offers both project roots");
                choices.SelectedItem=second;
                CaptureDirectories(dialog,"conversation-work-directory");
                Click(All<Button>(dialog).Single(button=>button.Name=="SaveWorkDirectory"));
            });
            var saved=pet.ProjectStore.Load().Projects.Single(item=>item.Id==project.Id);
            Check(saved.Conversations.Single(item=>item.Id==first.Id).WorkDirectory==second&&
                String.IsNullOrEmpty(saved.Conversations.Single(item=>item.Id==sibling.Id).WorkDirectory)&&
                ProjectCatalogStore.WorkDirectories(saved).SequenceEqual(new[]{primary,second}),
                "saving the conversation directory leaves its sibling and project roots untouched");

            Click(All<Button>(chat).Single(button=>button.Name=="ConversationProjectPicker"));
            var select=PopupButtons("SelectConversationProject").Single(button=>Equals(button.Tag,project.Id));
            var popupEdit=((DockPanel)select.Parent).Children.OfType<Button>().Single(button=>button.Name=="EditPickerProjectDirectories");
            Check(Equals(popupEdit.Content,TextResources.Get("workDirectories.edit")),"the draft project row offers Edit next to project selection");
            WithDirectoryDialog<NewProjectDialog>(()=>Click(popupEdit),dialog=>
            {
                var folders=All<WorkDirectoryList>(dialog).Single();
                Check(folders.Directories.SequenceEqual(new[]{primary,second}),"the draft picker opens the same project directory editor");
                folders.AddDirectory(third);
                Click(All<Button>(dialog).Single(button=>button.Name=="CreateProject"));
            });
            saved=pet.ProjectStore.Load().Projects.Single(item=>item.Id==project.Id);
            Check(ProjectCatalogStore.WorkDirectories(saved).SequenceEqual(new[]{primary,second,third})&&
                draft.ProjectId==ProjectCatalogStore.UnassignedProjectId&&draft.IsDraft,
                "editing a project in the picker adds the directory while keeping the draft unassigned");

            Click(All<Button>(chat).Single(button=>button.Name=="ConversationProjectPicker"));
            var noProjectEdit=PopupButtons("EditNoProjectWorkDirectory").Single();
            Check(Equals(noProjectEdit.Content,TextResources.Get("workDirectories.edit")),"No project offers Edit in the draft picker");
            WithDirectoryDialog<WorkConversationDirectoryDialog>(()=>Click(noProjectEdit),dialog=>
            {
                Check(dialog.Name=="EditDefaultWorkDirectory","No project opens the global default directory editor");
                All<WorkDirectoryList>(dialog).Single().AddDirectory(defaultFolder);
                CaptureDirectories(dialog,"default-work-directory");
                Click(All<Button>(dialog).Single(button=>button.Name=="SaveWorkDirectory"));
            });
            Check(pet.Settings.AgentWorkspace==defaultFolder&&pet.Store.Load().AgentWorkspace==defaultFolder&&
                String.IsNullOrEmpty(draft.Definition.WorkDirectory)&&draft.IsDraft&&
                !ProjectCatalogStore.AllConversations(pet.ProjectStore.Load()).Any(item=>item.Id==draft.Id),
                "No project changes the saved default without creating a conversation override or record");

            sidebar=All<ProjectSidebar>(chat).Single();
            var parentProject=All<Button>(sidebar).Single(button=>Equals(button.Tag,project.Id)&&button.Name.StartsWith("WorkspaceProject",StringComparison.Ordinal));
            var projectEdit=parentProject.ContextMenu.Items.OfType<MenuItem>().Single(item=>item.Name=="EditProjectDirectories");
            Check(Equals(projectEdit.Header,TextResources.Get("workDirectories.edit")),"the project menu offers Edit");
            WithDirectoryDialog<NewProjectDialog>(()=>projectEdit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)),dialog=>
            {
                var folders=All<WorkDirectoryList>(dialog).Single();
                var makePrimary=All<Button>(folders).Single(button=>button.Name=="SetPrimaryWorkDirectory"&&
                    All<TextBlock>((DockPanel)button.Parent).Any(text=>text.Text==third));
                Click(makePrimary);
                Check(dialog.Workspace==third,"the visible default-directory control moves the selected folder to first place");
                CaptureDirectories(dialog,"project-work-directories");
                Click(All<Button>(dialog).Single(button=>button.Name=="CreateProject"));
            });
            saved=pet.ProjectStore.Load().Projects.Single(item=>item.Id==project.Id);
            Check(ProjectCatalogStore.WorkDirectories(saved).SequenceEqual(new[]{third,primary,second})&&
                saved.Conversations.Single(item=>item.Id==first.Id).WorkDirectory==second&&pet.Settings.AgentWorkspace==defaultFolder,
                "changing the project default preserves explicit conversation directories and the global default");
        }
        static void PublishPlan(ConversationSession session, ChatMessage plan)
        {
            var subscribers=(Action<ChatMessage>)typeof(ConversationSession).GetField("MessageUpdated",hidden).GetValue(session);
            if(subscribers!=null)subscribers(plan);
            Pump();
        }
        static ChatMessage FinishPlan(ConversationSession session, string text, AgentTaskState task=null)
        {
            ChatMessage user;
            var message=session.History.BeginTurn("Fixture plan request","text",out user);
            if(task!=null)
            {
                var tasks=(Dictionary<string,AgentTaskState>)typeof(ConversationSession).GetField("agentTasks",hidden).GetValue(session);
                tasks[session.PersonaId]=task;
                session.History.LinkAgentTask(message.Id,task.Id);
            }
            var plan=session.History.Update(message.Id,text,"complete",null,0,null,null,true);
            PublishPlan(session,plan);
            return plan;
        }
        static void ClickPlanOffer(ChatWindow chat, string button)
        {
            All<Button>(chat).Single(item=>item.Name==button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static QueuedMessage QueueAndInspectPlan(ChatWindow chat, ConversationWorkspace workspace)
        {
            var previousContext=SynchronizationContext.Current;
            try
            {
                // Hold dispatcher-bound queue delivery until the saved request has been inspected.
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                ClickPlanOffer(chat,"AcceptPlanExecution");
                workspace.Queue.Hold();
                ClickPlanOffer(chat,"AcceptPlanExecution");
                var entry=workspace.Queue.Items.Single();
                workspace.Queue.Remove(entry.Id);
                return entry;
            }
            finally { SynchronizationContext.SetSynchronizationContext(previousContext); }
        }
        static void VerifyDeepSeekWebDefaults(PetWindow pet)
        {
            var web=pet.CreateDraftConversation(null,false,independent:true);
            Check(web.UsesDeepSeekWeb&&!pet.DeepSeekWeb.Connected,"an unconfigured ordinary draft defaults to Web without requiring sign-in");
            pet.PrepareConversationSubmission(web);pet.FinishConversationSubmission(web);
            Check(!pet.CreateDraftConversation(null,true,independent:true).UsesDeepSeekWeb,"Work does not default to the website");

            var quick=OpenQuick(pet);
            try
            {
                var quickWorkspace=(ConversationWorkspace)typeof(PetWindow).GetField("quickWorkspace",hidden).GetValue(pet);
                Check(quickWorkspace.UsesDeepSeekWeb&&!pet.Settings.QuickChatUsesDeepSeekWeb,
                    "quick starts on Web without saving an explicit quick preference");
            }
            finally {quick.Close();Pump();}

            pet.Settings.EnsureTextProviders();
            var provider=new TextProviderSettings{Name="Inactive fixture",Connection=new ConnectionSettings{
                BaseUrl="http://127.0.0.1:1",Protocol="openai",Model="local-fixture"}};
            provider.Models.Add("local-fixture");
            pet.Settings.TextProviders.Add(provider);
            pet.SaveSettings();
            Check(pet.CreateDraftConversation(null,false,independent:true).UsesDeepSeekWeb,
                "a model in a provider catalog does not change the default until that model is current");

            Check(pet.Settings.SelectTextModel(provider.Id,"local-fixture"),"the fixture makes its keyless local text model current");
            pet.SaveSettings();
            Check(!pet.CreateDraftConversation(null,false,independent:true).UsesDeepSeekWeb,"an ordinary draft keeps a configured current route");
            Check(pet.ProjectStore.Load().UnassignedConversations.Single(c=>c.Id==web.Id).UseDeepSeekWeb,
                "making another model current does not alter the saved conversation's route");
            quick=OpenQuick(pet);
            try
            {
                var quickWorkspace=(ConversationWorkspace)typeof(PetWindow).GetField("quickWorkspace",hidden).GetValue(pet);
                Check(!quickWorkspace.UsesDeepSeekWeb,"a quick draft without a Web preference keeps the current route");
            }
            finally {quick.Close();Pump();}

            pet.Settings.QuickChatUsesDeepSeekWeb=true;
            quick=OpenQuick(pet);
            try
            {
                var quickWorkspace=(ConversationWorkspace)typeof(PetWindow).GetField("quickWorkspace",hidden).GetValue(pet);
                Check(quickWorkspace.UsesDeepSeekWeb,"an explicit quick Web preference is retained when a model is current");
            }
            finally {quick.Close();Pump();}
        }

        static void VerifyDeepSeekWebVoiceAvailability(PetWindow pet)
        {
            var chat=Open(pet);
            var quick=OpenQuick(pet);
            try
            {
                var hosts=new Window[]{chat,quick};
                var composers=hosts.Select(window=>All<ConversationComposer>(window).Single()).ToArray();
                var microphones=hosts.Select(window=>All<Button>(window).Single(button=>button.Name=="VoiceRecord")).ToArray();
                var actions=hosts.Select(window=>All<Button>(window).Single(button=>button.Name==(window==chat?"SendMessage":"SendQuickMessage"))).ToArray();
                Check(hosts.All(window=>All<TextBlock>(window).Single(label=>label.Name=="CurrentTextModel").Text==TextResources.Get("deepSeekWeb.name")),
                    "both windows exercise the DeepSeek Web route");
                Check(microphones.All(button=>!button.IsEnabled) && actions.All(button=>!button.IsEnabled),
                    "unconfigured STT and Live are disabled in both windows");

                pet.Settings.Transcription=new ConnectionSettings{BaseUrl="http://127.0.0.1:1/v1",Model="asr-fixture"};
                foreach(var composer in composers)composer.RefreshModels();
                Check(microphones.All(button=>button.IsEnabled) && actions.All(button=>!button.IsEnabled),
                    "configured STT enables both microphones independently of Live");

                pet.Settings.Live=new ConnectionSettings{BaseUrl="ws://127.0.0.1:1/live",Model="live-fixture"};
                pet.Settings.Transcription=new ConnectionSettings();
                foreach(var composer in composers)composer.RefreshModels();
                Check(microphones.All(button=>!button.IsEnabled) && actions.All(button=>button.IsEnabled && (string)button.Tag=="live"),
                    "configured Live is the empty-composer action even without STT");
                foreach(var host in hosts)
                    All<MarkdownEditor>(host).Single(editor=>editor.Name==(host==chat?"MessageInput":"QuickMessageInput")).Text="typed web message";
                Check(actions.All(button=>button.IsEnabled && (string)button.Tag=="send"),"typed DeepSeek Web drafts still use Send");
            }
            finally{quick.Close();Pump();}
        }

        static void VerifyDeepSeekWebMenu(PetWindow pet)
        {
            var chat=Open(pet);
            var input=All<MarkdownEditor>(chat).Single(editor=>editor.Name=="MessageInput");
            input.Text="The model selector preserves this draft";
            SelectFirstDeepSeekModel(chat);
            Check(input.Text=="The model selector preserves this draft"&&!pet.DeepSeekWeb.Connected,"selection keeps the draft and does not sign in");
            var webWorkspace=pet.Workspaces.OpenWorkspaces.Single(workspace=>workspace.Id==chat.ConversationId);
            ChatMessage prompt;
            var reply=webWorkspace.Session.History.BeginTurn("web thread", "text",out prompt);
            webWorkspace.Session.History.Update(reply.Id,"existing web reply","complete");
            pet.Settings.EnsureTextProviders();
            var provider=pet.Settings.TextProviders.First();
            provider.Models.Add("fixture-api-route");
            pet.SaveSettings();
            var apiPicker=All<Button>(chat).Single(b=>b.Name=="TextModelPicker");
            var apiMenu=ModelMenu(apiPicker);
            var api=apiMenu.Items.OfType<MenuItem>().Single(item=>Equals(item.Tag,provider.Id+"/fixture-api-route"));
            WithDirectoryDialog<PermissionChangeDialog>(()=>api.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)),
                dialog=>Click(All<Button>(dialog).Single(b=>b.Name=="ConfirmPermissionChange")));
            apiMenu.IsOpen=false;apiPicker.ContextMenu.IsOpen=false;
            WaitForWebFixture(()=>chat.ConversationId!=webWorkspace.Id,"switching a web conversation to API opens a fresh ordinary draft");
            var apiWorkspace=pet.Workspaces.OpenWorkspaces.Single(workspace=>workspace.Id==chat.ConversationId);
            Check(!apiWorkspace.UsesDeepSeekWeb&&apiWorkspace.Session.InputDraft=="The model selector preserves this draft"&&
                webWorkspace.Session.History.Messages.Any(message=>message.Content=="existing web reply"),
                "source switching keeps drafts and previous messages with the appropriate conversation");
            var quick=OpenQuick(pet);
            SelectFirstDeepSeekModel(quick);
            Check(new SettingsStore(Path.Combine(pet.Store.DirectoryPath,"settings.json")).Load().QuickChatUsesDeepSeekWeb,
                "quick chat persists its own preferred route");
            quick.Close();Pump();
            quick=OpenQuick(pet);
            try
            {
                var picker=All<Button>(quick).Single(b=>b.Name=="TextModelPicker");
                var quickMenu=ModelMenu(picker);var first=(MenuItem)quickMenu.Items[0];
                Check(first.Name=="SelectDeepSeekWebModel"&&first.IsChecked,"reopened quick chat starts on its last selected route");
                quickMenu.IsOpen=false;picker.ContextMenu.IsOpen=false;
                var oldQuick=(ConversationWorkspace)typeof(PetWindow).GetField("quickWorkspace",hidden).GetValue(pet);
                All<MarkdownEditor>(quick).Single(editor=>editor.Name=="QuickMessageInput").Text="draft carried to ordinary chat";
                Click(All<Button>(quick).Single(button=>button.Name=="ExpandChat"));
                WaitForWebFixture(()=>chat.ConversationId==oldQuick.Id&&!quick.IsVisible,"expanding reuses the current quick workspace");
                Check(All<MarkdownEditor>(chat).Single(editor=>editor.Name=="MessageInput").Text=="draft carried to ordinary chat",
                    "expanding quick web chat keeps its draft");
                quick=OpenQuick(pet);
                var newQuick=(ConversationWorkspace)typeof(PetWindow).GetField("quickWorkspace",hidden).GetValue(pet);
                Check(newQuick.Id!=oldQuick.Id&&newQuick.UsesDeepSeekWeb&&chat.ConversationId==oldQuick.Id,
                    "quick chat opens a new web topic after expanding the previous one");
            }
            finally {if(quick.IsLoaded)quick.Close();Pump();}
            Mode(chat,true);chat.Activate();Pump();
            var workPicker=All<Button>(chat).Single(b=>b.Name=="TextModelPicker");
            var workMenu=ModelMenu(workPicker);
            Check(!workMenu.Items.OfType<MenuItem>().Any(item=>item.Name=="SelectDeepSeekWebModel"),"the work model menu excludes DeepSeek Web");
            workMenu.IsOpen=false;workPicker.ContextMenu.IsOpen=false;
        }

        static void VerifyDeepSeekWebDisabled(PetWindow pet)
        {
            Check(pet.Settings.DeepSeekWebEnabled,"DeepSeek Web defaults on");
            var chat=Open(pet);
            SelectFirstDeepSeekModel(chat);
            var existing=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);
            existing.Session.InputDraft="Keep this draft";
            pet.Settings.QuickChatUsesDeepSeekWeb=true;
            pet.Settings.DeepSeekWebEnabled=false;
            Check(!pet.CreateDraftConversation(null,false,independent:true).UsesDeepSeekWeb,
                "new ordinary drafts skip the disabled web route");
            var quick=OpenQuick(pet);
            try
            {
                var next=(ConversationWorkspace)typeof(PetWindow).GetField("quickWorkspace",hidden).GetValue(pet);
                Check(!next.UsesDeepSeekWeb&&pet.Settings.QuickChatUsesDeepSeekWeb,
                    "new quick drafts skip the disabled web route and preserve the saved preference");
                foreach(var window in new Window[]{chat,quick})
                {
                    var picker=All<Button>(window).Single(b=>b.Name=="TextModelPicker");
                    var menu=ModelMenu(picker);
                    Check(!menu.Items.OfType<MenuItem>().Any(item=>item.Name=="SelectDeepSeekWebModel"),
                        "the disabled web route is absent from both model menus");
                    menu.IsOpen=false;picker.ContextMenu.IsOpen=false;
                }
                Check(existing.UsesDeepSeekWeb&&existing.Session.InputDraft=="Keep this draft",
                    "a disabled web conversation keeps its source and draft");
                bool signedIn=false,submitted=false;
                try
                {
                    pet.ResumeDeepSeekWebSubmissionAsync(()=>{signedIn=true;return Task.FromResult(false);},
                        ()=>submitted=true).GetAwaiter().GetResult();
                    throw new Exception("disabled web submission must be blocked");
                }
                catch(ApiException error){Check(error.Message==TextResources.Get("deepSeekWeb.disabled"),"disabled submissions explain how to re-enable Web");}
                Check(!signedIn&&!submitted,"disabled web submission never starts login or sends");
                try
                {
                    pet.DeepSeekWeb.SendAsync(null,null,"disabled message",null,CancellationToken.None).GetAwaiter().GetResult();
                    throw new Exception("direct sends must respect the web setting");
                }
                catch(ApiException error){Check(error.Message==TextResources.Get("deepSeekWeb.disabled"),"direct sends respect the web setting");}
            }
            finally {quick.Close();Pump();}
            pet.Settings.DeepSeekWebEnabled=true;
            SelectFirstDeepSeekModel(chat);
        }

        static void SelectFirstDeepSeekModel(Window window)
        {
            var picker=All<Button>(window).Single(b=>b.Name=="TextModelPicker");
            var menu=ModelMenu(picker);
            var first=menu.Items[0] as MenuItem;
            Check(first!=null&&first.Name=="SelectDeepSeekWebModel"&&first.IsEnabled,"signed-out DeepSeek Web is the absolute first selectable model");
            first.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Pump();
            menu.IsOpen=false;picker.ContextMenu.IsOpen=false;
        }
        static ContextMenu ModelMenu(Button picker)
        {
            Click(picker);
            var panel=picker.ContextMenu.Items.OfType<StackPanel>().SingleOrDefault();
            var modelButton=panel==null?null:All<Button>(panel).SingleOrDefault(b=>b.Name=="ThinkingStrengthModelPicker");
            if(modelButton==null)return picker.ContextMenu;
            var menu=(ContextMenu)modelButton.Tag;
            if(!menu.IsOpen)Click(modelButton);
            return menu;
        }

        static QuickChatWindow OpenQuick(PetWindow pet)
        {
            pet.ShowQuickChat();Pump();return Application.Current.Windows.OfType<QuickChatWindow>().Single();
        }

        static void VerifyDeepSeekWebSubmission(PetWindow pet)
        {
            var context=SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var first=pet.CreateDraftConversation(null,false,independent:true);
            var second=pet.CreateDraftConversation(null,false,independent:true);
            var failed=pet.CreateDraftConversation(null,false,independent:true);
            var sent=new ConcurrentQueue<string>();
            foreach(var workspace in new[]{first,second})
            {
                workspace.Definition.UseDeepSeekWeb=true;
                workspace.Session.ConfigureDeepSeekWeb(()=>workspace.UsesDeepSeekWeb,(turn,update,cancellation)=>
                {sent.Enqueue(turn.Text);return Task.FromResult("fixture reply");});
            }
            var logins=new Queue<TaskCompletionSource<bool>>();
            Func<Window,Task<bool>> signIn=owner=>{var login=new TaskCompletionSource<bool>();logins.Enqueue(login);return login.Task;};
            var firstInput=new MarkdownEditor();
            var secondInput=new MarkdownEditor();
            var host=new Window{Width=600,Height=300};
            var other=new Window{Width=600,Height=300};
            var source=new ConversationComposer(pet,host,firstInput,new Button(),new TextBlock(),false,false,first.Session,first.Queue,signIn);
            var competitor=new ConversationComposer(pet,other,secondInput,new Button(),new TextBlock(),true,true,second.Session,second.Queue,signIn);
            host.Content=source;other.Content=competitor;
            try
            {
                failed.Definition.UseDeepSeekWeb=true;
                failed.Session.ConfigureDeepSeekWeb(()=>true,(turn,update,cancellation)=>
                    Task.FromException<string>(new ApiException("Simulated unconfirmed web turn")));
                failed.Queue.Enqueue("Leave this failed message for manual retry",conversationOnly:true);
                WaitForWebFixture(()=>failed.Queue.HasPending&&failed.Queue.IsPaused&&!failed.Queue.IsRunning,
                    "a failed web submission stays paused for manual retry");
                host.Show();host.Activate();Pump();
                var send=All<Button>(host).Single(b=>b.Name=="SendMessage");
                firstInput.Text="first explicit message";
                Click(send);Click(send);
                Check(logins.Count==1&&sent.IsEmpty&&!send.IsEnabled&&firstInput.Text=="first explicit message",
                    "clicking send locks the action immediately and preserves the draft during login");
                other.Show();other.Activate();Pump();
                secondInput.Text="competitor stays a draft";
                Click(All<Button>(other).Single(b=>b.Name=="SendQuickMessage"));
                Check(logins.Count==1&&secondInput.Text=="competitor stays a draft","the second composer cannot reserve the same login");
                logins.Dequeue().SetResult(true);
                WaitForWebFixture(()=>sent.Count==1&&!first.Queue.IsRunning,"the original submission resumes after login");
                Check(sent.Single()=="first explicit message"&&firstInput.Text==""&&failed.Queue.HasPending,
                    "login submits the original text exactly once without replaying another conversation's paused retry");
                var assistant=first.Session.History.Messages.Last(message=>message.Role=="assistant");
                var webReply=new ChatMessageView(assistant,source,pet,host,first.Session,first.Queue);
                var webMenu=All<Button>(webReply).Single(button=>button.Name=="MoreReply").ContextMenu;
                var apiReply=new ChatMessageView(assistant,source,pet,host,pet.Conversation,pet.InputQueue);
                var apiMenu=All<Button>(apiReply).Single(button=>button.Name=="MoreReply").ContextMenu;
                Check(!webMenu.Items.OfType<MenuItem>().Any(item=>item.Name=="RegenerateReply") &&
                    apiMenu.Items.OfType<MenuItem>().Any(item=>item.Name=="RegenerateReply"),
                    "regeneration is offered only for the API conversation");

                firstInput.Text="canceled draft";
                firstInput.Focus();
                firstInput.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(host),Environment.TickCount,Key.Enter)
                    {RoutedEvent=Keyboard.PreviewKeyDownEvent});
                firstInput.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(host),Environment.TickCount,Key.Enter)
                    {RoutedEvent=Keyboard.PreviewKeyUpEvent});
                Check(logins.Count==1&&!send.IsEnabled&&firstInput.Text=="canceled draft",
                    "Enter takes the same immediate login path as clicking send");
                logins.Dequeue().SetResult(false);Pump();
                Check(firstInput.Text=="canceled draft"&&sent.Count==1&&send.IsEnabled,
                    "cancel preserves the draft and reenables send");
                Click(send);firstInput.Text="an active draft edit";firstInput.Text="canceled draft";
                logins.Dequeue().SetResult(true);Pump();
                Check(firstInput.Text=="canceled draft"&&sent.Count==1,"editing and restoring a draft cancels automatic submission");

                Click(send);pet.Settings.DeepSeekWebEnabled=false;logins.Dequeue().SetResult(true);Pump();
                Check(firstInput.Text=="canceled draft"&&sent.Count==1,"disabling Web during login cancels automatic submission");
                pet.Settings.DeepSeekWebEnabled=true;
                Click(send);host.Close();logins.Dequeue().SetResult(true);Pump();
                Check(first.Session.InputDraft=="canceled draft"&&sent.Count==1,"closing the original composer cancels automatic submission");
            }
            finally {if(host.IsLoaded)host.Close();if(other.IsLoaded)other.Close();SynchronizationContext.SetSynchronizationContext(context);}
        }

        static void WaitForWebFixture(Func<bool> done,string message)
        {
            var deadline=DateTime.UtcNow.AddSeconds(6);
            while(!done()&&DateTime.UtcNow<deadline){Pump();Thread.Sleep(5);}
            Check(done(),message);
        }

        static void VerifyDeepSeekWebConnectionProgress(PetWindow pet)
        {
            var owner=new Window { Width=600,Height=300,ShowInTaskbar=false };
            owner.Show();
            try
            {
                int cancellations=0;
                var progress=new DeepSeekWebAccount.SignInProgress(owner,()=>cancellations++);
                progress.Show();Pump();
                Check(progress.IsVisible&&progress.Topmost&&!progress.ShowActivated&&ReferenceEquals(progress.Owner,owner)&&
                    All<ProgressBar>(progress).Single().IsIndeterminate,"first connection displays owner-centered animated progress without activation");
                progress.Dismiss();Pump();
                Check(!progress.IsVisible&&cancellations==0,"handoff closes progress without cancelling sign-in");
                var canceled=new DeepSeekWebAccount.SignInProgress(owner,()=>cancellations++);
                canceled.Show();canceled.Close();Pump();
                Check(!canceled.IsVisible&&cancellations==1,"dismissing the start-up window cancels sign-in");
            }
            finally{owner.Close();}
        }

        static void CheckDeepSeekWebProfileRotation(bool interruptedDisconnect)
        {
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"deepseek-rotation-"+Guid.NewGuid().ToString("N"));
            string previous=Guid.NewGuid().ToString("N");
            string previousMapping=Guid.NewGuid().ToString("N");
            string profile=Path.Combine(root,"profile-"+previous);
            Directory.CreateDirectory(profile);
            File.WriteAllText(Path.Combine(root,"profile-id"),previous);
            File.WriteAllText(Path.Combine(root,"mapping-id"),previousMapping);
            if(interruptedDisconnect)File.WriteAllText(Path.Combine(root,"retiring-profile-id"),previous);
            string locked=Path.Combine(profile,"webview-lock");
            File.WriteAllText(locked,"held by the old browser");
            using(var account=new DeepSeekWebAccount(root))
            {
                typeof(DeepSeekWebAccount).GetField("root",hidden).SetValue(account,root);
                var owner=new Window{Width=300,Height=220,ShowInTaskbar=false};
                owner.Show();
                TaskCompletionSource<bool> cleanupCompleting=null;
                try
                {
                    using(var lease=new FileStream(locked,FileMode.Open,FileAccess.Read,FileShare.Read))
                    {
                        if(!interruptedDisconnect)
                        {
                            var disconnect=account.DisconnectAsync();
                            WaitForWebFixture(()=>disconnect.IsCompleted,"disconnect completes while the old browser still owns a file");
                            disconnect.GetAwaiter().GetResult();
                        }
                        CancelDeepSeekWebReconnection(account,owner);
                        Check(File.ReadAllText(Path.Combine(root,"profile-id"))!=previous && File.Exists(locked),
                            "the login prompt can open with a new profile while the retired profile is locked");
                        Check(!File.Exists(Path.Combine(root,"mapping-id"))&&!File.Exists(Path.Combine(root,"retiring-profile-id")),
                            "old website topics and the interrupted disconnect cannot block the new login");
                        bool rejected=false;
                        try{account.RequireCurrentTopicProfile(previousMapping);}
                        catch(ApiException error){rejected=error.Message==TextResources.Get("deepSeekWeb.newTopic");}
                        Check(rejected,"a conversation bound to the previous login must start a fresh website topic");
                        if(interruptedDisconnect)
                        {
                            var cleanupField=typeof(DeepSeekWebAccount).GetField("retiredProfileCleanup",hidden);
                            var cleanup=(Task)cleanupField.GetValue(account);
                            WaitForWebFixture(()=>cleanup.IsCompleted,"the first cleanup exhausts its retries while the retired profile is locked");
                            // Let the next sign-in request cleanup before the previous task reports completion.
                            cleanupCompleting=new TaskCompletionSource<bool>();
                            cleanupField.SetValue(account,cleanupCompleting.Task);
                        }
                    }
                    string active=Path.Combine(root,"profile-"+File.ReadAllText(Path.Combine(root,"profile-id")));
                    Directory.CreateDirectory(active);
                    CancelDeepSeekWebReconnection(account,owner);
                    if(cleanupCompleting!=null)cleanupCompleting.SetResult(true);
                    WaitForWebFixture(()=>!Directory.Exists(profile),"a later login reclaims the unlocked retired profile");
                    Check(Directory.Exists(active),"cleanup preserves the active browser profile");
                }
                finally{if(cleanupCompleting!=null)cleanupCompleting.TrySetResult(true);owner.Close();}
            }
        }

        static void CancelDeepSeekWebReconnection(DeepSeekWebAccount account,Window owner)
        {
            var signIn=account.EnsureSignedInAsync(owner);
            var progress=Application.Current.Windows.OfType<DeepSeekWebAccount.SignInProgress>().Single();
            progress.Close();
            WaitForWebFixture(()=>signIn.IsCompleted,"closing reconnect progress cancels before WebView starts");
            Check(!signIn.GetAwaiter().GetResult(),"canceling reconnect reports no successful authorization");
        }

        [STAThread]public static int Main(string[] args)
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            if(args.Contains("--deepseek-web-menu"))
            {
                Run("new Chat and Quick Chat use Web only when no other model is current",VerifyDeepSeekWebDefaults,false);
                Run("DeepSeek Web is the first model in ordinary and quick chat",VerifyDeepSeekWebMenu,false);
                Run("DeepSeek Web exposes independent voice input and Live controls",VerifyDeepSeekWebVoiceAvailability,false);
                Run("DeepSeek Web opt-out hides the first model and protects web drafts",VerifyDeepSeekWebDisabled,false);
                Run("DeepSeek Web resumes a login-gated draft only while still safe",VerifyDeepSeekWebSubmission,false);
                Run("DeepSeek Web displays and dismisses first connection progress",VerifyDeepSeekWebConnectionProgress,false);
                Run("DeepSeek Web can reconnect after disconnecting a locked profile",_=>CheckDeepSeekWebProfileRotation(false),false);
                Run("DeepSeek Web repairs a previously interrupted disconnect",_=>CheckDeepSeekWebProfileRotation(true),false);
                app.Shutdown();return failed==0?0:1;
            }
            if(args.Contains("--project-picker-appearance-only"))
            {
                Run("project picker distinguishes an assigned project from unassigned states",VerifyProjectPickerAppearance,true);
                app.Shutdown();return failed==0?0:1;
            }
            Run("new Chat and Quick Chat use Web only when no other model is current",VerifyDeepSeekWebDefaults,false);
            Run("DeepSeek Web is the first model in ordinary and quick chat",VerifyDeepSeekWebMenu,false);
            Run("DeepSeek Web exposes independent voice input and Live controls",VerifyDeepSeekWebVoiceAvailability,false);
            Run("DeepSeek Web opt-out hides the first model and protects web drafts",VerifyDeepSeekWebDisabled,false);
            Run("DeepSeek Web resumes a login-gated draft only while still safe",VerifyDeepSeekWebSubmission,false);
            Run("DeepSeek Web displays and dismisses first connection progress",VerifyDeepSeekWebConnectionProgress,false);
            Run("DeepSeek Web can reconnect after disconnecting a locked profile",_=>CheckDeepSeekWebProfileRotation(false),false);
            Run("DeepSeek Web repairs a previously interrupted disconnect",_=>CheckDeepSeekWebProfileRotation(true),false);
            Run("project picker distinguishes an assigned project from unassigned states",VerifyProjectPickerAppearance,true);
            Run("Work directory edits preserve the scope of sidebar and draft picker actions",VerifyWorkDirectoryEntries,true);
            if(args.Contains("--work-directories-only")){app.Shutdown();return failed==0?0:1;}
            Run("full window personal draft is registered outside the quick section",delegate(PetWindow pet){var draft=pet.CreateDraftConversation(null,false);Check(draft.ProjectId==ProjectCatalogStore.UnassignedProjectId&&draft.Definition.Mode=="chat","full window draft uses quick owner");pet.PrepareConversationSubmission(draft);pet.FinishConversationSubmission(draft);Check(pet.Projects.UnassignedConversations.Any(c=>c.Id==draft.Id)&&!pet.Projects.QuickConversations.Any(c=>c.Id==draft.Id),"submitted full window chat was saved as quick chat");},false);
            Run("quick window registers only in the quick section on submission",delegate(PetWindow pet){pet.ShowQuickChat();Pump();var draft=(ConversationWorkspace)typeof(PetWindow).GetField("quickWorkspace",hidden).GetValue(pet);Check(draft.IsDraft&&draft.Definition.Mode=="quick"&&pet.Projects.QuickConversations.Count==0,"opening quick chat registered an empty record");pet.PrepareConversationSubmission(draft);pet.FinishConversationSubmission(draft);Check(pet.Projects.QuickConversations.Count==1&&pet.Projects.QuickConversations[0].Mode=="quick"&&!pet.Projects.UnassignedConversations.Any(),"submitted quick window did not use a quick record");foreach(var quick in Application.Current.Windows.OfType<QuickChatWindow>().ToArray())quick.Close();},false);
            Run("chat section plus creates a draft in that section",delegate(PetWindow pet){var chat=Open(pet);var sidebar=All<ProjectSidebar>(chat).Single();var section=sidebar.CreateSection("生活");All<Button>(sidebar).Single(b=>b.Name=="NewChatInSection_"+section.Id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();var draft=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);Check(draft.IsDraft&&draft.Definition.Mode=="chat"&&draft.Definition.SectionId==section.Id&&draft.ProjectId==ProjectCatalogStore.UnassignedProjectId,"chat plus did not create a draft under its section");pet.PrepareConversationSubmission(draft);pet.FinishConversationSubmission(draft);Check(pet.ProjectStore.Load().UnassignedConversations.Single(c=>c.Id==draft.Id).SectionId==section.Id,"submitted chat lost the chosen section");},false);
            Run("first full-window open in work mode exposes project selection",delegate(PetWindow pet){var chat=Open(pet);Check(Picker(chat),"initial work window has no enabled project picker");Check(chat.CanChooseProject,"initial work window cannot choose project");Check(!String.IsNullOrEmpty(chat.ConversationId),"initial open did not create a draft workspace");Check(!ProjectCatalogStore.AllConversations(pet.Projects).Any(),"opening an empty window saved a conversation");},true);
            Run("first full-window open in chat mode hides project selection",delegate(PetWindow pet){var chat=Open(pet);Check(!All<Button>(chat).Any(b=>b.Name=="ConversationProjectPicker"),"chat mode exposes project selection");Check(!chat.CanChooseProject,"chat mode allows programmatic project selection");},false);
            Run("the timeline is restricted to Work mode",delegate(PetWindow pet)
            {
                var chat=Open(pet);
                var rail=All<WorkTaskStatus>(chat).Single();
                Check(!rail.IsVisible,"an empty Work conversation hides the timeline");
                var workspace=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);
                var history=workspace.Session.History;
                ChatMessage prompt;
                var reply=history.BeginTurn("Timeline fixture request","text",out prompt);
                history.LinkAgentTask(reply.Id,"timeline-fixture");
                history.Update(reply.Id,"Timeline fixture result","complete");
                chat.ReloadHistory();Pump();
                Check(rail.IsVisible&&rail.VisibleTaskCount==1,"a Work conversation with task context exposes one marker");
                Mode(chat,false);
                Check(!rail.IsVisible,"Chat hides the timeline");
                Mode(chat,true);
                Check(rail.IsVisible&&rail.VisibleTaskCount==1,"Work restores the marker for its task");
            },true);
            Run("chat model picker offers the saved ChatGPT subscription", delegate(PetWindow pet)
            {
                var provider=new TextProviderSettings { Name="Codex", BrandId="codex",
                    Connection=new ConnectionSettings { Protocol="codex-oauth", OAuthRegistrationId=new string('a',64), Model="subscription" } };
                const string subscriptionModel="gpt-6.1-sol";
                provider.Models.Add(subscriptionModel);
                pet.Settings.TextProviders.Add(provider);
                var chat=Open(pet);
                var workspace=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);
                var composer=(ConversationComposer)typeof(ChatWindow).GetField("composer",hidden).GetValue(chat);
                typeof(ConversationComposer).GetMethod("OpenModels",hidden).Invoke(composer,null);
                var menu=(ContextMenu)typeof(ConversationComposer).GetField("modelMenu",hidden).GetValue(composer);
                var item=menu.Items.OfType<MenuItem>().Single(model=>Equals(model.Tag,provider.Id+"/"+subscriptionModel));
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.IsOpen=false;
                Check(workspace.Session.SubscriptionBinding(false).ProviderId==provider.Id&&workspace.Session.SubscriptionBinding(true)==null,
                    "Chat selects the subscription without binding an Agent runtime");
                var preview=(ToolTip)All<Button>(chat).Single(button=>button.Name=="ContextUsagePreview").ToolTip;
                Check(((StackPanel)preview.Content).Children.OfType<TextBlock>().Any(block=>block.Text.Contains("500k")),
                    "the context ring immediately uses the selected subscription model's published default");
            }, false);
            Run("quick chat selects subscription models and prompts after removal", delegate(PetWindow pet)
            {
                const string model="gpt-6.1-sol";
                var provider=new TextProviderSettings { Name="Codex", BrandId="codex",
                    Connection=new ConnectionSettings { Protocol="codex-oauth", OAuthRegistrationId=new string('b',64), Model=model } };
                provider.Models.Add(model);
                pet.Settings.TextProviders.Add(provider);
                pet.ShowQuickChat();Pump();
                var quick=Application.Current.Windows.OfType<QuickChatWindow>().Single();
                try
                {
                    var workspace=(ConversationWorkspace)typeof(PetWindow).GetField("quickWorkspace",hidden).GetValue(pet);
                    var composer=(ConversationComposer)typeof(QuickChatWindow).GetField("composer",hidden).GetValue(quick);
                    typeof(ConversationComposer).GetMethod("OpenModels",hidden).Invoke(composer,null);
                    var menu=(ContextMenu)typeof(ConversationComposer).GetField("modelMenu",hidden).GetValue(composer);
                    var item=menu.Items.OfType<MenuItem>().Single(option=>Equals(option.Tag,provider.Id+"/"+model));
                    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    menu.IsOpen=false;Pump();
                    Check(!workspace.EffectiveSettings().AgentEnabled&&workspace.Session.SubscriptionBinding(false).Model==model&&
                        workspace.Session.SubscriptionBinding(true)==null,"quick chat uses the ordinary subscription route even with Work as the global default");
                    workspace.Session.ValidateTextRoute(workspace.EffectiveSettings());
                    Check(All<TextBlock>(quick).Single(block=>block.Name=="CurrentTextModel").Text.Contains(model),
                        "the quick picker shows the selected subscription immediately");
                    pet.Settings.TextProviders.Remove(provider);
                    quick.RefreshPersona();Pump();
                    var placeholder=TextResources.Get("conversation.modelPicker.choose");
                    Check(All<TextBlock>(quick).Single(block=>block.Name=="CurrentTextModel").Text==placeholder,
                        "a removed subscription displays the choose-model placeholder");
                    bool rejected=false;
                    try { workspace.Session.ValidateTextRoute(workspace.EffectiveSettings()); }
                    catch(ApiException e) { rejected=e.Message==placeholder; }
                    Check(rejected,"a removed subscription asks for a new model before routing the next request");
                }
                finally { quick.Close();Pump(); }
            }, true);
            Run("unassigned work creates durable date-named folders and keeps the no-project caption", delegate(PetWindow pet)
            {
                string root=Directory.CreateDirectory(Path.Combine(pet.Store.DirectoryPath,"default-work")).FullName;
                pet.Settings.AgentWorkspace=root;
                var chat=Open(pet);
                var first=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);
                Check(!Directory.EnumerateFileSystemEntries(root).Any(),"the draft does not create a folder before submission");
                pet.PrepareConversationSubmission(first);pet.FinishConversationSubmission(first);
                var next=pet.CreateDraftConversation(null,true);
                pet.PrepareConversationSubmission(next);pet.FinishConversationSubmission(next);
                string date=DateTime.Today.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
                string firstPath=Path.Combine(root,date);
                Check(first.EffectiveSettings().AgentWorkspace==firstPath&&Directory.Exists(firstPath)&&
                    next.EffectiveSettings().AgentWorkspace==Path.Combine(root,date+"-2"),"each new conversation owns an independent date-based directory");
                var saved=pet.ProjectStore.Load().UnassignedConversations.Single(item=>item.Id==first.Id);
                Check(saved.UnassignedWorkspace==firstPath&&first.ProjectId==ProjectCatalogStore.UnassignedProjectId&&pet.Projects.Projects.Count==0,
                    "the project catalog persists the workspace and keeps both conversations unassigned");
                chat.RefreshAppearance();Pump();
                var picker=All<Button>(chat).Single(item=>item.Name=="ConversationProjectPicker");
                Check(Equals(picker.ToolTip,firstPath)&&All<TextBlock>(picker).Any(item=>item.Text==
                    TextResources.Get("conversationProjectPicker.refreshProjectPicker.inlineText.alternativeA")),
                    "the visible caption stays No project and the folder is accessible from that control");
            }, true);
            Run("Gmail search stays local outside Work mode", delegate(PetWindow pet)
            {
                var chat = Open(pet);
                var composer = typeof(ChatWindow).GetField("composer", hidden).GetValue(chat);
                var openGmail = typeof(ConversationComposer).GetMethod("TryOpenGmailCommand", hidden);
                Check((bool)openGmail.Invoke(composer, new object[] { "/GMAIL from:sender@example.invalid" }),
                    "reserved Gmail search would fall through to the ordinary model queue");
                Check(!(bool)openGmail.Invoke(composer, new object[] { "/gmailing" }), "unrelated text was claimed as a Gmail command");
                var input = All<MarkdownEditor>(chat).Single(editor => editor.Name == "MessageInput");
                var workspace = (ConversationWorkspace)typeof(ChatWindow).GetField("workspace", hidden).GetValue(chat);
                string query = "/gmail from:sender@example.invalid";
                input.Text = query;
                typeof(ConversationComposer).GetMethod("Submit", hidden).Invoke(composer, new object[] { false });
                var force = (System.Threading.Tasks.Task)typeof(ConversationComposer).GetMethod("InterruptDraft", hidden).Invoke(composer, new object[] { true });
                Check(force.IsCompleted && input.Text == query && !workspace.Queue.HasPending && !workspace.Queue.IsRunning && workspace.Session.History.Messages.Count == 0,
                    "ordinary send and force-send kept the query in the local draft without creating a conversation turn");
            }, false);
            Run("goal and plan controls share the work composer and stay out of Chat", delegate(PetWindow pet)
            {
                var chat=Open(pet);
                var composer=(ConversationComposer)typeof(ChatWindow).GetField("composer",hidden).GetValue(chat);
                var workspace=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);
                var input=All<MarkdownEditor>(chat).Single(editor=>editor.Name=="MessageInput");
                var placeholder=ChatUi.GetComposerPlaceholder(input);
                var plus=All<Button>(chat).Single(button=>button.Name=="AddAttachment");
                plus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                var menu=plus.ContextMenu;
                var plan=menu.Items.OfType<MenuItem>().Single(item=>item.Name=="AgentPlanMode");
                plan.IsChecked=true;plan.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));menu.IsOpen=false;Pump();
                var chip=All<Button>(chat).Single(button=>button.Name=="ComposerWorkMode");
                Check(chip.IsVisible&&workspace.EffectiveSettings().AgentPlanMode&&
                    placeholder.Text==TextResources.Get("conversationComposer.workMode.planPlaceholder"),
                    "plan entry must show a mode chip and the plan prompt");
                chip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Check(!chip.IsVisible&&!workspace.EffectiveSettings().AgentPlanMode&&placeholder.Text==TextResources.Get("chatUi.composer.text"),
                    "closing plan mode restores the normal placeholder and execution settings");
                typeof(ConversationComposer).GetMethod("BuildAtItems",hidden).Invoke(composer,null);
                var items=(System.Collections.IList)typeof(ConversationComposer).GetField("triggerItems",hidden).GetValue(composer);
                var goalItem=items.Cast<object>().Single(item=>(string)item.GetType().GetProperty("Title").GetValue(item)==
                    TextResources.Get("conversationComposer.buildAtItems.title.alternativeA"));
                ((Action)goalItem.GetType().GetField("Action").GetValue(goalItem))();Pump();
                Check(chip.IsVisible&&placeholder.Text==TextResources.Get("conversationComposer.workMode.goalPlaceholder")&&
                    pet.ConversationWorkMode(workspace.Session)=="goal","the @ entry switches to goal mode and its prompt");
                input.Text="整理使用手册并给出可运行示例";
                Check((bool)typeof(ConversationComposer).GetMethod("SaveInitialComposerGoal",hidden).Invoke(composer,null)&&
                    workspace.EffectiveSettings().AgentGoal==input.Text,"the first Work goal is saved on the current conversation");
                input.Clear();Pump();
                Check(placeholder.Text==TextResources.Get("conversationComposer.workMode.goalFollowUpPlaceholder"),
                    "a saved goal changes the hint to continue pursuing it");
                Mode(chat,false);
                var personal=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);
                Check(!chip.IsVisible&&personal.EffectiveSettings().AgentGoal==""&&!personal.EffectiveSettings().AgentPlanMode&&
                    placeholder.Text==TextResources.Get("chatUi.composer.text"),"Chat cannot see or apply work modes");
                Mode(chat,true);
                Check(chip.IsVisible&&pet.ConversationGoal(workspace.Session)=="整理使用手册并给出可运行示例",
                    "returning to Work restores the same conversation goal");
                chip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Check(!chip.IsVisible&&workspace.EffectiveSettings().AgentGoal==""&&pet.ConversationGoal(workspace.Session).Length>0,
                    "closing goal mode stops applying the goal while preserving its saved text");
            }, true);
            Run("workspace goal controls pause, edit, resume and delete a saved draft goal", delegate(PetWindow pet)
            {
                var chat=Open(pet);
                var workspace=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);
                pet.SetConversationWorkMode(workspace.Session,"goal");
                pet.SetConversationGoal(workspace.Session,"Write the first draft");
                typeof(ChatWindow).GetMethod("OpenWorkspacePlanGoal",hidden).Invoke(chat,new object[]{false});
                chat.UpdateLayout();Pump();
                var area=(PreviewWorkspace)typeof(ChatWindow).GetField("filePreview",hidden).GetValue(chat);
                var pane=(WorkspacePlanGoalPane)area.Selected;
                var toggle=All<Button>(pane).Single(button=>button.Name=="PauseWorkspaceGoal");
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Check(pet.ConversationGoal(workspace.Session)=="Write the first draft"&&workspace.EffectiveSettings().AgentGoal=="",
                    "pausing hides the goal from requests but keeps the saved draft goal");

                var composer=(ConversationComposer)typeof(ChatWindow).GetField("composer",hidden).GetValue(chat);
                typeof(ConversationComposer).GetMethod("ChangeComposerWorkMode",hidden).Invoke(composer,new object[]{"plan"});Pump();
                Check(workspace.EffectiveSettings().AgentPlanMode&&
                    All<TextBlock>(pane).Any(text=>text.IsVisible&&text.Text==TextResources.Get("workspaceGoal.paused")),
                    "switching the composer to Plan keeps the outstanding goal explicitly paused");

                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
                {
                    var modal=Application.Current.Windows.OfType<Window>().Single(window=>window.Name=="EditWorkspaceGoalDialog");
                    All<TextBox>(modal).Single(field=>field.Name=="WorkspaceGoalInput").Text="Review the finished draft";
                    All<Button>(modal).Single(button=>button.Name=="SaveWorkspaceGoal").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }));
                All<Button>(pane).Single(button=>button.Name=="EditWorkspaceGoal").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Check(pet.ConversationGoal(workspace.Session)=="Review the finished draft"&&workspace.EffectiveSettings().AgentGoal==""&&
                    workspace.EffectiveSettings().AgentPlanMode,"editing a paused goal keeps Plan Mode active");
                typeof(ConversationComposer).GetMethod("SelectGoalMode",hidden).Invoke(composer,null);Pump();
                Check(workspace.EffectiveSettings().AgentPlanMode&&workspace.EffectiveSettings().AgentGoal=="",
                    "selecting Goal opens the paused goal pane without resuming it");
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Check(workspace.EffectiveSettings().AgentGoal=="Review the finished draft","resuming uses the edited goal");

                var delete=All<Button>(pane).Single(button=>button.Name=="DeleteWorkspaceGoal");
                Action<string> closeConfirmation=buttonName=>Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
                {
                    var modal=Application.Current.Windows.OfType<Window>().Single(window=>window.Name=="DeleteWorkspaceGoalDialog");
                    All<Button>(modal).Single(button=>button.Name==buttonName).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }));
                closeConfirmation("KeepWorkspaceGoal");
                delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Check(pet.ConversationGoal(workspace.Session)=="Review the finished draft","canceling confirmation keeps the goal");
                closeConfirmation("ConfirmDeleteWorkspaceGoal");
                delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Check(pet.ConversationGoal(workspace.Session)==""&&workspace.EffectiveSettings().AgentGoal==""&&!toggle.IsVisible&&
                    All<FlowDocumentScrollViewer>(pane).Single().Document==null,"confirmed deletion clears saved goal and the open pane");
            }, true);
            Run("plan completion offers one explicit execution and retains the exact plan through a Work rebind", delegate(PetWindow pet)
            {
                pet.Settings.Text=new ConnectionSettings{BaseUrl="http://127.0.0.1:9",Model="plan-fixture"};
                var chat=Open(pet);
                var workspace=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);
                var card=All<Border>(chat).Single(item=>item.Name=="PlanExecutionOffer");
                pet.SetConversationWorkMode(workspace.Session,"plan");
                Check(!card.IsVisible,"entering Plan Mode without a new reply must not offer execution");

                var declined=FinishPlan(workspace.Session,"A declined plan");
                Check(card.IsVisible&&All<Button>(card).Single(b=>b.Name=="AcceptPlanExecution").IsEnabled,"a live final plan opens the execution offer");
                ClickPlanOffer(chat,"DeclinePlanExecution");
                PublishPlan(workspace.Session,declined);
                Check(!card.IsVisible&&!workspace.Queue.HasPending&&pet.ConversationWorkMode(workspace.Session)=="plan",
                    "declining neither executes nor reopens the same offer");

                Mode(chat,false);
                const string content="  # The offered plan\r\n\r\n1. Verify the current files.\r\n2. Keep the exact wording.  ";
                FinishPlan(workspace.Session,content);
                Check(!card.IsVisible&&!workspace.Queue.HasPending,"a plan that finishes away from Work cannot execute automatically");
                Mode(chat,true);
                Check(ReferenceEquals(workspace,typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat))&&card.IsVisible,
                    "returning to the same Work conversation shows the plan that finished in the background");
                var accept=All<Button>(card).Single(b=>b.Name=="AcceptPlanExecution");
                Mode(chat,false);
                accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!workspace.Queue.HasPending&&pet.ConversationWorkMode(workspace.Session)=="plan","a stale button cannot execute or alter the previous workspace");
                Mode(chat,true);
                Check(card.IsVisible,"switching views keeps an unanswered offer");

                var previousOptions=workspace.Definition.WorkOptions;
                pet.Settings.Text.BaseUrl="invalid-fixture-url";
                ClickPlanOffer(chat,"AcceptPlanExecution");
                Check(card.IsVisible&&!workspace.Queue.HasPending&&ReferenceEquals(workspace.Definition.WorkOptions,previousOptions),
                    "a rejected submission restores its original Plan Mode settings and remains available for retry");
                pet.Settings.Text.BaseUrl="http://127.0.0.1:9";

                var draft=All<MarkdownEditor>(chat).Single(editor=>editor.Name=="MessageInput");
                draft.Text="Keep my unsent draft";
                var entry=QueueAndInspectPlan(chat,workspace);
                Check(!card.IsVisible&&!workspace.EffectiveSettings().AgentPlanMode&&!entry.ConversationOnly&&
                    entry.Text==TextResources.Get("conversationComposer.planExecution.request")&&
                    String.Concat(entry.Attachments.Select(file=>file.Text))==content&&draft.Text=="Keep my unsent draft",
                    "Yes exits Plan Mode and enqueues the exact offered plan once without consuming an existing draft");
                Pump();

                pet.SetConversationWorkMode(workspace.Session,"plan");
                var structured=new AgentTaskState{PersonaId=workspace.Session.PersonaId,Workspace=workspace.ProjectWorkspace,Status="complete",
                    Plan=new List<AgentPlanStep>{new AgentPlanStep{Text="Keep the exact first step.",Status="pending"},new AgentPlanStep{Text="Keep the exact second step.",Status="in_progress"}}};
                const string summary="The plan is ready for execution.";
                FinishPlan(workspace.Session,summary,structured);
                Check(card.IsVisible,"a completed step-based plan opens the execution offer");
                structured.Plan[0].Text="Changed after the offer was shown";
                var structuredEntry=QueueAndInspectPlan(chat,workspace);
                Check(String.Concat(structuredEntry.Attachments.Select(file=>file.Text))==
                    "[pending] Keep the exact first step.\n[in_progress] Keep the exact second step.\n\n"+summary,
                    "the captured matching steps precede the exact final reply, even if the task state changes after the offer");
                Pump();

                pet.SetConversationWorkMode(workspace.Session,"plan");
                var closedOffer=FinishPlan(workspace.Session,"Close this plan without executing");
                ClickPlanOffer(chat,"ClosePlanExecutionOffer");
                PublishPlan(workspace.Session,closedOffer);
                Check(!card.IsVisible&&!workspace.Queue.HasPending&&pet.ConversationWorkMode(workspace.Session)=="plan",
                    "closing an offer preserves planning and prevents duplicate execution prompts");

                string extended=new string('a',99999)+"\uD83D\uDE00\r\n"+new string('b',80);
                var attachments=ConversationComposer.CreatePlanExecutionAttachments(extended);
                Check(attachments.Count==2&&String.Concat(attachments.Select(file=>file.Text))==extended&&
                    !Char.IsHighSurrogate(attachments[0].Text.Last()),"long plans preserve full Unicode text across ordered attachments");
            }, true);
            Run("mode switching refreshes project header without losing an unsent draft",delegate(PetWindow pet){var chat=Open(pet);var input=All<MarkdownEditor>(chat).Single(t=>t.Name=="MessageInput");input.Text="保留这条未发送的草稿";for(int i=0;i<3;i++){Mode(chat,false);Check(!All<Button>(chat).Any(b=>b.Name=="ConversationProjectPicker")&&!chat.CanChooseProject,"chat mode retained project header");Mode(chat,true);Check(Picker(chat)&&chat.CanChooseProject,"work mode failed to restore project header");Check(input.Text=="保留这条未发送的草稿","switching lost draft text");}Check(!ProjectCatalogStore.AllConversations(pet.Projects).Any(),"mode switch saved empty conversations");},true);
            Run("reopening the full window in work mode initializes the picker again",delegate(PetWindow pet){for(int repeat=0;repeat<20;repeat++){Open(pet).Close();Pump();Check(Picker(Open(pet)),"reopened work window has no picker at cycle "+repeat);}},true);
            Run("entry switching separates chat and restores the work project",delegate(PetWindow pet){var chat=Open(pet);var project=ProjectCatalogStore.CreateProject(pet.Projects,"previous project",pet.Store.DirectoryPath);var old=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);old.FollowProject(project);chat.RefreshAppearance();chat.UpdateLayout();Pump();Check(All<TextBlock>(chat).Any(t=>t.Text==project.Name),"selected project was not rendered");Mode(chat,false);var personal=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);Check(personal.ProjectId==ProjectCatalogStore.UnassignedProjectId&&!personal.EffectiveSettings().AgentEnabled,"chat draft retained the work project");Mode(chat,true);var work=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",hidden).GetValue(chat);Check(work.ProjectId==project.Id&&Picker(chat),"returning to work failed to restore the selected project");},true);
            Run("saved work records display their project header even when the global preference is chat",delegate(PetWindow pet){var project=ProjectCatalogStore.CreateProject(pet.Projects,"saved work",pet.Store.DirectoryPath);pet.OpenProjectConversation(project,project.Conversations[0]);Pump();var chat=Application.Current.Windows.OfType<ChatWindow>().Single();Check(All<Button>(chat).Any(b=>b.Name=="ConversationProjectPicker"&&b.IsVisible),"saved work record has no project header");Check(chat.WorkEntry&&All<Button>(chat).Any(b=>b.Name=="AgentPermissionPicker"),"saved work entry has no permission control");Check(!chat.CanChooseProject,"saved conversation incorrectly allows changing project");},false);
            app.Shutdown();Console.WriteLine("Conversation mode UI tests: "+passed+" passed, "+failed+" failed");return failed==0?0:1;
        }
    }
}
