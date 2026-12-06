using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
namespace Dafeiyu.Tests
{
    public static class ConversationRepeatSmoke
    {
        static int checks;static void Check(bool ok,string why){if(!ok)throw new Exception(why);checks++;Console.WriteLine("PASS "+why);}
        [STAThread] public static int Main(string[] args)
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};PetWindow pet=null;ChatWindow chat=null;string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"repeat-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
            try
            {
                var cfg=new PetSettings{AgentEnabled=false,SaveChatHistory=false,GreetingEnabled=false,ReadReplies=false,AutoUpdate=false};foreach(string key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";cfg.Text.BaseUrl="http://127.0.0.1:1";cfg.Text.Model="fixture";
                pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(root,"settings.json")),null);var api=new PendingApi();
                var project=new ProjectDefinition{Id="p",Name="p",Workspace=root};var firstDef=new ConversationDefinition{Id="a",Name="A"};var secondDef=new ConversationDefinition{Id="b",Name="B"};
                var firstSpeech=new HeldSpeech();var secondSpeech=new HeldSpeech();
                var first=ConversationWorkspace.Create(project,firstDef,root,"pet",()=>api,()=>firstSpeech,()=>null,()=>cfg,()=>true);
                var second=ConversationWorkspace.Create(project,secondDef,root,"pet",()=>api,()=>secondSpeech,()=>null,()=>cfg,()=>true);
                chat=new ChatWindow(pet,first);chat.Show();Pump();
                Send(chat,"第一轮");Wait(()=>api.Requests.Count==1);api.Complete(0);Wait(()=>!first.Session.IsBusy && !first.Queue.IsRunning);
                Check(first.Session.History.Messages.Count(m=>m.Role=="user")==1,"first completed conversation remains sendable state");
                chat.SwitchWorkspace(second);Pump();Send(chat,"第二轮");Wait(()=>api.Requests.Count==2);api.Complete(1);Wait(()=>!second.Session.IsBusy && !second.Queue.IsRunning);
                chat.SwitchWorkspace(first);Pump();Send(chat,"第三轮");Wait(()=>api.Requests.Count==3);api.Complete(2);Wait(()=>!first.Session.IsBusy && !first.Queue.IsRunning);
                Check(first.Session.History.Messages.Count(m=>m.Role=="user")==2 && api.Requests.Count==3,"a completed conversation can be sent again after switching projects and sessions");
                Check(second.Session.History.Messages.Count(m=>m.Role=="user")==1,"other session history remains isolated");
                if(args.Contains("--speech-switch"))CheckSpeechSwitching(pet,chat,first,second,firstSpeech,secondSpeech,api,cfg);
                Console.WriteLine("Conversation repeat smoke: "+checks+" passed");return 0;
            }catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}finally{if(chat!=null)chat.Close();if(pet!=null)pet.Close();}
        }
        static void CheckSpeechSwitching(PetWindow pet,ChatWindow chat,ConversationWorkspace first,ConversationWorkspace second,
            HeldSpeech firstSpeech,HeldSpeech secondSpeech,PendingApi api,PetSettings cfg)
        {
            cfg.ReadReplies=true;
            var firstReply=first.Session.History.Messages.Last(m=>m.Role=="assistant");
            var reading=first.Session.SpeakReplyAsync(firstReply.Id,cfg);
            Wait(()=>firstSpeech.Calls==1);
            chat.SwitchWorkspace(second);
            Check(firstSpeech.Token.IsCancellationRequested,"switching a conversation cancels its active read-aloud");
            Wait(()=>reading.IsCompleted);reading.GetAwaiter().GetResult();

            chat.SwitchWorkspace(first);Send(chat,"等待回复时切换");
            Wait(()=>api.Requests.Count==4);
            chat.SwitchWorkspace(second);
            api.Complete(3);
            Wait(()=>!first.Session.IsBusy&&!first.Queue.IsRunning);
            Check(firstSpeech.Calls==1&&first.Session.History.Messages.Last().Status=="complete",
                "leaving a pending turn suppresses its read-aloud and retains the completed reply");

            var background=first.Session.SendTextAsync("离开后开始的排队消息",cfg,"fixture");
            Wait(()=>api.Requests.Count==5);
            api.Complete(4);
            Wait(()=>background.IsCompleted);background.GetAwaiter().GetResult();
            Check(firstSpeech.Calls==1,"inactive conversations do not start a new automatic reading");

            Send(chat,"当前会话继续朗读");
            Wait(()=>api.Requests.Count==6);api.Complete(5);
            Wait(()=>secondSpeech.Calls==1);
            var quick=new QuickChatWindow(pet,first);
            try
            {
                quick.Show();quick.Activate();
                Wait(()=>quick.IsActive&&secondSpeech.Token.IsCancellationRequested);
                Check(quick.IsActive,"activating the quick conversation window stops speech in the full window");
            }
            finally{quick.Close();}
            Wait(()=>!second.Session.IsBusy);
            chat.SwitchWorkspace(first);chat.SwitchWorkspace(second);
            var secondReply=second.Session.History.Messages.Last(m=>m.Role=="assistant");
            var readingAgain=second.Session.SpeakReplyAsync(secondReply.Id,cfg);
            Wait(()=>secondSpeech.Calls==2);
            All<Button>(chat).Single(button=>button.Name=="ShellNewChat").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(secondSpeech.Token.IsCancellationRequested,"new conversation cancels the previous conversation's reading");
            Wait(()=>readingAgain.IsCompleted);readingAgain.GetAwaiter().GetResult();
            Check(second.Session.History.Messages.Last().Status=="complete","stopping speech does not cancel or change the reply");
        }
        static void Send(ChatWindow chat,string text){var input=All<MarkdownEditor>(chat).Single(t=>t.Name=="MessageInput");input.Text=text;var send=All<Button>(chat).Single(b=>b.Name=="SendMessage");if(!send.IsEnabled)throw new Exception("send disabled");send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}
        static void Wait(Func<bool> ready){var end=DateTime.UtcNow.AddSeconds(5);while(!ready()&&DateTime.UtcNow<end)Pump();if(!ready())throw new Exception("Timed out waiting for conversation state");}
        static void Pump(){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
        static IEnumerable<T> All<T>(DependencyObject root)where T:DependencyObject{if(root is T)yield return(T)root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var item in All<T>(VisualTreeHelper.GetChild(root,i)))yield return item;}
        sealed class PendingApi:IConversationApi
        {
            public readonly List<TaskCompletionSource<string>> Requests=new List<TaskCompletionSource<string>>();
            public Task<string> ChatAsync(ConnectionSettings s,IList<ChatMessage> m,CancellationToken t){var request=new TaskCompletionSource<string>();Requests.Add(request);t.Register(()=>request.TrySetCanceled());return request.Task;}
            public void Complete(int index){Requests[index].TrySetResult("done");}public Task<string> TranscribeAsync(ConnectionSettings s,byte[] w,CancellationToken t){return Task.FromResult("");}public Task<byte[]> SpeechAsync(ConnectionSettings s,string v,string x,CancellationToken t){return Task.FromResult(new byte[0]);}public void Dispose(){}
        }
        sealed class HeldSpeech:IReplySpeech
        {
            public CancellationToken Token;
            public int Calls;
            public async Task SpeakAsync(string text,PetSettings settings,CancellationToken token)
            {
                Token=token;Interlocked.Increment(ref Calls);
                var completion=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using(token.Register(()=>completion.TrySetCanceled()))await completion.Task.ConfigureAwait(false);
            }
            public void SetVolume(int n){}public void Stop(){}public void Dispose(){}
        }
    }
}
