using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    public static class PluginsUiTests
    {
        static int checks;
        static string evidence;
        static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;Console.WriteLine("PASS "+message);}
        static IEnumerable<T> All<T>(DependencyObject root) where T:DependencyObject {if(root is T)yield return (T)root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in All<T>(VisualTreeHelper.GetChild(root,i)))yield return child;}
        static T Control<T>(DependencyObject page,string name) where T:FrameworkElement{return All<T>(page).Single(c=>c.Name==name);}
        static void Click(DependencyObject page,string name){Control<Button>(page,name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}
        static void Pump(){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));}
        static void Save(FrameworkElement page,string name){page.UpdateLayout();var bitmap=new RenderTargetBitmap((int)Math.Ceiling(page.ActualWidth),(int)Math.Ceiling(page.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap.Render(page);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create(Path.Combine(evidence,name)))encoder.Save(file);}
        static void CaptureAppManagement(Window dialog,string name)
        {
            double width=dialog.Width;
            string theme=ThemeManager.Mode;
            try
            {
                dialog.Width=578;
                ThemeManager.Apply("light");Pump();
                Control<ScrollViewer>(dialog,"AppManagementScroll").ScrollToTop();Pump();
                Save((FrameworkElement)dialog.Content,name);
            }
            finally
            {
                dialog.Width=width;
                ThemeManager.Apply(theme);Pump();
            }
        }
        static string Skill(string root,string name,string description){string directory=Path.Combine(root,name);Directory.CreateDirectory(directory);File.WriteAllText(Path.Combine(directory,"SKILL.md"),"---\nname: "+name+"\ndescription: "+description+"\n---\n\n# Local instructions\nRead this fixture when the user asks for its workflow.\n");File.WriteAllText(Path.Combine(directory,"never-run.cmd"),"@echo unexpected>\""+Path.Combine(root,"executed.txt")+"\"");return directory;}
        static void Inside(FrameworkElement page,FrameworkElement child){Point at=child.TranslatePoint(new Point(),page);Check(at.X>=-1&&at.X+child.ActualWidth<=page.ActualWidth+1,child.Name+" stays inside the narrow page");}
        static void WithManagementDialog(PluginsPage page,Window host,string action,string name,Action<Window> verify)
        {
            Exception failure=null;
            bool visited=false;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var dialog=host.OwnedWindows.OfType<Window>().SingleOrDefault(window=>window.Name==name);
                try
                {
                    Check(dialog!=null&&dialog.IsVisible&&dialog.Owner==host,"management opens one owned window");
                    var frame=dialog.Content as Border;
                    Check(frame!=null&&frame.CornerRadius.TopLeft>=14&&dialog.AllowsTransparency,"management uses rounded window chrome");
                    var scroll=Control<ScrollViewer>(dialog,"AppManagementScroll");
                    Check(scroll.ExtentWidth<=scroll.ViewportWidth+1,"management content fits its viewport");
                    verify(dialog);
                    var escape=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(dialog),
                        Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.KeyDownEvent};
                    dialog.RaiseEvent(escape);
                    Check(!dialog.IsVisible,"Escape dismisses the management window");
                    visited=true;
                }
                catch(Exception error){failure=error;}
                finally{if(dialog!=null&&dialog.IsVisible)dialog.Close();}
            }));
            Click(page,action);
            if(failure!=null)throw failure;
            Check(visited,"management dialog completed without changing the app tab");
        }

        static void CheckPluginLocalFlows(PluginsPage page,PetWindow pet,string fixture)
        {
            var panel=All<PluginListPanel>(page).Single();
            var search=Control<TextBox>(page,"SearchPlugins");
            var source=Path.Combine(fixture,"local-extension");
            Directory.CreateDirectory(source);
            string manifest=LocalPluginManifest();
            File.WriteAllText(Path.Combine(source,"plugin.json"),manifest);
            File.WriteAllText(Path.Combine(source,"preset.md"),"Summarize the selected input.");
            search.Focus();
            panel.Prepare(source);Pump();
            Check(Control<Button>(page,"ConfirmPluginInstall").IsVisible&&pet.Plugins.List().Count==1,
                "folder opens the shared preview without installing");
            Click(page,"ConfirmPluginInstall");
            var installNotice=All<TextBlock>(page).FirstOrDefault(item=>item.Text.StartsWith(PluginListPanel.T("error"),StringComparison.Ordinal));
            Check(pet.Plugins.List().Any(item=>item.Id=="fixture-local"&&item.Enabled),"folder confirmation adds the local plugin to the unified list"+(installNotice==null?"":" · "+installNotice.Text));
            search.Text="unique local description";Pump();
            Check(All<Border>(page).Count(row=>row.Name=="InstalledPluginRow")==1,"plugin search matches the description");
            search.Text="";Pump();
            string archive=Path.Combine(fixture,"plugin-update.zip");
            File.WriteAllText(Path.Combine(source,"plugin.json"),manifest.Replace("1.0.0","1.1.0"));
            System.IO.Compression.ZipFile.CreateFromDirectory(source,archive);
            search.Focus();
            panel.Prepare(archive);Pump();
            Check(All<TextBlock>(page).Any(text=>text.Text=="~ plugin.json"),"ZIP update preview identifies the changed file");
            All<SkillAddOverlay>(page).Single(item=>item.IsOpen).Close();Pump();
            Check(pet.Plugins.Find("fixture-local").Version=="1.0.0"&&search.IsKeyboardFocusWithin,
                "cancelling the ZIP update keeps the installed version and restores focus");
            panel.Prepare(archive);Pump();Click(page,"ConfirmPluginInstall");
            Check(pet.Plugins.Find("fixture-local").Version=="1.1.0","ZIP confirms an update through the shared preview");
            pet.Plugins.Remove("fixture-local");
        }
        static string LocalPluginManifest()
        {
            var action=new PluginAction{id="local",title="Local action",input="request",type="runAgentPreset",preset="preset.md"};
            return PluginPackageReader.Json.Serialize(new{
                name="fixture-local",version="1.0.0",description="unique local description",
                extensions=new Dictionary<string,PluginExtension>{{PluginPackageReader.ExtensionKey,
                    new PluginExtension{apiVersion=1,displayName="Local fixture",actions=new[]{action}}}}
            });
        }

        static Rect Bounds(FrameworkElement child,Visual relativeTo)
        {
            return child.TransformToAncestor(relativeTo).TransformBounds(new Rect(child.RenderSize));
        }

        static void CheckCompanionLayout(PetWindow pet,string fixture)
        {
            var project=new ProjectDefinition{Id="companion-fixture",Name="Companion layout",Workspace=fixture};
            var definition=new ConversationDefinition{Id=Guid.NewGuid().ToString("N"),Name="Companion layout",Mode="work"};
            var workspace=pet.Workspaces.CreateWorkspace(project,definition);
            var chat=new ChatWindow(pet,workspace){Width=950,Height=720};
            chat.Show();
            Pump();
            try
            {
                var header=Control<Border>(chat,"ConversationProjectHeader");
                var settings=Control<Button>(chat,"ConversationProjectSettings");
                var mascot=Control<Image>(chat,"ComposerPluginCompanion");
                var before=Bounds(header,chat);
                pet.Plugins.SetEnabled("deskpet-composer-companion",true);
                var timeout=DateTime.UtcNow.AddSeconds(10);
                while(!mascot.IsVisible&&DateTime.UtcNow<timeout){Pump();System.Threading.Thread.Sleep(5);}
                chat.UpdateLayout();
                Check(mascot.IsVisible,"the bundled companion appears on the full work composer");
                var after=Bounds(header,chat);
                Check(Math.Abs(before.Top-after.Top)<1&&Math.Abs(before.Bottom-after.Bottom)<1,
                    "enabling the companion leaves the workspace header in place");
                Check(Bounds(mascot,chat).Right<=Bounds(settings,chat).Left-4&&!mascot.IsHitTestVisible,
                    "the companion leaves room for the workspace settings button");
                Save((FrameworkElement)chat.Content,"plugins-companion-work.png");
            }
            finally
            {
                pet.Plugins.SetEnabled("deskpet-composer-companion",false);
                chat.Close();
            }
        }

        static string WaitTool(System.Threading.Tasks.Task<string> task)
        {
            var deadline=DateTime.UtcNow.AddSeconds(10);
            while(!task.IsCompleted&&DateTime.UtcNow<deadline){Pump();System.Threading.Thread.Sleep(5);}
            Check(task.IsCompleted,"the draft tool completes its dispatcher handoff");
            return task.GetAwaiter().GetResult();
        }

        sealed class DraftTransport : IConversationApi
        {
            readonly string package;
            internal DraftTransport(string package){this.package=package;}
            public Task<string> ChatAsync(ConnectionSettings settings,IList<ChatMessage> messages,CancellationToken cancel)
            {return Task.FromResult(package);}
            public Task<string> TranscribeAsync(ConnectionSettings settings,byte[] audio,CancellationToken cancel){throw new NotSupportedException();}
            public Task<byte[]> SpeechAsync(ConnectionSettings settings,string voice,string text,CancellationToken cancel){throw new NotSupportedException();}
            public void Dispose(){}
        }
        sealed class DraftSpeech : IReplySpeech
        {
            public Task SpeakAsync(string text,PetSettings settings,CancellationToken cancel){return Task.FromResult(0);}
            public void Stop(){}
            public void SetVolume(int volume){}
            public void Dispose(){}
        }

        static void CheckConversationPluginDraft(PetWindow pet,string fixture)
        {
            var project=new ProjectDefinition{Id="plugin-tool-fixture",Name="Plugin from Work",Workspace=fixture};
            var conversation=new ConversationDefinition{Id=Guid.NewGuid().ToString("N"),Name="生成工作交接插件",Mode="work"};
            string manifest=LocalPluginManifest().Replace("fixture-local","plugin-from-work").Replace("Local fixture","工作交接助手").Replace("unique local description","整理本次工作并列出下一步。").Replace("Local action","整理交接");
            string package=PluginPackageReader.Json.Serialize(new{files=new Dictionary<string,string>{
                {"plugin.json",manifest},{"preset.md","Summarize the selected input."}
            }});
            var settings=pet.Settings.Copy();
            settings.Text=new ConnectionSettings {BaseUrl="http://127.0.0.1:1",ApiKey="fixture",Model="fixture",Protocol="openai"};
            using(var workspace=ConversationWorkspace.Create(project,conversation,fixture,pet.Skin.Id,
                ()=>new DraftTransport(package),()=>new DraftSpeech(),()=>null,()=>settings,()=>false))
            {
                workspace.Session.IsPluginAuthoring=true;
                var chat=new ChatWindow(pet,workspace){Width=1150,Height=780};
                chat.Show();Pump();
                try{
                    var editor=Control<MarkdownEditor>(chat,"MessageInput");
                    editor.Text="帮我创建一个工作交接插件，归纳本次工作和下一步。";
                    Click(chat,"SendMessage");
                    var end=DateTime.UtcNow.AddSeconds(5);
                    while(!All<Button>(chat).Any(button=>button.Name=="ConfirmPluginInstall")&&DateTime.UtcNow<end)
                    {Pump();Thread.Sleep(16);}
                    var reply=workspace.Session.History.Messages.LastOrDefault(message=>message.Role=="assistant");
                    var original=workspace.Session.History.Messages.Single(message=>message.Role=="user");
                    Check(original.WorkReference!=null&&original.WorkReference.Title==TextResources.Get("plugins.work.tool")&&
                        All<Border>(chat).Any(item=>item.Name=="SentWorkReference"&&item.IsVisible),
                        "the authoring reference is shown on the submitted user message");
                    Check(!workspace.Session.IsPluginAuthoring&&workspace.Session.DraftWorkReference==null&&
                        !All<Border>(editor).Any(item=>item.Name=="PluginAuthoringTool"),
                        "the sent reference is consumed from the composer");
                    Check(reply!=null&&workspace.Session.PluginCandidate(reply.Id)!=null,
                        "provider fallback staged a candidate on the real reply: "+(reply==null?"(none)":reply.Content));
                    Check(chat.CurrentPage=="home"&&All<Button>(chat).Any(button=>button.Name=="ConfirmPluginInstall"&&button.IsVisible)&&pet.Plugins.Find("plugin-from-work")==null,
                        "a validated plugin preview is attached to its Work reply before confirmation");
                    var other=pet.CreateDraftConversation(null,true);
                    chat.SwitchWorkspace(other);Pump();
                    Check(!All<Button>(chat).Any(button=>button.Name=="ConfirmPluginInstall"),"another conversation cannot display the draft");
                    chat.SwitchWorkspace(workspace);Pump();
                    Check(Control<Button>(chat,"ConfirmPluginInstall").IsVisible,"returning to the owning conversation restores its preview");
                    Save((FrameworkElement)chat.Content,"plugins-from-work-preview.png");
                    Click(chat,"ConfirmPluginInstall");
                    Check(pet.Plugins.Find("plugin-from-work").Origin=="ai","the user's confirm action installs the validated work draft");
                }
                finally{
                    if(pet.Plugins.Find("plugin-from-work")!=null)pet.Plugins.Remove("plugin-from-work");
                    chat.Close();
                }
            }
        }

        static void CheckPluginAuthoringEntry(PluginListPanel panel,PetWindow pet)
        {
            var existing=pet.CreateDraftConversation(null,true);
            existing.Session.InputDraft="已有草稿";
            panel.Draft(null);Pump();
            var chat=Application.Current.Windows.OfType<ChatWindow>().Single(w=>w.IsVisible);
            chat.Width=1150;chat.Height=780;Pump();
            var input=Control<MarkdownEditor>(chat,"MessageInput");
            Check(input.Text==TextResources.Get("plugins.work.create")&&existing.Session.InputDraft=="已有草稿",
                "create opens independent unsent work input with the original draft intact");
            var chip=Control<Border>(chat,"PluginAuthoringTool");
            Check(chip.IsVisible&&All<TextBlock>(chip).Single().Text=="Plugin Creator"&&
                All<Border>(input).Contains(chip),"Plugin Creator appears inline inside the editing control");
            Save((FrameworkElement)chat.Content,"plugins-work-create.png");

            var original=pet.Plugins.Find("deskpet-composer-companion");
            panel.Draft(original);Pump();
            Check(input.Text==TextResources.Format("plugins.work.revise",original.Name)&&
                Control<Border>(chat,"AttachmentCard").ToolTip as string==original.Id+"-source.txt",
                "revision opens Work with a prepared package source attachment");
            Save((FrameworkElement)chat.Content,"plugins-work-revise.png");
            string prompt=input.Text;
            Check(input.RemoveInlinePrefixAtCaret()==false,"Backspace later in the prompt leaves Plugin Creator attached");
            input.Select(0,0);
            var backspace=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(input),Environment.TickCount,Key.Back)
                {RoutedEvent=Keyboard.PreviewKeyDownEvent};
            input.RaiseEvent(backspace);
            Check(backspace.Handled,"Backspace next to Plugin Creator removes only the reference");
            Pump();
            Check(input.Text==prompt&&!All<Border>(input).Any(border=>border.Name=="PluginAuthoringTool")&&
                !All<Border>(chat).Any(border=>border.Name=="AttachmentCard"),
                "removing the reference leaves the prompt and removes its automatically attached revision scope");
            chat.Close();Pump();
        }

        static void CheckPluginManagementActions(PluginsPage page,Window host)
        {
            var card=All<Border>(page).Single(border=>border.Name=="SkillAddCard"&&border.IsVisible);
            var buttons=All<Button>(card).Where(button=>button.Content is string).ToArray();
            var done=buttons.Single(button=>(string)button.Content==PluginListPanel.T("done"));
            Check(ReferenceEquals(done.Background,Ui.Blue)&&ReferenceEquals(done.Foreground,Brushes.White),
                "Done uses the blue primary button style");
            var remove=buttons.Single(button=>(string)button.Content==PluginListPanel.T("remove"));
            Check(Math.Abs(Bounds(done,card).Bottom-Bounds(remove,card).Bottom)<1&&Bounds(done,card).Left>Bounds(remove,card).Right,
                "wide management aligns Done to the right of the five actions");
            var width=host.Width;
            try
            {
                host.Width=460;
                Pump();
                Check(buttons.All(button=>Bounds(button,card).Left>=0&&Bounds(button,card).Right<=card.ActualWidth),
                    "all six management actions fit inside the narrow overlay");
                Save(page,"plugins-companion-manage-narrow.png");
            }
            finally{host.Width=width;Pump();}
        }

        static void CheckSearchPlaceholder(PluginsPage page,string name,string label)
        {
            var search=Control<TextBox>(page,name);
            var placeholder=((Grid)search.Parent).Children.OfType<TextBlock>().Single();
            search.Focus();Pump();page.UpdateLayout();
            var caret=search.GetRectFromCharacterIndex(0);
            var origin=placeholder.TranslatePoint(new Point(),search);
            Check(!caret.IsEmpty&&Math.Abs(origin.X-caret.X)<=.5&&Math.Abs(origin.Y-caret.Y)<=.5&&
                placeholder.FontSize==search.FontSize,label+" search hint and caret share the text origin ("+origin+" vs "+caret.TopLeft+")");
            search.Text="fixture search";Pump();
            Check(!placeholder.IsVisible,label+" search hides its hint while typing");
            search.Clear();Pump();
            Check(placeholder.IsVisible,label+" search restores its hint when cleared");
        }

        static Border PluginDialog(PluginsPage page)
        {return All<Border>(page).Single(border=>border.Name=="SkillAddCard"&&border.IsVisible);}

        static Button PluginDialogAction(DependencyObject scope,string key)
        {return All<Button>(scope).Single(button=>button.IsVisible&&button.Content as string==PluginListPanel.T(key));}

        static void UsePluginAction(PluginsPage page,string key)
        {PluginDialogAction(PluginDialog(page),key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}

        static void CheckPluginDialogs(PluginsPage page,Window host)
        {
            double width=host.Width,height=host.Height;
            try
            {
                Click(page,"ManagePlugin");
                UsePluginAction(page,"update");
                var card=PluginDialog(page);
                var folder=Bounds(PluginDialogAction(card,"folder"),card);
                var zip=Bounds(PluginDialogAction(card,"zip"),card);
                Check(Math.Abs(folder.Top-zip.Top)<1&&folder.Right<zip.Left&&card.ActualHeight<260,
                    "local plugin picker shows two compact choices in one row");
                Save(page,"plugins-local-picker.png");
                Click(card,"CloseSkillAddOverlay");

                Click(page,"ManagePlugin");
                UsePluginAction(page,"source");
                card=PluginDialog(page);
                var manifest=All<Expander>(card).Single(item=>item.IsVisible&&item.Header as string=="plugin.json");
                manifest.IsExpanded=true;Pump();
                Check(All<TextBox>(manifest).Any(text=>text.IsReadOnly&&text.IsVisible&&text.Text.Contains("deskpet-composer-companion")),
                    "source opens with the package file names visible and shows read-only contents");
                Save(page,"plugins-source-files.png");
                Click(card,"CloseSkillAddOverlay");
            }
            finally{host.Width=width;host.Height=height;Pump();}
        }

        [STAThread] public static int Main(string[] args)
        {
            if(args.Contains("--compile-only")){Console.WriteLine("Plugins UI tests compiled; GUI execution intentionally deferred.");return 0;}
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};PetWindow pet=null;Window host=null;PluginsPage page=null;
            string fixture=Path.Combine(Directory.GetCurrentDirectory(),"work","plugins-fixture-"+Guid.NewGuid().ToString("N"));
            evidence=Path.Combine(Directory.GetCurrentDirectory(),"work","plugins-ui-evidence");Directory.CreateDirectory(evidence);Directory.CreateDirectory(fixture);
            try{
                var settings=new PetSettings{AutoUpdate=false,GreetingEnabled=false,ReadReplies=false,AgentEnabled=true,OnboardingState="completed"};foreach(var key in settings.Hotkeys.Keys.ToArray())settings.Hotkeys[key]="";
                settings.GitHub=new ConnectionSettings { BaseUrl=GitHubClient.PublicApi, Protocol="github", ApiKey="github_pat_plugins_fixture" };
                pet=new PetWindow(null,settings,new SettingsStore(Path.Combine(fixture,"data","settings.json")),null);
                page=new PluginsPage(pet);host=new Window{Content=page};Ui.Window(host,"拓展 · 本地样本验收",1050,840);host.MinWidth=0;host.MinHeight=0;host.Show();Pump();
                Check(TextResources.Get("extensions.title")=="拓展"&&TextResources.Get("extensions.navigation")=="拓展"&&TextResources.Get("plugins.tab")=="插件","Extensions parent differs from Plugins child and sidebar label");
                CheckSearchPlaceholder(page,"PluginsSearch","Installed skill");
                var addSkill=Control<Button>(page,"ImportManagedSkill");
                Point skillCorner=addSkill.TranslatePoint(new Point(addSkill.ActualWidth,0),page);
                Click(page,"PluginsExtensionsTab");
                CheckSearchPlaceholder(page,"SearchPlugins","Plugin");
                var addPlugin=Control<Button>(page,"AddPlugin");
                Point pluginCorner=addPlugin.TranslatePoint(new Point(addPlugin.ActualWidth,0),page);
                Check(addPlugin.IsVisible&&(skillCorner-pluginCorner).Length<=1,
                    "Add Plugin aligns with Add Skill in the top-right header");
                Save(page,"plugins-add-in-header.png");
                Click(page,"AddPlugin");
                var addMenu=addPlugin.ContextMenu;
                Check(addMenu!=null&&addMenu.IsOpen&&addMenu.PlacementTarget==addPlugin&&
                    addMenu.Items.OfType<MenuItem>().Select(item=>item.Header).SequenceEqual(
                        new[]{PluginListPanel.T("local"),PluginListPanel.T("create")}),
                    "the header button opens both plugin creation options at its own position");
                addMenu.IsOpen=false;Pump();
                host.Width=360;Pump();Inside(page,addPlugin);
                var extensionsTab=Control<Button>(page,"PluginsExtensionsTab");
                Check(addPlugin.TranslatePoint(new Point(),page).Y<extensionsTab.TranslatePoint(new Point(),page).Y,
                    "Add Plugin remains above the tabs in a narrow window");
                Click(page,"PluginsSkillsTab");
                Check(Control<Button>(page,"ImportManagedSkill").IsVisible&&!All<Button>(page).Any(button=>button.Name=="AddPlugin"&&button.IsVisible),
                    "switching back to Skills restores its header action");
                host.Width=1050;Pump();Click(page,"PluginsExtensionsTab");
                Check(pet.Plugins.List().Count==1&&!pet.Plugins.List()[0].Enabled,"bundled example is initially disabled in unified list");
                Check(Control<CheckBox>(page,"PluginEnabled").IsChecked==false,"list exposes disabled enable switch before Manage");
                ThemeManager.Apply("dark");Pump();
                var codexSubagent=Control<CheckBox>(page,"EnableLocalCodexSubagent");
                var claudeSubagent=Control<CheckBox>(page,"EnableLocalClaudeCodeSubagent");
                Check(codexSubagent.IsVisible&&claudeSubagent.IsVisible&&codexSubagent.IsChecked==false&&claudeSubagent.IsChecked==false,
                    "the Plugins tab displays two disabled built-in review plugins");
                var exampleCard=All<Border>(page).Single(row=>row.Name=="InstalledPluginRow");
                var localCards=All<Border>(page).Where(row=>row.Name=="BuiltInSubagentPlugin").ToArray();
                Check(localCards.Length==2&&localCards.All(card=>card.Padding==exampleCard.Padding&&
                    card.CornerRadius==exampleCard.CornerRadius&&((Grid)card.Child).ColumnDefinitions.Count==4),
                    "both local plugins share the normal plugin card layout");
                Save(page,"local-subagent-plugins-dark.png");
                codexSubagent.IsChecked=true;Pump();
                var localSettings=pet.Store.Load();
                Check(localSettings.CodexSubagentEnabled&&!localSettings.ClaudeCodeSubagentEnabled,"enabling Codex saves without enabling Claude Code");
                codexSubagent.IsChecked=false;claudeSubagent.IsChecked=true;Pump();
                localSettings=pet.Store.Load();
                Check(!localSettings.CodexSubagentEnabled&&localSettings.ClaudeCodeSubagentEnabled,"enabling Claude Code saves without enabling Codex");
                claudeSubagent.IsChecked=false;Pump();
                var manageCodex=All<Button>(page).Single(button=>button.Name=="ManageLocalSubagentPlugin"&&Equals(button.Tag,LocalSubagent.CodexId));
                manageCodex.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Check(Control<CheckBox>(page,"LocalSubagentDetailEnabled").IsChecked==false,"the built-in management panel reflects the card switch");
                var codexDetails=All<SkillAddOverlay>(page).Single(o=>o.IsOpen);
                Check(All<TextBlock>(codexDetails).Any(item=>item.Text==TextResources.Get("localSubagents.codexHelp"))&&
                    !All<TextBlock>(codexDetails).Any(item=>item.Text.Contains("ANTHROPIC_API_KEY")),
                    "Codex management only shows its own setup");
                Save(page,"local-subagent-manage-dark.png");
                codexDetails.Close();Pump();
                var manageClaude=All<Button>(page).Single(button=>button.Name=="ManageLocalSubagentPlugin"&&Equals(button.Tag,LocalSubagent.ClaudeId));
                manageClaude.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                var claudeDetails=All<SkillAddOverlay>(page).Single(o=>o.IsOpen);
                Check(All<TextBlock>(claudeDetails).Any(item=>item.Text==TextResources.Get("localSubagents.claudeHelp"))&&
                    !All<TextBlock>(claudeDetails).Any(item=>item.Text==TextResources.Get("localSubagents.codexHelp")),
                    "Claude Code management only shows its own setup");
                Control<CheckBox>(page,"LocalSubagentDetailEnabled").IsChecked=true;Pump();
                localSettings=pet.Store.Load();
                Check(localSettings.ClaudeCodeSubagentEnabled&&!localSettings.CodexSubagentEnabled,
                    "the Claude Code management switch only changes its own plugin");
                Control<CheckBox>(page,"LocalSubagentDetailEnabled").IsChecked=false;Pump();
                Save(page,"claude-subagent-manage-dark.png");
                claudeDetails.Close();Pump();ThemeManager.Apply("light");Pump();
                Save(page,"plugins-unified-light.png");
                if(args.Contains("--work-plugin-screenshots"))
                {
                    CheckPluginAuthoringEntry(All<PluginListPanel>(page).Single(),pet);
                    CheckConversationPluginDraft(pet,fixture);
                    Console.WriteLine("Plugin authoring UI evidence: "+evidence);
                    return 0;
                }
                CheckCompanionLayout(pet,fixture);
                CheckConversationPluginDraft(pet,fixture);
                Control<CheckBox>(page,"PluginEnabled").IsChecked=true;Pump();Check(pet.Plugins.List()[0].Enabled,"list switch enables actual installed plugin");
                Click(page,"ManagePlugin");Check(Control<CheckBox>(page,"PluginDetailEnabled").IsChecked==true,"management reflects list switch");
                CheckPluginManagementActions(page,host);
                Save(page,"plugins-companion-manage.png");
                Control<CheckBox>(page,"PluginDetailEnabled").IsChecked=false;Pump();Check(!pet.Plugins.List()[0].Enabled&&Control<CheckBox>(page,"PluginEnabled").IsChecked==false,"management disable synchronizes list and persistence");
                All<SkillAddOverlay>(page).Single(o=>o.IsOpen).Close();Pump();
                host.Width=520;host.Height=560;ThemeManager.Apply("dark");Pump();Save(page,"plugins-unified-dark-narrow.png");
                Inside(page,Control<FrameworkElement>(page,"PluginEnabled"));Inside(page,Control<FrameworkElement>(page,"ManagePlugin"));
                host.Width=1050;host.Height=840;ThemeManager.Apply("light");CheckPluginDialogs(page,host);CheckPluginLocalFlows(page,pet,fixture);Click(page,"PluginsSkillsTab");
                ThemeManager.Apply("dark");Pump();var selectedTab=Control<Button>(page,"PluginsSkillsTab");Check(((SolidColorBrush)selectedTab.Background).Color!=((SolidColorBrush)page.Background).Color,"dark selected plugin tab visibly separates from the page");ThemeManager.Apply("light");Pump();
                Check(Control<TextBlock>(page,"ManagedSkillsEmpty").IsVisible,"a fresh library has an actionable empty state");
                Check((string)Control<Button>(page,"PluginsSkillsTab").Content=="技能  0"&&(string)Control<Button>(page,"PluginsMcpTab").Content=="MCP  0","tab counts come from the local library and saved MCP configurations");
                Check(!page.HasUnsavedEdits,"opening the page does not create a draft MCP configuration");
                Save(page,"plugins-empty.png");
                string first=Skill(fixture,"writing-helper","写作整理：将笔记整理成清楚的说明"),second=Skill(fixture,"review-helper","检查本地项目的代码与变更记录，帮助完成有依据的审阅");
                Check(page.ImportDirectory(first)&&page.ImportDirectory(second),"explicit import adds valid local skill folders");Pump();
                string directory=Path.Combine(pet.Store.DirectoryPath,"skills");var library=new ManagedSkillLibrary(directory);
                Check(library.List().Count==2&&library.List().All(s=>s.Enabled)&&All<Border>(page).Count(b=>b.Name=="ManagedSkillRow")==2,"imported skills appear as enabled real list rows");
                Check(File.Exists(Path.Combine(first,"SKILL.md"))&&File.Exists(Path.Combine(directory,"writing-helper","SKILL.md")),"import keeps the source and creates the managed copy");
                Check(!page.ImportDirectory(first)&&Control<TextBlock>(page,"PluginsStatus").Text.Contains("同名"),"duplicate import shows a useful error without a phantom row");
                Save(page,"plugins-skills.png");ThemeManager.Apply("dark");Pump();Save(page,"plugins-skills-dark.png");ThemeManager.Apply("light");Pump();Save(page,"plugins-skills-light-restored.png");
                var search=Control<TextBox>(page,"PluginsSearch");search.Text="写作整理";Pump();Check(All<Border>(page).Count(b=>b.Name=="ManagedSkillRow")==1,"search filters the actual description");search.Text="REVIEW-HELPER";Pump();Check(All<Border>(page).Single(b=>b.Name=="ManagedSkillRow").Tag as string=="review-helper","search matches names without case sensitivity");
                search.Text="unmatched fixture";Pump();Check(Control<TextBlock>(page,"ManagedSkillsNoResults").IsVisible&&!All<TextBlock>(page).Any(t=>t.Name=="ManagedSkillsEmpty"),"no search results is distinct from an empty library");search.Text="";Pump();
                var toggle=All<CheckBox>(page).Single(c=>c.Name=="ManagedSkillEnabled"&&(string)c.Tag=="writing-helper");toggle.IsChecked=false;Pump();Check(!new ManagedSkillLibrary(directory).List().Single(s=>s.Id=="writing-helper").Enabled,"the visible enable switch persists to the registry");Check((string)Control<Button>(page,"PluginsSkillsTab").Content=="技能  2","disabled skills remain counted as installed");
                var detail=All<Button>(page).Single(b=>b.Name=="ManagedSkillDetails"&&(string)b.Tag=="writing-helper");detail.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();var source=Control<TextBox>(page,"ManagedSkillContent");Check(source.IsReadOnly&&source.Text.Contains("# Local instructions"),"details show the actual SKILL.md as readonly text");Check(Control<TextBlock>(page,"ManagedSkillDirectory").Text==Path.Combine(directory,"writing-helper"),"details identify the managed directory");Save(page,"plugins-details.png");
                foreach(double width in new[]{460d,360d}){host.Width=width;Pump();host.UpdateLayout();Check(page.DesiredSize.Width<=page.ActualWidth+1,"the page measures within a "+width+" DIP host");foreach(string name in new[]{"PluginsSearch","ImportManagedSkill","ManagedSkillContent"})Inside(page,Control<FrameworkElement>(page,name));foreach(var row in All<Border>(page).Where(b=>b.Name=="ManagedSkillRow"))Inside(page,row);var scroll=All<ScrollViewer>(page).First();Check(scroll.ExtentWidth<=scroll.ViewportWidth+1,"skills content does not overflow horizontally at "+width+" DIP");Save(page,"plugins-narrow-"+width+".png");}
                host.Width=1050;Pump();Click(page,"RemoveManagedSkill");Check(new ManagedSkillLibrary(directory).List().Count==2&&Control<TextBlock>(page,"ManagedSkillRemoveConfirmation").IsVisible,"first remove click requires explicit confirmation");Click(page,"CancelRemoveManagedSkill");Check(new ManagedSkillLibrary(directory).List().Count==2,"cancel preserves the managed skill");
                Click(page,"PluginsMcpTab");Check(Control<McpSettingsPanel>(page,"McpSettingsPanel").IsVisible,"MCP tab exposes the retained actual configuration editor");Click(page,"AddMcpServer");var mcpName=Control<TextBox>(page,"McpServerName");mcpName.Text="unsaved plugin fixture";Check(page.HasUnsavedEdits,"an edited MCP draft is reported as unsaved");Click(page,"PluginsSkillsTab");Click(page,"PluginsMcpTab");Check(ReferenceEquals(Control<TextBox>(page,"McpServerName"),mcpName)&&mcpName.Text=="unsaved plugin fixture"&&page.HasUnsavedEdits,"tab switching preserves the original MCP editor and its unsaved draft");
                var mcpTab=Control<Button>(page,"PluginsMcpTab");
                var appsTab=Control<Button>(page,"PluginsAppsTab");
                var tabs=(Panel)appsTab.Parent;
                Check(tabs.Children.IndexOf(appsTab)==tabs.Children.IndexOf(mcpTab)+1&&ReferenceEquals(appsTab.Template,mcpTab.Template),
                    "Apps follows MCP and uses the shared plugin tab style");
                Click(page,"PluginsAppsTab");
                Check(Control<GitHubAppPanel>(page,"GitHubAppPanel").IsVisible&&Control<GmailConnectionRow>(page,"GmailAppRow").IsVisible,
                    "Apps displays both connection cards");
                Check(!All<CheckBox>(page).Any(box=>box.IsVisible&&
                    (box.Name=="EnableLocalCodexSubagent"||box.Name=="EnableLocalClaudeCodeSubagent")),
                    "Apps has no local review plugin switches");
                Check(Control<Border>(page,"GitHubAppLogo").Child is Viewbox&&
                    ((Image)Control<Border>(page,"GmailAppLogo").Child).Source!=null,
                    "both Apps cards render their built-in brand icons without a network request");
                var qqLogo=(BitmapSource)((Image)Control<Border>(page,"QQMailAppLogo").Child).Source;
                var netEaseLogo=(BitmapSource)((Image)Control<Border>(page,"NetEaseMailAppLogo").Child).Source;
                Check(qqLogo.PixelWidth==96&&netEaseLogo.PixelWidth==48,
                    "QQ Mail and NetEase Mail render their embedded webmail brand marks");
                var gitHubCard=Control<GitHubAppPanel>(page,"GitHubAppPanel");
                var gmailCard=Control<GmailConnectionRow>(page,"GmailAppRow");
                Check(All<Button>(gitHubCard).Select(button=>button.Name).SequenceEqual(new[]{"ManageGitHubApp"})&&
                    All<Button>(gmailCard).Select(button=>button.Name).SequenceEqual(new[]{"ManageGmailApp"}),
                    "both cards expose a single management action");
                Save(page,"plugins-apps.png");
                ThemeManager.Apply("dark");Pump();Save(page,"plugins-apps-dark.png");ThemeManager.Apply("light");Pump();
                host.Width=360;Pump();
                var appsScroll=Control<ScrollViewer>(page,"ManagedAppsScroll");
                Check(appsScroll.ExtentWidth<=appsScroll.ViewportWidth+1,"Apps fits the narrow plugin page");
                foreach(string name in new[]{"ManageGitHubApp","ManageGmailApp"})
                {
                    var manage=Control<Button>(page,name);
                    Point right=manage.TranslatePoint(new Point(manage.ActualWidth,0),appsScroll);
                    Check(right.X>=appsScroll.ViewportWidth-25&&right.X<=appsScroll.ViewportWidth+1,
                        name+" stays at the right edge of the narrow app card");
                    string appName=name=="ManageGitHubApp"?"GitHub":"Gmail";
                    Check(Equals(manage.Content,"管理")&&
                        System.Windows.Automation.AutomationProperties.GetName(manage)=="管理 "+appName,
                        name+" uses the shared caption and identifies the app to screen readers");
                }
                WithManagementDialog(page,host,"ManageGitHubApp","GitHubAppManagement",dialog=>
                {
                    var close=Control<Button>(dialog,"CloseDialog");
                    var surface=(Border)close.Template.FindName("CloseHighlight",close);
                    var icon=(Viewbox)close.Content;
                    var center=icon.TranslatePoint(new Point(icon.ActualWidth/2,icon.ActualHeight/2),surface);
                    Check(Math.Abs(center.X-surface.ActualWidth/2)<.6&&Math.Abs(center.Y-surface.ActualHeight/2)<.6,
                        "GitHub dialog X is centered on its usual highlight");
                    var method=Control<ComboBox>(dialog,"GitHubConnectionMethod");
                    Check(method.Items.Count==4&&method.SelectedIndex==2&&Control<PasswordBox>(dialog,"GitHubAppToken").IsVisible,
                        "GitHub management defaults to the credential method already connected");
                    Check(!All<Button>(dialog).Any(button=>button.Name=="ConnectGitHubCli"||button.Name=="ConnectGitHubCredentialManager"),
                        "The PAT method presents only its own controls");
                    method.SelectedIndex=0;Pump();
                    bool hasManager=GitHubCredentialManager.Find()!=null;
                    Check(Control<Button>(dialog,"ConnectGitHubCredentialManager").IsVisible==hasManager&&
                        Control<Button>(dialog,"AuthorizeGitHubCredentialManager").IsVisible==hasManager&&
                        Control<Button>(dialog,"InstallGitHubCredentialManager").IsVisible!=hasManager&&
                        !All<PasswordBox>(dialog).Any(box=>box.Name=="GitHubAppToken"),
                        "The recommended Git Credential Manager method offers browser authorization or installation");
                    method.SelectedIndex=1;Pump();
                    bool hasCli=GitHubCliTransport.Find()!=null;
                    Check(Control<Button>(dialog,"ConnectGitHubCli").IsVisible==hasCli&&
                        Control<Button>(dialog,"AuthorizeGitHubCli").IsVisible==hasCli&&
                        Control<Button>(dialog,"InstallGitHubCli").IsVisible!=hasCli&&
                        !All<Button>(dialog).Any(button=>button.Name=="ConnectGitHubCredentialManager")&&
                        String.IsNullOrEmpty(pet.Settings.GitHubLocalAccount),
                        "The GitHub CLI method offers its own authorization or installation");
                    Check(Equals(Control<Button>(dialog,"OpenGitHubWeb").Tag,new Uri("https://github.com/login")),
                        "GitHub management links to the public sign-in page");
                    Check(Control<Button>(dialog,"DisconnectGitHubApp").IsVisible,
                        "a connected GitHub account can disconnect from the management window");
                    Control<Expander>(dialog,"GitHubConnectionAdvanced").IsExpanded=true;Pump();
                    var proxySwitch=Control<CheckBox>(dialog,"UseGitHubPushProxy");
                    var proxyAddress=Control<TextBox>(dialog,"GitHubPushProxyAddress");
                    Check(proxySwitch.IsChecked==false&&!proxyAddress.IsEnabled,"GitHub push uses a direct connection by default");
                    proxySwitch.IsChecked=true;
                    proxyAddress.Text="127.0.0.1:17890";
                    Click(dialog,"SaveGitHubPushNetwork");
                    var saveDeadline=DateTime.UtcNow.AddSeconds(10);
                    while(!pet.Settings.GitHub.UseProxy)
                    {
                        if(DateTime.UtcNow>saveDeadline)throw new TimeoutException("GitHub push proxy save did not complete");
                        Pump();System.Threading.Thread.Sleep(1);
                    }
                    Pump();
                    Check(pet.Store.Load().GitHub.ProxyAddress=="http://127.0.0.1:17890/",
                        "GitHub push network settings save a validated proxy endpoint");
                    Save((FrameworkElement)dialog.Content,"plugins-github-management.png");
                    Click(dialog,"DisconnectGitHubApp");
                    var deadline=DateTime.UtcNow.AddSeconds(10);
                    while(GitHubAppConnection.IsConnected(pet.Settings))
                    {
                        if(DateTime.UtcNow>deadline)throw new TimeoutException("GitHub disconnection did not complete");
                        Pump();System.Threading.Thread.Sleep(1);
                    }
                    Pump();
                    Check(!Control<Button>(dialog,"DisconnectGitHubApp").IsVisible&&
                        !GitHubAppConnection.IsConnected(pet.Store.Load()),"disconnect saves the cleared connection and refreshes the dialog");
                    Check(pet.Store.Load().GitHub.UseProxy&&pet.Store.Load().GitHub.ProxyAddress=="http://127.0.0.1:17890/",
                        "Disconnect clears the account and retains the independent GitHub push network setting");
                    method.SelectedIndex=0;
                    Control<Expander>(dialog,"GitHubConnectionAdvanced").IsExpanded=false;
                    CaptureAppManagement(dialog,"plugins-github-gcm.png");
                });
                WithManagementDialog(page,host,"ManageGitHubApp","GitHubAppManagement",dialog=>
                {
                    var authorize=Control<Button>(dialog,"ConnectOfficialGitHubApp");
                    var install=Control<Button>(dialog,"InstallOfficialGitHubApp").Tag as Uri;
                    var access=Control<Button>(dialog,"ManageOfficialGitHubAppAccess");
                    Check(authorize.IsVisible&&authorize.IsEnabled&&
                        !All<PasswordBox>(dialog).Any(box=>box.Name=="GitHubAppToken"),
                        "With no saved GitHub account, management opens directly to browser authorization");
                    Check(Equals(install,new Uri("https://github.com/apps/deskpet-ebao/installations/new")),
                        "The official method links to selecting the App installation's repositories on GitHub");
                    Check(access.IsVisible&&Equals(access.Tag,new Uri("https://github.com/settings/installations")),
                        "The official method links to management of existing GitHub App installations");
                    Check(!Control<Button>(dialog,"CancelOfficialGitHubAppAuthorization").IsVisible&&
                        !Control<ComboBox>(dialog,"OfficialGitHubAppRepositories").IsVisible,
                        "Cancellation appears only during authorization and repository selection requires a connected account");
                    CaptureAppManagement(dialog,"plugins-github-official.png");

                    pet.Settings.GitHub.Protocol=GitHubClient.OfficialAppProtocol;
                    pet.Settings.GitHub.OAuthRegistrationId="missing-account-fixture";
                    pet.Settings.GitHub.ApiKey="github_pat_legacy_fixture";
                    pet.Settings.GitHubLocalAccount="detached-fixture";
                    pet.Settings.GitHubRepository="fixture/previous";
                    gitHubCard.Refresh();Pump();
                    var disconnect=Control<Button>(dialog,"DisconnectGitHubApp");
                    Check(!GitHubAppConnection.IsConnected(pet.Settings)&&disconnect.IsVisible&&
                        !Control<ComboBox>(dialog,"OfficialGitHubAppRepositories").IsVisible,
                        "A missing official credential cannot fall back to a saved PAT and can still be disconnected");
                    Click(dialog,"DisconnectGitHubApp");
                    var deadline=DateTime.UtcNow.AddSeconds(10);
                    while(GitHubClient.UsesOfficialApp(pet.Settings))
                    {
                        if(DateTime.UtcNow>deadline)throw new TimeoutException("Official GitHub App disconnection did not complete");
                        Pump();System.Threading.Thread.Sleep(1);
                    }
                    var saved=pet.Store.Load();
                    Check(String.IsNullOrEmpty(saved.GitHub.OAuthRegistrationId)&&String.IsNullOrEmpty(saved.GitHubLocalAccount)&&
                        String.IsNullOrEmpty(saved.GitHubRepository)&&saved.GitHub.UseProxy,
                        "Official disconnection clears its saved account and default repository while retaining the push proxy");
                });
                ThemeManager.Apply("dark");Pump();
                WithManagementDialog(page,host,"ManageGmailApp","GmailAppManagement",dialog=>
                {
                    var method=Control<ComboBox>(dialog,"GmailConnectionMethod");
                    Check(method.Items.Count==2&&method.SelectedIndex==0,"Gmail defaults to the recommended browser method");
                    var connect=Control<Button>(dialog,"GmailConnect");
                    var import=Control<Button>(dialog,"GmailImportOAuthClient");
                    var cloud=Control<Button>(dialog,"OpenGmailCloudSetup");
                    var gmailSend=Control<CheckBox>(dialog,"GmailAllowSending");
                    Check(!connect.IsVisible&&import.IsVisible&&cloud.IsVisible&&!Control<Button>(dialog,"GmailView").IsVisible,
                        "A missing client offers setup and import instead of an authorization or mailbox action");
                    Check(!gmailSend.IsVisible,"Gmail requires a connected account before sending can be enabled");
                    Check(Equals(cloud.Tag,new Uri("https://console.cloud.google.com/auth/clients")),"Gmail setup opens Google's OAuth clients page");
                    CaptureAppManagement(dialog,"plugins-gmail-browser.png");
                    method.SelectedIndex=1;Pump();
                    Check(Control<TextBlock>(dialog,"GmailConnectionMethodHeading").Text==TextResources.Get("apps.gmail.management.customHeading")&&import.IsVisible&&!connect.IsVisible,
                        "Selecting a custom client shows its setup actions and explanation");
                    var apiSetup=Control<Button>(dialog,"OpenGmailApiSetup");
                    Check(apiSetup.IsVisible&&Equals(apiSetup.Tag,new Uri("https://console.cloud.google.com/apis/library/gmail.googleapis.com")),
                        "The custom client method links to enabling Gmail API in the same project");
                    string clientFile=Path.Combine(fixture,"gmail-desktop-client.json");
                    File.WriteAllText(clientFile,"{\"installed\":{\"client_id\":\"123-plugins-ui.apps.googleusercontent.com\",\"client_secret\":\"desktop-fixture\"}}");
                    pet.GmailApp.ImportClientAsync(clientFile,System.Threading.CancellationToken.None).GetAwaiter().GetResult();
                    gmailCard.Refresh();Pump();
                    Check(connect.IsVisible&&connect.IsEnabled&&cloud.IsVisible&&!Control<Button>(dialog,"GmailView").IsVisible,
                        "An imported client enables browser authorization without opening the mailbox");
                    method.SelectedIndex=0;Pump();
                    Check(connect.IsVisible&&!import.IsVisible&&!cloud.IsVisible,
                        "The ready recommended method presents browser authorization without client setup actions");
                    var gmailWeb=Control<Button>(dialog,"OpenGmailWeb");
                    Check(gmailWeb.IsEnabled&&Equals(gmailWeb.Tag,new Uri("https://mail.google.com/")),
                        "Gmail keeps its separate web mailbox link");
                    Check(Equals(Control<Button>(dialog,"ManageGoogleAccountAccess").Tag,new Uri("https://myaccount.google.com/connections")),
                        "Gmail management links to Google Account permissions");
                    Save((FrameworkElement)dialog.Content,"plugins-gmail-management-dark.png");
                    new GmailAppTokenStore(pet.Store.DirectoryPath).Write(new GmailAppCredentials
                    {
                        ClientId="123-plugins-ui.apps.googleusercontent.com", EmailAddress="fixture@example.test",
                        AccessToken="plugin-ui-fixture-access", RefreshToken="plugin-ui-fixture-refresh", ExpiresUtc=DateTimeOffset.UtcNow.AddHours(1)
                    });
                    gmailCard.Refresh();Pump();
                    Check(gmailSend.IsVisible&&gmailSend.IsEnabled&&gmailSend.IsChecked==false&&Control<Button>(dialog,"GmailView").IsVisible,
                        "A connected Gmail account can read mail with sending disabled by default");
                    CaptureAppManagement(dialog,"plugins-gmail-connected.png");
                });
                foreach(var provider in new[]
                {
                    new { Id="QQMail", Image="qq-mail", Web="https://mail.qq.com/", Setup="apps.personalMail.qqSetup", Provider=PersonalMailProvider.QQ, Address="fixture@qq.com" },
                    new { Id="NetEaseMail", Image="netease-mail", Web="https://email.163.com/", Setup="apps.personalMail.netEaseSetup", Provider=PersonalMailProvider.NetEase, Address="fixture@126.com" }
                })
                {
                    var card=Control<PersonalMailConnectionRow>(page,provider.Id+"AppRow");
                    Check(All<Button>(card).Single().Name=="Manage"+provider.Id+"App",provider.Id+" exposes its own management card");
                    PasswordBox enteredCode=null;
                    WithManagementDialog(page,host,"Manage"+provider.Id+"App",provider.Id+"AppManagement",dialog=>
                    {
                        var address=Control<TextBox>(dialog,provider.Id+"Email");
                        enteredCode=Control<PasswordBox>(dialog,provider.Id+"AuthorizationCode");
                        var connect=Control<Button>(dialog,provider.Id+"Connect");
                        var viewInbox=Control<Button>(dialog,provider.Id+"Inbox");
                        var disconnect=Control<Button>(dialog,provider.Id+"Disconnect");
                        var allowSending=Control<CheckBox>(dialog,provider.Id+"AllowSending");
                        Check(address.IsVisible&&enteredCode.IsVisible&&enteredCode.Password.Length==0&&!connect.IsEnabled,
                            provider.Id+" starts with an empty masked client authorization code field");
                        Check(Equals(Control<Button>(dialog,provider.Id+"Web").Tag,new Uri(provider.Web))&&
                            Control<TextBlock>(dialog,provider.Id+"SetupInstructions").Text==TextResources.Get(provider.Setup),
                            provider.Id+" links to the provider and explains its authorization steps");
                        Check(!viewInbox.IsVisible&&!disconnect.IsVisible,
                            provider.Id+" shows mailbox actions after validation");
                        Check(!allowSending.IsVisible,
                            provider.Id+" requires a connected account before sending can be enabled");
                        CaptureAppManagement(dialog,"plugins-"+provider.Image+"-setup.png");
                        address.Text=provider.Address;
                        enteredCode.Password="fixture-client-code";
                        Pump();
                        Check(connect.IsEnabled,provider.Id+" enables manual validation after both fields are entered");

                        var accounts=new PersonalMailStore(pet.Store.DirectoryPath,provider.Provider);
                        accounts.Write(new PersonalMailAccount(provider.Address,PersonalMailService.HostForEmail(provider.Provider,provider.Address),
                            "fixture-client-code",Guid.NewGuid().ToString("N")));
                        card.Refresh();Pump();
                        Check(viewInbox.IsVisible&&disconnect.IsVisible&&!address.IsVisible&&allowSending.IsVisible&&allowSending.IsChecked==false,
                            provider.Id+" shows its connected mailbox and defaults to read-only use");
                        CaptureAppManagement(dialog,"plugins-"+provider.Image+"-connected.png");
                        allowSending.IsChecked=true;Pump();
                        Check(accounts.Read().SendEnabled,provider.Id+" saves explicit permission for its connected account");
                        Click(dialog,provider.Id+"Disconnect");
                        Check(accounts.Read()==null&&!viewInbox.IsVisible&&!allowSending.IsVisible,
                            provider.Id+" clears its account and send permission on disconnect");
                    });
                    Check(enteredCode!=null&&enteredCode.Password.Length==0,provider.Id+" clears the draft authorization code when the dialog closes");
                }
                ThemeManager.Apply("light");Pump();
                host.Width=1050;Pump();
                VerifyMailReview(host);
                Click(page,"PluginsMcpTab");
                Check(ReferenceEquals(Control<TextBox>(page,"McpServerName"),mcpName)&&mcpName.Text=="unsaved plugin fixture",
                    "visiting Apps preserves the unsaved MCP editor");
                Check(pet.McpConnections.Status.Length==0&&!File.Exists(Path.Combine(fixture,"executed.txt")),"opening tabs importing and viewing skills never connects MCP or executes bundled scripts");
                Control<TextBox>(page,"McpServerEndpoint").Text="https://localhost.invalid/mcp";Click(page,"SaveMcpServers");
                var saving=(System.Threading.Tasks.Task<bool>)typeof(PetWindow).GetField("explicitSettingsSave",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(pet);
                if(saving!=null){var deadline=DateTime.UtcNow.AddSeconds(15);while(!saving.IsCompleted){if(DateTime.UtcNow>deadline)throw new TimeoutException("MCP save did not complete");Pump();System.Threading.Thread.Sleep(1);}Check(saving.GetAwaiter().GetResult(),"actual MCP save completes successfully");Pump();}
                Check((string)Control<Button>(page,"PluginsMcpTab").Content=="MCP  1"&&!page.HasUnsavedEdits,"MCP tab count updates only after the actual configuration saves");Save(page,"plugins-mcp.png");ThemeManager.Apply("dark");Pump();Check(((SolidColorBrush)Control<Button>(page,"PluginsMcpTab").Background).Color!=((SolidColorBrush)page.Background).Color,"existing MCP tab retains a distinct selected surface after theme switching");Save(page,"plugins-mcp-dark.png");Click(page,"PluginsSkillsTab");Check(((SolidColorBrush)Control<Button>(page,"PluginsSkillsTab").Background).Color!=((SolidColorBrush)page.Background).Color,"switching tabs in dark mode moves the distinct selected surface");ThemeManager.Apply("light");Pump();
                host.Content=null;page.Dispose();page=new PluginsPage(pet);host.Content=page;Pump();Check(!All<CheckBox>(page).Single(c=>c.Name=="ManagedSkillEnabled"&&(string)c.Tag=="writing-helper").IsChecked.Value,"reopening the page retains the disabled skill state");
                All<Button>(page).Single(b=>b.Name=="ManagedSkillDetails"&&(string)b.Tag=="writing-helper").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Click(page,"RemoveManagedSkill");Click(page,"RemoveManagedSkill");Check(new ManagedSkillLibrary(directory).List().Count==1&&File.Exists(Path.Combine(first,"SKILL.md")),"confirmed removal unregisters the managed skill while preserving the source");
                Check(pet.McpConnections.Status.Length==0&&!File.Exists(Path.Combine(fixture,"executed.txt")),"saved configuration and final navigation still perform no automatic connection or script execution");
                Console.WriteLine("Plugins UI tests: "+checks+" passed. Evidence: "+evidence);return 0;
            }catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}
            finally{if(host!=null)host.Close();if(page!=null)page.Dispose();if(pet!=null)pet.Close();app.Shutdown();}
        }

        static void VerifyMailReview(Window owner)
        {
            var delivery=new System.Threading.Tasks.TaskCompletionSource<bool>();
            MailSendMessage approved=null;
            int sends=0;
            var composer=new MailComposeWindow(owner,"sender@example.test",(message,token)=>
            {
                approved=message;
                sends++;
                return delivery.Task;
            });
            composer.Show();
            Pump();
            try
            {
                Check(!Control<Button>(composer,"ConfirmMailSend").IsVisible,"send confirmation is available only after reviewing a draft");
                Control<TextBox>(composer,"MailDraftTo").Text="recipient@example.test";
                Control<TextBox>(composer,"MailDraftCc").Text="copy@example.test";
                Control<TextBox>(composer,"MailDraftBcc").Text="blind@example.test";
                var subject=Control<TextBox>(composer,"MailDraftSubject");
                subject.Text="Review required";
                Control<TextBox>(composer,"MailDraftBody").Text="A concrete email body.";
                Click(composer,"ReviewMailDraft");
                var review=Control<StackPanel>(composer,"MailComposeReview");
                var reviewedBody=Control<TextBox>(review,"ReviewedMailBody");
                Check(sends==0&&reviewedBody.IsReadOnly&&reviewedBody.Text=="A concrete email body.",
                    "opening the read-only review makes no send request");
                Check(new[]{"sender@example.test","recipient@example.test","copy@example.test","blind@example.test","Review required"}
                    .All(value=>All<TextBlock>(review).Any(text=>text.Text.Contains(value))),"mail review exposes sender and all recipient fields");
                Save((FrameworkElement)composer.Content,"plugins-mail-review-light.png");

                Click(composer,"EditReviewedMail");
                subject.Text="Verified subject";
                Click(composer,"ReviewMailDraft");
                subject.Text="Draft edit after preview";
                Click(composer,"ConfirmMailSend");
                Click(composer,"ConfirmMailSend");
                Check(sends==1&&approved.Subject=="Verified subject","confirmation dispatches the approved snapshot exactly once");
                composer.Close();
                Check(composer.IsVisible,"mail window remains open while transport result is pending");

                delivery.SetException(new IOException("fixture transport uncertainty"));
                Pump();
                Check(!Control<Button>(composer,"ConfirmMailSend").IsVisible&&subject.Text=="Draft edit after preview"&&
                    Control<TextBlock>(composer,"MailComposeStatus").Text==TextResources.Get("mailSend.error.unknown"),
                    "unknown delivery preserves the draft and requires a fresh review before another attempt");
                delivery=new System.Threading.Tasks.TaskCompletionSource<bool>();
                Click(composer,"ReviewMailDraft");
                Click(composer,"ConfirmMailSend");
                delivery.SetResult(true);
                Pump();
                Check(sends==2&&!Control<Button>(composer,"ConfirmMailSend").IsVisible&&
                    Control<TextBlock>(composer,"MailComposeStatus").Text==TextResources.Get("mailCompose.sent"),
                    "successful delivery clears the draft and removes further confirmation");
            }
            finally
            {
                if(!delivery.Task.IsCompleted){delivery.TrySetCanceled();Pump();}
                if(composer.IsVisible)composer.Close();
            }
        }
    }
}
