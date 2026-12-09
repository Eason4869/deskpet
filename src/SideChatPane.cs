using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace Dafeiyu
{
    // The temporary session owns its history and cancellation. Its parent supplies
    // public context per request; project tools use the existing read-only profile.
    internal sealed class SideChatPane:Grid,IDisposable
    {
        sealed class SilentSpeech:IReplySpeech
        {
            public Task SpeakAsync(string text,PetSettings settings,CancellationToken cancel){return Task.FromResult(0);}
            public void Stop(){}public void SetVolume(int volume){}public void Dispose(){}
        }
        sealed class MessageRow
        {
            internal MarkdownView Body;
            internal TextBlock State;
        }
        readonly PetSettings snapshot;
        readonly string projectPrompt;
        readonly ConversationSession parent;
        readonly Action<SideChatPane,ChatMessage> replyCompleted;
        Window host;
        readonly string companionName;
        readonly ImageSource avatar;
        readonly StackPanel messages=new StackPanel{Margin=new Thickness(26,18,26,12),MaxWidth=900};
        readonly Dictionary<string,MessageRow> rendered=new Dictionary<string,MessageRow>();
        readonly MarkdownEditor input=new MarkdownEditor{Name="SideChatInput",MaxLength=8000,MinHeight=60,MaxHeight=150,Padding=new Thickness(2,4,2,4),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        readonly TextBlock status=LocalizedUi.Text(()=>(TextResources.Get("sideChatPane.status.text")),11,AgentUi.Muted);
        readonly Button send=ChatUi.Action("send",()=>(TextResources.Get("sideChatPane.send.text"))),
            stop=ChatUi.Action("stop-solid",()=>(TextResources.Get("sideChatPane.send.text.alternativeA")));
        readonly ScrollViewer scroll;
        readonly MessageUpdatePump updates;
        readonly TextBlock title;
        CancellationTokenSource titleRequest;
        int requestRevision;
        bool disposed;
        string firstQuestion="",generatedTitle="",attemptedTitleTurn;
        internal ConversationSession Session{get;private set;}
        internal event Action SummaryChanged;
        internal bool IsDisposed {get{return disposed;}}
        internal string SummaryTitle {get{return generatedTitle.Length==0?firstQuestion:generatedTitle;}}

        internal SideChatPane(PetWindow pet,Window host,PetSettings settings,string projectName,IConversationApi api=null,ConversationSession parent=null,bool allowProjectRead=true,
            Action<SideChatPane,ChatMessage> replyCompleted=null)
        {
            if(pet==null)throw new ArgumentNullException("pet");if(host==null)throw new ArgumentNullException("host");if(settings==null)throw new ArgumentNullException("settings");
            companionName=pet.Skin==null?TextResources.Get("sideChatPane.sideChatPane.petSkinName"):pet.Skin.Name;
            this.parent=parent??pet.Conversation;
            this.replyCompleted=replyCompleted;
            snapshot=settings.Copy();snapshot.AgentEnabled=allowProjectRead&&Directory.Exists(snapshot.AgentWorkspace)&&AgentCapabilityResolver.Resolve(snapshot,null).SupportsTools;snapshot.SaveChatHistory=false;snapshot.ReadReplies=false;snapshot.ShowPredictedMessages=false;
            snapshot.AgentGoal="";snapshot.AgentPlanMode=true;snapshot.AgentFullAccess=false;snapshot.AgentApprovalMode=AgentApprovalMode.Ask;snapshot.AgentSandboxEnabled=true;snapshot.AgentSandboxReadDirectories="";snapshot.AgentBackupFiles=false;
            string project=String.IsNullOrWhiteSpace(projectName)?TextResources.Get("sideChatPane.sideChatPane.projectStringIsNullOrWhiteSpace"):projectName;
            projectPrompt="\n\nThis is a temporary side chat for its owning conversation. Project: "+project+"\nWorkspace: "+(snapshot.AgentWorkspace??"")+"\nRequest context includes public messages from the owning main conversation. This side chat has separate history; do not claim to have changed the main conversation."+(snapshot.AgentEnabled?" You may use read-only tools to inspect this project. Do not modify files or execute commands. Claim to have inspected a file only after actually reading it.":" Project-reading tools are unavailable. Do not claim to have read project files.");
            Session=new ConversationSession(api??new ApiClient(),new SilentSpeech(),()=>null,null,()=>false,maintenance:pet.DataMaintenance);
            try{avatar=SkinCatalog.GetAvatar(pet.Skin);}catch(Exception error){if(!(error is IOException||error is UnauthorizedAccessException||error is ArgumentException||error is InvalidOperationException||error is NotSupportedException))throw;}
            Name="SideChatPane";Background=ThemeManager.Surface;
            RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});RowDefinitions.Add(new RowDefinition());RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var heading=new DockPanel{Margin=new Thickness(22,12,22,10),MaxWidth=900};
            if(avatar!=null)
            {
                var portrait=new Image{Source=avatar,Width=34,Height=34,Stretch=Stretch.Uniform,
                    Clip=new RectangleGeometry(new Rect(0,0,34,34),6.8,6.8),Margin=new Thickness(0,0,10,0),
                    VerticalAlignment=VerticalAlignment.Top};
                DockPanel.SetDock(portrait,Dock.Left);heading.Children.Add(portrait);
            }
            var headerText=new StackPanel();title=LocalizedUi.Text(TitleText,15,AgentUi.Ink);title.Name="SideChatTitle";
            title.FontWeight=FontWeights.SemiBold;headerText.Children.Add(title);
            var detail=LocalizedUi.Text(()=>(TextResources.Get("sideChatPane.contextHint")),11,AgentUi.Muted);
            detail.TextWrapping=TextWrapping.Wrap;detail.Margin=new Thickness(0,3,0,0);headerText.Children.Add(detail);
            heading.Children.Add(headerText);Children.Add(heading);
            scroll=Ui.Scroll(messages);scroll.Name="SideChatHistory";Grid.SetRow(scroll,1);Children.Add(scroll);
            ChatUi.FollowGrowingHistory(scroll,()=>ChatUi.QueueHistoryFollow(scroll,()=>!disposed));
            var projectInk=String.IsNullOrWhiteSpace(projectName)?AgentUi.Muted:AgentUi.Ink;
            var projectLabel=Ui.InlineText(project,12,projectInk);projectLabel.Name="SideChatProjectName";
            projectLabel.TextTrimming=TextTrimming.CharacterEllipsis;projectLabel.ToolTip=snapshot.AgentWorkspace;
            projectLabel.VerticalAlignment=VerticalAlignment.Center;projectLabel.Margin=new Thickness(6,0,8,0);
            var projectIcon=UiIcons.Image("folder",projectInk);
            projectIcon.Width=projectIcon.Height=14;projectIcon.VerticalAlignment=VerticalAlignment.Center;
            var projectContext=new DockPanel{Margin=new Thickness(5,0,0,0)};
            DockPanel.SetDock(projectIcon,Dock.Left);projectContext.Children.Add(projectIcon);projectContext.Children.Add(projectLabel);
            var buttons=new StackPanel{Orientation=Orientation.Horizontal};
            send.Name="SendSideChat";send.Width=send.Height=send.MinHeight=32;
            send.Background=ThemeManager.ActionSurface;send.BorderBrush=send.Background;send.Content=UiIcons.Image("send",Brushes.White);
            stop.Name="StopSideChat";stop.Width=stop.Height=stop.MinHeight=32;
            buttons.Children.Add(stop);buttons.Children.Add(send);
            status.Name="SideChatStatus";status.TextWrapping=TextWrapping.Wrap;
            var footer=ChatUi.Composer(input,projectContext,buttons,status,false);
            footer.Name="SideChatComposer";footer.MaxWidth=900;footer.Margin=new Thickness(22,6,22,12);
            Grid.SetRow(footer,2);Children.Add(footer);
            send.Click+=async delegate{await SendDraftAsync();};stop.Click+=async delegate{try{await Session.StopAsync();}catch(Exception error){ShowError(error);}};
            input.TextChanged+=delegate{RefreshState();};input.PreviewKeyDown+=async delegate(object sender,KeyEventArgs e){if(e.Key!=Key.Enter||input.IsComposing||(Keyboard.Modifiers&ModifierKeys.Shift)!=0)return;e.Handled=true;if(!Session.IsBusy)await SendDraftAsync();};
            Session.MessageAdded+=MessageAdded;Session.StateChanged+=StateChanged;updates=new MessageUpdatePump(Session,MessageAdded);AttachHost(host);RefreshState();
        }

        internal async Task SendAsync(string text)
        {
            if(disposed)throw new ObjectDisposedException("SideChatPane");
            int revision=requestRevision;
            var request=snapshot.Copy();
            request.SystemPrompt=request.AgentSystemPrompt=PromptForRequest(TextResources.CaptureLanguage());
            await Session.SendTextAsync(text,request,companionName,steeringContext:parent.SnapshotPublicContext());
            if(disposed||revision!=requestRevision)return;
            var reply=Session.History.Messages.LastOrDefault(message=>message.Role=="assistant");
            if(replyCompleted!=null&&reply!=null&&reply.Status=="complete")replyCompleted(this,reply);
            GenerateTitle();
        }
        internal string PromptForRequest(LanguageSelection language)
        {return PersonaProfiles.LocalizeDefaultPrompt(snapshot.AgentSystemPrompt??PetSettings.DefaultAgentSystemPrompt,language)+projectPrompt;}

        string TitleText(){return SummaryTitle.Length==0?TextResources.Get("sideChatPane.sideChatPane.text"):SummaryTitle;}
        void NotifySummaryChanged(){if(SummaryChanged!=null)SummaryChanged();}

        async void GenerateTitle()
        {
            if(disposed||titleRequest!=null||generatedTitle.Length!=0)return;
            var reply=Session.History.Messages.LastOrDefault(item=>item.Role=="assistant"&&item.Status=="complete"&&!String.IsNullOrWhiteSpace(item.Content));
            if(reply==null||reply.TurnId==attemptedTitleTurn)return;
            attemptedTitleTurn=reply.TurnId;
            using(var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(30)))
            {
                titleRequest=cancel;
                try
                {
                    string result=await Session.GenerateTitleForTurnAsync(snapshot,cancel.Token,reply.TurnId);
                    if(disposed||cancel.IsCancellationRequested||String.IsNullOrWhiteSpace(result))return;
                    generatedTitle=result;LocalizedUi.Set(title,"Text",TitleText);NotifySummaryChanged();
                }
                catch(OperationCanceledException){}
                catch(Exception error){System.Diagnostics.Trace.WriteLine("Side chat title: "+error.GetType().Name);}
                finally{if(ReferenceEquals(titleRequest,cancel))titleRequest=null;}
            }
        }
        async Task SendDraftAsync()
        {
            if(disposed||Session.IsBusy||String.IsNullOrWhiteSpace(input.Text))return;
            string text=input.Text;int previous=Session.History.Messages.Count;input.Clear();
            try{await SendAsync(text);}catch(Exception error){if(!disposed&&Session.History.Messages.Count==previous&&String.IsNullOrEmpty(input.Text))input.Text=text;ShowError(error);}
        }
        void MessageAdded(ChatMessage message)
        {
            if(disposed||Dispatcher.HasShutdownStarted)return;if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(()=>MessageAdded(message)));return;}
            bool follow=ChatUi.AtLatestMessage(scroll),sent=false;MessageRow row;
            if(!rendered.TryGetValue(message.Id,out row))
            {
                sent=ChatUi.IsSentMessage(message);
                bool user=message.Role=="user";
                var line=new StackPanel{Margin=new Thickness(0,0,0,user?20:24),
                    HorizontalAlignment=user?HorizontalAlignment.Right:HorizontalAlignment.Stretch};
                row=new MessageRow{Body=new MarkdownView{Name="SideChatMessage",FontSize=14,FitContentWidth=user},
                    State=Ui.Text("",11,AgentUi.Muted)};
                if(user)
                {
                    line.SetBinding(MaxWidthProperty,new Binding("ActualWidth"){Source=messages,Converter=new ChatWidthConverter(.7,0)});
                    line.Children.Add(ChatUi.UserBubble(row.Body,false));
                }
                else
                {
                    line.Children.Add(row.Body);
                    row.State.Margin=new Thickness(0,5,0,0);line.Children.Add(row.State);
                }
                messages.Children.Add(line);rendered.Add(message.Id,row);
            }
            row.Body.Text=message.Content;LocalizedUi.Set(row.State,"Text",()=>(message.ReplyRetryAttempt>0?MessagePresentation.Reconnecting(message):message.Status=="pending"?TextResources.Get("sideChatPane.messageAdded.statusMessageStatus"):message.Status=="cancelled"||message.Status=="interrupted"?TextResources.Get("sideChatPane.messageAdded.statusMessageStatus.alternativeA"):message.Status=="error"?TextResources.Get("sideChatPane.messageAdded.statusMessageStatus.alternativeB"):""));row.State.Visibility=String.IsNullOrEmpty(row.State.Text)?Visibility.Collapsed:Visibility.Visible;
            if(message.Role=="user"&&firstQuestion.Length==0)
            {
                firstQuestion=(message.Content??"").Replace('\r',' ').Replace('\n',' ').Trim();
                if(firstQuestion.Length>40)firstQuestion=firstQuestion.Substring(0,40).Trim();
                LocalizedUi.Set(title,"Text",TitleText);NotifySummaryChanged();
            }
            if(follow||sent)ChatUi.QueueHistoryFollow(scroll,()=>!disposed,sent);
        }
        void StateChanged()
        {if(disposed||Dispatcher.HasShutdownStarted)return;if(Dispatcher.CheckAccess())RefreshStateAndSummary();else Dispatcher.BeginInvoke(new Action(RefreshStateAndSummary));}
        void RefreshStateAndSummary(){if(disposed)return;RefreshState();NotifySummaryChanged();}
        void RefreshState()
        {if(disposed)return;bool busy=Session.IsBusy;send.IsEnabled=!busy&&!String.IsNullOrWhiteSpace(input.Text);send.Visibility=busy?Visibility.Collapsed:Visibility.Visible;stop.Visibility=busy?Visibility.Visible:Visibility.Collapsed;status.Text=busy?TextResources.Get("sideChatPane.refreshState.busyStringIsNullOrEmpty"):String.IsNullOrEmpty(Session.LastNotice)?TextResources.Get("sideChatPane.refreshState.busyStringIsNullOrEmpty.alternativeA"):Session.LastNotice;}
        void ShowError(Exception error){if(disposed)return;LocalizedUi.Set(status,"Text",()=>(error is OperationCanceledException?TextResources.Get("sideChatPane.showError.invalidOperationExceptionErrorMessage"):error is ApiException||error is InvalidOperationException?error.Message:TextResources.Get("sideChatPane.showError.invalidOperationExceptionErrorMessage.alternativeA")));}
        internal void AttachHost(Window owner)
        {
            if(host!=null)host.Closed-=HostClosed;
            host=owner;
            if(host!=null)host.Closed+=HostClosed;
        }

        void HostClosed(object sender,EventArgs args)
        {
            if(ReferenceEquals(host,sender))Dispose();
        }
        static async void ObserveStop(Task task){try{await task.ConfigureAwait(false);}catch(Exception error){System.Diagnostics.Trace.WriteLine("Temporary chat shutdown: "+error.GetType().Name);}}
        internal void CancelPendingRequests()
        {
            requestRevision++;
            var cancel=titleRequest;titleRequest=null;
            // Signal cancellation without waiting for continuations on the dispatcher.
            try{if(cancel!=null)cancel.Cancel();}
            finally{ObserveStop(Session.StopAsync());}
        }
        public void Dispose()
        {
            if(disposed)return;disposed=true;AttachHost(null);Session.MessageAdded-=MessageAdded;Session.StateChanged-=StateChanged;updates.Dispose();
            try{CancelPendingRequests();}finally{Session.Dispose();}
        }
    }
}
