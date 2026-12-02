using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
namespace Dafeiyu.Tests
{
    public static class FinalOutputFilesTests
    {
        static int checks;static void Check(bool ok,string text){if(!ok)throw new Exception(text);checks++;Console.WriteLine("PASS "+text);}
        static IEnumerable<T> All<T>(DependencyObject p)where T:DependencyObject{if(p is T)yield return(T)p;for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++)foreach(var t in All<T>(VisualTreeHelper.GetChild(p,i)))yield return t;}
        [STAThread]public static int Main()
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};PetWindow pet=null;
            try{
                string root=Path.Combine(Directory.GetCurrentDirectory(),"work","permissions","outputs-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);string zip=Path.Combine(root,"交付 (最终).zip"),html=Path.Combine(root,"背景板.html");File.WriteAllBytes(zip,new byte[]{80,75,3,4,0,255});File.WriteAllText(html,"<h1>测试交付</h1>");
                var cfg=new PetSettings{AutoUpdate=false,GreetingEnabled=false,ShowPredictedMessages=false,OnboardingState="completed",AgentWorkspace=root};foreach(string key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(root,"data","settings.json")),null);
                var message=new ChatMessage("assistant","文件已准备好。\n\n[下载压缩包](<"+new Uri(zip).AbsoluteUri+">)\n\n[网页](<"+new Uri(html).AbsoluteUri+">)");var history=new StackPanel();var host=new Window{Content=history,Width=720,Height=650};var view=new ChatMessageView(message,history,pet,host);history.Children.Add(view);host.Show();host.UpdateLayout();Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate{}));
                var cards=All<Border>(view).Where(b=>b.Name=="OutputFileCard").ToArray();Check(cards.Length==2,"final local ZIP and HTML links render two deliverable cards");
                foreach(var card in cards){var names=card.ContextMenu.Items.OfType<MenuItem>().Select(i=>i.Header as string).ToArray();Check(new[]{"打开文件","打开方式…","另存为…","复制路径","复制文件内容","在资源管理器中打开"}.All(names.Contains),"output card retains all existing file actions");}
                Check(cards.All(card=>card.ContextMenu.Items.OfType<MenuItem>().Single(i=>(string)i.Header=="打开方式…").HasItems),"every output card exposes an expandable Open with submenu");
                Check(!cards[0].ContextMenu.Items.OfType<MenuItem>().Single(i=>(string)i.Header=="复制文件内容").IsEnabled,"binary ZIP keeps copy-content entry disabled");
                var summary=new AgentChangeSummaryCard(p=>{});var task=new AgentTaskState{Workspace=root,Status="complete"};task.Changes.Add(new AgentChange{Path=html,Status="modified",AddedLines=1,RemovedLines=0});summary.Refresh(task);view.SetChangeSummary(summary);host.UpdateLayout();
                Check(cards[0].TranslatePoint(new Point(),view).Y>=summary.TranslatePoint(new Point(0,summary.ActualHeight),view).Y&&All<StackPanel>(view).Single(p=>p.Name=="ReplyActions").TranslatePoint(new Point(),view).Y>=cards[1].TranslatePoint(new Point(0,cards[1].ActualHeight),view).Y,"delivery cards appear after edited-files summary and before reply actions");
                var bitmap=new RenderTargetBitmap((int)host.ActualWidth,(int)host.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(host);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var output=File.Create(Path.Combine(Directory.GetCurrentDirectory(),"work","permissions","final-output-files.png")))png.Save(output);
                ReplyFileReference reference;Check(ReplyFileReference.TryCreate(new Uri(html).AbsoluteUri,null,out reference)&&reference.ReadText()=="<h1>测试交付</h1>","copy-content backend reads actual UTF-8 delivery file");
                var large=new byte[ChatAttachment.MaximumBytes+1024];large[0]=80;large[large.Length-1]=255;File.WriteAllBytes(zip,large);Check(ReplyFileReference.TryCreate(new Uri(zip).AbsoluteUri,null,out reference),"large binary delivery is a reference, not an upload attachment");string saved=Path.Combine(root,"另存.zip");reference.SaveTo(saved);Check(File.ReadAllBytes(saved).SequenceEqual(large),"save-as backend preserves binary bytes beyond upload limits");
                string bad="[web](https://example.com/a.zip) [remote](file://server/share/a.zip) [duplicate](<"+new Uri(zip).AbsoluteUri+">) [same](<"+new Uri(zip).AbsoluteUri+">)\n\n```md\n[example](<"+new Uri(html).AbsoluteUri+">)\n```";Check(ReplyFileReference.Parse(bad).Count==1,"reference parser skips remote URLs, examples in code and duplicate paths");
                var store=new HistoryStore(Path.Combine(root,"history"));store.SaveAsync("fixture",new[]{message}).GetAwaiter().GetResult();var restored=store.Load("fixture").Single();Check(ReplyFileReference.Parse(restored.Content).Count==2,"delivery links survive encrypted history reopen without uploading file bytes");
                var pending=new ChatMessage("assistant",message.Content,"pending","pending","text");view.Update(pending);Check(!All<Border>(view).Any(b=>b.Name=="OutputFileCard"),"streaming output does not expose partial deliverables");view.Update(message);view.Update(message.Copy());Check(All<Border>(view).Count(b=>b.Name=="OutputFileCard")==2,"completion publishes delivery cards once");
                File.Delete(html);history.Children.Clear();var reopened=new ChatMessageView(restored,history,pet,host);history.Children.Add(reopened);host.UpdateLayout();var unavailable=All<Border>(reopened).Single(b=>b.Name=="OutputFileCard"&&(b.ToolTip as string)==html);Check(!unavailable.ContextMenu.Items.OfType<MenuItem>().Single(i=>(string)i.Header=="打开文件").IsEnabled&&unavailable.ContextMenu.Items.OfType<MenuItem>().Single(i=>(string)i.Header=="复制路径").IsEnabled,"missing historical files remain visible with unavailable actions");
                int invoked=0;var menu=FileActionsMenu.Create(()=>invoked++,()=>invoked++,()=>invoked++,()=>invoked++,()=>invoked++,()=>invoked++);foreach(MenuItem item in menu.Items)if(!item.HasItems)item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));((MenuItem)((MenuItem)menu.Items[1]).Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Check(invoked==6,"shared file menu invokes each action once including the nested system picker");
                int discovered=0,selected=0,chooser=0;string opened=null;string chosenPath=Path.Combine(root,"中文 (最终) output.txt");var registered=new List<OpenWithApplication>{new OpenWithApplication("Fixture document app",path=>{selected++;opened=path;})};
                var choices=FileActionsMenu.Create(()=>{},()=>chooser++,()=>{},()=>{},()=>{},()=>{},true,true,()=>{discovered++;return registered;},application=>application.Open(chosenPath));var with=(MenuItem)choices.Items[1];
                Check(with.HasItems&&discovered==0,"creating the submenu does not enumerate or launch applications");with.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent,with));
                Check(discovered==1&&with.Items.Count==3&&((MenuItem)with.Items[0]).Header as string=="Fixture document app"&&with.Items[1] is Separator,"opening submenu lists discovered applications before the other-app picker");
                ((MenuItem)with.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Check(selected==1&&opened==chosenPath&&chooser==0,"application selection receives the exact Unicode path with spaces and parentheses without invoking the picker");
                ((MenuItem)with.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Check(chooser==1&&selected==1,"other-app item invokes only the system picker");
                registered.Clear();with.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent,with));Check(discovered==2&&with.Items.Count==1,"reopening refreshes associations and retains picker when no application is registered");
                var attachment=new ChatMessage("user","");attachment.SetAttachments(new[]{ChatAttachment.FromText("未落盘.txt","fixture")});var attachmentView=new ChatMessageView(attachment,history,pet,host);history.Children.Add(attachmentView);host.UpdateLayout();
                Check(All<Border>(attachmentView).Single(card=>card.ContextMenu!=null).ContextMenu.Items.OfType<MenuItem>().Single(i=>(string)i.Header=="打开方式…").HasItems,"uploaded attachment cards use the same expandable Open with menu");
                Check(WindowsOpenWith.Applications("extensionless").Count==0,"extensionless files retain picker without unrelated application guesses");
                var native=WindowsOpenWith.Applications("说明 (最终).txt");Check(native.Count>0&&native.All(application=>!String.IsNullOrWhiteSpace(application.Name)),"Windows Shell enumerates actual registered text handlers with display names");Console.WriteLine("Registered text apps: "+String.Join(", ",native.Select(application=>application.Name)));
                var attachmentCard=All<Border>(attachmentView).Single(card=>card.ContextMenu!=null);var actualMenu=attachmentCard.ContextMenu;actualMenu.PlacementTarget=attachmentCard;actualMenu.IsOpen=true;var actualWith=(MenuItem)actualMenu.Items[1];actualWith.IsSubmenuOpen=true;Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate{}));
                Check(actualWith.IsSubmenuOpen&&actualWith.Items.OfType<MenuItem>().Select(item=>item.Header as string).Take(native.Count).SequenceEqual(native.Select(application=>application.Name)),"actual rendered attachment submenu exposes the registered applications");
                var popup=(System.Windows.Controls.Primitives.Popup)actualWith.Template.FindName("PART_Popup",actualWith);var popupContent=(FrameworkElement)popup.Child;popupContent.UpdateLayout();var menuBitmap=new RenderTargetBitmap((int)Math.Ceiling(popupContent.ActualWidth),(int)Math.Ceiling(popupContent.ActualHeight),96,96,PixelFormats.Pbgra32);menuBitmap.Render(popupContent);var menuPng=new PngBitmapEncoder();menuPng.Frames.Add(BitmapFrame.Create(menuBitmap));using(var output=File.Create(Path.Combine(Directory.GetCurrentDirectory(),"work","permissions","open-with-menu.png")))menuPng.Save(output);actualWith.IsSubmenuOpen=false;actualMenu.IsOpen=false;
                bool missingRejected=false;try{WindowsOpenWith.ChooseApplication(Path.Combine(root,"missing.txt"),IntPtr.Zero);}catch(FileNotFoundException){missingRejected=true;}Check(missingRejected,"missing file is rejected before opening the system picker");
                var picture=new ChatMessage("assistant","图片已准备好");picture.SetAttachments(new[]{ChatAttachment.CreateImage("fixture.png",new byte[]{137,80,78,71,13,10,26,10})});view.Update(picture);Check(!All<Border>(view).Single(b=>b.Name=="OutputFileCard").ContextMenu.Items.OfType<MenuItem>().Single(i=>(string)i.Header=="复制文件内容").IsEnabled,"assistant binary image attachment cannot copy encoded content as text");
                history.Children.Clear();
                var passed=new AgentDeliveryRecord{Id="explicit-check",Label="dotnet test",IsValidation=true,ExitCode=0,FinishedUtc=new DateTime(2026,10,24,12,0,0,DateTimeKind.Utc)};
                task.DeliveryRecords.Add(passed);task.DeliveryRecords.Add(new AgentDeliveryRecord{Id="ordinary",Label="Get-Date",ExitCode=0});
                message.AgentTaskId=task.Id;message.ChangeSummary=AgentReplyChangeSummary.FromTask(task);
                var ownedView=new ChatMessageView(message,history,pet,host);history.Children.Add(ownedView);
                ownedView.RefreshChangeSummary(task,(t,p)=>{},null);host.UpdateLayout();
                var ownedCard=All<AgentChangeSummaryCard>(ownedView).Single();
                Check(All<Border>(ownedCard).Count(b=>b.Name=="OutputFileCard")==2&&ownedView.RevealDelivery(),"task-linked output files share the card and its explicit reveal action");
                ownedView.RefreshChangeSummary(task,(t,p)=>{},(t,c)=>{});host.UpdateLayout();
                Check(All<Border>(ownedView).Count(b=>b.Name=="OutputFileCard")==2,"gaining undo capability maintains both explicit outputs without duplicating them");
                history.Children.Clear();
                var cardWithFacts=new AgentChangeSummaryCard(p=>{});AgentFactsPane pane=null;
                cardWithFacts.SaveFact=r=>{pane=new AgentFactsPane(task,r);history.Children.Add(pane);};cardWithFacts.Refresh(task);history.Children.Add(cardWithFacts);host.UpdateLayout();
                All<Button>(cardWithFacts).Single(b=>b.Name=="SaveDeliveryFact").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));host.UpdateLayout();
                var field=All<TextBox>(pane).Single(b=>b.Name=="AgentProjectFactText");
                var factStore=new AgentTaskMemory(root);
                Check(field.Text=="dotnet test"&&factStore.List().Count==0,"only confirmed validation offers an editable unsaved fact");
                field.Text="dotnet test (project suite)";All<Button>(pane).Single(b=>b.Name=="SaveAgentProjectFact").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var fact=factStore.List().Single();Check(fact.Text==field.Text&&fact.TaskId==task.Id&&fact.ExecutionId==passed.Id&&fact.VerifiedUtc==passed.FinishedUtc,"editor confirmation preserves user edits and the original evidence");
                history.Children.Clear();var again=new AgentFactsPane(task,passed);history.Children.Add(again);host.UpdateLayout();
                Check(All<TextBox>(again).Single(b=>b.Name=="AgentProjectFactText").Text==fact.Text,"reopening the same evidence edits the existing fact");
                All<Button>(again).Single(b=>b.Name=="DeleteAgentProjectFact").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(factStore.List().Count==0,"deleting the confirmed fact removes it from project context");
                Console.WriteLine("Final output files: "+checks+" passed");return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}finally{foreach(var window in app.Windows.OfType<Window>().ToArray())window.Close();if(pet!=null)pet.Close();app.Shutdown();}
        }
    }
}
