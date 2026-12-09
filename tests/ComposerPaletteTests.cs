using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading;
using System.Windows.Threading;
namespace Dafeiyu.Tests
{
    public static class ComposerPaletteTests
    {
        static int passed,failed;static readonly BindingFlags hidden=BindingFlags.NonPublic|BindingFlags.Instance;
        static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
        static void Run(string name,Action action){try{action();passed++;Console.WriteLine("PASS "+name);}catch(Exception e){failed++;Console.WriteLine("FAIL "+name+": "+e.Message);}}
        static System.Collections.Generic.IEnumerable<T> All<T>(DependencyObject root)where T:DependencyObject{if(root is T)yield return(T)root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var x in All<T>(VisualTreeHelper.GetChild(root,i)))yield return x;}
        static void Pump(){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate{}));}
        static void SaveWorkReference(FrameworkElement content, FrameworkElement overlay, string file)
        {
            content.UpdateLayout();
            var surface=new DrawingVisual();
            using(var draw=surface.RenderOpen())
            {
                var sizes=new Rect(0,0,content.ActualWidth,content.ActualHeight);
                draw.DrawRectangle(new VisualBrush(content),null,sizes);
                if(overlay!=null)
                {
                    var origin=content.PointToScreen(new Point());
                    var point=overlay.PointToScreen(new Point())-origin;
                    var within=PresentationSource.FromVisual(content).CompositionTarget.TransformFromDevice.Transform(point);
                    draw.DrawRectangle(new VisualBrush(overlay),null,new Rect((Point)within,new Size(overlay.ActualWidth,overlay.ActualHeight)));
                }
            }
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth),(int)Math.Ceiling(content.ActualHeight),96,96,PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var output=File.Create(file))encoder.Save(output);
        }

        static int WorkReferenceFixture()
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var fixture=Path.Combine(Directory.GetCurrentDirectory(),"work","curated-reference-fixture-"+Guid.NewGuid().ToString("N"));
            var evidence=Path.Combine(Directory.GetCurrentDirectory(),"work","curated-reference-evidence");
            Directory.CreateDirectory(fixture);Directory.CreateDirectory(evidence);
            var cfg=new PetSettings{AgentEnabled=true,AgentPlanMode=false,AutoUpdate=false,GreetingEnabled=false,ReadReplies=false,
                OnboardingState="completed",AgentWorkspace=fixture,ThemeMode="light"};
            cfg.Text=new ConnectionSettings{BaseUrl="http://127.0.0.1:1",ApiKey="fixture",Model="fixture",Protocol="openai",ToolSupport=CapabilitySupport.Supported};
            cfg.ImageProviders.Add(new ImageGenerationProvider{Id="fixture-image",
                Connection=new ConnectionSettings{BaseUrl="http://127.0.0.1:1",ApiKey="fixture",Model="fixture-image",Protocol="openai"}});
            foreach(var key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";
            var pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(fixture,"data","settings.json")),null);
            ChatWindow chat=null;
            try
            {
                string pluginPath=Path.Combine(fixture,"plugin");Directory.CreateDirectory(pluginPath);
                File.WriteAllText(Path.Combine(pluginPath,"review.md"),"Return a concise record of the requested review.");
                var manifest=new PluginManifest{
                    name="palette-review",version="1.0.0",description="检查交付内容和后续步骤",
                    extensions=new System.Collections.Generic.Dictionary<string,PluginExtension>{
                        {PluginPackageReader.ExtensionKey,new PluginExtension{apiVersion=1,displayName="工作交付",actions=new[]{
                            new PluginAction{id="review",title="整理交付说明",description="整理工作成果和交接要点",
                                type="runAgentPreset",input="request",preset="review.md"}
                        }}}
                    }
                };
                File.WriteAllText(Path.Combine(pluginPath,"plugin.json"),PluginPackageReader.Json.Serialize(manifest));
                using(var package=new PluginPackageReader().Prepare(pluginPath,CancellationToken.None))pet.Plugins.Install(package);
                string skillPath=Path.Combine(fixture,"skill");Directory.CreateDirectory(skillPath);
                File.WriteAllText(Path.Combine(skillPath,"SKILL.md"),"---\\nname: release-review\\ndescription: 检查发布说明和验证记录\\n---\\nReview the user's release scope.".Replace("\\n","\n"));
                new ManagedSkillLibrary(ManagedSkillLibrary.ActiveDirectory).Import(skillPath);
                var project=new ProjectDefinition{Id="curated-reference-fixture",Name="DeskPet",Workspace=fixture};
                var conversation=new ConversationDefinition{Id=Guid.NewGuid().ToString("N"),Name="工作工具引用",Mode="work"};
                var workspace=pet.Workspaces.CreateWorkspace(project,conversation);
                chat=new ChatWindow(pet,workspace){Width=1150,Height=780};chat.Show();chat.Activate();Pump();
                var input=All<MarkdownEditor>(chat).Single(t=>t.Name=="MessageInput");
                var composer=(ConversationComposer)typeof(ChatWindow).GetField("composer",hidden).GetValue(chat);
                composer.SnapshotTargetProvider=()=>new ApplicationSnapshotTarget{AppName="ChatGPT",Title="ChatGPT"};
                var popup=(Popup)typeof(ConversationComposer).GetField("triggerPopup",hidden).GetValue(composer);
                var content=(FrameworkElement)chat.Content;
                input.Focus();Pump();
                var placeholder=ChatUi.GetComposerPlaceholder(input);
                double blankPlaceholderTop=placeholder.TranslatePoint(new Point(),input).Y;
                SaveWorkReference(content,null,Path.Combine(evidence,"work-composer-without-reference.png"));
                input.Text="/";input.CaretIndex=1;Pump();
                var slashLabels=All<TextBlock>(popup.Child).Select(x=>x.Text).ToArray();
                Check(popup.IsOpen && slashLabels.Contains("目标") && !slashLabels.Contains("技能") &&
                    !slashLabels.Contains("release-review"),"slash opens the Work commands without installed skills");
                input.Text="/release-review";input.CaretIndex=input.Text.Length;Pump();
                Check(!All<Grid>(popup.Child).Any(item=>item.Name=="ComposerCommand"),
                    "filtering slash commands cannot find a skill");
                input.Text="请帮我准备发布说明 @";input.CaretIndex=input.Text.Length;Pump();
                double plainTextTop=input.GetRectFromCharacterIndex(0).Top;
                Check(popup.IsOpen,"the Work @ palette opened above the composer");
                var groups=All<TextBlock>(popup.Child).Where(x=>x.Name=="ComposerCommandGroup").Select(x=>x.Text).ToArray();
                Check(groups.SequenceEqual(new[]{"添加","设置","技能","插件","工具"}),
                    "Work @ groups appear out of order: "+String.Join(" → ",groups));
                var titles=All<TextBlock>(popup.Child).Select(x=>x.Text).ToArray();
                foreach(string name in new[]{"文件和文件夹","附加 ChatGPT","模型配置","工作设置","Plugin Creator","先提问","查找项目文件","读取 GitHub 仓库","构建项目","测试项目","生成图片","整理交付说明","release-review"})
                    Check(titles.Contains(name),"expected curated item is absent: "+name);
                SaveWorkReference(content,(FrameworkElement)popup.Child,Path.Combine(evidence,"work-at-menu-ordered.png"));
                All<ScrollViewer>(popup.Child).Single().ScrollToBottom();Pump();
                SaveWorkReference(content,(FrameworkElement)popup.Child,Path.Combine(evidence,"work-at-menu-ordered-scroll.png"));

                input.Text="请帮我准备发布说明 @release-review";input.CaretIndex=input.Text.Length;Pump();
                var skillRow=All<Grid>(popup.Child).Single(item=>item.Name=="ComposerCommand");
                skillRow.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonUpEvent});Pump();
                var skillReference=workspace.Session.DraftWorkReference;
                Check(!popup.IsOpen && skillReference.Tool==WorkToolReference.Skill && skillReference.Skill=="release-review" &&
                    input.Text=="请帮我准备发布说明 ","@ still inserts a structured skill reference and preserves the user's prompt");
                typeof(ConversationComposer).GetMethod("PrepareWorkReference",hidden).Invoke(composer,new object[]{skillReference,input.Text});
                input.Select(0,0);
                input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(input),Environment.TickCount,Key.Back){RoutedEvent=Keyboard.PreviewKeyDownEvent});
                input.Text="请帮我准备发布说明 @先提问";input.CaretIndex=input.Text.Length;Pump();
                var row=All<Grid>(popup.Child).Single(item=>item.Name=="ComposerCommand");
                row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonUpEvent});Pump();
                Check(!popup.IsOpen&&workspace.Session.DraftWorkReference.Tool==WorkToolReference.AskUser&&
                    input.Text=="请帮我准备发布说明 "&&workspace.Session.History.Messages.Count==0&&!workspace.Queue.IsRunning,
                    "selecting references preserves prompt and never sends it");
                double referenceTextTop=input.GetRectFromCharacterIndex(0).Top;
                Check(Math.Abs(referenceTextTop-plainTextTop)<=.75,
                    "adding a reference moves the first text line ("+plainTextTop+" → "+referenceTextTop+")");
                SaveWorkReference(content,null,Path.Combine(evidence,"work-at-selected-reference.png"));
                input.Text="";Pump();
                double referencePlaceholderTop=placeholder.TranslatePoint(new Point(),input).Y;
                Check(placeholder.IsVisible&&Math.Abs(referencePlaceholderTop-blankPlaceholderTop)<=.75,
                    "the empty hint jumps after adding a reference ("+blankPlaceholderTop+" → "+referencePlaceholderTop+")");
                SaveWorkReference(content,null,Path.Combine(evidence,"work-composer-with-reference.png"));
                input.Text="请帮我准备发布说明 ";Pump();
                input.Select(0,0);var backspace=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(input),Environment.TickCount,Key.Back){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                input.RaiseEvent(backspace);Pump();
                Check(backspace.Handled&&workspace.Session.DraftWorkReference==null&&input.Text=="请帮我准备发布说明 ","Backspace removes only the structured reference");
                Check(WorkToolReferences.Instruction(WorkToolReference.AskUser,null,false,false).Contains("ask_user")&&
                    WorkToolReferences.Instruction(WorkToolReference.Skill,"release-review",true,false).Contains("deskpet_load_skill")&&
                    WorkToolReferences.Instruction(WorkToolReference.GenerateImage,null,true,false)=="",
                    "trusted adapter references select actual enabled tool names");
                cfg.AgentPlanMode=true;project.PlanMode=true;input.Text="@";input.CaretIndex=1;Pump();
                var planTitles=All<TextBlock>(popup.Child).Select(x=>x.Text).ToArray();
                Check(planTitles.Contains("先提问")&&planTitles.Contains("读取 GitHub 仓库")&&
                    !planTitles.Contains("构建项目")&&!planTitles.Contains("测试项目")&&!planTitles.Contains("生成图片")&&!planTitles.Contains("整理交付说明"),
                    "read-only plan mode excludes write-capable references");
                Console.WriteLine("Curated Work @ palette and WPF captures passed: "+evidence);
                return 0;
            }
            catch(Exception error){Console.Error.WriteLine(error);return 1;}
            finally{if(chat!=null)chat.Close();pet.Close();app.Shutdown();}
        }
        static void DetachedWorkReferenceCanBeRemoved()
        {
            var input=new MarkdownEditor{Text="keep the draft"};
            input.SetInlinePrefix("Work reference");
            var line=(System.Windows.Documents.Paragraph)input.Document.Blocks.FirstBlock;
            var badge=line.Inlines.OfType<System.Windows.Documents.InlineUIContainer>().Single();
            int removed=0;
            input.InlinePrefixRemoved+=delegate{removed++;};

            line.Inlines.Remove(badge);
            input.CaretIndex=input.Text.Length;
            Check(!input.RemoveInlinePrefixAtCaret()&&removed==0,"Backspace within the text does not clear the detached reference");
            input.Select(0,4);
            Check(!input.RemoveInlinePrefixAtCaret()&&removed==0,"an active selection still receives ordinary Backspace");
            input.CaretIndex=0;
            Check(!input.CaretPosition.IsInSameDocument(badge.ElementEnd),"removing the inline detaches its text position");
            Check(input.RemoveInlinePrefixAtCaret()&&removed==1&&input.Text=="keep the draft",
                "Backspace at the beginning clears a detached reference and preserves the draft");
            Check(!input.RemoveInlinePrefixAtCaret()&&removed==1,"the reference removal is raised only once");
        }

        [STAThread] public static int Main(string[] args){if(args.Contains("--work-tool-screenshots"))return WorkReferenceFixture();var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};var cfg=new PetSettings{AgentEnabled=false,AutoUpdate=false,GreetingEnabled=false,ReadReplies=false};foreach(var key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";var pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"palette-"+Guid.NewGuid().ToString("N"),"settings.json")),null);var chat=new ChatWindow(pet);chat.Show();Pump();var input=All<MarkdownEditor>(chat).Single(t=>t.Name=="MessageInput");var composer=typeof(ChatWindow).GetField("composer",hidden).GetValue(chat);var type=composer.GetType();var popup=(Popup)type.GetField("triggerPopup",hidden).GetValue(composer);
            try{
                Run("Backspace after a rich text edit detaches the Work reference",DetachedWorkReferenceCanBeRemoved);
                Run("hidden quick chat never opens a palette when the shared full-chat draft changes",delegate{
                    var quick=new QuickChatWindow(pet);try{
                        quick.Show();Pump();var quickInput=All<MarkdownEditor>(quick).Single();quickInput.Focus();quickInput.Text="@";quickInput.CaretIndex=1;Pump();
                        var quickComposer=typeof(QuickChatWindow).GetField("composer",hidden).GetValue(quick);var quickPopup=(Popup)type.GetField("triggerPopup",hidden).GetValue(quickComposer);
                        Check(quickPopup.IsOpen,"visible quick-chat palette did not open");quick.Hide();chat.Activate();input.Focus();Pump();
                        Check(!quickPopup.IsOpen,"hiding quick chat left its palette open");
                        foreach(string trigger in new[]{"/","@"}){input.Text="";input.Text=trigger;input.CaretIndex=1;Pump();Check(popup.IsOpen,"full-chat palette did not open for "+trigger);Check(!quickPopup.IsOpen,"shared draft opened the hidden quick-chat palette for "+trigger);Check(quickInput.Text==trigger,"shared draft stopped synchronizing");}
                    }finally{quick.Close();input.Text="";input.Focus();Pump();}
                });
                Run("slash menu is grouped, scrollable and bounded by the composer",delegate{input.Text="/";input.CaretIndex=input.Text.Length;Pump();Check(popup.IsOpen&&All<ScrollViewer>(popup.Child).Any(s=>s.MaxHeight<=400),"command menu is not bounded/scrollable");Check(All<TextBlock>(popup.Child).Any(t=>t.Name=="ComposerCommandGroup"),"command groups missing");Check(((FrameworkElement)popup.Child).Width<=chat.ActualWidth-20,"menu exceeds chat width");});
                Run("mouse command removes only its trigger fragment and preserves the draft",delegate{input.Text="草稿 /导出记录 后缀";input.CaretIndex="草稿 /导出记录".Length;Pump();var rows=(System.Collections.IList)type.GetField("triggerRows",hidden).GetValue(composer);Check(rows.Count==1,"filter did not narrow to export");((Border)rows[0]).Child.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonUpEvent});Check(!input.Text.Contains("/导出记录")&&input.Text.StartsWith("草稿")&&input.Text.EndsWith("后缀"),"mouse command left trigger text or lost draft");});
                Run("slash side-chat command opens a temporary pane and preserves surrounding draft",delegate{input.Text="草稿 /侧边 后缀";input.CaretIndex="草稿 /侧边".Length;Pump();var rows=(System.Collections.IList)type.GetField("triggerRows",hidden).GetValue(composer);Check(rows.Count==1,"slash menu lacks the side-chat command");((Border)rows[0]).Child.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonUpEvent});Pump();Check(All<SideChatPane>(chat).Count()==1&&input.Text.StartsWith("草稿")&&input.Text.EndsWith("后缀")&&!input.Text.Contains("/侧边"),"side-chat command did not open its pane or preserve the draft");});
                Run("unavailable snapshot is disabled rather than executing a blank action",delegate{
                    var snapshotComposer=(ConversationComposer)composer;var previousProvider=snapshotComposer.SnapshotTargetProvider;int probes=0;
                    try{
                        // Narrow runners put the side chat in a tab that hides the
                        // main editor. Reproduce that layout, then close the real tab
                        // before asking the main editor to own a command palette.
                        chat.Width=900;Pump();chat.Activate();
                        var sideInput=All<MarkdownEditor>(chat).Single(t=>t.Name=="SideChatInput");sideInput.Focus();Pump();
                        Check(!input.IsVisible&&sideInput.IsKeyboardFocusWithin,"compact side-chat fixture did not hide the main editor and own focus");
                        snapshotComposer.SnapshotTargetProvider=delegate{probes++;return null;};
                        input.Text="@快照";input.CaretIndex=input.Text.Length;Pump();
                        Check(!popup.IsOpen&&probes==0,"hidden main editor opened a snapshot palette or queried its target");input.Text="";Pump();
                        var closeSideChat=All<Button>(chat).Single(b=>b.Name=="ClosePreviewTab");Check(closeSideChat.IsVisible&&closeSideChat.IsEnabled,"side-chat close button is unavailable");
                        closeSideChat.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                        Check(input.IsVisible&&!All<SideChatPane>(chat).Any(),"closing the side-chat tab did not restore the visible main editor");
                        chat.Activate();input.Focus();Pump();Check(input.IsKeyboardFocusWithin,"snapshot fixture could not focus the main editor (visible="+input.IsVisible+", width="+chat.ActualWidth+")");
                        input.Text="@快照";input.CaretIndex=input.Text.Length;Pump();
                        Check(popup.IsOpen&&probes>0,"snapshot palette did not open with the unavailable target provider");
                        var row=All<Grid>(popup.Child).Single(e=>e.Name=="ComposerCommand");
                        Check(All<TextBlock>(row).Any(t=>t.Text=="附加应用快照")&&!row.IsEnabled,"unavailable snapshot appears enabled or does not match the filtered command");
                        string draft=input.Text;int attachments=snapshotComposer.SnapshotPendingAttachments().Count;
                        row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonUpEvent});Pump();
                        Check(input.Text==draft&&snapshotComposer.SnapshotPendingAttachments().Count==attachments&&popup.IsOpen,"disabled snapshot consumed the draft or attempted to add an attachment");
                    }finally{snapshotComposer.SnapshotTargetProvider=previousProvider;input.Text="";Pump();}
                });
                Run("chat header omits removed clear and export buttons; export remains in the file command",delegate{Check(!All<Button>(chat).Any(b=>b.Name=="ClearChat")&&!All<Button>(chat).Any(b=>b.Name=="ExportChat"&&b.IsVisible)&&All<Button>(chat).Any(b=>b.Name=="AppMenuFile"),"header actions do not match requested scope");});
            }finally{chat.Close();pet.Close();app.Shutdown();}Console.WriteLine("Composer palette tests: "+passed+" passed, "+failed+" failed");return failed==0?0:1;
        }
    }
}
