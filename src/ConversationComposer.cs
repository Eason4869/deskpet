using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Dafeiyu
{
    internal sealed partial class ConversationComposer : StackPanel
    {
        PredictionSuggestions predictionSuggestions;AgentChangeStatus changeStatus;AgentApprovalSurface approvals;
        readonly PetWindow pet;readonly Window host;readonly MarkdownEditor input;readonly TextBlock status,aiNotice;ConversationQueue queue;ConversationSession session;
        readonly Button primary,options;readonly Border queueBox;readonly StackPanel rows;readonly TextBlock queueLabel;readonly Button resume;
        const double ThinkingMenuWidth=316,ThinkingTrackWidth=292,ThinkingTrackHeight=22,ThinkingThumbSize=28,ThinkingStopInset=12,ThinkingLayerHeight=36;
        readonly Button modelPicker;readonly TextBlock modelLabel,thinkingChipLabel;readonly ContextMenu modelMenu,thinkingMenu;readonly TextBlock thinkingLabel,thinkingModelLabel;readonly Button thinkingModelPicker;readonly Canvas thinkingTicks,thinkingStars,thinkingThumbLayer;readonly Border thinkingInput;readonly Grid thinkingTrackHost;readonly Border thinkingFill;readonly Ellipse thinkingThumb;ToolTip modelRequestTip,modelWebTip;int thinkingIndex;double thinkingPosition;bool draggingThinking,thinkingAnimating;int thinkingAnimationRevision;string[] thinkingValues=new string[0];bool refreshingThinking;string modelDisplayLabel;
        readonly Button modePicker;readonly TextBlock modeLabel;readonly Border modeIcon;
        readonly QueueReorderController reorder;
        internal Func<ApplicationSnapshotTarget> SnapshotTargetProvider=ApplicationSnapshots.Topmost;
        readonly bool conversationOnly;
        ComposerCompanionSlot pluginCompanionSlot;
        InstalledPlugin renderedCompanion;int companionRevision;
        readonly Button addAttachment;readonly WrapPanel attachmentChips=new WrapPanel();readonly ScrollViewer attachmentArea;
        readonly System.Collections.Generic.Dictionary<string,System.Collections.Generic.List<ChatAttachment>> attachmentDrafts=new System.Collections.Generic.Dictionary<string,System.Collections.Generic.List<ChatAttachment>>();
        string attachmentPersona;bool loadingAttachments;
        System.Threading.CancellationTokenSource attachmentRead;
        string AttachmentKey {get{return (session.KernelSession==null?session.GetHashCode().ToString():session.KernelSession.SessionId)+":"+session.PersonaId;}}
        System.Collections.Generic.List<ChatAttachment> Attachments {get{System.Collections.Generic.List<ChatAttachment> files;string id=AttachmentKey;if(!attachmentDrafts.TryGetValue(id,out files))attachmentDrafts[id]=files=new System.Collections.Generic.List<ChatAttachment>();return files;}}
        readonly DictationSession dictation;readonly Button record,finishDictation,stopDictation;readonly FrameworkElement normalSurface;readonly Border recordingSurface;readonly DictationWaveform waveform;
        readonly Button polishDictation;
        const double ComposerTextControlOffset=4;
        string dictationPrefix,dictationText;
        CancellationTokenSource dictationPolishing;
        readonly System.Windows.Threading.DispatcherTimer meter=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};
        readonly System.Diagnostics.Stopwatch recordingTime=new System.Diagnostics.Stopwatch();bool finishing;
        string signature="",editingId,lastDictationNotice="";TextBox editor;bool resumeAfterEdit,closed,subscribed;int editRevision;
        int webSubmissionRevision;
        bool webSubmissionPending;
        bool webSourceShown;
        readonly Func<Window,System.Threading.Tasks.Task<bool>> deepSeekWebSignIn;
        PetSettings WorkSettings {get{return pet.ConversationSettings(session);}}
        internal Func<Action> PrepareSubmission;internal Action Submitted;
        readonly Grid inputSurface=new Grid();
        readonly Grid ordinaryComposer=new Grid();
        readonly Grid footer;
        FrameworkElement projectHeader;
        AgentQuestionSurface questionSurface;
        ConversationSession questionOwner;
        internal void SetProjectHeader(FrameworkElement header){if(projectHeader!=null)Children.Remove(projectHeader);projectHeader=header;if(header!=null)Children.Insert(Children.IndexOf(inputSurface),header);}
        internal void FocusPendingApproval(){if(approvals!=null&&approvals.Presentation!=null)approvals.Presentation.Activate();}
        internal void MountQuestionSurface(AgentQuestionSurface surface)
        {
            questionSurface=surface;
            questionSurface.ExpansionChanged+=RefreshQuestionComposer;
            Grid.SetRow(surface,0);
            inputSurface.Children.Add(surface);
            host.SizeChanged+=UpdateQuestionHeight;
            UpdateQuestionHeight(host,null);
            RefreshQuestionComposer(false);
        }
        void RefreshQuestionComposer(bool restoreFocus)
        {
            if(closed)return;
            bool expanded=questionSurface.HasExpandedQuestion;
            var previousOwner=questionOwner;
            if(expanded&&previousOwner==null)CloseTrigger();
            questionOwner=expanded?session:null;
            ordinaryComposer.Visibility=footer.Visibility=expanded?Visibility.Collapsed:Visibility.Visible;
            if(!expanded&&restoreFocus&&ReferenceEquals(previousOwner,session)&&host.IsActive&&input.IsVisible)
                input.Focus();
        }
        void UpdateQuestionHeight(object sender, SizeChangedEventArgs args)
        {
            if(host.ActualHeight>0)questionSurface.MaxHeight=Math.Min(340,host.ActualHeight*.45);
        }
        // "/" and "@" palettes share one popup and are filtered as you type.
        sealed class TriggerItem{public string Title{get;set;}public string Hint,Icon,Group,GroupIcon;public Action Action;}
        Popup triggerPopup;readonly StackPanel triggerList=new StackPanel{Margin=new Thickness(4)};
        readonly ScrollViewer triggerScroll=new ScrollViewer{MaxHeight=360,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        readonly TextBlock triggerEmpty=LocalizedUi.Text(()=>(TextResources.Get("conversationComposer.triggerEmpty.text")),12,AgentUi.Muted);
        readonly System.Collections.Generic.List<TriggerItem> triggerItems=new System.Collections.Generic.List<TriggerItem>();
        string triggerQuery="";int triggerIndex;
        public bool HasEdit {get{return editingId!=null || Attachments.Count>0 || loadingAttachments;}}
        internal bool DismissPrediction(){return predictionSuggestions!=null && predictionSuggestions.DismissGhost();}
        public ConversationComposer(PetWindow pet,Window host,MarkdownEditor input,Button record,TextBlock status,bool compact,bool conversationOnly=false,ConversationSession sessionOverride=null,ConversationQueue queueOverride=null,Func<Window,System.Threading.Tasks.Task<bool>> deepSeekWebSignIn=null)
        {
            this.pet=pet;this.host=host;this.input=input;this.status=status;queue=queueOverride??pet.InputQueue;session=sessionOverride??pet.Conversation;dictation=pet.Dictation;this.record=record;this.conversationOnly=conversationOnly;
            this.deepSeekWebSignIn=deepSeekWebSignIn??(owner=>pet.DeepSeekWeb.EnsureSignedInAsync(owner));
            predictionSuggestions=new PredictionSuggestions(pet,sessionOverride,queueOverride,input,host){
                AdditionalBlocker=()=>session.UsesDeepSeekWeb||HasEdit||ComposerWorkMode.Length>0||CodexSelection()!=null,DefaultPlaceholder=ComposerPlaceholderText};Children.Add(predictionSuggestions);
            // The running task's real change count sits directly above the queue
            // rows and the input box, and collapses outside a running task.
            if(!(host is ChatWindow)){changeStatus=new AgentChangeStatus(pet,host,sessionOverride);Children.Add(changeStatus);}
            var queueBody=new StackPanel();var heading=new DockPanel{Margin=new Thickness(10,4,7,1)};
            resume=SmallText(()=>(TextResources.Get("conversationComposer.conversationComposer.smallText")),"ResumeQueue");resume.Foreground=Ui.Blue;resume.Click+=delegate{Try(delegate{queue.Resume();});};DockPanel.SetDock(resume,Dock.Right);heading.Children.Add(resume);
            queueLabel=Ui.Text("",10,Ui.Muted);queueLabel.VerticalAlignment=VerticalAlignment.Center;heading.Children.Add(queueLabel);queueBody.Children.Add(heading);
            rows=new StackPanel();var list=Ui.Scroll(rows);list.MaxHeight=compact?112:160;queueBody.Children.Add(list);
            reorder=new QueueReorderController(rows,list,(id,before)=>queue.MoveBefore(id,before),Error);
            Unloaded+=delegate{reorder.Cancel();};
            IsVisibleChanged+=delegate{if(!IsVisible){ClearDictationPolish();webSubmissionRevision++;reorder.Cancel();CloseTrigger();}};
            queueBox=new Border{Child=queueBody,BorderBrush=Ui.Line,BorderThickness=new Thickness(1,1,1,0),CornerRadius=new CornerRadius(14,14,0,0),Margin=new Thickness(10,0,10,-10),Padding=new Thickness(0,0,0,14),Background=Ui.Brush("#FAFBFD")};Children.Add(queueBox);
            var controls=new StackPanel{Orientation=Orientation.Horizontal};record.Margin=new Thickness(0);record.Width=32;record.Height=32;record.MinHeight=32;
            polishDictation=SmallText(()=>TextResources.Get("dictationPolish.action"),"PolishDictation");
            polishDictation.Visibility=Visibility.Collapsed;polishDictation.VerticalAlignment=VerticalAlignment.Center;
            polishDictation.RenderTransform=new TranslateTransform(0,ComposerTextControlOffset);
            Hint(polishDictation,()=>TextResources.Get("dictationPolish.action"));polishDictation.Click+=async delegate{await PolishDictatedDraftAsync();};controls.Children.Add(polishDictation);
            options=UiIcons.Button("down",()=>(TextResources.Get("conversationComposer.conversationComposer.uiIcons")));options.Name="SendOptions";options.Width=22;options.MinWidth=0;options.Margin=new Thickness(0,0,3,0);options.Padding=new Thickness(2);controls.Children.Add(options);
            record.Margin=new Thickness(0,0,5,0);controls.Children.Add(record);
            var menu=ChatUi.Menu();var interrupt=LocalizedUi.With(new MenuItem{Header=TextResources.Get("conversationComposer.conversationComposer.header")},"Header",()=>(TextResources.Get("conversationComposer.conversationComposer.header")));interrupt.Click+=async delegate{await InterruptDraft();};menu.Items.Add(interrupt);var force=LocalizedUi.With(new MenuItem{Header=TextResources.Get("conversationComposer.conversationComposer.header.alternativeA")},"Header",()=>(TextResources.Get("conversationComposer.conversationComposer.header.alternativeA")));force.Click+=async delegate{await InterruptDraft(true);};menu.Items.Add(force);options.ContextMenu=menu;options.Click+=delegate{menu.PlacementTarget=options;menu.IsOpen=true;};
            primary=ChatUi.Action("send",()=>(TextResources.Get("conversationComposer.conversationComposer.chatUiAction")));primary.Name=compact?"SendQuickMessage":"SendMessage";primary.Width=primary.Height=primary.MinHeight=32;primary.Background=Ui.Brush("#357FF5");primary.BorderBrush=primary.Background;controls.Children.Add(primary);
            primary.Click+=async delegate
            {
                if(session.UsesDeepSeekWeb&&(session.IsBusy||queue.IsRunning)){try{await queue.PauseAsync();}catch(Exception error){Error(error);}return;}
                if(!String.IsNullOrWhiteSpace(input.Text) || Attachments.Count>0){Submit();return;}
                if(session.IsBusy || queue.IsRunning){try{await queue.PauseAsync();}catch(Exception e){Error(e);}return;}
                if(LiveReady)pet.ShowLiveCall(host);
            };
            modelLabel=Ui.InlineText("",12,Ui.Ink);modelLabel.Name="CurrentTextModel";modelLabel.TextWrapping=TextWrapping.NoWrap;modelLabel.TextTrimming=TextTrimming.CharacterEllipsis;modelLabel.VerticalAlignment=VerticalAlignment.Center;
            thinkingChipLabel=Ui.InlineText("",12,ThemeManager.Brush("#8C9199","#A0A9B8"));thinkingChipLabel.Name="CurrentThinkingStrength";thinkingChipLabel.Margin=new Thickness(9,0,0,0);thinkingChipLabel.VerticalAlignment=VerticalAlignment.Center;thinkingChipLabel.Visibility=Visibility.Collapsed;
            var modelContent=new DockPanel();DockPanel.SetDock(thinkingChipLabel,Dock.Right);modelContent.Children.Add(thinkingChipLabel);modelContent.Children.Add(modelLabel);
            modelPicker=Ui.Button("");modelPicker.Name="TextModelPicker";modelPicker.Content=modelContent;modelPicker.MinHeight=32;modelPicker.MinWidth=0;modelPicker.MaxWidth=280;modelPicker.Padding=new Thickness(7,3,7,3);modelPicker.Margin=new Thickness(0,0,6,0);modelPicker.Background=Brushes.Transparent;modelPicker.BorderBrush=Brushes.Transparent;modelPicker.HorizontalAlignment=HorizontalAlignment.Right;
            modelPicker.Template=(ControlTemplate)ThemeManager.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Border x:Name='surface' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='9' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Stretch' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='surface' Property='Background' Value='#EFEFEF'/></Trigger><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='surface' Property='Background' Value='#EFEFEF'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
            var modelTipContent=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            var modelTipAction=LocalizedUi.Text(()=>TextResources.Get("thinkingStrength.action"),12,Brushes.White);
            modelTipAction.LineHeight=17;modelTipAction.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;modelTipAction.TextWrapping=TextWrapping.NoWrap;modelTipAction.VerticalAlignment=VerticalAlignment.Center;modelTipAction.Margin=new Thickness(0);
            modelTipContent.Children.Add(modelTipAction);
            var modelTipShortcut=new TextBlock{Text="Ctrl+Shift+M",FontSize=11,Foreground=Brushes.White,LineHeight=15,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.NoWrap};
            modelTipContent.Children.Add(new Border{Background=Ui.Brush("#4A4D54"),CornerRadius=new CornerRadius(5),Padding=new Thickness(6,2,6,2),Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Center,Child=modelTipShortcut});
            modelRequestTip=new ToolTip{Content=modelTipContent,Placement=System.Windows.Controls.Primitives.PlacementMode.Top};modelWebTip=new ToolTip{Content=LocalizedUi.Text(()=>TextResources.Get("deepSeekWeb.privacy"),12,Brushes.White),Placement=System.Windows.Controls.Primitives.PlacementMode.Top};ToolTipService.SetInitialShowDelay(modelPicker,200);modelPicker.ToolTip=modelRequestTip;
            modelMenu=ChatUi.Menu();modelMenu.MaxHeight=420;modelMenu.MaxWidth=460;modelMenu.Placement=System.Windows.Controls.Primitives.PlacementMode.Top;
            thinkingMenu=ChatUi.Menu();thinkingMenu.Name="ThinkingStrengthMenu";thinkingMenu.Width=ThinkingMenuWidth+20;thinkingMenu.Padding=new Thickness(0);thinkingMenu.StaysOpen=true;thinkingMenu.Placement=System.Windows.Controls.Primitives.PlacementMode.Top;
            thinkingLabel=Ui.Text("",13,Ui.Blue);thinkingLabel.Name="ThinkingStrengthLabel";thinkingLabel.FontWeight=FontWeights.SemiBold;thinkingLabel.HorizontalAlignment=HorizontalAlignment.Center;thinkingLabel.LineHeight=17;thinkingLabel.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            thinkingModelLabel=Ui.Text("",12,Ui.Muted);thinkingModelLabel.Name="ThinkingStrengthModel";thinkingModelLabel.TextTrimming=TextTrimming.CharacterEllipsis;thinkingModelLabel.HorizontalAlignment=HorizontalAlignment.Center;thinkingModelLabel.VerticalAlignment=VerticalAlignment.Center;thinkingModelLabel.LineHeight=16;thinkingModelLabel.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            thinkingModelPicker=Ui.Button("");thinkingModelPicker.Name="ThinkingStrengthModelPicker";thinkingModelPicker.Height=22;thinkingModelPicker.Padding=new Thickness(8,0,8,0);thinkingModelPicker.Background=Brushes.Transparent;thinkingModelPicker.BorderBrush=Brushes.Transparent;thinkingModelPicker.Tag=modelMenu;
            thinkingModelPicker.Template=(ControlTemplate)ThemeManager.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Border Background='Transparent' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Stretch' VerticalAlignment='Center'/></Border></ControlTemplate>");
            var thinkingModelContent=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};var thinkingArrow=new Path{Data=Geometry.Parse("M0,0 L5,5 L0,10"),Stretch=Stretch.None,Stroke=Ui.Muted,StrokeThickness=1.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Width=8,Height=12,Margin=new Thickness(7,0,0,0),VerticalAlignment=VerticalAlignment.Center};thinkingModelContent.Children.Add(thinkingModelLabel);thinkingModelContent.Children.Add(thinkingArrow);thinkingModelPicker.Content=thinkingModelContent;
            thinkingTrackHost=new Grid{Name="ThinkingStrengthTrack",Width=ThinkingTrackWidth,Height=ThinkingTrackHeight,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            var thinkingRail=new Border{Name="ThinkingStrengthRail",Background=Ui.Brush("#E4E7EC"),CornerRadius=new CornerRadius(ThinkingTrackHeight/2)};thinkingTrackHost.Children.Add(thinkingRail);
            thinkingFill=new Border{Name="ThinkingStrengthFill",HorizontalAlignment=HorizontalAlignment.Left,Width=0,Background=Ui.Brush("#0B84FF"),CornerRadius=new CornerRadius(ThinkingTrackHeight/2,0,0,ThinkingTrackHeight/2)};thinkingTrackHost.Children.Add(thinkingFill);
            thinkingTicks=new Canvas{Name="ThinkingStrengthTicks",Width=ThinkingTrackWidth,Height=ThinkingTrackHeight,IsHitTestVisible=false};Panel.SetZIndex(thinkingTicks,2);thinkingTrackHost.Children.Add(thinkingTicks);
            thinkingStars=new Canvas{Name="ThinkingStrengthStarlight",Width=ThinkingTrackWidth,Height=ThinkingTrackHeight,IsHitTestVisible=false,Visibility=Visibility.Collapsed,Clip=new RectangleGeometry(new Rect(0,0,ThinkingTrackWidth,ThinkingTrackHeight),ThinkingTrackHeight/2,ThinkingTrackHeight/2)};Panel.SetZIndex(thinkingStars,3);thinkingTrackHost.Children.Add(thinkingStars);
            thinkingStars.SizeChanged+=delegate{if(thinkingStars.ActualWidth>0)thinkingStars.Clip=new RectangleGeometry(new Rect(0,0,thinkingStars.ActualWidth,thinkingStars.ActualHeight),thinkingStars.ActualHeight/2,thinkingStars.ActualHeight/2);};
            thinkingThumbLayer=new Canvas{Name="ThinkingStrengthThumbLayer",Width=ThinkingMenuWidth,Height=ThinkingLayerHeight,IsHitTestVisible=false};
            thinkingThumb=new Ellipse{Name="ThinkingStrengthThumb",Width=ThinkingThumbSize,Height=ThinkingThumbSize,Fill=Brushes.White,Stroke=Ui.Brush("#7E8998"),StrokeThickness=3,Effect=new DropShadowEffect{Color=Color.FromRgb(110,120,135),Direction=0,ShadowDepth=0,BlurRadius=5,Opacity=.32}};Canvas.SetTop(thinkingThumb,(ThinkingLayerHeight-ThinkingThumbSize)/2);thinkingThumbLayer.Children.Add(thinkingThumb);
            thinkingInput=new Border{Name="ThinkingStrengthInput",Background=Brushes.Transparent,Focusable=true,Cursor=Cursors.Hand,Width=ThinkingMenuWidth,Height=ThinkingLayerHeight};
            var thinkingSliderHost=new Grid{Width=ThinkingMenuWidth,Height=ThinkingLayerHeight};thinkingSliderHost.Children.Add(thinkingTrackHost);thinkingSliderHost.Children.Add(thinkingThumbLayer);thinkingSliderHost.Children.Add(thinkingInput);
            var thinkingHeaderContent=new StackPanel();thinkingHeaderContent.Children.Add(thinkingLabel);thinkingHeaderContent.Children.Add(thinkingModelPicker);
            var thinkingHeader=new Border{Name="ThinkingStrengthHeader",Width=244,HorizontalAlignment=HorizontalAlignment.Center,CornerRadius=new CornerRadius(10),Padding=new Thickness(6,4,6,4),Background=Brushes.Transparent,Child=thinkingHeaderContent};
            Action<bool> setThinkingHeaderHighlight=delegate(bool active){thinkingHeader.Background=active?Ui.Brush("#F2F3F5"):Brushes.Transparent;};
            thinkingHeader.MouseEnter+=delegate{setThinkingHeaderHighlight(true);};
            thinkingHeader.MouseLeave+=delegate{if(!thinkingModelPicker.IsKeyboardFocused)setThinkingHeaderHighlight(false);};
            thinkingModelPicker.GotKeyboardFocus+=delegate{setThinkingHeaderHighlight(true);};
            thinkingModelPicker.LostKeyboardFocus+=delegate{if(!thinkingHeader.IsMouseOver)setThinkingHeaderHighlight(false);};
            var thinkingPanel=new StackPanel{Width=ThinkingMenuWidth,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,3,0,2)};thinkingPanel.Children.Add(thinkingHeader);thinkingSliderHost.Margin=new Thickness(0,2,0,0);thinkingPanel.Children.Add(thinkingSliderHost);
            var thinkingHostStyle=new Style(typeof(MenuItem));thinkingHostStyle.Setters.Add(new Setter(Control.FocusableProperty,false));thinkingHostStyle.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(0)));thinkingHostStyle.Setters.Add(new Setter(Control.TemplateProperty,ThemeManager.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='MenuItem'><ContentPresenter Content='{TemplateBinding Header}'/></ControlTemplate>")));thinkingMenu.ItemContainerStyle=thinkingHostStyle;thinkingMenu.Items.Add(thinkingPanel);
            thinkingModelPicker.Click+=delegate{thinkingMenu.IsOpen=false;OpenThinkingModelList();};
            thinkingInput.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){thinkingInput.Focus();thinkingInput.CaptureMouse();BeginThinkingDrag(e.GetPosition(thinkingTrackHost).X);e.Handled=true;};
            thinkingInput.MouseMove+=delegate(object sender,MouseEventArgs e){if(thinkingInput.IsMouseCaptured)DragThinkingTo(e.GetPosition(thinkingTrackHost).X);};
            thinkingInput.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){if(thinkingInput.IsMouseCaptured)thinkingInput.ReleaseMouseCapture();EndThinkingDrag();e.Handled=true;};
            thinkingInput.LostKeyboardFocus+=delegate{if(!draggingThinking)SaveThinkingStrength();};
            thinkingInput.KeyDown+=delegate(object sender,KeyEventArgs e){int step=e.Key==Key.Left?-1:e.Key==Key.Right?1:0;if(step!=0){SetThinkingIndex(thinkingIndex+step,true);e.Handled=true;}};
            modelPicker.ContextMenu=thinkingMenu;
            modelPicker.Click+=delegate{OpenThinkingPicker();};modelPicker.ContextMenuOpening+=delegate(object sender,ContextMenuEventArgs e){e.Handled=true;OpenThinkingPicker();};
            modelPicker.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Down || e.Key==Key.F4){e.Handled=true;OpenThinkingPicker();}};
            // The status line stays outside both surfaces while recording replaces
            // the composer body with a real microphone waveform and explicit controls.
            addAttachment=UiIcons.Button("plus",()=>(TextResources.Get("conversationComposer.conversationComposer.uiIcons.alternativeA")));addAttachment.Name="AddAttachment";addAttachment.Width=addAttachment.Height=addAttachment.MinHeight=32;addAttachment.Padding=new Thickness(5);addAttachment.Margin=new Thickness(0);addAttachment.Content=new TextBlock{Text="+",FontSize=23,Foreground=Ui.Ink,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            addAttachment.Click+=delegate{OpenAddMenu();};Hint(addAttachment,()=> (TextResources.Get("conversationComposer.conversationComposer.hint")));
            // Quick chat always uses personal conversation settings. Permissions
            // belong to the full work entry; Tab only accepts predictions.
            if(!conversationOnly)
            {
                modeLabel=Ui.Text("",13,Ui.Muted);modeLabel.Name="AgentPermissionLabel";modeLabel.Height=18;modeLabel.LineHeight=18;modeLabel.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;modeLabel.VerticalAlignment=VerticalAlignment.Center;
                var modeContent=new StackPanel{Orientation=Orientation.Horizontal};modeIcon=new Border{Name="ConversationModeGlyph",Width=16,Height=18,Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center};modeContent.Children.Add(modeIcon);modeContent.Children.Add(modeLabel);
                modePicker=SmallText("","AgentPermissionPicker");modePicker.Content=modeContent;modePicker.Width=118;modePicker.Height=32;modePicker.MinHeight=32;modePicker.Padding=new Thickness(5,3,5,3);modePicker.HorizontalAlignment=HorizontalAlignment.Left;modePicker.VerticalAlignment=VerticalAlignment.Center;modePicker.Click+=delegate{OpenPermissions();};Hint(modePicker,()=> (TextResources.Get("conversationComposer.conversationComposer.hint.alternativeA")));
            }
            attachmentArea=new ScrollViewer{Content=attachmentChips,MaxHeight=compact?124:146,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Visibility=Visibility.Collapsed};
            var modelControls=CreateContextControls();
            var leading=new Grid{MinWidth=0};leading.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(36)});leading.Children.Add(addAttachment);
            if(conversationOnly){leading.ColumnDefinitions.Add(new ColumnDefinition{MinWidth=0});Grid.SetColumn(modelControls,1);leading.Children.Add(modelControls);}
            else
            {
                leading.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                leading.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                leading.ColumnDefinitions.Add(new ColumnDefinition{MinWidth=0});
                Grid.SetColumn(modePicker,1);leading.Children.Add(modePicker);
                var workMode=CreateWorkModeChip();Grid.SetColumn(workMode,2);leading.Children.Add(workMode);
                Grid.SetColumn(modelControls,3);leading.Children.Add(modelControls);
            }
            modelPicker.HorizontalAlignment=HorizontalAlignment.Right;modelPicker.VerticalAlignment=VerticalAlignment.Center;modelPicker.Margin=new Thickness(0,0,2,0);modelPicker.RenderTransform=new TranslateTransform(0,ComposerTextControlOffset);
            record.Padding=new Thickness(5);primary.Padding=new Thickness(0);options.Padding=new Thickness(1);
            normalSurface=ChatUi.Composer(input,leading,controls,new TextBlock{Visibility=Visibility.Collapsed},compact,attachmentArea);
            inputSurface.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            inputSurface.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            Grid.SetRow(ordinaryComposer,1);
            ordinaryComposer.Children.Add(normalSurface);
            inputSurface.Children.Add(ordinaryComposer);
            if(!compact&&!conversationOnly){pluginCompanionSlot=new ComposerCompanionSlot(ordinaryComposer);pet.Plugins.Changed+=ReloadPluginCompanion;ReloadPluginCompanion();}Children.Add(BuildPlanExecutionOffer());Children.Add(inputSurface);
            var recordingBody=new StackPanel();var recordingLabel=LocalizedUi.Text(()=>(TextResources.Get("conversationComposer.conversationComposer.text")),12,Ui.Muted);recordingLabel.MinHeight=48;recordingLabel.Padding=new Thickness(4,6,4,6);recordingBody.Children.Add(recordingLabel);var recordingControls=new DockPanel{Margin=new Thickness(2,8,2,0)};
            stopDictation=UiIcons.Button("stop-solid",()=>(TextResources.Get("conversationComposer.conversationComposer.uiIcons.alternativeB")));stopDictation.Name="StopDictation";stopDictation.Width=32;stopDictation.Height=32;stopDictation.MinHeight=32;stopDictation.Content=UiIcons.Image("stop-solid",Ui.Brush("#202329"));stopDictation.Margin=new Thickness(0,0,5,0);stopDictation.Click+=async delegate{await FinishDictation(false);};
            finishDictation=ChatUi.Action("send",()=>(TextResources.Get("conversationComposer.conversationComposer.chatUiAction.alternativeA")));finishDictation.Name="FinishDictation";finishDictation.Width=finishDictation.Height=finishDictation.MinHeight=32;finishDictation.Background=ThemeManager.ActionSurface;finishDictation.BorderBrush=finishDictation.Background;finishDictation.Content=UiIcons.Image("send",Brushes.White);finishDictation.Click+=async delegate{await FinishDictation(true);};DockPanel.SetDock(finishDictation,Dock.Right);recordingControls.Children.Add(finishDictation);
            DockPanel.SetDock(stopDictation,Dock.Right);recordingControls.Children.Add(stopDictation);
            waveform=new DictationWaveform{Height=32};recordingControls.Children.Add(waveform);recordingBody.Children.Add(recordingControls);
            recordingSurface=new Border{Child=recordingBody,Background=ThemeManager.Surface,BorderBrush=Ui.Line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(22),Padding=new Thickness(8),Visibility=Visibility.Collapsed};ordinaryComposer.Children.Add(recordingSurface);
            footer=new Grid{Name="ComposerFooter",Margin=new Thickness(3,3,3,0)};footer.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});footer.ColumnDefinitions.Add(new ColumnDefinition());
            status.Margin=new Thickness(0);status.MinHeight=0;status.MaxHeight=28;status.TextWrapping=TextWrapping.NoWrap;status.TextTrimming=TextTrimming.CharacterEllipsis;status.VerticalAlignment=VerticalAlignment.Center;footer.Children.Add(status);
            status.SetBinding(TextBlock.ToolTipProperty,new System.Windows.Data.Binding("Text"){Source=status});
            aiNotice=Ui.Text("",10,Ui.Brush("#969BA2"));aiNotice.Name="AiAccuracyNotice";aiNotice.TextAlignment=TextAlignment.Right;aiNotice.TextWrapping=TextWrapping.NoWrap;aiNotice.TextTrimming=TextTrimming.CharacterEllipsis;aiNotice.LineHeight=12;aiNotice.Margin=new Thickness(8,0,0,0);aiNotice.VerticalAlignment=VerticalAlignment.Center;aiNotice.SetBinding(TextBlock.ToolTipProperty,new System.Windows.Data.Binding("Text"){Source=aiNotice});Grid.SetColumn(aiNotice,1);if(!conversationOnly)footer.Children.Add(aiNotice);Children.Add(footer);
            footer.SizeChanged+=delegate{status.MaxWidth=Math.Max(80,footer.ActualWidth*(conversationOnly?1:.4));};
            Children.Add(new CopilotRuntimeProgressView());
            Hint(record,()=> (TextResources.Get("conversationComposer.conversationComposer.hint.alternativeB")));Hint(stopDictation,()=> (TextResources.Get("conversationComposer.conversationComposer.hint.alternativeC")));Hint(finishDictation,()=> (TextResources.Get("conversationComposer.conversationComposer.hint.alternativeD")));record.Click+=delegate{if(CanRecordVoice())Try(delegate{ClearDictationPolish();dictation.Start(this);recordingTime.Restart();waveform.Clear();});};
            meter.Tick+=async delegate{if(!dictation.Owns(this)){meter.Stop();return;}waveform.Push(dictation.InputLevel);if(dictation.Stage==DictationStage.Recording && recordingTime.Elapsed.TotalSeconds>=60)await FinishDictation(false);};
            host.PreviewKeyDown+=async delegate(object sender,KeyEventArgs e)
            {
                if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&e.Key==Key.M){e.Handled=true;OpenThinkingPicker();return;}
                if(e.Key==Key.Escape && dictation.Owns(this)){e.Handled=true;try{await dictation.CancelAsync(this);}catch(Exception error){Error(error);}}
            };
            LocalizedUi.Set(input,"ToolTip",()=>(TextResources.Get("conversationComposer.conversationComposer.inputToolTip")));
            input.TextChanged+=InputChanged;input.InlinePrefixRemoved+=RemovePluginAuthoringReference;session.InputDraftChanged+=RestoreDraft;RestoreDraft();
            triggerPopup=new Popup{Name="ComposerTriggerMenu",Placement=System.Windows.Controls.Primitives.PlacementMode.Top,PlacementTarget=input,StaysOpen=false,AllowsTransparency=true};
            triggerScroll.Content=new StackPanel{Children={triggerList,triggerEmpty}};triggerPopup.Child=new Border{Child=triggerScroll,Background=ThemeManager.Surface,BorderBrush=Ui.Brush("#E6E8EC"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(18),Padding=new Thickness(5),Margin=new Thickness(2,2,2,7)};
            input.LostKeyboardFocus+=delegate{CloseTrigger();};input.SelectionChanged+=delegate{RefreshTrigger();};input.PreviewKeyDown+=async delegate(object sender,KeyEventArgs e)
            {
                if(HandleTriggerKey(e))return;
                if(e.Key==Key.Tab && Keyboard.Modifiers==ModifierKeys.None && !input.IsComposing && predictionSuggestions!=null && predictionSuggestions.TryAcceptGhost()){e.Handled=true;return;}
                if(e.Key!=Key.Enter || input.IsComposing || (Keyboard.Modifiers&ModifierKeys.Shift)!=0)return;bool control=(Keyboard.Modifiers&ModifierKeys.Control)!=0;
                if(!control&&predictionSuggestions!=null&&predictionSuggestions.GhostActive){e.Handled=true;if(predictionSuggestions.AllowEnter())predictionSuggestions.TryAcceptGhost();return;}
                if(predictionSuggestions!=null&&predictionSuggestions.EnterHeld){e.Handled=true;return;}
                if(!pet.Settings.SendOnEnter && !control)return;e.Handled=true;
                if(predictionSuggestions!=null && !predictionSuggestions.AllowEnter())return;
                // Only a plain Enter confirms the ghost; Ctrl+Enter keeps its
                // dedicated steer / stop-and-send meaning.
                if((Keyboard.Modifiers&ModifierKeys.Control)==0 && predictionSuggestions!=null && predictionSuggestions.TryAcceptGhost())return;
                if(control&&session.IsBusy&&!session.UsesDeepSeekWeb&&session.DraftWorkReference==null&&!session.IsPluginAuthoring){if(pet.Settings.FollowUpBehavior=="steer")Submit(true);else await InterruptDraft();}else Submit();
            };
            CommandManager.AddPreviewExecutedHandler(input,async delegate(object sender,ExecutedRoutedEventArgs e)
            {
                if(e.Command!=ApplicationCommands.Paste)return;
                try
                {
                    if(Clipboard.ContainsFileDropList()){var files=Clipboard.GetFileDropList().Cast<string>().ToArray();e.Handled=true;await ImportDataObjectAsync(new DataObject(DataFormats.FileDrop,files));}
                    else if(Clipboard.ContainsImage()){var picture=Clipboard.GetImage();if(picture==null)return;e.Handled=true;await ImportDataObjectAsync(new DataObject(DataFormats.Bitmap,picture));}
                }
                catch(Exception error){if(!(error is System.Runtime.InteropServices.ExternalException || error is UnauthorizedAccessException))throw;e.Handled=true;LocalizedUi.Set(status,"Text",()=>(TextResources.Get("conversationComposer.conversationComposer.status")));}
            });
            CommandManager.AddPreviewCanExecuteHandler(input,delegate(object sender,CanExecuteRoutedEventArgs e)
            {
                if(e.Command!=ApplicationCommands.Paste)return;
                e.Handled=true;
                try{e.CanExecute=!input.IsReadOnly && (Clipboard.ContainsText() || (CanAdd() && (Clipboard.ContainsFileDropList() || Clipboard.ContainsImage())));}
                catch(Exception error){if(!(error is System.Runtime.InteropServices.ExternalException || error is UnauthorizedAccessException))throw;e.CanExecute=false;}
            });
            input.ContextMenu=ChatUi.EditorMenu(input,false);
            host.AllowDrop=true;
            host.PreviewDragOver+=delegate(object sender,DragEventArgs e){if(e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Bitmap)){e.Effects=CanAdd()?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;}};
            host.PreviewDrop+=async delegate(object sender,DragEventArgs e)
            {
                if(e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Bitmap)){e.Handled=true;await ImportDataObjectAsync(e.Data);}
            };
            Loaded+=delegate{if(!subscribed){queue.Changed+=Refresh;session.ContextUsageChanged+=Refresh;pet.Live.StateChanged+=Refresh;dictation.Changed+=Refresh;subscribed=true;}Refresh();};
            host.IsVisibleChanged+=async delegate{if(!host.IsVisible && dictation.Owns(this))try{await dictation.CancelAsync(this);}catch(Exception e){Error(e);}};
            host.Closed+=HostClosed;
            BindApprovals();RefreshModels();Refresh();
        }
        void BindApprovals()
        {
            if(approvals!=null)approvals.Dispose();
            var bound=session;approvals=new AgentApprovalSurface(bound.ApprovalProvider as AgentApprovalController,r=>AgentApprovalSurface.Matches(bound,r),host,inputSurface);
            BindPlanExecutionOffer();
        }
        internal void Rebind(ConversationSession nextSession,ConversationQueue nextQueue)
        {
            if(nextSession==null || nextQueue==null)throw new ArgumentNullException("session");
            if(!ReferenceEquals(session,nextSession)){ClearDictationPolish();webSubmissionRevision++;if(attachmentRead!=null)attachmentRead.Cancel();CancelOwnedDictation();}
            CloseContextPreview();session.InputDraftChanged-=RestoreDraft;if(subscribed){queue.Changed-=Refresh;session.ContextUsageChanged-=Refresh;}session=nextSession;queue=nextQueue;session.InputDraftChanged+=RestoreDraft;if(subscribed){queue.Changed+=Refresh;session.ContextUsageChanged+=Refresh;}predictionSuggestions.Rebind(nextSession,nextQueue);if(changeStatus!=null)changeStatus.Rebind(nextSession);RestoreDraft();BindApprovals();RefreshModels();Refresh();
        }
        void InputChanged(object sender,TextChangedEventArgs args){if(closed)return;if(dictationText!=null && input.Text!=dictationPrefix+dictationText)ClearDictationPolish();webSubmissionRevision++;if(session.InputDraft!=input.Text)pet.NoteProactiveDraftChanged(session);session.InputDraft=input.Text;RefreshAction();RefreshTrigger();}
        void RestoreDraft()
        {
            if(closed)return;
            if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(RestoreDraft));return;}
            var reference=conversationOnly?null:session.DraftWorkReference;
            if(reference!=null)input.SetInlinePrefix(reference.Title,reference.Icon);
            else input.SetInlinePrefix(!conversationOnly&&session.IsPluginAuthoring?TextResources.Get("plugins.work.tool"):null,
                !conversationOnly&&session.IsPluginAuthoring?"mcp":null);
            input.Text=session.InputDraft;
        }
        void RemovePluginAuthoringReference()
        {
            session.DraftWorkReference=null;
            if(!session.IsPluginAuthoring)return;
            session.IsPluginAuthoring=false;
            var source=session.WorkPluginSource;
            if(source!=null)
                Attachments.RemoveAll(file=>file.Name==source.AttachmentName&&file.SourcePath==null&&file.ImportedFile==null);
            pet.NoteProactiveDraftChanged(session);
            RefreshAttachments();
            RefreshAction();
        }
        public void RefreshModels()
        {
            bool webSourceChanged=webSourceShown!=session.UsesDeepSeekWeb;
            if(webSourceChanged){webSubmissionRevision++;webSourceShown=session.UsesDeepSeekWeb;}
            LocalizedUi.Set(aiNotice,"Text",()=>(TextResources.Format("conversationComposer.refreshModels.petSkinName",pet.Skin.DisplayName)));
            if(predictionSuggestions!=null)predictionSuggestions.RefreshState();
            input.PlainTextMode=pet.Settings.PlainTextEditor;input.ToolTip=TextResources.Format("conversationComposer.refreshModels.toolTipChatUiSendHint",ChatUi.SendHint(pet.Settings));if(status.Text.StartsWith(TextResources.Get("conversationComposer.refreshModels.statusStartsWith")) || status.Text.StartsWith(TextResources.Get("conversationComposer.refreshModels.statusStartsWith.alternativeA")))status.Text=ChatUi.SendHint(pet.Settings);RefreshAction();
            RefreshComposerContextUsage();
            if(session.UsesDeepSeekWeb)
            {
                modelDisplayLabel=DeepSeekWebName();LocalizedUi.Set(modelLabel,"Text",DeepSeekWebName);thinkingChipLabel.Visibility=Visibility.Collapsed;thinkingChipLabel.Text="";
                modelPicker.ToolTip=modelWebTip;
                LocalizedUi.Automation(modelPicker,()=>TextResources.Format("conversation.modelPicker.accessibleName",DeepSeekWebName()));
                if(webSourceChanged)LocalizedUi.Set(status,"Text",()=>TextResources.Get("deepSeekWeb.privacy"));RefreshThinkingPicker();return;
            }
            pet.Settings.EnsureTextProviders();var binding=CodexSelection();
            var provider=binding==null?pet.Settings.TextProviders.FirstOrDefault(p=>p.Id==pet.Settings.ActiveTextProviderId)
                :session.SelectedSubscription(pet.Settings,binding);
            string model=binding==null?pet.Settings.Text.Model:provider==null?"":binding.Model;
            string label=String.IsNullOrWhiteSpace(model)?TextResources.Get("conversation.modelPicker.choose"):provider==null?model:provider.DisplayName(model);
            if(binding!=null&&provider!=null)label=TextResources.Format("codexWork.modelUsingPlan",label);
            modelDisplayLabel=label;var connection=provider==null?pet.Settings.Text:provider.Connection;bool showStrength=ThinkingStrengthSetting.Supports(connection)&&!String.IsNullOrWhiteSpace(model);
            LocalizedUi.Set(modelLabel,"Text",()=>label);
            LocalizedUi.Set(thinkingChipLabel,"Text",()=>showStrength?ThinkingStrengthSetting.Label(ThinkingStrengthSetting.Normalize(pet.Settings.ThinkingStrength,pet.Settings.ThinkingStrengthOptions)):"");
            thinkingChipLabel.Visibility=showStrength?Visibility.Visible:Visibility.Collapsed;
            string description=provider==null||String.IsNullOrWhiteSpace(model)?label:provider.Name+" · "+label;
            modelPicker.ToolTip=modelRequestTip;
            LocalizedUi.Automation(modelPicker,()=>(TextResources.Format("conversation.modelPicker.accessibleName",description+(String.IsNullOrWhiteSpace(model)||label==model?"":"\n"+model))));RefreshThinkingPicker();
        }
        void RefreshThinkingPicker()
        {
            if(thinkingLabel==null)return;
            string options=ThinkingStrengthSetting.NormalizeOptions(pet.Settings.ThinkingStrengthOptions);
            thinkingValues=ThinkingStrengthSetting.Values(options);
            string value=ThinkingStrengthSetting.Normalize(pet.Settings.ThinkingStrength,options);
            bool supported=!session.UsesDeepSeekWeb&&ThinkingStrengthSetting.Supports(pet.Settings.Text);
            refreshingThinking=true;
            try
            {
                thinkingIndex=ThinkingStrengthSetting.Index(value,options);
                thinkingPosition=ThinkingStop(Math.Max(0,Math.Min(thinkingValues.Length-1,thinkingIndex)),Math.Max(1,thinkingValues.Length));
                thinkingLabel.Text=ThinkingStrengthSetting.Label(value);
                thinkingModelLabel.Text=modelDisplayLabel??"";
                thinkingModelPicker.IsEnabled=!session.UsesDeepSeekWeb;
                thinkingInput.IsEnabled=supported;thinkingInput.Opacity=supported?1:.55;
            }
            finally{refreshingThinking=false;}
            if(!thinkingAnimating){CancelThinkingAnimation();draggingThinking=false;}
            UpdateThinkingVisual();
            RefreshThinkingMotion(supported?value:ThinkingStrengthSetting.None);
        }
        void RefreshThinkingStarlight()
        {
            if(thinkingStars==null)return;
            thinkingStars.Children.Clear();
            if(thinkingStars.Visibility!=Visibility.Visible)return;
            var colors=new[]{Color.FromRgb(255,255,255),Color.FromRgb(189,226,255),Color.FromRgb(126,232,255),Color.FromRgb(216,205,255)};
            for(int index=0;index<12;index++)
            {
                double size=3.6+(index%3)*.8,start=-12+(ThinkingTrackWidth+12)*(index+.5)/12,y=6+(index%4)*1.5;var color=colors[index%colors.Length];
                var points=new PointCollection{new Point(0,-size),new Point(size*.28,-size*.28),new Point(size,0),new Point(size*.28,size*.28),new Point(0,size),new Point(-size*.28,size*.28),new Point(-size,0),new Point(-size*.28,-size*.28)};
                var star=new Polygon{Points=points,Fill=new SolidColorBrush(color),Opacity=.92,RenderTransform=new TranslateTransform(start,0)};
                Canvas.SetTop(star,y);thinkingStars.Children.Add(star);
                var travel=new DoubleAnimation(start,ThinkingTrackWidth-size-4,TimeSpan.FromMilliseconds(1050+index*75)){RepeatBehavior=RepeatBehavior.Forever};
                var twinkle=new DoubleAnimation(.55,1,TimeSpan.FromMilliseconds(480+index*28)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,BeginTime=TimeSpan.FromMilliseconds(index*40)};
                ((TranslateTransform)star.RenderTransform).BeginAnimation(TranslateTransform.XProperty,travel);star.BeginAnimation(OpacityProperty,twinkle);
            }
        }
        static double ThinkingStop(int index,int count)
        {
            return ThinkingStopInset+(ThinkingTrackWidth-2*ThinkingStopInset)*(count<=1?.5:(double)index/(count-1));
        }
        static double ThinkingThumbOffset(double position)
        {
            return (ThinkingMenuWidth-ThinkingTrackWidth)/2.0+position-ThinkingThumbSize/2.0;
        }
        double ClampThinkingPosition(double x)
        {
            int count=Math.Max(1,thinkingValues.Length);
            if(count<=1)return ThinkingStop(0,1);
            double first=ThinkingStop(0,count),last=ThinkingStop(count-1,count);
            return Math.Max(first,Math.Min(last,x));
        }
        int ThinkingIndexForPosition(double position)
        {
            int count=Math.Max(1,thinkingValues.Length);
            if(count<=1)return 0;
            double first=ThinkingStop(0,count),span=ThinkingStop(count-1,count)-first;
            if(span<=0)return 0;
            return Math.Max(0,Math.Min(count-1,(int)Math.Round((position-first)/span*(count-1))));
        }
        void BeginThinkingDrag(double x)
        {
            if(!thinkingInput.IsEnabled||thinkingValues.Length==0)return;
            CancelThinkingAnimation();
            draggingThinking=true;
            DragThinkingTo(x);
        }
        void DragThinkingTo(double x)
        {
            if(thinkingValues.Length==0)return;
            thinkingPosition=ClampThinkingPosition(x);
            int nearest=ThinkingIndexForPosition(thinkingPosition);
            if(nearest!=thinkingIndex)
            {
                thinkingIndex=nearest;string draft=thinkingValues[nearest];
                thinkingLabel.Text=ThinkingStrengthSetting.Label(draft);
                RefreshThinkingMotion(draft);
            }
            UpdateThinkingVisual();
        }
        void EndThinkingDrag()
        {
            if(!draggingThinking)return;
            draggingThinking=false;
            SnapThinking(ThinkingIndexForPosition(thinkingPosition),true);
        }
        void SetThinkingIndex(int index,bool save)
        {
            SnapThinking(index,save);
        }
        void SnapThinking(int index,bool save)
        {
            int count=Math.Max(1,thinkingValues.Length);
            index=Math.Max(0,Math.Min(count-1,index));
            if(index!=thinkingIndex)
            {
                thinkingIndex=index;string draft=thinkingValues[index];
                thinkingLabel.Text=ThinkingStrengthSetting.Label(draft);
                RefreshThinkingMotion(draft);
            }
            AnimateThinkingTo(ThinkingStop(index,count));
            if(save)SaveThinkingStrength();
        }
        void AnimateThinkingTo(double target)
        {
            if(thinkingFill==null||thinkingThumb==null)return;
            int count=Math.Max(1,thinkingValues.Length);
            int revision=++thinkingAnimationRevision;
            double from=thinkingPosition,radius=ThinkingTrackHeight/2.0,last=ThinkingStop(count-1,count);
            double toFill=count<=1||target>=last-.01?ThinkingTrackWidth:Math.Max(radius*2,target);
            thinkingPosition=target;
            bool roundRight=count<=1||target>=last-.01;
            thinkingFill.CornerRadius=new CornerRadius(radius,roundRight?radius:0,roundRight?radius:0,radius);
            DrawThinkingTicks(target);
            double fromLeft=ThinkingThumbOffset(from),toLeft=ThinkingThumbOffset(target);
            if(Math.Abs(from-target)<.5)
            {
                thinkingFill.BeginAnimation(FrameworkElement.WidthProperty,null);
                thinkingThumb.BeginAnimation(Canvas.LeftProperty,null);
                thinkingAnimating=false;
                thinkingFill.Width=toFill;Canvas.SetLeft(thinkingThumb,toLeft);
                return;
            }
            var ease=new CubicEase{EasingMode=EasingMode.EaseOut};
            var duration=TimeSpan.FromMilliseconds(190);
            thinkingAnimating=true;
            var widthAnimation=new DoubleAnimation(thinkingFill.Width,toFill,duration){EasingFunction=ease};
            var leftAnimation=new DoubleAnimation(fromLeft,toLeft,duration){EasingFunction=ease};
            widthAnimation.Completed+=delegate
            {
                if(revision!=thinkingAnimationRevision||draggingThinking)return;
                thinkingAnimating=false;
                thinkingFill.BeginAnimation(FrameworkElement.WidthProperty,null);
                thinkingThumb.BeginAnimation(Canvas.LeftProperty,null);
                UpdateThinkingVisual();
            };
            thinkingThumb.BeginAnimation(Canvas.LeftProperty,leftAnimation);
            thinkingFill.BeginAnimation(FrameworkElement.WidthProperty,widthAnimation);
        }
        void CancelThinkingAnimation()
        {
            thinkingAnimationRevision++;
            thinkingAnimating=false;
            if(thinkingThumb!=null)thinkingThumb.BeginAnimation(Canvas.LeftProperty,null);
            if(thinkingFill!=null)thinkingFill.BeginAnimation(FrameworkElement.WidthProperty,null);
        }
        void DrawThinkingTicks(double position)
        {
            if(thinkingTicks==null)return;
            thinkingTicks.Children.Clear();
            int count=Math.Max(1,thinkingValues.Length);
            for(int index=0;index<count;index++)
            {
                double stop=ThinkingStop(index,count);
                if(Math.Abs(stop-position)<ThinkingThumbSize/2+1)continue;
                var dot=new Ellipse{Width=5,Height=5,Fill=stop<=position+.5?Brushes.White:new SolidColorBrush(Color.FromRgb(166,173,184))};
                Canvas.SetLeft(dot,stop-2.5);Canvas.SetTop(dot,(ThinkingTrackHeight-5)/2.0);thinkingTicks.Children.Add(dot);
            }
        }
        void UpdateThinkingVisual()
        {
            if(thinkingFill==null||thinkingTicks==null||thinkingThumb==null)return;
            int count=Math.Max(1,thinkingValues.Length);
            double radius=ThinkingTrackHeight/2.0,last=ThinkingStop(count-1,count);
            double position=count<=1?ThinkingStop(0,1):Math.Max(ThinkingStop(0,count),Math.Min(last,thinkingPosition));
            thinkingPosition=position;
            bool roundRight=count<=1||position>=last-.01;
            thinkingFill.Width=roundRight?ThinkingTrackWidth:Math.Max(radius*2,position);
            thinkingFill.CornerRadius=new CornerRadius(radius,roundRight?radius:0,roundRight?radius:0,radius);
            DrawThinkingTicks(position);
            Canvas.SetLeft(thinkingThumb,ThinkingThumbOffset(position));
            Canvas.SetTop(thinkingThumb,(ThinkingLayerHeight-ThinkingThumbSize)/2.0);
        }
        void RefreshThinkingMotion(string value)
        {
            if(thinkingFill==null||thinkingLabel==null||thinkingStars==null)return;
            var effect=thinkingFill.Effect as DropShadowEffect;
            if(value==ThinkingStrengthSetting.Ultra)
            {
                thinkingStars.Visibility=Visibility.Visible;
                if(effect==null)effect=new DropShadowEffect{Color=Color.FromRgb(11,132,255),Direction=0,ShadowDepth=0,BlurRadius=8,Opacity=.32};
                thinkingFill.Effect=effect;
                effect.BeginAnimation(DropShadowEffect.BlurRadiusProperty,new DoubleAnimation(8,18,TimeSpan.FromMilliseconds(620)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});
                effect.BeginAnimation(DropShadowEffect.OpacityProperty,new DoubleAnimation(.22,.6,TimeSpan.FromMilliseconds(620)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});
                thinkingLabel.BeginAnimation(OpacityProperty,new DoubleAnimation(.72,1,TimeSpan.FromMilliseconds(620)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});
                RefreshThinkingStarlight();
            }
            else
            {
                thinkingStars.Visibility=Visibility.Collapsed;thinkingStars.Children.Clear();
                if(effect!=null){effect.BeginAnimation(DropShadowEffect.BlurRadiusProperty,null);effect.BeginAnimation(DropShadowEffect.OpacityProperty,null);}
                thinkingFill.Effect=null;thinkingLabel.BeginAnimation(OpacityProperty,null);thinkingLabel.Opacity=1;
            }
        }
        void OpenThinkingPicker()
        {
            RefreshModels();
            if(session.UsesDeepSeekWeb||!ThinkingStrengthSetting.Supports(pet.Settings.Text)){OpenModels();return;}
            thinkingMenu.PlacementTarget=modelPicker;thinkingMenu.IsOpen=true;
        }
        async void SaveThinkingStrength()
        {
            if(refreshingThinking||thinkingValues.Length==0)return;
            string value=thinkingValues[Math.Max(0,Math.Min(thinkingValues.Length-1,thinkingIndex))];
            if(value==pet.Settings.ThinkingStrength)return;
            try
            {
                bool saved=await pet.RunSettingsEditAsync(thinkingInput,()=>pet.PersistSettingsAsync(target=>
                {
                    target.ThinkingStrength=value;target.Text.ThinkingStrength=value;
                }),"thinking-strength");
                if(saved)RefreshModels();else status.Text=pet.Notice;
            }
            catch(Exception error){Error(error);}
        }
        static string DeepSeekWebName(){return TextResources.Get("deepSeekWeb.name");}
        void RefreshComposerContextUsage()
        {
            if(!session.UsesDeepSeekWeb){RefreshContextUsage();return;}
            if(contextPreview!=null)contextPreview.Visibility=Visibility.Collapsed;
            if(contextTip!=null)contextTip.IsOpen=false;
        }
        void RefreshMode()
        {
            var cfg=WorkSettings;bool work=cfg.AgentEnabled;var shownMode=AgentAccessPolicy.DisplayMode(cfg);
            if(modeLabel!=null)modeLabel.Text=AgentAccessPolicy.Label(cfg).Split('·')[0].Trim();
            var color=shownMode==AgentApprovalMode.Full?Ui.Brush("#F36C21"):AgentUi.Muted;
            if(modeLabel!=null){modeLabel.Foreground=color;modeLabel.RenderTransform=null;}
            if(modeIcon!=null){modeIcon.Child=PermissionGlyph(shownMode,color);modeIcon.Tag="permissions";}
            if(modePicker!=null){modePicker.Width=Double.NaN;modePicker.MaxWidth=170;modePicker.Padding=new Thickness(6,0,8,0);modePicker.Margin=new Thickness(0,0,8,0);modePicker.Background=Brushes.Transparent;modePicker.BorderBrush=Brushes.Transparent;modePicker.Visibility=work?Visibility.Visible:Visibility.Collapsed;Hint(modePicker,()=> (TextResources.Get("conversationComposer.refreshMode.hint")));LocalizedUi.Automation(modePicker,()=>(TextResources.Format("conversationComposer.refreshMode.automationAutomationPropertiesSetName",AgentAccessPolicy.Label(cfg))));}
        }
        void OpenThinkingModelList()
        {
            OpenModels();
        }
        void OpenModels()
        {
            RefreshModels();modelMenu.Items.Clear();
            var binding=CodexSelection();
            var selectionSession=session;
            bool chooseCodex=CanSelectCodex();
            bool work=WorkSettings.AgentEnabled&&!conversationOnly;
            if(!work&&pet.CanSelectDeepSeekWeb(session))
            {
                var web=LocalizedUi.With(new MenuItem{Name="SelectDeepSeekWebModel",IsCheckable=true,IsChecked=session.UsesDeepSeekWeb},"Header",DeepSeekWebName);
                web.Click+=delegate
                {
                    if(!ReferenceEquals(selectionSession,session))return;
                    Try(delegate
                    {
                        if(loadingAttachments)throw new ApiException(TextResources.Get("deepSeekWeb.busy"));
                        if(!pet.ConfirmDeepSeekWebSource(session,host,true))return;
                        pet.SelectDeepSeekWebSource(session,host,true);
                        pet.RefreshChatAppearance();
                        if(!closed){RefreshModels();input.Focus();}
                    });
                };
                modelMenu.Items.Add(web);
            }
            foreach(var provider in pet.Settings.TextProviders)
            {
                bool subscription=provider.Connection.Protocol=="codex-oauth";
                if(subscription&&(!chooseCodex||String.IsNullOrEmpty(provider.Connection.OAuthRegistrationId)))continue;
                if(provider.Models.Count==0)continue;
                if(modelMenu.Items.Count>0)modelMenu.Items.Add(new Separator());
                modelMenu.Items.Add(new MenuItem{Header=provider.Name,IsEnabled=false,FontWeight=FontWeights.SemiBold});
                foreach(string model in provider.Models)
                {
                    string providerId=provider.Id,selectedModel=model;
                    string displayName=provider.DisplayName(model);
                    var label=Ui.Text(displayName,12);label.MaxWidth=360;label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
                    bool selected=!session.UsesDeepSeekWeb&&(binding!=null?binding.ProviderId==provider.Id&&binding.Model==model:provider.Id==pet.Settings.ActiveTextProviderId&&model==pet.Settings.Text.Model);
                    var item=new MenuItem{Name="SelectTextModel",Header=label,ToolTip=provider.Name+" · "+displayName+(displayName==model?"":"\n"+model),IsCheckable=true,IsChecked=selected,Tag=provider.Id+"/"+model};
                    System.Windows.Automation.AutomationProperties.SetName(item,provider.Name+" · "+displayName+"，"+model);
                    item.Click+=async delegate
                    {
                        if(!ReferenceEquals(selectionSession,session))return;
                        try
                        {
                            var currentProvider=pet.Settings.TextProviders.Find(p=>p.Id==providerId&&p.Models.Contains(selectedModel));
                            if(currentProvider==null||(currentProvider.Connection.Protocol=="codex-oauth")!=subscription)
                                throw new ApiException(TextResources.Get("conversation.modelPicker.choose"));
                            bool leaveWeb=selectionSession.UsesDeepSeekWeb;
                            if(leaveWeb&&!pet.ConfirmDeepSeekWebSource(selectionSession,host,false))return;
                            if(leaveWeb&&subscription)
                            {
                                pet.SelectDeepSeekWebSource(selectionSession,host,false).SetCodexChatBinding(currentProvider,selectedModel);
                                pet.RefreshChatAppearance();
                                return;
                            }
                            if(subscription||binding!=null)
                            {
                                if(queue.IsRunning||session.IsBusy)throw new ApiException(TextResources.Get("codexWork.sessionUnavailable"));
                                if(work&&subscription&&binding==null&&!PermissionChangeDialog.Confirm(host,
                                    TextResources.Get("codexWork.enableTitle"),TextResources.Get("codexWork.enableScope")))return;
                                if(work)session.SetCodexBinding(subscription?currentProvider:null,selectedModel);
                                else session.SetCodexChatBinding(subscription?currentProvider:null,selectedModel);
                                if(subscription){RefreshModels();return;}
                            }
                            bool saved=await pet.RunSettingsEditAsync(modelPicker,()=>pet.PersistSettingsAsync(target=>
                            {
                                if(!target.SelectTextModel(providerId,selectedModel))
                                    throw new ApiException(TextResources.Get("conversation.modelPicker.choose"));
                            }),"select-model");
                            if(saved)
                            {
                                if(leaveWeb&&!closed&&ReferenceEquals(selectionSession,session))
                                {
                                    var next=pet.SelectDeepSeekWebSource(selectionSession,host,false);
                                    if(next.SubscriptionBinding(false)!=null)next.SetCodexChatBinding(null,selectedModel);
                                }
                                pet.RefreshChatAppearance();if(!closed)RefreshModels();
                            }
                            else status.Text=pet.Notice;
                        }
                        catch(Exception error){Error(error);}
                    };modelMenu.Items.Add(item);
                }
            }
            if(modelMenu.Items.Count>0)modelMenu.Items.Add(new Separator());
            var imageMenu=LocalizedUi.With(new MenuItem{Name="ImageDescriptionMenu"},"Header",()=>TextResources.Get("imageDescription.settings.title"));var menuSession=session;var menuWorkspace=pet.Workspaces.OpenWorkspaces.FirstOrDefault(w=>Object.ReferenceEquals(w.Session,menuSession));string menuPersona=menuSession.PersonaId;var cfg=pet.ConversationSettings(menuSession);var current=pet.ConversationImageDescriptionDraft(menuSession);string mode=current==null?"inherit":current.Mode;
            var inherit=LocalizedUi.With(new MenuItem{IsCheckable=true,IsChecked=mode=="inherit"},"Header",()=>TextResources.Get("imageDescription.inherit"));inherit.Click+=delegate{Try(delegate{pet.SetConversationImageDescription(menuSession,menuWorkspace,menuPersona,null);});};imageMenu.Items.Add(inherit);
            var disabled=LocalizedUi.With(new MenuItem{IsCheckable=true,IsChecked=mode=="disabled"},"Header",()=>TextResources.Get("imageDescription.none"));disabled.Click+=delegate{Try(delegate{pet.SetConversationImageDescription(menuSession,menuWorkspace,menuPersona,new ImageDescriptionOverride{Mode="disabled"});});};imageMenu.Items.Add(disabled);
            var route=ImageModelResolver.Resolve(cfg,null).Route;imageMenu.Items.Add(LocalizedUi.With(new MenuItem{IsEnabled=false},"Header",()=>route==ImageRouteKind.Direct?TextResources.Get("imageDescription.direct"):route==ImageRouteKind.Described?TextResources.Get("imageDescription.described"):TextResources.Get("imageDescription.unavailable")));
            var candidates=ImageModelResolver.Candidates(cfg);foreach(var candidate in candidates){var provider=cfg.TextProviders.Find(p=>p.Id==candidate.ProviderId);if(provider==null)continue;var captured=candidate.Copy();string label=provider.Name+" · "+provider.DisplayName(candidate.ModelId);var item=new MenuItem{Header=new TextBlock{Text=label,MaxWidth=320,TextTrimming=TextTrimming.CharacterEllipsis},ToolTip=label+"\n"+candidate.ModelId,IsCheckable=true,IsChecked=mode=="selected"&&current.Model!=null&&current.Model.ProviderId==candidate.ProviderId&&current.Model.ModelId==candidate.ModelId};item.Click+=delegate{Try(delegate{pet.SetConversationImageDescription(menuSession,menuWorkspace,menuPersona,new ImageDescriptionOverride{Mode="selected",Model=captured});});};imageMenu.Items.Add(item);}
            if(mode=="selected"&&(current.Model==null||!candidates.Any(c=>c.ProviderId==current.Model.ProviderId&&c.ModelId==current.Model.ModelId)))imageMenu.Items.Add(LocalizedUi.With(new MenuItem{IsEnabled=false,IsCheckable=true,IsChecked=true,ToolTip=current.Model==null?null:current.Model.ProviderId+" / "+current.Model.ModelId},"Header",()=>TextResources.Get("imageDescription.invalid")));
            if(!session.UsesDeepSeekWeb)modelMenu.Items.Add(imageMenu);
            if(binding!=null)
            {
                var usage=LocalizedUi.With(new MenuItem{Name="CodexManageUsage"},"Header",()=>TextResources.Get("codexWork.usage"));
                usage.Click+=delegate{CodexWorkUsage.Open();};modelMenu.Items.Add(usage);
            }
            if(modelMenu.Items.Count>0)modelMenu.Items.Add(new Separator());
            var configure=LocalizedUi.With(new MenuItem{Name="ConfigureTextModels",Header=TextResources.Get("conversationComposer.openModels.header")},"Header",()=>(TextResources.Get("conversationComposer.openModels.header")));configure.Click+=delegate{pet.ShowSettings(true);};modelMenu.Items.Add(configure);
            modelMenu.PlacementTarget=modelPicker;modelMenu.IsOpen=true;
        }

        bool CanSelectCodex(){return session.KernelSession!=null;}
        CodexWorkBinding CodexSelection(){return CanSelectCodex()&&!session.UsesDeepSeekWeb?session.SubscriptionBinding(WorkSettings.AgentEnabled&&!conversationOnly):null;}
        async void Submit(bool opposite=false)
        {
            if((String.IsNullOrWhiteSpace(input.Text) && Attachments.Count==0) || loadingAttachments || pet.LiveActive || pet.IsUpdating)return;
            if(!pet.ProactiveSessionOwnerCurrent(session)){status.Text=TextResources.Get("desktopObservation.switchCompanion");return;}
            if(session.UsesDeepSeekWeb){await SubmitDeepSeekWebAsync();return;}
            if(TryOpenGmailCommand(input.Text))return;
            if(pet.IsProactiveTransient(session))
            {
                string submitted=input.Text;var files=ChatAttachment.Snapshot(Attachments);long revision=pet.ProactiveDraftRevision(session);IsEnabled=false;
                try{
                    await pet.SendProactiveAsync(session,submitted,files,()=>Dispatcher.BeginInvoke(new Action(delegate{if(closed)return;pet.AcknowledgeProactiveSubmission(session,revision);IsEnabled=true;input.Focus();})));
                }catch(Exception error){if(!closed)Error(error);}
                finally{if(!closed)IsEnabled=true;}
                return;
            }
            if(TryExecutePermissionCommand(input.Text)){input.Clear();return;}
            if(!SaveInitialComposerGoal())return;
            var reference=conversationOnly?null:session.DraftWorkReference;
            if(reference==null&&!session.IsPluginAuthoring&&session.IsBusy && !opposite && pet.Settings.FollowUpBehavior=="steer"){await InterruptDraft();return;}
            Try(()=>EnqueueDraft(input.Text,reference));
        }
        async System.Threading.Tasks.Task SubmitDeepSeekWebAsync()
        {
            if(webSubmissionPending)return;
            var source=session;
            string text=input.Text,persona=session.PersonaId;
            int revision=webSubmissionRevision;
            try
            {
                if(Attachments.Count!=0)throw new ApiException(TextResources.Get("deepSeekWeb.textOnly"));
                if(session.IsBusy||queue.IsRunning||queue.HasPending)throw new ApiException(TextResources.Get("deepSeekWeb.busy"));
                webSubmissionPending=true;
                primary.IsEnabled=false;
                await pet.ResumeDeepSeekWebSubmissionAsync(()=>deepSeekWebSignIn(host),delegate
                {
                    if(closed||!IsVisible||!host.IsVisible||!ReferenceEquals(source,session)||!session.UsesDeepSeekWeb||
                        persona!=session.PersonaId||revision!=webSubmissionRevision||text!=input.Text||Attachments.Count!=0||
                        pet.LiveActive||pet.IsUpdating||!pet.ProactiveSessionOwnerCurrent(session))return;
                    if(session.IsBusy||queue.IsRunning||queue.HasPending||pet.DeepSeekWeb.Busy)
                        throw new ApiException(TextResources.Get("deepSeekWeb.busy"));
                    pet.ValidateDeepSeekWebContinuation(session);
                    EnqueueDraft(text,null);
                });
            }
            catch(Exception error){if(!closed)Error(error);}
            finally {webSubmissionPending=false;if(!closed)RefreshAction();}
        }
        void EnqueueDraft(string text,ComposerWorkReference reference)
        {
            using(session.EnterRequestActivity())
            {
                if(reference==null&&!conversationOnly&&session.IsPluginAuthoring)
                {
                    var authoring=WorkToolReferences.Badge(WorkToolReference.PluginCreator,null);
                    reference=new ComposerWorkReference{Tool=WorkToolReference.PluginCreator,Title=authoring.Title,Icon=authoring.Icon};
                }
                Action rollback=PrepareSubmission==null?null:PrepareSubmission();
                try
                {
                    if(reference==null)queue.Enqueue(text,Attachments,conversationOnly);
                    else queue.EnqueueWithToolReference(text,Attachments,conversationOnly,
                        PrepareWorkReference(reference,text),reference.Tool,reference.Skill,new WorkReferenceBadge(reference.Title,reference.Icon));
                }
                catch{if(rollback!=null)rollback();throw;}
                if(reference!=null)
                {
                    session.DraftWorkReference=null;
                    session.IsPluginAuthoring=false;
                    input.SetInlinePrefix(null);
                }
                if(Submitted!=null)Submitted();
                Attachments.Clear();RefreshAttachments();input.Clear();input.Focus();
            }
        }
        internal System.Collections.Generic.List<ChatAttachment> SnapshotPendingAttachments(){return ChatAttachment.Snapshot(Attachments);}
        internal void ReplacePendingAttachments(System.Collections.Generic.IEnumerable<ChatAttachment> files){Attachments.Clear();Attachments.AddRange(ChatAttachment.Snapshot(files));RefreshAttachments();RefreshAction();}
        internal void AddAttachments(System.Collections.Generic.IEnumerable<ChatAttachment> files)
        {
            if(session.UsesDeepSeekWeb){Error(new ApiException(TextResources.Get("deepSeekWeb.textOnly")));return;}
            var combined=ChatAttachment.Snapshot(Attachments.Concat(files));Attachments.Clear();Attachments.AddRange(combined);pet.NoteProactiveDraftChanged(session);RefreshAttachments();RefreshAction();
        }
        void OpenAddMenu()
        {
            var menu=ChatUi.Menu();menu.Items.Add(LocalizedUi.With(new MenuItem{Header=TextResources.Get("conversationComposer.openAddMenu.header"),IsEnabled=false,Foreground=Ui.Muted},"Header",()=>(TextResources.Get("conversationComposer.openAddMenu.header"))));
            var files=LocalizedUi.With(new MenuItem{Header=TextResources.Get("conversationComposer.openAddMenu.header.alternativeA"),Name="AddFilesAndFolders",Icon=UiIcons.Image("attachment",Ui.Muted)},"Header",()=>(TextResources.Get("conversationComposer.openAddMenu.header.alternativeA")));
            files.Click+=async delegate{await PickAttachments();};menu.Items.Add(files);
            var fullChat=host as ChatWindow;if(!conversationOnly&&fullChat!=null){var terminal=LocalizedUi.With(new MenuItem{Header=TextResources.Get("conversationComposer.openAddMenu.header.alternativeB"),Name="OpenTerminal",Icon=UiIcons.Image("terminal",Ui.Muted)},"Header",()=>(TextResources.Get("conversationComposer.openAddMenu.header.alternativeB")));terminal.Click+=delegate{fullChat.OpenTerminal();};menu.Items.Add(terminal);}
            var target=SnapshotTargetProvider();
            var snapshots=LocalizedUi.With(LocalizedUi.With(new MenuItem{Header=target==null?TextResources.Get("conversationComposer.openAddMenu.nullTargetAppName.alternativeA"):TextResources.Format("conversationComposer.openAddMenu.nullTargetAppName",target.AppName),Name="AddApplicationSnapshot",Icon=UiIcons.Image("snapshot",Ui.Muted),IsEnabled=target!=null,ToolTip=target==null?TextResources.Get("conversationComposer.openAddMenu.nullTargetTitle"):target.Title},"Header",()=>(target==null?TextResources.Get("conversationComposer.openAddMenu.nullTargetAppName.alternativeA"):TextResources.Format("conversationComposer.openAddMenu.nullTargetAppName",target.AppName))),"ToolTip",()=>(target==null?TextResources.Get("conversationComposer.openAddMenu.nullTargetTitle"):target.Title));
            if(target!=null){snapshots.Icon=SnapshotIcon(target);snapshots.Click+=async delegate{await CaptureApplication(target);};}menu.Items.Add(snapshots);
            if(CanUseComposerWorkModes())
            {
                var savedGoal=pet.ConversationGoal(session);
                var goal=new MenuItem{Header=AddMenuLabel(()=>TextResources.Get("conversationComposer.openAddMenu.addMenuLabel"),
                    ()=>String.IsNullOrWhiteSpace(savedGoal)?TextResources.Get("conversationComposer.openAddMenu.addMenuLabel.alternativeA"):savedGoal),
                    Name="SetAgentGoal",Icon=UiIcons.Image("target",Ui.Muted),IsEnabled=!session.IsBusy&&!queue.IsRunning};
                goal.Click+=delegate{SelectGoalMode();};menu.Items.Add(goal);
                var plan=new MenuItem{Header=AddMenuLabel(()=>TextResources.Get("conversationComposer.openAddMenu.addMenuLabel.alternativeB"),
                    ()=>ComposerWorkMode=="plan"?TextResources.Get("conversationComposer.openAddMenu.addMenuLabel.alternativeC"):TextResources.Get("conversationComposer.openAddMenu.addMenuLabel.alternativeD")),
                    Name="AgentPlanMode",Icon=UiIcons.Image("list",Ui.Muted),IsCheckable=true,IsChecked=ComposerWorkMode=="plan",IsEnabled=!session.IsBusy&&!queue.IsRunning};
                plan.Click+=delegate{ChangeComposerWorkMode(plan.IsChecked?"plan":"");};menu.Items.Add(plan);
            }
            addAttachment.ContextMenu=menu;menu.PlacementTarget=addAttachment;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Top;menu.IsOpen=true;
        }
        static FrameworkElement AddMenuLabel(System.Func<string> title,System.Func<string> description)
        {var row=new StackPanel{Orientation=Orientation.Horizontal};row.Children.Add(LocalizedUi.InlineText(()=> (title()),13));var hint=LocalizedUi.InlineText(()=> (description().Replace("\r"," ").Replace("\n"," ")),12,Ui.Brush("#A0A4AB"));hint.MaxWidth=210;hint.TextWrapping=TextWrapping.NoWrap;hint.TextTrimming=TextTrimming.CharacterEllipsis;hint.Margin=new Thickness(9,0,0,0);row.Children.Add(hint);return row;}
        static FrameworkElement SnapshotIcon(ApplicationSnapshotTarget target)
        {
            if(target.IconPng!=null)try
            {
                var bitmap=new System.Windows.Media.Imaging.BitmapImage();using(var stream=new System.IO.MemoryStream(target.IconPng)){bitmap.BeginInit();bitmap.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();}
                return new Image{Source=bitmap,Width=18,Height=18,Stretch=Stretch.Uniform};
            }
            catch(Exception e){if(!(e is System.IO.IOException || e is NotSupportedException || e is ArgumentException || e is FormatException))throw;}
            return UiIcons.Image("snapshot",Ui.Muted);
        }
        void ShowGoal()
        {
            var dialog=new Window{Owner=host,WindowStartupLocation=WindowStartupLocation.CenterOwner};LocalizedUi.Window(dialog,()=>(TextResources.Get("conversationComposer.showGoal.window")),470,320);dialog.ResizeMode=ResizeMode.NoResize;
            var body=new StackPanel{Margin=new Thickness(20)};body.Children.Add(LocalizedUi.Text(()=>(TextResources.Get("conversationComposer.showGoal.text")),18));body.Children.Add(LocalizedUi.Text(()=>(TextResources.Get("conversationComposer.showGoal.text.alternativeA")),12,Ui.Muted));var goal=Ui.Field(pet.ConversationGoal(session),true);goal.Name="AgentGoalInput";goal.MaxLength=4000;goal.Height=115;goal.Margin=new Thickness(0,12,0,12);body.Children.Add(goal);
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};var clear=LocalizedUi.Button(()=>(TextResources.Get("conversationComposer.showGoal.text.alternativeB")));clear.Click+=delegate{goal.Clear();};buttons.Children.Add(clear);var save=LocalizedUi.Button(()=>(TextResources.Get("common.save")),true);save.Name="SaveAgentGoal";save.Click+=delegate{Try(delegate{pet.SetConversationGoal(session,goal.Text.Trim());RefreshAction();dialog.Close();});};buttons.Children.Add(save);body.Children.Add(buttons);body.Margin=new Thickness(24);((FrameworkElement)body.Children[0]).Margin=new Thickness(0,0,32,0);DialogUi.Apply(dialog,Ui.Scroll(body));dialog.ShowDialog();
        }
        async System.Threading.Tasks.Task CaptureApplication(ApplicationSnapshotTarget target)
        {
            if(Attachments.Count>=4){LocalizedUi.Set(status,"Text",()=>(TextResources.Get("conversationComposer.captureApplication.status")));return;}
            string persona=pet.Skin.Id;loadingAttachments=true;RefreshAction();LocalizedUi.Set(status,"Text",()=>(TextResources.Get("conversationComposer.captureApplication.status.alternativeA")));
            try{byte[] png=await ApplicationSnapshots.CaptureAsync(target,System.Threading.CancellationToken.None);if(closed || pet.Skin.Id!=persona)return;AddAttachments(new[]{ChatAttachment.CreateImage(TextResources.Format("conversationComposer.captureApplication.chatAttachmentCreateImage",DateTime.Now.ToString("HHmmss")),png)});LocalizedUi.Set(status,"Text",()=>(TextResources.Get("conversationComposer.captureApplication.status.alternativeB")));}
            catch(Exception e){if(!closed)LocalizedUi.Set(status,"Text",()=>(e is ApiException || e is InvalidOperationException?e.Message:TextResources.Get("conversationComposer.captureApplication.invalidOperationExceptionEMessage")));}
            finally{loadingAttachments=false;if(!closed)RefreshAction();}
        }
        internal async System.Threading.Tasks.Task PickAttachments()
        {
            if(!CanAdd())return;
            try{var paths=AttachmentPicker.Show(new System.Windows.Interop.WindowInteropHelper(host).Handle);if(paths.Length>0)await AddPathsAsync(paths);}catch(Exception e){Error(e);}
        }
        bool CanAdd(){return !closed && !session.UsesDeepSeekWeb && !loadingAttachments && !pet.IsUpdating && !pet.LiveActive && !dictation.IsBusy;}
        internal async System.Threading.Tasks.Task<bool> ImportDataObjectAsync(IDataObject data)
        {
            if(data.GetDataPresent(DataFormats.FileDrop)){var paths=data.GetData(DataFormats.FileDrop) as string[];if(paths==null)return false;await AddPathsAsync(paths);return true;}
            if(data.GetDataPresent(DataFormats.Bitmap)){var bitmap=data.GetData(DataFormats.Bitmap) as System.Windows.Media.Imaging.BitmapSource;if(bitmap==null)return false;await AddBitmapAsync(bitmap,TextResources.Get("conversationComposer.importDataObjectAsync.addBitmapAsync"));return true;}
            return false;
        }
        internal async System.Threading.Tasks.Task AddPathsAsync(string[] paths)
        {
            if(!CanAdd()||paths==null||paths.Length==0)return;
            if(paths.Length+Attachments.Count>4){Error(new ApiException(TextResources.Get("conversationComposer.addPathsAsync.text")));return;}
            string draftKey=AttachmentKey,dataRoot=pet.Store.DirectoryPath;
            string attachmentOwner=session.AttachmentOwnerId;
            loadingAttachments=true;RefreshAction();
            var read=new System.Threading.CancellationTokenSource();
            attachmentRead=read;
            FileContentService.Batch result=null;
            Exception failure=null;
            try
            {
                using(session.EnterRequestActivity())
                result=await System.Threading.Tasks.Task.Run(()=>FileContentService.ImportBatch(paths,dataRoot,false,path=>
                {
                    string full=System.IO.Path.GetFullPath(path);string name=System.IO.Path.GetFileName(full.TrimEnd('\\','/'));if(String.IsNullOrEmpty(name))name=TextResources.Get("conversationComposer.addPathsAsync.name");
                    return ChatAttachment.FromText(TextResources.Format("conversationComposer.addPathsAsync.chatAttachmentFromText",name),TextResources.Format("conversationComposer.addPathsAsync.chatAttachmentFromText.alternativeA",full));
                },read.Token,attachmentOwner));
            }
            catch(OperationCanceledException){ }
            catch(Exception error){failure=error;}
            try
            {
                await Dispatcher.InvokeAsync(new Action(delegate
                {
                    try
                    {
                        if(closed)return;
                        if(failure!=null){Error(failure);return;}
                        if(result==null||read.IsCancellationRequested||AttachmentKey!=draftKey)return;
                        AddAttachments(result.Files);
                        if(result.Errors.Count!=0)status.Text=String.Join("\n",result.Errors);
                        result=null;
                    }
                    catch(Exception error){if(!closed)Error(error);}
                    finally
                    {
                        attachmentRead=null;
                        loadingAttachments=false;
                        if(!closed)RefreshAction();
                    }
                }));
            }
            catch(OperationCanceledException){if(!Dispatcher.HasShutdownStarted)throw;}
            finally
            {
                try{if(result!=null)FileContentService.Discard(dataRoot,result.Files);}
                finally{read.Dispose();}
            }
        }
        async System.Threading.Tasks.Task AddBitmapAsync(System.Windows.Media.Imaging.BitmapSource source,string prefix)
        {
            if(!CanAdd())return;string draftKey=AttachmentKey;loadingAttachments=true;RefreshAction();byte[] png=null;Exception failure=null;
            try{var bitmap=source.Clone();bitmap.Freeze();png=await System.Threading.Tasks.Task.Run(delegate{var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using(var memory=new System.IO.MemoryStream()){encoder.Save(memory);return memory.ToArray();}});}
            catch(Exception error){failure=error;}
            await Dispatcher.InvokeAsync(new Action(delegate
            {
                try{if(!closed){if(failure!=null){if(failure is ApiException)Error(failure);else LocalizedUi.Set(status,"Text",()=>(TextResources.Get("conversationComposer.addBitmapAsync.status")));}else if(AttachmentKey==draftKey)AddAttachments(new[]{ChatAttachment.CreateImage(prefix+DateTime.Now.ToString("HHmmssfff")+".png",png)});}}
                finally{loadingAttachments=false;if(!closed)RefreshAction();}
            }));
        }
        void RefreshAttachments()
        {
            if(predictionSuggestions!=null)predictionSuggestions.RefreshState();
            attachmentPersona=AttachmentKey;attachmentChips.Children.Clear();
            foreach(var file in Attachments)
            {
                var card=new Grid{Width=file.IsImage?116:146,Height=116};card.RowDefinitions.Add(new RowDefinition());card.RowDefinitions.Add(new RowDefinition{Height=new GridLength(27)});
                FrameworkElement visual=UiIcons.Image("file",Ui.Muted);visual.Width=visual.Height=27;visual.HorizontalAlignment=HorizontalAlignment.Center;visual.VerticalAlignment=VerticalAlignment.Center;
                if(file.IsImage)try{var bitmap=new System.Windows.Media.Imaging.BitmapImage();using(var stream=new System.IO.MemoryStream(Convert.FromBase64String(file.Data))){bitmap.BeginInit();bitmap.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;bitmap.DecodePixelWidth=240;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();}visual=new Image{Name="AttachmentThumbnail",Source=bitmap,Stretch=Stretch.UniformToFill};}catch(Exception e){if(!(e is System.IO.IOException || e is FormatException || e is NotSupportedException || e is ArgumentException))throw;}
                card.Children.Add(visual);var name=Ui.Text(file.Name,11);name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;name.Margin=new Thickness(7,4,7,3);Grid.SetRow(name,1);card.Children.Add(name);
                var remove=SmallText("×","RemoveAttachment");LocalizedUi.Set(remove,"ToolTip",()=>(TextResources.Format("conversationComposer.refreshAttachments.toolTipFileName",file.Name)));remove.Width=remove.Height=remove.MinHeight=22;remove.Background=ThemeManager.Surface;remove.HorizontalAlignment=HorizontalAlignment.Right;remove.VerticalAlignment=VerticalAlignment.Top;remove.Margin=new Thickness(0,3,3,0);remove.Click+=delegate{Attachments.Remove(file);pet.NoteProactiveDraftChanged(session);RefreshAttachments();RefreshAction();};card.Children.Add(remove);
                CloseButtonFeedback.Apply(remove);
                var attachmentCard=new Border{Name="AttachmentCard",Child=card,Background=Ui.Brush("#F7F7F8"),BorderBrush=Ui.Brush("#E4E5E8"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Margin=new Thickness(0,0,7,6),ClipToBounds=true,ToolTip=file.Name};
                if(file.IsImage)
                {
                    attachmentCard.Focusable=true;attachmentCard.Cursor=Cursors.Hand;LocalizedUi.Set(attachmentCard,"ToolTip",()=>(TextResources.Format("conversationComposer.refreshAttachments.toolTipFileName.alternativeA",file.Name)));LocalizedUi.Automation(attachmentCard,()=>(TextResources.Format("conversationComposer.refreshAttachments.automationAutomationPropertiesSetName",file.Name)));
                    attachmentCard.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){e.Handled=true;ChatImagePreview.OpenAttachment(host,file);};
                    attachmentCard.KeyDown+=delegate(object sender,KeyEventArgs e){if(ReferenceEquals(e.OriginalSource,attachmentCard)&&(e.Key==Key.Enter||e.Key==Key.Space)){e.Handled=true;ChatImagePreview.OpenAttachment(host,file);}};
                    if(FileOcrService.Available)
                    {
                        var ocr=new MenuItem{Header="OCR"};
                        ocr.Click+=async delegate
                        {
                            string key=AttachmentKey;
                            try
                            {
                                string root=pet.Store.DirectoryPath;
                                string text=await System.Threading.Tasks.Task.Run(()=>FileOcrService.ReadImage(file,root,null,System.Threading.CancellationToken.None));
                                if(!closed&&AttachmentKey==key&&!String.IsNullOrWhiteSpace(text))
                                    AddAttachments(new[]{ChatAttachment.FromText(file.Name.Substring(0,Math.Min(245,file.Name.Length))+".txt",text)});
                            }
                            catch(Exception error){if(!FileContentService.IsReadFailure(error))throw;status.Text=FileContentService.UserError(error);}
                        };
                        attachmentCard.ContextMenu=new ContextMenu();
                        attachmentCard.ContextMenu.Items.Add(ocr);
                    }
                }
                else if(file.ImportedFile!=null)
                {
                    Action show=delegate
                    {
                        string key=AttachmentKey;
                        new AttachmentPreviewWindow(host,file,pet.Store.DirectoryPath,selection=>
                        {
                            if(closed||AttachmentKey!=key)return;
                            int index=Attachments.IndexOf(file);
                            if(index<0)return;
                            if(selection.Image!=null){AddAttachments(new[]{ChatAttachment.CreateImage(file.Name+".png",selection.Image)});return;}
                            Attachments[index]=file.SelectImportedText(FileContentService.FormatResult(selection));
                            pet.NoteProactiveDraftChanged(session);RefreshAttachments();
                        }).ShowDialog();
                    };
                    attachmentCard.Focusable=true;attachmentCard.Cursor=Cursors.Hand;
                    attachmentCard.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){if(!(e.OriginalSource is Button)){e.Handled=true;show();}};
                    attachmentCard.KeyDown+=delegate(object sender,KeyEventArgs e){if(ReferenceEquals(e.OriginalSource,attachmentCard)&&(e.Key==Key.Enter||e.Key==Key.Space)){e.Handled=true;show();}};
                }
                attachmentChips.Children.Add(attachmentCard);
            }
            attachmentArea.Visibility=Attachments.Count==0?Visibility.Collapsed:Visibility.Visible;
        }
        async System.Threading.Tasks.Task InterruptDraft(bool force=false)
        {
            if(session.UsesDeepSeekWeb)return;
            if(session.DraftWorkReference!=null||session.IsPluginAuthoring){Submit(true);return;}
            if((String.IsNullOrWhiteSpace(input.Text) && Attachments.Count==0) || loadingAttachments || pet.LiveActive || pet.IsUpdating)return;
            if(TryOpenGmailCommand(input.Text))return;
            if(!SaveInitialComposerGoal())return;
            string text=input.Text;var files=ChatAttachment.Snapshot(Attachments);string persona=pet.Skin.Id;string attachmentKey=AttachmentKey;
            try{if(force)await queue.InterruptAsync(text,null,files,conversationOnly);else await queue.SteerAsync(text,null,files,conversationOnly);if(pet.Skin.Id==persona && input.Text==text)input.Clear();var draft=attachmentDrafts[attachmentKey];foreach(var file in files)draft.RemoveAll(f=>f.Name==file.Name && f.Data==file.Data && f.Text==file.Text);RefreshAttachments();}catch(Exception e){Error(e);}
        }
        // ---- "/" and "@" palettes -------------------------------------------------
        void RefreshTrigger()
        {
            if(closed || triggerPopup==null)return;
            if(session.UsesDeepSeekWeb){CloseTrigger();return;}
            // Shared drafts also update hidden composers. Only the focused,
            // visible editor may own a command popup.
            if(!host.IsVisible || !input.IsVisible || !input.IsKeyboardFocusWithin){CloseTrigger();return;}
            int caret=input.CaretIndex;if(caret<0)caret=input.Text.Length;
            string before=input.Text.Substring(0,Math.Min(caret,input.Text.Length));
            int start=before.Length;string query="";char kind='\0';
            for(int i=before.Length-1;i>=0;i--)
            {
                char c=before[i];
                if(c=='/' || c=='@')
                {
                    if(i>0 && !Char.IsWhiteSpace(before[i-1]))break;
                    kind=c;start=i+1;query=before.Substring(start);break;
                }
                if(Char.IsWhiteSpace(c))break;
            }
            if(kind=='\0'){CloseTrigger();return;}
            triggerQuery=query;
            if(triggerPopup.IsOpen && triggerCacheKind==kind)RenderTrigger();else OpenTrigger(kind);
        }
        char triggerCacheKind;
        void OpenTrigger(char kind)
        {
            triggerCacheKind=kind;triggerItems.Clear();
            if(kind=='@')BuildAtItems();else BuildSlashItems();
            var chatHost=host as ChatWindow;
            if(!conversationOnly&&chatHost!=null&&chatHost.CanChooseProject)triggerItems.Insert(0,LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.openTrigger.title"),Hint=TextResources.Get("conversationComposer.openTrigger.hint"),Icon="folder",Group=kind=='@'?TextResources.Get("conversationComposer.openTrigger.groupKind"):TextResources.Get("conversationComposer.openTrigger.groupKind.alternativeA"),Action=chatHost.OpenProjectSelection},"Title",()=>(TextResources.Get("conversationComposer.openTrigger.title"))));
            foreach(var item in triggerItems)if(item.Group==null)item.Group=kind=='@'?TextResources.Get("conversationComposer.openTrigger.itemGroupKind"):TextResources.Get("conversationComposer.openTrigger.itemGroupKind.alternativeA");
            triggerScroll.MaxHeight=kind=='@'?420:360;
            ((FrameworkElement)triggerPopup.Child).Width=kind=='@'?Math.Max(1,Math.Min(620,input.ActualWidth)):
                Math.Max(260,Math.Min(620,normalSurface.ActualWidth-4));
            triggerIndex=0;RenderTrigger();triggerPopup.IsOpen=true;
        }
        readonly System.Collections.Generic.List<Border> triggerRows=new System.Collections.Generic.List<Border>();
        readonly System.Collections.Generic.List<TriggerItem> triggerMatches=new System.Collections.Generic.List<TriggerItem>();
        static bool TriggerMatch(TriggerItem item,string query){return query.Length==0 || (item.Title??"").IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 || (item.Hint??"").IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;}
        void RenderTrigger()
        {
            string query=triggerQuery??"";
            triggerMatches.Clear();foreach(var item in triggerItems)if(TriggerMatch(item,query))triggerMatches.Add(item);
            if(triggerIndex>=triggerMatches.Count)triggerIndex=Math.Max(0,triggerMatches.Count-1);
            triggerList.Children.Clear();triggerRows.Clear();triggerEmpty.Visibility=triggerMatches.Count==0?Visibility.Visible:Visibility.Collapsed;
            string group=null;for(int i=0;i<triggerMatches.Count;i++)
            {
                var item=triggerMatches[i];
                if(group!=item.Group)
                {
                    group=item.Group;
                    var heading=Ui.Text(group,11,Ui.Brush("#969BA3"));heading.Name="ComposerCommandGroup";
                    if(item.GroupIcon==null){heading.Margin=new Thickness(9,8,9,6);triggerList.Children.Add(heading);}
                    else
                    {
                        var label=new StackPanel{Margin=new Thickness(9,6,9,3),Orientation=Orientation.Horizontal};
                        var groupIcon=ReferenceIcon(item.GroupIcon,Ui.Muted,12);groupIcon.Width=groupIcon.Height=12;
                        groupIcon.Margin=new Thickness(0,0,5,0);label.Children.Add(groupIcon);
                        label.Children.Add(heading);triggerList.Children.Add(label);
                    }
                }
                var row=new Grid{Name="ComposerCommand",Cursor=item.Action==null?Cursors.Arrow:Cursors.Hand,MinHeight=28,IsEnabled=item.Action!=null};
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(24)});row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});row.ColumnDefinitions.Add(new ColumnDefinition());
                var icon=ReferenceIcon(item.Icon??"chat",AgentUi.Muted,15);icon.Width=icon.Height=15;icon.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(icon);
                var title=LocalizedUi.InlineText(()=>item.Title??"",12,item.Action==null?Ui.Brush("#BABDC2"):AgentUi.Ink);title.MaxWidth=triggerCacheKind=='@'?220:150;title.TextTrimming=TextTrimming.CharacterEllipsis;title.VerticalAlignment=VerticalAlignment.Center;title.Margin=new Thickness(2,0,10,0);Grid.SetColumn(title,1);row.Children.Add(title);
                var hint=Ui.InlineText(item.Hint??"",11,Ui.Brush("#A0A4AB"));hint.TextTrimming=TextTrimming.CharacterEllipsis;hint.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(hint,2);row.Children.Add(hint);
                var captured=item;int index=i;
                // Only the highlight moves: rebuilding the list here would yank the
                // row from under the pointer and make the menu flicker.
                row.MouseEnter+=delegate{SelectTrigger(index);};
                row.MouseLeftButtonUp+=delegate{CommitTrigger(captured);};
                var border=new Border{Child=row,CornerRadius=new CornerRadius(7),Padding=new Thickness(8,4,8,4),Margin=new Thickness(1,0,1,0)};
                triggerRows.Add(border);triggerList.Children.Add(border);
            }
            SelectTrigger(triggerIndex);
        }
        void SelectTrigger(int index)
        {
            if(triggerRows.Count==0)return;
            if(index<0)index=0;if(index>=triggerRows.Count)index=triggerRows.Count-1;
            triggerIndex=index;
            for(int i=0;i<triggerRows.Count;i++)triggerRows[i].Background=i==triggerIndex&&triggerMatches[i].Action!=null?Ui.Brush("#F0F1F2"):Brushes.Transparent;
            if(triggerPopup.IsOpen&&triggerIndex>=0&&triggerIndex<triggerRows.Count)triggerRows[triggerIndex].BringIntoView();
        }
        void SelectNextEnabledTrigger(int step){for(int i=1;i<=triggerMatches.Count;i++){int next=(triggerIndex+step*i+triggerMatches.Count)%triggerMatches.Count;if(triggerMatches[next].Action!=null){SelectTrigger(next);return;}}}
        void CommitTrigger(TriggerItem item)
        {
            if(item==null || item.Action==null)return;
            int caret=Math.Min(input.CaretIndex,input.Text.Length);string text=input.Text;int cut=caret;
            for(int i=caret-1;i>=0;i--){char c=text[i];if((c=='/'||c=='@')&&(i==0||Char.IsWhiteSpace(text[i-1]))){cut=i;break;}if(Char.IsWhiteSpace(c))break;}
            CloseTrigger();input.Text=text.Substring(0,cut)+text.Substring(caret);input.CaretIndex=cut;
            try{if(item.Action!=null)item.Action();}catch(Exception e){Error(e);}
        }
        void CloseTrigger(){if(triggerPopup!=null)triggerPopup.IsOpen=false;triggerItems.Clear();triggerMatches.Clear();triggerRows.Clear();triggerQuery="";}
        bool HandleTriggerKey(KeyEventArgs e)
        {
            if(triggerPopup==null || !triggerPopup.IsOpen)return false;
            var matches=triggerMatches;
            if(e.Key==Key.Escape){e.Handled=true;CloseTrigger();return true;}
            if(e.Key==Key.Down){e.Handled=true;if(matches.Count>0)SelectNextEnabledTrigger(1);return true;}
            if(e.Key==Key.Up){e.Handled=true;if(matches.Count>0)SelectNextEnabledTrigger(-1);return true;}
            if(e.Key==Key.Tab || (e.Key==Key.Enter && (Keyboard.Modifiers&ModifierKeys.Shift)==0))
            {
                if(matches.Count==0)return false;
                e.Handled=true;var item=matches[Math.Min(triggerIndex,matches.Count-1)];
                CommitTrigger(item);return true;
            }
            return false;
        }
        void BuildAtItems()
        {
            triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.buildAtItems.title"),Hint=TextResources.Get("conversationComposer.buildAtItems.hint"),Icon="attachment",Action=delegate{var ignored=PickAttachments();}},"Title",()=>(TextResources.Get("conversationComposer.buildAtItems.title"))));
            var target=SnapshotTargetProvider();
            triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=target==null?TextResources.Get("conversationComposer.buildAtItems.nullTargetAppName.alternativeA"):TextResources.Format("conversationComposer.buildAtItems.nullTargetAppName",target.AppName),Hint=target==null?TextResources.Get("conversationComposer.buildAtItems.nullTargetTitle"):target.Title,Icon="snapshot",Action=target==null?(Action)null:delegate{var ignored=CaptureApplication(target);}},"Title",()=>(target==null?TextResources.Get("conversationComposer.buildAtItems.nullTargetAppName.alternativeA"):TextResources.Format("conversationComposer.buildAtItems.nullTargetAppName",target.AppName))));
            if(CanUseComposerWorkModes())
            {
                string saved=pet.ConversationGoal(session);
                triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.buildAtItems.title.alternativeA"),Hint=String.IsNullOrWhiteSpace(saved)?TextResources.Get("conversationComposer.buildAtItems.hintStringIsNullOrWhiteSpace"):saved,Icon="target",Action=SelectGoalMode},"Title",()=>(TextResources.Get("conversationComposer.buildAtItems.title.alternativeA"))));
                triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.buildAtItems.title.alternativeB"),Hint=ComposerWorkMode=="plan"?TextResources.Get("conversationComposer.buildAtItems.hintWorkSettingsAgentPlanMode"):TextResources.Get("conversationComposer.buildAtItems.hintWorkSettingsAgentPlanMode.alternativeA"),Icon="list",Action=delegate{ChangeComposerWorkMode(ComposerWorkMode=="plan"?"":"plan");}},"Title",()=>(TextResources.Get("conversationComposer.buildAtItems.title.alternativeB"))));
            }
            triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.buildAtItems.title.alternativeC"),Hint=TextResources.Get("conversationComposer.buildAtItems.hint.alternativeA"),Icon="settings",Group=TextResources.Get("conversationComposer.buildAtItems.group"),Action=delegate{pet.ShowSettings(true);}},"Title",()=>(TextResources.Get("conversationComposer.buildAtItems.title.alternativeC"))));
            triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.buildAtItems.title.alternativeD"),Hint=TextResources.Get("conversationComposer.buildAtItems.hint.alternativeB"),Icon="settings",Group=TextResources.Get("conversationComposer.buildAtItems.group"),Action=delegate{pet.ShowWorkSettings();}},"Title",()=>(TextResources.Get("conversationComposer.buildAtItems.title.alternativeD"))));
            AddWorkReferenceItems();
        }
        bool CanOpenWorkGmail()
        {
            var chat=host as ChatWindow;
            return chat!=null&&chat.WorkEntry&&WorkSettings.AgentEnabled;
        }
        bool TryOpenGmailCommand(string input)
        {
            if(String.IsNullOrWhiteSpace(input))return false;
            const string command="/gmail";
            string text=input.Trim();
            if(!text.StartsWith(command,StringComparison.OrdinalIgnoreCase)
                ||text.Length>command.Length&&!Char.IsWhiteSpace(text[command.Length]))return false;
            if(!CanOpenWorkGmail())
            {
                LocalizedUi.Set(status,"Text",()=>TextResources.Get("conversationSession.resumeAgentTaskAsync.text"));
                return true;
            }
            OpenWorkGmail(text.Substring(command.Length).Trim());
            this.input.Clear();
            return true;
        }
        void OpenWorkGmail(string query)
        {
            var settings=WorkSettings.Copy();
            pet.ShowGmail(host,()=>settings,query);
        }
        void BuildSlashItems()
        {
            if(!conversationOnly&&WorkSettings.AgentEnabled&&session.SubscriptionBinding(true)==null)foreach(var plugin in pet.Plugins.List().Where(p=>p.Enabled&&p.Manifest!=null))foreach(var action in plugin.Manifest.DeskPet.actions??new PluginAction[0])if(!String.IsNullOrEmpty(action.command)){string pluginId=plugin.Id,actionId=action.id;triggerItems.Add(new TriggerItem{Title=action.command,Hint=String.IsNullOrWhiteSpace(action.description)?action.title:action.description,Icon="mcp",Action=()=>PluginActionView.Show(pet,host,session,queue,pluginId,actionId)});}
            var chat=host as ChatWindow;
            if(CanOpenWorkGmail())triggerItems.Add(new TriggerItem{Title="Gmail",Hint=TextResources.Get("apps.gmail.search"),Icon="file",Action=()=>OpenWorkGmail("")});
            if(chat!=null)triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("chatFilePreview.openSideChat.filePreviewAddPage"),Hint=TextResources.Get("sideChatPane.contextHint"),Icon="chat",Action=chat.OpenSideChat},"Title",()=>TextResources.Get("chatFilePreview.openSideChat.filePreviewAddPage")));
            triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.buildSlashItems.title"),Hint=TextResources.Get("conversationComposer.buildSlashItems.hint"),Icon="chat",Action=delegate{pet.NewActiveConversation();}},"Title",()=>(TextResources.Get("conversationComposer.buildSlashItems.title"))));
            if(!conversationOnly)
            {
                if(WorkSettings.AgentEnabled){triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.buildSlashItems.title.alternativeA"),Hint=TextResources.Get("conversationComposer.buildSlashItems.hint.alternativeA"),Icon="target",Action=OpenPermissions},"Title",()=>(TextResources.Get("conversationComposer.buildSlashItems.title.alternativeA"))));triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.buildSlashItems.title.alternativeB"),Hint=TextResources.Get("conversationComposer.buildSlashItems.hint.alternativeB"),Icon="target",Action=delegate{status.Text=AgentAccessPolicy.Label(WorkSettings);}},"Title",()=>(TextResources.Get("conversationComposer.buildSlashItems.title.alternativeB"))));}
                if(CanUseComposerWorkModes())
                {
                    triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.buildSlashItems.title.alternativeC"),Hint=ComposerWorkMode=="plan"?TextResources.Get("conversationComposer.buildSlashItems.hintWorkSettingsAgentPlanMode"):TextResources.Get("conversationComposer.buildSlashItems.hintWorkSettingsAgentPlanMode.alternativeA"),Icon="list",Action=delegate{ChangeComposerWorkMode(ComposerWorkMode=="plan"?"":"plan");}},"Title",()=>(TextResources.Get("conversationComposer.buildSlashItems.title.alternativeC"))));
                    triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.buildSlashItems.title.alternativeD"),Hint=TextResources.Get("conversationComposer.buildSlashItems.hint.alternativeC"),Icon="target",Action=SelectGoalMode},"Title",()=>(TextResources.Get("conversationComposer.buildSlashItems.title.alternativeD"))));
                }
            }
            triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.buildSlashItems.title.alternativeE"),Hint=TextResources.Get("conversation.modelPicker.hint"),Icon="settings",Action=OpenModels},"Title",()=>(TextResources.Get("conversationComposer.buildSlashItems.title.alternativeE"))));
            triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.buildSlashItems.title.alternativeF"),Hint=TextResources.Get("conversationComposer.buildSlashItems.hint.alternativeE"),Icon="mic",Action=delegate{Try(delegate{dictation.Start(this);recordingTime.Restart();waveform.Clear();});}},"Title",()=>(TextResources.Get("conversationComposer.buildSlashItems.title.alternativeF"))));
            triggerItems.Add(LocalizedUi.With(new TriggerItem{Group=TextResources.Get("conversationComposer.buildSlashItems.group.alternativeA"),Title=TextResources.Get("conversationComposer.buildSlashItems.title.alternativeG"),Hint=TextResources.Get("conversationComposer.buildSlashItems.hint.alternativeF"),Icon="trash",Action=async delegate{var target=session;var workspace=pet.Workspaces.OpenWorkspaces.FirstOrDefault(w=>Object.ReferenceEquals(w.Session,target));string persona=target.PersonaId;try{if(await target.ClearWithCompletion()){pet.ClearImageDescriptionAfterHistory(target,workspace,persona);LocalizedUi.Set(status,"Text",()=>(TextResources.Get("conversationComposer.buildSlashItems.status")));}}catch(Exception e){Error(e);}}},"Title",()=>(TextResources.Get("conversationComposer.buildSlashItems.title.alternativeG"))));
            triggerItems.Add(LocalizedUi.With(new TriggerItem{Group=TextResources.Get("conversationComposer.buildSlashItems.group.alternativeA"),Title=TextResources.Get("conversationComposer.buildSlashItems.title.alternativeH"),Hint=TextResources.Get("conversationComposer.buildSlashItems.hint.alternativeG"),Icon="file",Action=delegate{LocalizedUi.Set(status,"Text",()=>(TextResources.Get("conversationComposer.buildSlashItems.status.alternativeA")));}},"Title",()=>(TextResources.Get("conversationComposer.buildSlashItems.title.alternativeH"))));
            triggerItems.Add(LocalizedUi.With(new TriggerItem{Title=TextResources.Get("conversationComposer.buildSlashItems.title.alternativeI"),Hint=TextResources.Get("conversationComposer.buildSlashItems.hint.alternativeH"),Icon="settings",Action=delegate{pet.ShowSettings(true);}},"Title",()=>(TextResources.Get("conversationComposer.buildSlashItems.title.alternativeI"))));
        }
        internal void Detach()
        {
            if(pluginCompanionSlot!=null)pet.Plugins.Changed-=ReloadPluginCompanion;
            if(closed)return;closed=true;ClearDictationPolish();if(attachmentRead!=null)attachmentRead.Cancel();input.TextChanged-=InputChanged;input.InlinePrefixRemoved-=RemovePluginAuthoringReference;session.InputDraftChanged-=RestoreDraft;meter.Stop();reorder.Cancel();CloseTrigger();DetachContextPreview();
            if(questionSurface!=null)
            {
                host.SizeChanged-=UpdateQuestionHeight;
                questionSurface.ExpansionChanged-=RefreshQuestionComposer;
            }
            if(predictionSuggestions!=null)predictionSuggestions.Dispose();
            if(changeStatus!=null)changeStatus.Dispose();
            if(approvals!=null)approvals.Dispose();
            DisposePlanExecutionOffer();
            if(subscribed)
            {
                queue.Changed-=Refresh;session.ContextUsageChanged-=Refresh;
                pet.Live.StateChanged-=Refresh;dictation.Changed-=Refresh;subscribed=false;
            }
            host.Closed-=HostClosed;CancelOwnedDictation();
        }
        void HostClosed(object sender,EventArgs args){Detach();}
        async void CancelOwnedDictation()
        {
            if(!dictation.Owns(this))return;
            try{await dictation.CancelAsync(this);}catch(OperationCanceledException){}catch(ObjectDisposedException){}catch(Exception error){Error(error);}
        }
        void Refresh()
        {
            if(closed)return;if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(Refresh));return;}
            RefreshAction();var items=queue.Items.Where(m=>!m.IsGuidance || (queue.IsPaused && !String.IsNullOrEmpty(queue.Notice))).ToList();
            string next=String.Join("|",items.Select(m=>m.Id+":"+m.Text+":"+m.IsGuidance))+"/"+queue.IsPaused+"/"+editingId;
            queueBox.Visibility=items.Count==0?Visibility.Collapsed:Visibility.Visible;
            queueLabel.Text=(items.Count>0 && items.All(m=>m.IsGuidance)?TextResources.Get("conversationComposer.refresh.queueLabel"):queue.IsPaused?TextResources.Get("conversationComposer.refresh.queueLabel.alternativeA"):TextResources.Get("conversationComposer.refresh.queueLabel.alternativeB"))+items.Count+TextResources.Get("conversationComposer.refresh.queueLabel.alternativeC");
            resume.Visibility=queue.IsPaused && items.Count>0 && editingId==null?Visibility.Visible:Visibility.Collapsed;resume.IsEnabled=!pet.LiveActive;
            if(!String.IsNullOrEmpty(queue.Notice))status.Text=queue.Notice;
            RefreshDictation();
            if(signature==next)return;signature=next;reorder.Cancel();
            string draft=editor==null?null:editor.Text;rows.Children.Clear();editor=null;
            foreach(var item in items)
            {
                var captured=item;var row=new Grid{Name="QueuedMessageRow",Tag=item.Id,Margin=new Thickness(9,2,7,2),Background=Brushes.Transparent};row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(34)});row.ColumnDefinitions.Add(new ColumnDefinition());row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                if(item.Id==editingId)
                {
                    var editPanel=new StackPanel();editor=Ui.Field(draft??item.Text,true);editor.Name="QueueEditInput";editor.MaxLength=8000;editor.MinHeight=46;editor.MaxHeight=72;editor.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;editPanel.Children.Add(editor);
                    var editTools=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};var save=SmallText(()=>(TextResources.Get("common.save")),"SaveQueuedEdit");save.Click+=delegate{Try(delegate{queue.Edit(captured.Id,editor.Text);EndEdit();});};editTools.Children.Add(save);var cancel=SmallText(()=>(TextResources.Get("common.cancel")),"CancelQueuedEdit");cancel.Click+=delegate{EndEdit();};editTools.Children.Add(cancel);editPanel.Children.Add(editTools);Grid.SetColumnSpan(editPanel,3);row.Children.Add(editPanel);
                }
                else
                {
                    var leading=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};row.Children.Add(leading);
                    var grip=SmallText("","ReorderQueuedMessage");grip.Width=18;grip.Padding=new Thickness(2);grip.Cursor=Cursors.SizeAll;LocalizedUi.Set(grip,"ToolTip",()=>(TextResources.Get("conversationComposer.refresh.gripToolTip")));grip.Opacity=0;grip.IsEnabled=items.Count>1 && editingId==null;grip.Visibility=items.Count>1?Visibility.Visible:Visibility.Collapsed;
                    LocalizedUi.Automation(grip,()=>(TextResources.Format("conversationComposer.refresh.automationAutomationPropertiesSetName",item.Text)));
                    var dots=new System.Windows.Controls.Primitives.UniformGrid{Rows=3,Columns=2,Width=8,Height=12};for(int dot=0;dot<6;dot++)dots.Children.Add(new System.Windows.Shapes.Ellipse{Width=2,Height=2,Fill=Ui.Muted});grip.Content=dots;leading.Children.Add(grip);
                    var queueArrow=UiIcons.Image("queue",Ui.Muted);queueArrow.Name="QueueMessageIcon";queueArrow.Width=queueArrow.Height=13;queueArrow.VerticalAlignment=VerticalAlignment.Center;queueArrow.Margin=new Thickness(1,0,2,0);leading.Children.Add(queueArrow);
                    row.MouseEnter+=delegate{grip.Opacity=1;};row.MouseLeave+=delegate{if(!grip.IsKeyboardFocusWithin && !grip.IsMouseCaptured)grip.Opacity=0;};grip.GotKeyboardFocus+=delegate{grip.Opacity=1;};grip.LostKeyboardFocus+=delegate{if(!row.IsMouseOver)grip.Opacity=0;};reorder.Attach(grip,row);
                    string referenceTitle=item.WorkReference==null?"":"["+item.WorkReference.Title+"] ";
                    var text=LocalizedUi.InlineText(()=>((item.IsGuidance?TextResources.Get("conversationComposer.refresh.inlineText"):"")+referenceTitle+item.Text.Replace("\r"," ").Replace("\n"," ")),12);text.TextWrapping=TextWrapping.NoWrap;text.TextTrimming=TextTrimming.CharacterEllipsis;text.VerticalAlignment=VerticalAlignment.Center;text.Margin=new Thickness(2,0,5,0);LocalizedUi.Set(text,"ToolTip",()=>((item.IsGuidance?TextResources.Get("conversationComposer.refresh.textToolTip"):"")+referenceTitle+item.Text));Grid.SetColumn(text,1);row.Children.Add(text);
                    var tools=new StackPanel{Orientation=Orientation.Horizontal};Grid.SetColumn(tools,2);row.Children.Add(tools);
                    var guide=SmallText(()=>(TextResources.Get("conversationComposer.refresh.smallText")),"GuideQueuedMessage");var guideLabel=new StackPanel{Orientation=Orientation.Horizontal};var guideArrow=UiIcons.Image("steer",Ui.Muted);guideArrow.Width=guideArrow.Height=12;guideArrow.Margin=new Thickness(0,0,3,0);guideArrow.VerticalAlignment=VerticalAlignment.Center;guideLabel.Children.Add(guideArrow);guideLabel.Children.Add(LocalizedUi.InlineText(()=>(TextResources.Get("conversationComposer.refresh.inlineText.alternativeA")),11,Ui.Muted));guide.Content=guideLabel;LocalizedUi.Set(guide,"ToolTip",()=>(TextResources.Get("conversationComposer.refresh.guideToolTip")));guide.Click+=async delegate{try{await queue.SteerAsync(captured.Text,captured.Id);}catch(Exception e){Error(e);}};if(!captured.RequiresOwnTurn)tools.Children.Add(guide);
                    var remove=SmallIcon("trash",()=>(TextResources.Get("conversationComposer.refresh.smallIcon")),"RemoveQueuedMessage");remove.Click+=delegate{Try(()=>queue.Remove(captured.Id));};tools.Children.Add(remove);
                    var edit=SmallIcon("edit",()=>(TextResources.Get("conversationComposer.refresh.smallIcon.alternativeA")),"EditQueuedMessage");edit.Click+=delegate{resumeAfterEdit=!queue.IsPaused;editRevision=queue.PauseRevision;editingId=captured.Id;queue.Hold();Refresh();if(editor!=null){editor.Focus();editor.SelectAll();}};tools.Children.Add(edit);
                }
                rows.Children.Add(row);
            }
            if(editingId!=null && !items.Any(m=>m.Id==editingId)){editingId=null;editor=null;}
        }
        void EndEdit(){editingId=null;editor=null;signature="";if(resumeAfterEdit && editRevision==queue.PauseRevision)Try(()=>queue.Resume());Refresh();}
        bool LiveReady {get{return pet.LiveActive || GeminiLiveSession.HasConfiguredModel(pet.Settings.Live);}}
        bool CanRecordVoice()
        {
            return !pet.IsUpdating && !pet.LiveActive && !dictation.IsBusy && session.Stage!=ConversationStage.Recording &&
                DictationSession.HasConfiguredModel(pet.Settings.Transcription);
        }
        void RefreshAction()
        {
            RefreshPluginCompanion();
            if(attachmentPersona!=AttachmentKey)RefreshAttachments();
            input.PlainTextMode=pet.Settings.PlainTextEditor;RefreshMode();RefreshComposerContextUsage();RefreshComposerWorkMode();RefreshPlanExecutionOffer();
            bool web=session.UsesDeepSeekWeb;
            bool text=!String.IsNullOrWhiteSpace(input.Text) || Attachments.Count>0,busy=session.IsBusy || queue.IsRunning;
            bool liveReady=!text && !busy && LiveReady;
            string action=web&&busy?"stop":text?"send":busy?"stop":web&&!liveReady?"send":"live";
            bool steering=!web&&busy&&pet.Settings.FollowUpBehavior=="steer",queued=!web&&(busy||queue.Items.Count>0);
            Func<string> label=()=>action=="stop"?TextResources.Get("conversationComposer.refreshAction.labelText.alternativeC"):action=="live"?TextResources.Get("conversationComposer.refreshAction.labelText.alternativeD"):steering?TextResources.Get("conversationComposer.refreshAction.labelText"):queued?TextResources.Get("conversationComposer.refreshAction.labelText.alternativeA"):TextResources.Get("conversationComposer.refreshAction.labelText.alternativeB");
            primary.Tag=action;Hint(primary,label);
            primary.Content=UiIcons.Image(action=="stop"?"stop-solid":action,Brushes.White);((FrameworkElement)primary.Content).Width=18;((FrameworkElement)primary.Content).Height=18;
            primary.IsEnabled=!(web && webSubmissionPending) && !loadingAttachments && !pet.IsUpdating && (!pet.LiveActive || !text) && (text || busy || liveReady && !dictation.IsBusy);options.Visibility=!web && text && busy && !pet.LiveActive?Visibility.Visible:Visibility.Collapsed;
            addAttachment.IsEnabled=CanAdd();
            Hint(addAttachment,()=> (TextResources.Get("conversationComposer.refreshAction.hint")+(conversationOnly || !WorkSettings.AgentPlanMode?"":TextResources.Get("conversationComposer.refreshAction.hint.alternativeA"))));
            record.IsEnabled=CanRecordVoice();RefreshPolishAction();
        }
        async void ReloadPluginCompanion()
        {
            if(closed)return;if(!Dispatcher.CheckAccess()){await Dispatcher.InvokeAsync(new Action(ReloadPluginCompanion));return;}
            CloseTrigger();int revision=++companionRevision;renderedCompanion=null;RefreshPluginCompanion();var library=pet.Plugins;
            try{var installed=await System.Threading.Tasks.Task.Run(()=>library.GetComposerCompanion());if(closed||revision!=companionRevision)return;renderedCompanion=installed;RefreshPluginCompanion();}
            catch(Exception e){if(!(e is System.IO.IOException||e is UnauthorizedAccessException||e is InvalidOperationException||e is ArgumentException))throw;status.Text=e.Message;}
        }
        void RefreshPluginCompanion()
        {
            if(pluginCompanionSlot==null)return;
            if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(RefreshPluginCompanion));return;}
            var plugin=renderedCompanion;
            pluginCompanionSlot.Show(plugin!=null&&WorkSettings.AgentEnabled&&!dictation.Owns(this)?PluginPackageReader.Reference(plugin.DirectoryPath,plugin.Manifest.DeskPet.composerCompanion.image):null);
        }
        void RefreshDictation()
        {
            RefreshPluginCompanion();
            bool own=dictation.Owns(this);normalSurface.Visibility=own?Visibility.Collapsed:Visibility.Visible;recordingSurface.Visibility=own?Visibility.Visible:Visibility.Collapsed;
            finishDictation.IsEnabled=stopDictation.IsEnabled=own && dictation.Stage==DictationStage.Recording && !finishing;
            if(own){LocalizedUi.Set(status,"Text",()=>(dictation.Stage==DictationStage.Recognizing?TextResources.Get("conversationComposer.refreshDictation.stageDictationStageRecognizing"):""));if(!meter.IsEnabled)meter.Start();}else{meter.Stop();}
            string notice=dictation.LastNotice;
            if(!own && !String.IsNullOrEmpty(notice) && notice!=lastDictationNotice)status.Text=notice;
            lastDictationNotice=notice;
        }
        async Task FinishDictation(bool send)
        {
            if(finishing || !dictation.Owns(this))return;finishing=true;RefreshDictation();
            var source=session;string persona=source.PersonaId;
            bool autoPolish=pet.Settings.AutoPolishDictation;
            try
            {
                string text=await dictation.FinishAsync(this);
                if(closed || !IsVisible || !ReferenceEquals(source,session) || source.PersonaId!=persona || String.IsNullOrWhiteSpace(text))return;
                dictationPrefix=String.IsNullOrWhiteSpace(input.Text)?"":input.Text+Environment.NewLine;
                dictationText=text;input.Text=dictationPrefix+text;input.CaretIndex=input.Text.Length;input.Focus();
                RefreshPolishAction();ShowRecognizedDraft();
                if((!autoPolish || session.UsesDeepSeekWeb || await PolishDictatedDraftAsync()) && send)Submit();
            }
            catch(OperationCanceledException){if(!closed)LocalizedUi.Set(status,"Text",()=>(TextResources.Get("conversationComposer.finishDictation.status")));}catch(Exception e){if(!closed)Error(e);}
            finally{finishing=false;RefreshAction();RefreshDictation();}
        }
        void ShowRecognizedDraft()
        {
            LocalizedUi.Set(status,"Text",()=>input.Text.Length>8000?TextResources.Get("conversationComposer.finishDictation.statusInputLength"):TextResources.Get("conversationComposer.finishDictation.statusInputLength.alternativeA"));
        }
        void RefreshPolishAction()
        {
            if(polishDictation==null)return;
            polishDictation.Visibility=dictationText==null || session.UsesDeepSeekWeb?Visibility.Collapsed:Visibility.Visible;
            polishDictation.IsEnabled=dictationPolishing==null;
            Func<string> label=()=>dictationPolishing==null ? TextResources.Get("dictationPolish.action") : TextResources.Get("dictationPolish.busyAction");
            LocalizedUi.Set(polishDictation,"Content",label);
            Hint(polishDictation,label);
        }
        ConnectionSettings CurrentPolishConnection()
        {
            var settings=WorkSettings;
            return DictationSession.PolishConnection(session,settings,settings.AgentEnabled&&!conversationOnly);
        }
        void ClearDictationPolish()
        {
            dictationPrefix=dictationText=null;
            if(dictationPolishing!=null){var pending=dictationPolishing;dictationPolishing=null;pending.Cancel();if(!closed)ShowRecognizedDraft();}
            RefreshPolishAction();
        }
        async Task<bool> PolishDictatedDraftAsync()
        {
            if(dictationText==null || dictationPolishing!=null)return false;
            var prefix=dictationPrefix;var text=dictationText;var source=session;string persona=source.PersonaId;
            using(var pending=new CancellationTokenSource())
            {
                dictationPolishing=pending;RefreshPolishAction();LocalizedUi.Set(status,"Text",()=>TextResources.Get("dictationPolish.pending"));
                try
                {
                    var connection=CurrentPolishConnection();
                    string polished=await dictation.PolishAsync(connection,text,pending.Token);
                    if(closed || !IsVisible || dictationPolishing!=pending || !ReferenceEquals(source,session) || source.PersonaId!=persona || input.Text!=prefix+text)return false;
                    if(!DictationSession.SamePolishConnection(connection,CurrentPolishConnection())){ShowRecognizedDraft();return false;}
                    if(polished==null || (prefix.Length+polished.Length>8000 && prefix.Length+text.Length<=8000))
                    {
                        LocalizedUi.Set(status,"Text",()=>TextResources.Get("dictationPolish.failed"));return true;
                    }
                    dictationText=dictationPrefix=null;input.Text=prefix+polished;input.CaretIndex=input.Text.Length;ShowRecognizedDraft();return true;
                }
                catch(OperationCanceledException){return false;}
                catch(Exception error){if(!closed && dictationPolishing==pending)Error(error);return false;}
                finally{if(dictationPolishing==pending){dictationPolishing=null;RefreshPolishAction();}}
            }
        }
        static Button SmallText(string text,string name){var b=Ui.Button(text);b.Name=name;b.FontSize=11;b.MinHeight=26;b.Padding=new Thickness(6,2,6,2);b.Margin=new Thickness(0);b.Background=Brushes.Transparent;b.BorderBrush=Brushes.Transparent;b.Foreground=Ui.Muted;return b;}
        static void Hint(Button button,System.Func<string> text)
        {
            var hint=button.ToolTip as ToolTip;
            if(hint==null)
            {
                hint=new ToolTip{PlacementTarget=button,Placement=System.Windows.Controls.Primitives.PlacementMode.Custom};
                hint.CustomPopupPlacementCallback=delegate(Size popup,Size target,Point offset){return new[]{new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point((target.Width-popup.Width)/2,-popup.Height),System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)};};
                button.ToolTip=hint;ToolTipService.SetInitialShowDelay(button,350);
            }
            LocalizedUi.Set(hint,"Content",()=> (text()));LocalizedUi.Automation(button,()=> (text()));
        }
        static Button SmallIcon(string icon,string label,string name){var b=UiIcons.Button(icon,label);b.Name=name;b.Width=26;b.Height=26;b.MinHeight=26;b.Margin=new Thickness(0);b.Padding=new Thickness(4);var glyph=(FrameworkElement)b.Content;glyph.Width=glyph.Height=14;return b;}
        void Try(Action action){try{action();}catch(Exception e){Error(e);}}
        void Error(Exception e){LocalizedUi.Set(status,"Text",()=>(e is ApiException || e is InvalidOperationException?e.Message:e is OperationCanceledException?TextResources.Get("conversationComposer.error.eIsOperationCanceledException"):TextResources.Get("conversationComposer.error.eIsOperationCanceledException.alternativeA")));}
static Button SmallText(System.Func<string> text,string name){return LocalizedUi.With(SmallText(text(),name),"Content",text);}
static Button SmallIcon(string icon,System.Func<string> label,string name){return LocalizedUi.Caption(SmallIcon(icon,label(),name),label);}}
}
