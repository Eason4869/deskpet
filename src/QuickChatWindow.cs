using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
namespace Dafeiyu
{
    public sealed class QuickChatWindow : Window
    {
        internal void OpenBrowserLink(Uri uri){pet.OpenChatBrowserLink(uri);}
        readonly PetWindow pet;readonly ConversationSession session;readonly ConversationQueue queue;readonly MarkdownEditor input;MarkdownView reply;readonly StackPanel messages=new StackPanel();readonly System.Collections.Generic.Dictionary<string,ChatMessageView> rendered=new System.Collections.Generic.Dictionary<string,ChatMessageView>();readonly ScrollViewer scroll;readonly TextBlock status;readonly Button record;readonly ConversationComposer composer;readonly Image avatar;
        const double TailHeight=14;
        readonly Grid root=new Grid();
        readonly Path outline;
        double tailCenter=double.NaN,paintedTailCenter=double.NaN;
        bool closed;string renderedPersona;readonly MessageUpdatePump messagePump;
        readonly Button close;readonly Button taskDetails;GuideFocusScope guideScope;
        readonly AgentQuestionSurface questionSurface;
        internal bool CanAnswerQuestion(AgentQuestionRequest request){return AgentQuestionSurface.Matches(session,request);}
        public QuickChatWindow(PetWindow companion,ConversationWorkspace workspace=null,Action expandReply=null)
        {
            pet=companion;session=workspace==null?pet.Conversation:workspace.Session;queue=workspace==null?pet.InputQueue:workspace.Queue;Icon=Ui.ApplicationIcon();Width=400;Height=Math.Min(470,Math.Max(300,SystemParameters.WorkArea.Height-24));AllowsTransparency=true;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;Topmost=pet.Settings.Topmost;Background=Brushes.Transparent;FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=12;Foreground=Ui.Ink;SlimScrollBars.Install(this);UseLayoutRounding=true;
            var motion=new ChatWindowMotion(this);
            root.RowDefinitions.Add(new RowDefinition());root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(TailHeight)});
            outline=new Path{Name="QuickChatOutline",Fill=ThemeManager.Surface,Stroke=ThemeManager.CardBorder,StrokeThickness=1};
            var chrome=new Canvas();chrome.Children.Add(outline);Grid.SetRowSpan(chrome,2);root.Children.Add(chrome);
            root.SizeChanged+=delegate{DrawOutline();};
            var panel=new Grid{Margin=new Thickness(18,14,18,4)};
            panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});panel.RowDefinitions.Add(new RowDefinition());panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var header=new DockPanel();
            close=UiIcons.Button("close",()=>(TextResources.Get("quickChatWindow.quickChatWindow.uiIcons")));CloseButtonFeedback.Apply(close, destructive: true);close.Name="CloseQuickChat";close.Margin=new Thickness(0);close.Click+=delegate {motion.Close();};DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
            var expand=UiIcons.Button("expand",()=>(TextResources.Get("quickChatWindow.quickChatWindow.uiIcons.alternativeA")));expand.Name="ExpandChat";expand.Click+=delegate {if(expandReply!=null)expandReply();else pet.ShowChat();};DockPanel.SetDock(expand,Dock.Right);header.Children.Add(expand);
            avatar=new Image{Source=SkinCatalog.GetAvatar(pet.Skin),Width=34,Height=34,Stretch=Stretch.Uniform,Clip=new RectangleGeometry(new Rect(0,0,34,34),6.8,6.8),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)};avatar.Name="QuickAvatar";RenderOptions.SetBitmapScalingMode(avatar,BitmapScalingMode.HighQuality);DockPanel.SetDock(avatar,Dock.Left);header.Children.Add(avatar);
            taskDetails=LocalizedUi.Button(()=>(TextResources.Get("quickChatWindow.quickChatWindow.text")));taskDetails.Name="QuickAgentTask";taskDetails.FontSize=11;taskDetails.MinHeight=24;taskDetails.Click+=delegate{pet.ShowChat();};DockPanel.SetDock(taskDetails,Dock.Right);header.Children.Add(taskDetails);
            var identity=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};identity.Children.Add(UiIcons.Speech(pet));
            var quickBadge=LocalizedUi.Text(()=>(TextResources.Get("quickChatWindow.quickChatWindow.text.alternativeA")),11,Ui.Muted);quickBadge.Name="QuickChatBadge";quickBadge.Margin=new Thickness(8,1,0,0);quickBadge.VerticalAlignment=VerticalAlignment.Center;identity.Children.Add(quickBadge);
            header.Children.Add(identity);panel.Children.Add(header);
            scroll=Ui.Scroll(messages);scroll.Name="QuickHistoryScroll";scroll.Margin=new Thickness(0,12,0,8);Grid.SetRow(scroll,1);panel.Children.Add(scroll);questionSurface=new AgentQuestionSurface(pet.QuestionController,r=>AgentQuestionSurface.Matches(session,r));
            status=Ui.Text("",11,Ui.Muted);status.Name="QuickStatus";
            input=new MarkdownEditor();input.Name="QuickMessageInput";input.MaxLength=8000;input.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape){if(composer!=null && composer.DismissPrediction()){e.Handled=true;return;}e.Handled=true;motion.Close();}};
            record=UiIcons.Button("mic",()=>(TextResources.Get("quickChatWindow.quickChatWindow.uiIcons.alternativeB")));record.Name="VoiceRecord";
            composer=new ConversationComposer(pet,this,input,record,status,true,true,session,queue);composer.MountQuestionSurface(questionSurface);Grid.SetRow(composer,2);panel.Children.Add(composer);
            questionSurface.ExpansionChanged+=delegate{questionSurface.RefreshReplyAnchors(session,rendered);};
            if(workspace!=null){composer.PrepareSubmission=delegate{return pet.PrepareConversationSubmission(workspace);};composer.Submitted=delegate{pet.FinishConversationSubmission(workspace);};}
            root.Children.Add(new Border{Child=panel,Padding=new Thickness(1)});Content=root;
            messagePump=new MessageUpdatePump(session,Message);session.MessageAdded+=Message;session.HistoryChanged+=HistoryChanged;session.StateChanged+=RefreshState;session.AgentTaskChanged+=RefreshState;pet.Live.StateChanged+=RefreshState;pet.Live.PartialTranscript+=Partial;Loaded+=delegate {FollowPet();FocusInput();};IsVisibleChanged+=delegate {if(IsVisible)RefreshState();};Closed+=delegate {closed=true;questionSurface.Dispose();pet.CancelQuestionsWithoutHost(this);composer.Detach();messagePump.Dispose();session.MessageAdded-=Message;session.HistoryChanged-=HistoryChanged;session.StateChanged-=RefreshState;session.AgentTaskChanged-=RefreshState;pet.Live.StateChanged-=RefreshState;pet.Live.PartialTranscript-=Partial;};RefreshPersona();RefreshState();
        }
        internal System.Collections.Generic.List<ChatAttachment> SnapshotPendingAttachments(){return composer.SnapshotPendingAttachments();}
        internal void ReplacePendingAttachments(System.Collections.Generic.IEnumerable<ChatAttachment> files){composer.ReplacePendingAttachments(files);}
        public bool HasDraft { get { return !String.IsNullOrWhiteSpace(input.Text) || (composer!=null && composer.HasEdit); } }
        internal void SetGuidePreview(bool active)
        {
            if(guideScope!=null){guideScope.Dispose();guideScope=null;RefreshState();}
            if(active){UpdateLayout();guideScope=new GuideFocusScope((UIElement)Content,close,reply,avatar);}
        }
        public void FocusInput(){if(input.IsVisible)input.Focus();}
        public void FollowPet()
        {
            if(closed)return;
            var center=BubblePlacement.FollowPet(this,pet);
            if(!center.HasValue)return;
            tailCenter=center.Value;
            if(double.IsNaN(paintedTailCenter)||Math.Abs(tailCenter-paintedTailCenter)>=.01)DrawOutline();
        }
        void DrawOutline()
        {
            const double inset=.5, radius=20, tailHalfWidth=12;
            double width=root.ActualWidth,height=root.ActualHeight;
            if(width<2*(radius+tailHalfWidth+2)||height<TailHeight+2*radius+1)return;
            double right=width-inset,bottom=height-TailHeight-inset;
            double clearance=inset+radius+tailHalfWidth+2;
            double center=Math.Max(clearance,Math.Min(width-clearance,double.IsNaN(tailCenter)?width/2:tailCenter));
            var geometry=new StreamGeometry();
            using(var path=geometry.Open())
            {
                var corner=new Size(radius,radius);
                path.BeginFigure(new Point(inset+radius,inset),true,true);
                path.LineTo(new Point(right-radius,inset),true,false);
                path.ArcTo(new Point(right,inset+radius),corner,0,false,SweepDirection.Clockwise,true,false);
                path.LineTo(new Point(right,bottom-radius),true,false);
                path.ArcTo(new Point(right-radius,bottom),corner,0,false,SweepDirection.Clockwise,true,false);
                path.LineTo(new Point(center+tailHalfWidth+2,bottom),true,false);
                path.QuadraticBezierTo(new Point(center+tailHalfWidth,bottom),new Point(center+tailHalfWidth-1,bottom+1),true,false);
                path.LineTo(new Point(center+1.5,height-2),true,false);
                path.QuadraticBezierTo(new Point(center,height+.25),new Point(center-1.5,height-2),true,false);
                path.LineTo(new Point(center-tailHalfWidth+1,bottom+1),true,false);
                path.QuadraticBezierTo(new Point(center-tailHalfWidth,bottom),new Point(center-tailHalfWidth-2,bottom),true,false);
                path.LineTo(new Point(inset+radius,bottom),true,false);
                path.ArcTo(new Point(inset,bottom-radius),corner,0,false,SweepDirection.Clockwise,true,false);
                path.LineTo(new Point(inset,inset+radius),true,false);
                path.ArcTo(new Point(inset+radius,inset),corner,0,false,SweepDirection.Clockwise,true,false);
            }
            geometry.Freeze();
            outline.Data=geometry;
            paintedTailCenter=tailCenter;
        }
        public void RefreshPersona(){if(composer!=null)composer.RefreshModels();avatar.Source=SkinCatalog.GetAvatar(pet.Skin);LocalizedUi.Set(avatar,"ToolTip",()=>(pet.Skin.DisplayName));if(!(Content is LiveCallView))LocalizedUi.Set(this,"Title",()=>(TextResources.Format("quickChatWindow.refreshPersona.petSkinName",pet.Skin.DisplayName)));if(renderedPersona!=pet.Skin.Id){renderedPersona=pet.Skin.Id;ReloadHistory();}RefreshState();}
        void ReloadHistory()
        {
            messages.Children.Clear();rendered.Clear();
            reply=LocalizedUi.With(new MarkdownView{Name="QuickReply",Text=TextResources.Get("quickChatWindow.reloadHistory.text"),Margin=new Thickness(3,14,3,12)},"Text",()=>(TextResources.Get("quickChatWindow.reloadHistory.text")));
            var history=session.History.Messages;foreach(var message in history.Skip(Math.Max(0,history.Count-20)))Message(message);
            if(rendered.Count==0)messages.Children.Add(reply);
            Dispatcher.BeginInvoke(new Action(delegate{if(!closed)scroll.ScrollToEnd();}));
        }
        void Message(ChatMessage message)
        {
            if(closed)return;if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(()=>Message(message)));return;}
            if(!session.History.Messages.Any(m=>m.Id==message.Id))return;
            bool follow=scroll.ScrollableHeight-scroll.VerticalOffset<32;ChatMessageView view;
            if(rendered.TryGetValue(message.Id,out view))view.Update(message);
            else
            {
                if(rendered.Count==0)messages.Children.Clear();
                view=new ChatMessageView(message,messages,pet,this,session,queue);rendered[message.Id]=view;messages.Children.Add(view);
                if(message.Role=="assistant"){reply.Name="";reply=view.Body;reply.Name="QuickReply";}
                while(messages.Children.Count>20){var old=(ChatMessageView)messages.Children[0];rendered.Remove((string)old.Tag);messages.Children.RemoveAt(0);}
            }
            questionSurface.RefreshReplyAnchors(session,rendered);
            if(follow)Dispatcher.BeginInvoke(new Action(delegate{if(!closed)scroll.ScrollToEnd();}));
        }
        void HistoryChanged(){if(closed)return;if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(HistoryChanged));return;}renderedPersona=null;RefreshPersona();}
        void Partial(string role,string text){if(closed)return;if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(()=>Partial(role,text)));return;}if(pet.LiveActive && role=="assistant")reply.Text=text;}
        void RefreshState()
        {
            if(closed)return;if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(RefreshState));return;}
            taskDetails.Visibility=session.CurrentAgentTask==null?Visibility.Collapsed:Visibility.Visible;
            if(pet.DictationActive)return;
            status.Text=pet.LiveActive?pet.Live.Status:session.Stage==ConversationStage.Thinking?TextResources.Get("quickChatWindow.refreshState.recognizingStringIsNullOrEmpty"):session.Stage==ConversationStage.Speaking?TextResources.Get("quickChatWindow.refreshState.recognizingStringIsNullOrEmpty.alternativeA"):session.Stage==ConversationStage.Recording?TextResources.Get("quickChatWindow.refreshState.recognizingStringIsNullOrEmpty.alternativeB"):session.Stage==ConversationStage.Recognizing?TextResources.Get("quickChatWindow.refreshState.recognizingStringIsNullOrEmpty.alternativeC"):!String.IsNullOrEmpty(session.AgentTaskWarning)?session.AgentTaskWarning:String.IsNullOrEmpty(session.HistoryWarning)?(String.IsNullOrEmpty(session.LastNotice)?ChatUi.SendHint(pet.Settings):session.LastNotice):session.HistoryWarning;
        }
    }
}
