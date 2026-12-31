using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dafeiyu
{
    // Both Windows chat surfaces render the same message and keep expansion state
    // while streaming snapshots update only their text.
    internal sealed partial class ChatMessageView : Border
    {
        public readonly MarkdownView Body;
        readonly TextBlock state,thinkingLabel;
        readonly TextBlock elapsed;
        // A lightweight activity line shared by chat and work processing.
        readonly Border activityIcon=new Border{Name="ProcessActivityIcon",Width=14,Height=14,Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed};
        readonly StackPanel transcript=new StackPanel{Name="ReplyTranscript"};
        readonly Dictionary<string,MarkdownView> transcriptText=new Dictionary<string,MarkdownView>();
        readonly Dictionary<string,FrameworkElement> transcriptRows=new Dictionary<string,FrameworkElement>();
        LinearGradientBrush shimmerBrush;System.Windows.Media.Animation.DoubleAnimation shimmerAnimation;
        readonly System.Windows.Threading.DispatcherTimer clock=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
        readonly TextBox details;
        readonly Expander thinking;
        readonly StackPanel toolLog=new StackPanel();
        readonly Dictionary<string,Expander> toolRows=new Dictionary<string,Expander>();
        readonly StackPanel thoughtArea=new StackPanel{Name="ThinkingProcess"};

        bool inspectThinking;bool detailedProcess;readonly PetWindow pet;
        AgentToolEvent runningActivity;
        readonly bool user,personal;readonly ConversationSession session;readonly ConversationQueue queue;readonly Window host;
        IList<ChatMessage> questionAnswers=new ChatMessage[0];
        readonly StackPanel actions;ChatMessage current;
        public ChatMessageView(ChatMessage message,FrameworkElement history,PetWindow pet,Window host,ConversationSession sessionOverride=null,ConversationQueue queueOverride=null)
        {
            this.pet=pet;this.host=host;session=sessionOverride??pet.Conversation;queue=queueOverride??pet.InputQueue;detailedProcess=pet.Settings.AgentDetailedProcess;user=message.Role=="user";Name=user?"UserMessage":"AssistantMessage";Tag=message.Id;
            HorizontalAlignment=user?HorizontalAlignment.Right:HorizontalAlignment.Stretch;
            Background=Brushes.Transparent;BorderThickness=new Thickness(0);
            personal=host is ChatWindow && ((ChatWindow)host).IsPersonalConversation;
            if(!user)questionAnswers=session.History.QuestionAnswersFor(message.Id);
            Padding=user?new Thickness(0):new Thickness(2,8,2,4);Margin=new Thickness(0,0,0,(user?24:28)+(personal?3:0));
            if(user)SetBinding(MaxWidthProperty,new Binding("ActualWidth"){Source=history,Converter=new ChatWidthConverter(.5,0)});
            var panel=new StackPanel();Child=panel;
            elapsed=Ui.Text("",12,Ui.Brush("#969BA3"));elapsed.Name="ReplyElapsedTime";
            if(!user)panel.Children.Add(new Border{Child=elapsed,BorderBrush=Ui.Brush("#ECECEC"),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(0,0,0,8),Margin=new Thickness(0,0,0,10)});
            clock.Tick+=delegate{RefreshElapsed();if(IsCommandActivity(runningActivity))RefreshRunningActivity(runningActivity);};Loaded+=delegate{RefreshElapsed();LoadProcessMotion();};Unloaded+=delegate{clock.Stop();UnloadProcessMotion();};
            thinkingLabel=Ui.InlineText("",12,AgentUi.Muted);thinkingLabel.Name="ProcessStatus";thinkingLabel.TextWrapping=TextWrapping.NoWrap;thinkingLabel.TextTrimming=TextTrimming.CharacterEllipsis;
            thinkingLabel.SetBinding(MaxWidthProperty,new Binding("ActualWidth"){Source=this,Converter=new ChatWidthConverter(1,90)});
            details=TextBox("",13,AgentUi.Muted);details.MaxHeight=240;details.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;details.Margin=new Thickness(20,7,0,8);
            var processDetails=new StackPanel();InitializeProcessAvatar(message,processDetails);processDetails.Children.Add(details);processDetails.Children.Add(toolLog);
            // Collapsed by default: only the single activity line is visible.
            var activityHeader=new StackPanel{Orientation=Orientation.Horizontal};if(!user)activityHeader.Children.Add(processAvatar);activityHeader.Children.Add(activityIcon);activityHeader.Children.Add(thinkingLabel);
            thinking=new Expander{Name="ReasoningDetails",Header=activityHeader,Content=processDetails,IsExpanded=inspectThinking || detailedProcess,BorderThickness=new Thickness(0),Background=Brushes.Transparent,Visibility=Visibility.Collapsed};
            ChatUi.ProcessExpander(thinking);
            thoughtArea.Margin=new Thickness(0,10,0,0);
            if(!user)thoughtArea.Children.Add(thinking);
            if(user && message.Attachments!=null && message.Attachments.Count>0)
            {
                var files=new WrapPanel{Name="SentAttachments",HorizontalAlignment=user?HorizontalAlignment.Right:HorizontalAlignment.Left,Margin=new Thickness(0,0,0,8)};
                foreach(var file in message.Attachments)files.Children.Add(AttachmentCard(file));
                panel.Children.Add(files);
            }
            Body=new MarkdownView{Text=message.Content,FitContentWidth=user};
            if(user)
            {
                var content=message.QuestionPrompt==null?(FrameworkElement)Body:ChatQuestionAnswerBubble.Create(message);
                if(message.WorkReference!=null&&!String.IsNullOrWhiteSpace(message.WorkReference.Title))
                {
                    var referenced=new StackPanel();
                    var badge=MarkdownEditor.ReferenceBadge(message.WorkReference.Title,message.WorkReference.Icon);
                    badge.Name="SentWorkReference";badge.HorizontalAlignment=HorizontalAlignment.Left;badge.Margin=new Thickness(0,0,0,5);
                    referenced.Children.Add(badge);referenced.Children.Add(content);content=referenced;
                }
                var bubble=ChatUi.UserBubble(content,personal);
                bubble.Visibility=String.IsNullOrEmpty(message.Content)?Visibility.Collapsed:Visibility.Visible;
                panel.Children.Add(bubble);
            }
            else
            {
                transcript.Children.Add(Body);
                panel.Children.Add(transcript);
            }
            if(!user)panel.Children.Add(pendingQuestionLinks);
            state=Ui.Text("",11,Ui.Muted);state.Margin=new Thickness(0,6,0,0);if(!user)panel.Children.Add(state);
            if(!user){panel.Children.Add(agentJobsHost);panel.Children.Add(generatedImagesHost);panel.Children.Add(changeSummaryHost);panel.Children.Add(outputFiles);panel.Children.Add(workPluginPreviewHost);}
            actions=new StackPanel{Name="ReplyActions",Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,7,0,0)};
            if(user)
            {
                var userActions=new StackPanel{Name="UserMessageActions",Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,3,0,0),Opacity=0};
                var sent=Ui.Text(message.Timestamp.ToLocalTime().ToString("HH:mm"),11,Ui.Brush("#969BA3"));sent.Name="UserMessageTime";sent.VerticalAlignment=VerticalAlignment.Center;sent.Margin=new Thickness(0,0,7,0);sent.ToolTip=message.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");userActions.Children.Add(sent);
                var copyUser=ActionIcon("copy",()=>(TextResources.Get("chatMessageView.chatMessageView.actionIcon")),"CopyUserMessage");copyUser.Margin=new Thickness(0);copyUser.Click+=delegate{try{Clipboard.SetText(current.Content??"");}catch(System.Runtime.InteropServices.COMException){session.ReportNotice(TextResources.Message("chatMessageView.chatMessageView.sessionReportNotice"));}};userActions.Children.Add(copyUser);panel.Children.Add(userActions);
                Action syncActions=delegate{userActions.Opacity=IsMouseOver || IsKeyboardFocusWithin?1:0;};MouseEnter+=delegate{syncActions();};MouseLeave+=delegate{syncActions();};GotKeyboardFocus+=delegate{syncActions();};LostKeyboardFocus+=delegate{Dispatcher.BeginInvoke(syncActions);};
            }
            if(!user)
            {
                var copy=ActionIcon("copy",()=>(TextResources.Get("common.copy")),"CopyReply");copy.Click+=delegate{try{Clipboard.SetText(current.Content);}catch(System.Runtime.InteropServices.COMException){session.ReportNotice(TextResources.Message("chatMessageView.chatMessageView.sessionReportNotice"));}};actions.Children.Add(copy);
                var speak=ActionIcon("speaker",()=>(TextResources.Get("chatMessageView.chatMessageView.actionIcon.alternativeA")),"ReadReply");speak.Click+=async delegate{try{if(session.Stage==ConversationStage.Speaking)pet.StopReplySpeech();else await session.SpeakReplyAsync(current.Id,pet.Settings);}catch(Exception e){session.ReportNotice(e is ApiException || e is InvalidOperationException?e.Message:TextResources.Get("chatMessageView.chatMessageView.sessionReportNotice.alternativeA"));}};actions.Children.Add(speak);
                var more=ActionIcon("more",()=>(TextResources.Get("chatMessageView.chatMessageView.actionIcon.alternativeB")),"MoreReply");var menu=ChatUi.Menu();var regenerate=LocalizedUi.With(new MenuItem{Header=TextResources.Get("chatMessageView.chatMessageView.header.alternativeD"),Name="RegenerateReply"},"Header",()=>(TextResources.Get("chatMessageView.chatMessageView.header.alternativeD")));regenerate.Click+=async delegate{bool resumeQueue=!queue.IsPaused;queue.Hold();try{await session.RegenerateAsync(current.Id,pet.ConversationSettings(session),pet.Skin.Name);}catch(Exception e){session.ReportNotice(e is ApiException || e is InvalidOperationException?e.Message:TextResources.Get("chatMessageView.chatMessageView.sessionReportNotice.alternativeB"));}finally{if(resumeQueue)queue.Resume();}};if(message.Source!="proactive"&&!session.UsesDeepSeekWeb)menu.Items.Add(regenerate);
                var inspect=LocalizedUi.With(new MenuItem{Header=TextResources.Get("chatMessageView.chatMessageView.header.alternativeE"),IsCheckable=true},"Header",()=>(TextResources.Get("chatMessageView.chatMessageView.header.alternativeE")));inspect.Click+=delegate{inspectThinking=inspect.IsChecked;thinking.IsExpanded=inspectThinking;Update(current);};menu.Items.Add(inspect);
                var plain=LocalizedUi.With(new MenuItem{Header=TextResources.Get("chatMessageView.chatMessageView.header.alternativeA")},"Header",()=>(TextResources.Get("chatMessageView.chatMessageView.header.alternativeA")));plain.Click+=delegate{try{Clipboard.SetText(MarkdownContent.PlainText(current.Content));}catch(System.Runtime.InteropServices.COMException){session.ReportNotice(TextResources.Message("chatMessageView.chatMessageView.sessionReportNotice"));}};menu.Items.Add(plain);
                var export=LocalizedUi.With(new MenuItem{Header=TextResources.Get("chatMessageView.chatMessageView.header.alternativeF")},"Header",()=>(TextResources.Get("chatMessageView.chatMessageView.header.alternativeF")));export.Click+=delegate{var picker=new Microsoft.Win32.SaveFileDialog{Filter="Markdown (*.md)|*.md",FileName="DeskPet-reply-"+current.Timestamp.ToLocalTime().ToString("yyyyMMdd-HHmmss")+".md"};if(picker.ShowDialog(host)==true)try{File.WriteAllText(picker.FileName,current.Content,new System.Text.UTF8Encoding(false));}catch(IOException){session.ReportNotice(TextResources.Message("chatMessageView.chatMessageView.sessionReportNotice.alternativeC"));}catch(UnauthorizedAccessException){session.ReportNotice(TextResources.Message("chatMessageView.chatMessageView.sessionReportNotice.alternativeD"));}};menu.Items.Add(export);more.ContextMenu=menu;more.Click+=delegate{regenerate.IsEnabled=!pet.DialogueBusy && !queue.IsRunning;menu.PlacementTarget=more;menu.IsOpen=true;};actions.Children.Add(more);panel.Children.Add(actions);
            }
            InitializeComputerUsePreview(panel);
            if(!user)panel.Children.Add(thoughtArea);
            Update(message);
        }
        void RefreshElapsed()
        {
            if(user || current==null){clock.Stop();return;}
            elapsed.Text=current.ProcessingStartedAt.HasValue?current.ProcessingLabel(DateTime.UtcNow):"";
            ((Border)elapsed.Parent).Visibility=current.ProcessingStartedAt.HasValue?Visibility.Visible:Visibility.Collapsed;
            if(IsLoaded && current.Status=="pending" && current.ProcessingStartedAt.HasValue)clock.Start();else clock.Stop();
        }
        Border AttachmentCard(ChatAttachment file)
        {
            var card=new Border{Name="SentAttachmentCard",Width=file.IsImage?88:220,Height=80,CornerRadius=new CornerRadius(10),BorderBrush=Ui.Brush("#E2E3E6"),BorderThickness=new Thickness(1),Background=Ui.Brush("#FAFAFA"),Margin=new Thickness(6,0,0,0),ToolTip=String.IsNullOrWhiteSpace(file.SourcePath)?file.Name:file.SourcePath,ContextMenu=AttachmentMenu(file)};
            if(file.IsImage)
            {
                card.Focusable=true;card.Cursor=System.Windows.Input.Cursors.Hand;LocalizedUi.Set(card,"ToolTip",()=>(TextResources.Format("chatMessageView.attachmentCard.toolTipFileName",file.Name)));LocalizedUi.Automation(card,()=>(TextResources.Format("chatMessageView.attachmentCard.automationAutomationPropertiesSetName",file.Name)));
                card.MouseLeftButtonUp+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs e){e.Handled=true;ChatImagePreview.OpenAttachment(host,file);};
                card.KeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){if(e.Key==System.Windows.Input.Key.Enter||e.Key==System.Windows.Input.Key.Space){e.Handled=true;ChatImagePreview.OpenAttachment(host,file);}};
            }
            else if(file.ImportedFile!=null)
            {
                Action show=()=>new AttachmentPreviewWindow(host,file,pet.Store.DirectoryPath).ShowDialog();
                card.Focusable=true;card.Cursor=System.Windows.Input.Cursors.Hand;
                card.MouseLeftButtonUp+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs e){e.Handled=true;show();};
                card.KeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e)
                {if(e.Key==System.Windows.Input.Key.Enter||e.Key==System.Windows.Input.Key.Space){e.Handled=true;show();}};
            }
            if(file.IsImage)try
            {
                int width,height;bool limited;var bitmap=ChatImagePreview.DecodeImage(ChatImagePreview.DecodeBase64(file.Data,ChatAttachment.MaximumBytes),160,out width,out height,out limited);
                // Painting the border itself clips the thumbnail to its rounded corners.
                card.Background=new ImageBrush(bitmap){Stretch=Stretch.UniformToFill};return card;
            }
            catch(Exception e){if(!(e is IOException || e is FormatException || e is NotSupportedException || e is ArgumentException || e is InvalidOperationException || e is System.Runtime.InteropServices.ExternalException))throw;}
            var content=new Grid{Margin=new Thickness(10,8,10,6)};content.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(32)});content.ColumnDefinitions.Add(new ColumnDefinition());var icon=UiIcons.Image("file",Ui.Muted);icon.Width=icon.Height=24;icon.HorizontalAlignment=HorizontalAlignment.Left;icon.VerticalAlignment=VerticalAlignment.Top;Grid.SetColumn(icon,0);content.Children.Add(icon);
            var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};var label=Ui.Text(file.Name,11,Ui.Blue);label.TextWrapping=TextWrapping.Wrap;label.TextTrimming=TextTrimming.CharacterEllipsis;label.MaxHeight=34;text.Children.Add(label);var detail=LocalizedUi.Text(()=>(file.MediaType=="text/plain"?TextResources.Get("chatMessageView.attachmentCard.text"):file.MediaType??TextResources.Get("chatMessageView.attachmentCard.text.alternativeA")),10,Ui.Muted);detail.TextTrimming=TextTrimming.CharacterEllipsis;text.Children.Add(detail);Grid.SetColumn(text,1);content.Children.Add(text);card.Child=content;return card;
        }
        ContextMenu AttachmentMenu(ChatAttachment file)
        {
            if(file.ImportedFile!=null)
            {
                var menu=new ContextMenu();
                var preview=new MenuItem{Header=TextResources.Get("fileCompatibility.preview")};
                preview.Click+=delegate{new AttachmentPreviewWindow(host,file,pet.Store.DirectoryPath).ShowDialog();};
                var export=new MenuItem{Header=TextResources.Get("common.save")};
                export.Click+=delegate{SaveAttachmentAs(file);};
                menu.Items.Add(preview);menu.Items.Add(export);
                return menu;
            }
            return FileActionsMenu.Create(()=>OpenAttachment(file),()=>OpenAttachmentWith(file),()=>RevealAttachment(file),()=>CopyAttachmentPath(file),()=>CopyAttachmentContent(file),()=>SaveAttachmentAs(file),true,file.MediaType=="text/plain"||!String.IsNullOrEmpty(file.Text),()=>WindowsOpenWith.Applications(file.Name),application=>{try{application.Open(EnsureAttachmentPath(file));}catch(Exception e){ReportAttachmentError(TextResources.Get("chatMessageView.openAttachmentWith.reportAttachmentError"),e);}});
        }
        void OpenAttachment(ChatAttachment file){try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(EnsureAttachmentPath(file)){UseShellExecute=true});}catch(Exception e){ReportAttachmentError(TextResources.Get("chatMessageView.openAttachment.reportAttachmentError"),e);}}
        void OpenAttachmentWith(ChatAttachment file){try{WindowsOpenWith.ChooseApplication(EnsureAttachmentPath(file),new System.Windows.Interop.WindowInteropHelper(host).Handle);}catch(Exception e){ReportAttachmentError(TextResources.Get("chatMessageView.openAttachmentWith.reportAttachmentError"),e);}}
        void RevealAttachment(ChatAttachment file){try{string path=EnsureAttachmentPath(file);System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe","/select,\""+path+"\""){UseShellExecute=true});}catch(Exception e){ReportAttachmentError(TextResources.Get("chatMessageView.revealAttachment.reportAttachmentError"),e);}}
        void CopyAttachmentPath(ChatAttachment file){try{Clipboard.SetText(AttachmentPath(file));session.ReportNotice(TextResources.Message("chatMessageView.copyAttachmentPath.sessionReportNotice"));}catch(Exception e){ReportAttachmentError(TextResources.Get("chatMessageView.copyAttachmentPath.reportAttachmentError"),e);}}
        void CopyAttachmentContent(ChatAttachment file)
        {
            try{string content=file.Text; if(String.IsNullOrEmpty(content)){byte[] bytes=AttachmentBytes(file);content=System.Text.Encoding.UTF8.GetString(bytes);}if(String.IsNullOrWhiteSpace(content))throw new InvalidOperationException(TextResources.Get("chatMessageView.copyAttachmentContent.text"));Clipboard.SetText(content);session.ReportNotice(TextResources.Message("chatMessageView.copyAttachmentContent.sessionReportNotice"));}catch(Exception e){ReportAttachmentError(TextResources.Get("chatMessageView.copyAttachmentContent.reportAttachmentError"),e);}
        }
        void SaveAttachmentAs(ChatAttachment file)
        {
            var picker=new Microsoft.Win32.SaveFileDialog{FileName=file.Name,Filter=TextResources.Get("chatMessageView.saveAttachmentAs.filter")};if(picker.ShowDialog(host)!=true)return;
            try
            {
                if(file.ImportedFile!=null)
                    FileContentService.Export(file.ImportedFile,pet.Store.DirectoryPath,picker.FileName);
                else if(file.MediaType=="text/plain"&&String.IsNullOrEmpty(file.Data))File.WriteAllText(picker.FileName,file.Text??"",new System.Text.UTF8Encoding(false));
                else File.WriteAllBytes(picker.FileName,AttachmentBytes(file));
                session.ReportNotice(TextResources.Message("chatMessageView.saveAttachmentAs.sessionReportNotice"));
            }
            catch(Exception e){ReportAttachmentError(TextResources.Get("chatMessageView.saveAttachmentAs.reportAttachmentError"),e);}
        }
        string AttachmentPath(ChatAttachment file)
        {
            if(!String.IsNullOrWhiteSpace(file.SourcePath) && File.Exists(file.SourcePath))return file.SourcePath;
            return WriteAttachmentCopy(file,file.Name);
        }
        internal static string WriteAttachmentCopy(ChatAttachment file,string name)
        {string directory=Path.Combine(Path.GetTempPath(),"DeskPet-attachments");Directory.CreateDirectory(directory);string safe=Path.GetFileName(name??"attachment");if(String.IsNullOrWhiteSpace(safe))safe="attachment";string path=Path.Combine(directory,Guid.NewGuid().ToString("N")+"-"+safe);File.WriteAllBytes(path,AttachmentBytes(file));return path;}
        string EnsureAttachmentPath(ChatAttachment file){return AttachmentPath(file);}
        static byte[] AttachmentBytes(ChatAttachment file)
        {
            if(!String.IsNullOrEmpty(file.Data))return Convert.FromBase64String(file.Data);return System.Text.Encoding.UTF8.GetBytes(file.Text??"");
        }
        void ReportAttachmentError(string prefix,Exception error)
        {
            if(error is IOException || error is UnauthorizedAccessException || error is InvalidOperationException || error is System.ComponentModel.Win32Exception || error is FormatException)session.ReportNotice(prefix+"："+error.Message);else throw error;
        }
        static Button ActionIcon(string icon,string label,string name){var button=UiIcons.Button(icon,label);button.Name=name;button.Width=button.Height=button.MinHeight=28;button.Padding=new Thickness(3);button.Content=UiIcons.Image(icon,Ui.Brush("#969BA3"));button.Margin=new Thickness(0,0,5,0);return button;}
        static TextBox TextBox(string text,int size,Brush color)
        {return new TextBox{Text=text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,BorderThickness=new Thickness(0),Background=Brushes.Transparent,Foreground=color,Padding=new Thickness(0),FontSize=size,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};}
        public void Update(ChatMessage message)
        {
            bool firstSnapshot=current==null;current=message;
            UpdateOutputFiles(message);
            if(!user){RefreshGeneratedImages(message);RefreshWorkPluginCandidate(message);}
            RefreshElapsed();
            bool detailChanged=detailedProcess!=pet.Settings.AgentDetailedProcess;
            if(detailChanged)detailedProcess=pet.Settings.AgentDetailedProcess;
            var events=message.ToolEvents??new List<AgentToolEvent>();
            if(user)SetTranscriptText(Body,message.Content);
            else UpdateTranscript(message.Content,events);
            bool hasThinking=!String.IsNullOrWhiteSpace(message.Reasoning),active=message.Status=="pending";
            bool hasTools=message.ToolEvents!=null && message.ToolEvents.Count>0,workMode=message.WorkMode;
            bool hasRecord=hasThinking || hasTools || (workMode && message.ProcessingStartedAt.HasValue);
            bool showProcess=!user && (active || hasRecord);
            thoughtArea.Visibility=showProcess?Visibility.Visible:Visibility.Collapsed;
            thinking.Visibility=Visibility.Visible;
            details.Visibility=!workMode && hasThinking?Visibility.Visible:Visibility.Collapsed;
            // "详细过程" keeps its meaning as an expand-by-default override; the
            // resting state stays collapsed so only the single line shows.
            if(inspectThinking && hasRecord)thinking.IsExpanded=true;
            else if(!active && (processWasPending || firstSnapshot))thinking.IsExpanded=false;
            else if(active && detailChanged)thinking.IsExpanded=detailedProcess;
            processWasPending=active;
            var recordEvents=events.Where(item=>!transcriptRows.ContainsKey("tool:"+item.Id)).ToArray();
            foreach(var id in toolRows.Keys.Where(id=>!recordEvents.Any(e=>e.Id==id)).ToArray()){toolLog.Children.Remove(toolRows[id]);toolRows.Remove(id);}
            foreach(var item in recordEvents)
            {
                Expander row;if(!toolRows.TryGetValue(item.Id,out row))
                {
                    var line=Ui.Text("",12,AgentUi.Muted);line.Name="AgentToolLog";line.TextWrapping=TextWrapping.NoWrap;line.TextTrimming=TextTrimming.CharacterEllipsis;line.SetBinding(MaxWidthProperty,new Binding("ActualWidth"){Source=this,Converter=new ChatWidthConverter(1,30)});
                    var toolDetails=TextBox("",12,AgentUi.Muted);toolDetails.MaxHeight=200;toolDetails.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
                    row=new Expander{Name="AgentToolDetails",Header=line,Content=toolDetails,IsExpanded=inspectThinking,Margin=new Thickness(3,2,0,3)};ChatUi.ProcessExpander(row);toolRows[item.Id]=row;toolLog.Children.Add(row);
                }
                else if(active && detailChanged)row.IsExpanded=inspectThinking;
                UpdateToolRow(row,item);
            }
            RefreshAgentJobCards(message);
            details.Text=message.Reasoning??"";
            RefreshProcessRecordSummary(message,events);
            UpdateProcess(message,events,active,workMode);
            LocalizedUi.Set(state,"Text",()=>active?"":MessagePresentation.Status(message.Status));
            state.Visibility=String.IsNullOrEmpty(state.Text)?Visibility.Collapsed:Visibility.Visible;
            actions.Visibility=message.Status=="complete" && !String.IsNullOrWhiteSpace(message.Content)?Visibility.Visible:Visibility.Collapsed;
        }
        void UpdateProcess(ChatMessage message,List<AgentToolEvent> events,bool active,bool workMode)
        {
            string text=message.Reasoning??"";
            var running=events.LastOrDefault(t=>t.Status=="running" || t.Status=="pending");
            bool waiting=active && workMode && message.ReplyAttention!=WorkAttention.None;
            bool reconnecting=active && message.ReplyRetryAttempt>0;
            runningActivity=active && workMode && !waiting && !reconnecting?running:null;
            string icon=waiting?(message.ReplyAttention==WorkAttention.Answer?"chat":"list"):
                runningActivity==null?null:ActivityIcon(runningActivity.Name);
            activityIcon.Visibility=icon!=null?Visibility.Visible:Visibility.Collapsed;
            if(processAvatar!=null)processAvatar.Visibility=active && workMode && runningActivity==null?Visibility.Collapsed:Visibility.Visible;
            if(icon!=null&&!String.Equals(activityIcon.Tag as string,icon,StringComparison.Ordinal)){activityIcon.Tag=icon;var glyph=UiIcons.Image(icon,AgentUi.Muted);glyph.Width=activityIcon.Width;glyph.Height=activityIcon.Height;activityIcon.Child=glyph;}
            if(waiting)
                LocalizedUi.Set(thinkingLabel,"Text",()=>message.ReplyAttention==WorkAttention.Answer?
                    TextResources.Get("workTaskStatus.waitingAnswer"):TextResources.Get("workTaskStatus.waitingApproval"));
            else if(reconnecting)
                LocalizedUi.Set(thinkingLabel,"Text",()=>MessagePresentation.Reconnecting(message));
            else if(active && workMode)
            {
                // Work mode: one lightweight line describing the current action.
                bool settling=events.Any(item=>item.TranscriptOffset==message.Content.Length && !AgentTurnRecording.IsUnfinished(item));
                if(running!=null)RefreshRunningActivity(running);
                else thinkingLabel.Text=settling?TextResources.Get("chatMessageView.updateProcess.runningNullActivityVerb"):
                    TextResources.Get("chatMessageView.updateProcess.runningNullActivityVerb.alternativeA");
            }
            else if(active)
            {
                string last=text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).LastOrDefault()??"";
                thinkingLabel.Text=String.IsNullOrEmpty(last)?TextResources.Get("chatMessageView.updateProcess.thinkingLabelStringIsNullOrEmpty"):last;
            }
            else
            {
                StopShimmer();
                thinkingLabel.Foreground=AgentUi.Muted;
                LocalizedUi.Set(thinkingLabel,"Text",()=>(workMode?TextResources.Get("chatMessageView.updateProcess.thinkingLabelWorkMode"):TextResources.Get("chatMessageView.updateProcess.thinkingLabelWorkMode.alternativeA")));
            }
            RefreshProcessMotion(SystemParameters.ClientAreaAnimation);
        }
        static bool IsCommandActivity(AgentToolEvent activity)
        {
            return activity!=null && (activity.Name=="exec_command" || activity.Name=="run_command" || activity.Name=="codex.commandExecution");
        }

        void RefreshRunningActivity(AgentToolEvent activity)
        {
            bool waiting=IsCommandActivity(activity) && activity.StartedAt.HasValue &&
                DateTime.UtcNow-activity.StartedAt.Value>=TimeSpan.FromSeconds(4);
            string target=ActivityTarget(activity);
            string caption=waiting?TextResources.Format("chatMessageView.commandWaiting",target):
                (ActivityVerb(activity.Name)+" "+target).TrimEnd();
            if(thinkingLabel.Text!=caption)thinkingLabel.Text=caption;
        }

        // Legacy names remain renderable in saved chat history.
        static string ActivityIcon(string name)
        {
            switch(name){case "write_file":case "edit_file":case "apply_patch":return "edit";case "run_command":case "exec_command":case "codex.commandExecution":case "build_project":case "test_project":return "terminal";case "open_directory":return "folder-open";case "create_directory":return "folder";case "find_files":case "search_files":case "github_search_code":return "search";case "update_plan":case "list_commands":case AgentRepositoryTools.CheckCi:return "list";case "fetch_url":case "web_search":case "codex.webSearch":case AgentRepositoryTools.Clone:
                case "github_create_repository":case "git_push":case "github_push":case "github_create_pull_request":return "globe";case "codex.fileChange":return "edit";case "restore_file":return "back";default:return "file";}
        }
        internal void RefreshQuestionAnswers()
        {
            questionAnswers=session.History.QuestionAnswersFor(current.Id);
            Update(current);
        }
        void UpdateTranscript(string content,List<AgentToolEvent> events)
        {
            content=content??"";
            var tools=events.Where(item=>item.TranscriptOffset.HasValue && !AgentTurnRecording.IsUnfinished(item) &&
                !(item.Name=="ask_user" && questionAnswers.Any(answer=>answer.QuestionCallId==item.Id)));
            var results=tools.Select(item=>new{Key="tool:"+item.Id,Offset=item.TranscriptOffset.Value,
                    Order=item.TranscriptOrder,Tool=item,Answer=(ChatMessage)null})
                .Concat(questionAnswers.Select(answer=>
                {
                    var previousAnchor=answer.QuestionTranscriptOffset.HasValue?null:
                        events.FirstOrDefault(item=>item.Id==answer.QuestionCallId && item.Name=="ask_user" && item.TranscriptOffset.HasValue);
                    return new{Key="answer:"+answer.Id,
                        Offset=answer.QuestionTranscriptOffset??(previousAnchor==null?content.Length:previousAnchor.TranscriptOffset.Value),
                        Order=answer.QuestionTranscriptOffset.HasValue?answer.QuestionTranscriptOrder:
                            previousAnchor==null?long.MaxValue:previousAnchor.TranscriptOrder,
                        Tool=(AgentToolEvent)null,Answer=answer};
                }))
                .OrderBy(item=>item.Offset).ThenBy(item=>item.Order);
            var ordered=new List<UIElement>();
            var markdown=Body;
            int start=0;
            foreach(var item in results)
            {
                int end=Math.Max(start,Math.Min(content.Length,item.Offset));
                if(end>0 && end<content.Length && Char.IsLowSurrogate(content[end]) && Char.IsHighSurrogate(content[end-1]))end++;
                SetTranscriptText(markdown,content.Substring(start,end-start));
                ordered.Add(markdown);
                FrameworkElement row;
                if(!transcriptRows.TryGetValue(item.Key,out row))
                {
                    row=item.Answer==null?(FrameworkElement)CreateTranscriptToolResult(item.Tool):CreateInlineQuestionAnswer(item.Answer);
                    transcriptRows.Add(item.Key,row);
                }
                if(item.Tool!=null)
                {
                    var tool=(Expander)row;
                    var caption=(TextBlock)((StackPanel)tool.Header).Children[1];
                    LocalizedUi.Set(caption,"Text",()=>CompletedActivityLabel(item.Tool));
                    ((TextBox)tool.Content).Text=item.Tool.Summary??"";
                }
                ordered.Add(row);
                if(!transcriptText.TryGetValue(item.Key,out markdown))
                {
                    markdown=new MarkdownView();
                    transcriptText.Add(item.Key,markdown);
                }
                start=end;
            }
            SetTranscriptText(markdown,content.Substring(start));
            ordered.Add(markdown);
            var keep=new HashSet<UIElement>(ordered);
            for(int i=transcript.Children.Count-1;i>=0;i--)
                if(!keep.Contains(transcript.Children[i]))transcript.Children.RemoveAt(i);
            foreach(var id in transcriptRows.Keys.Where(id=>!keep.Contains(transcriptRows[id])).ToArray())
            {
                transcriptRows.Remove(id);
                transcriptText.Remove(id);
            }
            for(int i=0;i<ordered.Count;i++)
            {
                var child=ordered[i];
                if(i<transcript.Children.Count && transcript.Children[i]==child)continue;
                if(transcript.Children.Contains(child))transcript.Children.Remove(child);
                transcript.Children.Insert(i,child);
            }
        }

        Border CreateInlineQuestionAnswer(ChatMessage answer)
        {
            var bubble=ChatUi.UserBubble(ChatQuestionAnswerBubble.Create(answer),personal);
            bubble.Name="InlineQuestionAnswer";
            bubble.Margin=new Thickness(0,8,0,8);
            bubble.SetBinding(MaxWidthProperty,new Binding("ActualWidth"){Source=this,Converter=new ChatWidthConverter(.5,0)});
            return bubble;
        }

        Expander CreateTranscriptToolResult(AgentToolEvent item)
        {
            var label=Ui.InlineText("",12,AgentUi.Muted);
            label.Name="TranscriptToolSummary";
            label.VerticalAlignment=VerticalAlignment.Bottom;
            label.SetBinding(MaxWidthProperty,new Binding("ActualWidth"){Source=this,Converter=new ChatWidthConverter(1,52)});
            var icon=UiIcons.Image(ActivityIcon(item.Name),AgentUi.Muted);
            icon.Width=icon.Height=14;icon.Margin=new Thickness(0,0,7,0);
            icon.VerticalAlignment=VerticalAlignment.Bottom;
            var header=new StackPanel{Orientation=Orientation.Horizontal};
            header.Children.Add(icon);header.Children.Add(label);
            var full=TextBox("",12,AgentUi.Muted);
            full.MaxHeight=200;full.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            var row=new Expander{Name="TranscriptToolResult",Header=header,Content=full,Margin=new Thickness(0,4,0,4)};
            ChatUi.ProcessExpander(row);
            return row;
        }

        static void SetTranscriptText(MarkdownView markdown,string content)
        {
            if(markdown.Text!=content)markdown.Text=content;
            markdown.Visibility=String.IsNullOrWhiteSpace(content)?Visibility.Collapsed:Visibility.Visible;
        }

        static void UpdateToolRow(Expander row,AgentToolEvent item)
        {
            string summary=(item.Summary??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??item.Name;
            LocalizedUi.Set((TextBlock)row.Header,"Text",()=>((item.Status=="running"?"◌ ":item.Status=="error"?"! ":"⌘ ")+summary+(item.Status=="running"?TextResources.Get("chatMessageView.update.text"):"")));
            ((TextBox)row.Content).Text=item.Summary??"";
        }

        static string CompletedActivityLabel(AgentToolEvent item)
        {
            if(item.Status=="skipped")return TextResources.Get("scheduledTasks.skipped");
            if(item.Status=="cancelled" || item.Status=="interrupted")return MessagePresentation.Status(item.Status);
            string operation;
            switch(item.Name)
            {
                case "run_command":case "exec_command":case "codex.commandExecution":
                    operation=TextResources.Get("nativeAgentClient.agentToolSummary.nameCallName.alternativeN");break;
                case "web_search":case "codex.webSearch":
                    operation=TextResources.Get("webSearch.searching");break;
                default:
                    return (item.Status=="error"?"! ":"")+FirstActivityLine(item);
            }
            return item.Status=="error"?TextResources.Format("nativeAgentClient.agentToolSummary.template.alternativeB",operation):
                item.Status=="complete"?TextResources.Format("nativeAgentClient.agentToolSummary.template.alternativeA",operation,""):
                FirstActivityLine(item);
        }

        static string ActivityVerb(string name)
        {
            switch(name)
            {
                case "write_file":case "edit_file":case "apply_patch":case "create_directory":case "codex.fileChange":return TextResources.Get("chatMessageView.activityVerb.text");
                case "run_command":case "exec_command":case "open_directory":case "codex.commandExecution":return TextResources.Get("chatMessageView.activityVerb.text.alternativeA");
                case "read_file":case "read_files":case "list_files":case "find_files":case "search_files":case "list_changes":case "read_output":case "fetch_url":
                case "github_read_file":case "github_list_files":case "github_search_code":case "github_read_issue":case "github_list_pull_requests":
                case AgentRepositoryTools.Resolve:case AgentRepositoryTools.List:case AgentRepositoryTools.Read:
                case "inspect_dev_tools":return TextResources.Get("chatMessageView.activityVerb.text.alternativeB");
                case AgentRepositoryTools.Clone:return TextResources.Get("chatMessageView.activity.fetchingSource");
                case "build_project":return TextResources.Get("chatMessageView.activity.building");
                case "test_project":return TextResources.Get("chatMessageView.activity.testing");
                case AgentRepositoryTools.CheckCi:return TextResources.Get("chatMessageView.activity.checkingCi");
                case "github_create_repository":case "git_push":case "github_push":case "github_create_pull_request":
                    return TextResources.Get("chatMessageView.activity.updatingGitHub");
                case "web_search":case "codex.webSearch":
                    return TextResources.Format("nativeAgentClient.agentToolSummary.template",TextResources.Get("webSearch.searching"),"");
                case "restore_file":return TextResources.Get("chatMessageView.activityVerb.text.alternativeC");
                case "update_plan":case "list_commands":return TextResources.Get("chatMessageView.activityVerb.text.alternativeD");
                default:return TextResources.Get("chatMessageView.activityVerb.text.alternativeE");
            }
        }
        static string FirstActivityLine(AgentToolEvent item)
        {
            return (item.Summary??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??item.Name;
        }

        static string ActivityTarget(AgentToolEvent item)
        {
            string summary=FirstActivityLine(item);
            if(item.Name.StartsWith("codex.",StringComparison.Ordinal))return summary;
            int split=summary.IndexOf(' ');
            if(split>0 && split<summary.Length-1)return summary.Substring(split+1);
            return summary==item.Name?"":summary;
        }
        // A light band sweeps across the activity text so the working state reads
        // as live without animating the rest of the UI.
        void StartShimmer()
        {
            if(user || !IsLoaded || !SystemParameters.ClientAreaAnimation)return;
            // Re-bind even when the brush already exists: the activity line's
            // Foreground is reset on every snapshot, which would otherwise drop
            // the animated brush after the first update.
            if(shimmerBrush!=null){thinkingLabel.Foreground=shimmerBrush;return;}
            shimmerBrush=new LinearGradientBrush{StartPoint=new Point(0,0.5),EndPoint=new Point(1,0.5),MappingMode=BrushMappingMode.RelativeToBoundingBox,SpreadMethod=GradientSpreadMethod.Repeat};
            var mutedColor=((SolidColorBrush)AgentUi.Muted).Color;
            shimmerBrush.GradientStops.Add(new GradientStop(mutedColor,0));
            shimmerBrush.GradientStops.Add(new GradientStop(Color.FromRgb(0xD9,0xDD,0xE4),0.45));
            shimmerBrush.GradientStops.Add(new GradientStop(mutedColor,0.9));
            // Transform uses device-independent pixels. RelativeTransform moves
            // in brush coordinates, so the sweep actually crosses the text.
            var sweep=new TranslateTransform();shimmerBrush.RelativeTransform=sweep;
            shimmerAnimation=new System.Windows.Media.Animation.DoubleAnimation(-1,1,TimeSpan.FromSeconds(1.9)){RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever};
            thinkingLabel.Foreground=shimmerBrush;sweep.BeginAnimation(TranslateTransform.XProperty,shimmerAnimation);
        }
        void StopShimmer()
        {
            var sweep=shimmerBrush==null?null:shimmerBrush.RelativeTransform as TranslateTransform;if(sweep!=null)sweep.BeginAnimation(TranslateTransform.XProperty,null);
            shimmerBrush=null;shimmerAnimation=null;
            if(thinkingLabel!=null)thinkingLabel.Foreground=AgentUi.Muted;
        }
static Button ActionIcon(string icon,System.Func<string> label,string name){return LocalizedUi.Caption(ActionIcon(icon,label(),name),label);}}
    internal sealed class ChatWidthConverter : IValueConverter
    {
        readonly double factor,inset;public ChatWidthConverter(double factor,double inset){this.factor=factor;this.inset=inset;}
        public object Convert(object value,Type targetType,object parameter,CultureInfo culture){return Math.Max(1,(double)value*factor-inset);}
        public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture){throw new NotSupportedException();}
    }
}
