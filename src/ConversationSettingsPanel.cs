using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dafeiyu
{
    public sealed class ConversationSettingsPanel : UserControl
    {
        readonly PetWindow pet;
        readonly CheckBox predicted,plainText,autoPolish,showContext,readReplies,detailed;
        readonly ComboBox defaultMode,sendShortcut,followUp;
        readonly Button thinkingLevels;
        Popup thinkingLevelsPopup;
        TextBlock thinkingLevelsText;
        readonly Dictionary<string,Path> thinkingChecks=new Dictionary<string,Path>();
        readonly HashSet<string> thinkingSelection=new HashSet<string>(StringComparer.Ordinal);
        readonly TextBlock notice;
        readonly SettingsPageHeader header;readonly ScrollViewer[] pages;
        PetSettings baseline;bool refreshing;
        internal int SelectedSection {get{return header.SelectedIndex;}}
        internal event Action SelectionChanged;
        internal void SelectSection(int index){header.Select(index);}
        internal void ShowTarget(string name){SelectSection(name=="DefaultConversationMode"||name=="ThinkingStrengthLevels"?0:name=="ReadReplies"||name=="ShowContextUsage"||name=="AgentDetailedProcess"?2:1);}
        public bool HasUnsavedChanges
        {
            get{return baseline!=null&&(defaultMode.SelectedIndex!=(baseline.AgentEnabled?1:0)||predicted.IsChecked!=baseline.ShowPredictedMessages||plainText.IsChecked!=baseline.PlainTextEditor||autoPolish.IsChecked!=baseline.AutoPolishDictation||showContext.IsChecked!=baseline.ShowContextUsage||readReplies.IsChecked!=baseline.ReadReplies||detailed.IsChecked!=baseline.AgentDetailedProcess||sendShortcut.SelectedIndex!=(baseline.SendOnEnter?0:1)||followUp.SelectedIndex!=(baseline.FollowUpBehavior=="steer"?1:0)||DraftThinkingOptions()!=ThinkingStrengthSetting.NormalizeOptions(baseline.ThinkingStrengthOptions));}
        }
        public ConversationSettingsPanel(PetWindow companion)
        {
            if(companion==null)throw new ArgumentNullException("companion");pet=companion;Name="ConversationSettingsPanel";Background=ThemeManager.Surface;
            var shell=new DockPanel{LastChildFill=true};
            var footer=new DockPanel{Margin=new Thickness(24,14,24,16)};
            var actions=new StackPanel{Orientation=Orientation.Horizontal};
            var restore=LocalizedUi.Button(()=>TextResources.Get("settingsLayout.restore"));restore.Name="RestoreConversationSettings";restore.Margin=new Thickness(0,0,10,0);restore.Click+=delegate{baseline=null;RefreshState();};actions.Children.Add(restore);
            var save=LocalizedUi.Button(()=>TextResources.Get("settingsLayout.save"),true);save.Name="SaveConversationSettings";save.Margin=new Thickness(0);save.Click+=async delegate{await SaveAsync();};actions.Children.Add(save);DockPanel.SetDock(actions,Dock.Right);footer.Children.Add(actions);
            notice=Ui.Text("",11,Ui.Muted);notice.Name="ConversationSettingsNotice";notice.VerticalAlignment=VerticalAlignment.Center;notice.Margin=new Thickness(0,0,12,0);footer.Children.Add(notice);
            var footerBorder=new Border{Child=footer,BorderBrush=Ui.Line,BorderThickness=new Thickness(0,1,0,0)};DockPanel.SetDock(footerBorder,Dock.Bottom);shell.Children.Add(footerBorder);
            SettingsSurface.SetFixedFooter(this,footerBorder);
            header=new SettingsPageHeader(()=>TextResources.Get("settingsLayout.conversationTitle"),()=>TextResources.Get("settingsLayout.conversationDescription"),()=>new[]{TextResources.Get("settingsLayout.modeGroup"),TextResources.Get("settingsLayout.inputGroup"),TextResources.Get("settingsLayout.displayGroup")},new[]{"ConversationDefaultsTab","ConversationInputTab","ConversationDisplayTab"}){Margin=new Thickness(24,22,24,18)};DockPanel.SetDock(header,Dock.Top);shell.Children.Add(header);
            var defaultContent=new StackPanel{Margin=new Thickness(0,0,0,24)};var inputContent=new StackPanel{Margin=new Thickness(0,0,0,24)};var displayContent=new StackPanel{Margin=new Thickness(0,0,0,24)};
            var defaults=new StackPanel();defaultMode=Options("DefaultConversationMode",()=>new[]{TextResources.Get("settingsLayout.chatMode"),TextResources.Get("settingsLayout.workMode")});defaults.Children.Add(Ui.SettingRow(()=>TextResources.Get("settingsLayout.defaultMode"),()=>TextResources.Get("settingsLayout.defaultModeHelp"),defaultMode));
            thinkingLevels=BuildThinkingLevels();defaults.Children.Add(Ui.SettingRow(()=>TextResources.Get("thinkingStrength.levels"),()=>TextResources.Get("thinkingStrength.levelsHelp"),thinkingLevels));
            defaultMode.Width=128;defaultMode.HorizontalAlignment=HorizontalAlignment.Right;
            thinkingLevels.SizeChanged+=delegate{if(thinkingLevels.ActualWidth>0&&Math.Abs(defaultMode.Width-thinkingLevels.ActualWidth)>.5)defaultMode.Width=thinkingLevels.ActualWidth;};
            AddGroup(defaultContent,()=>TextResources.Get("settingsLayout.modeGroup"),defaults);
            var input=new StackPanel();sendShortcut=Options("SendShortcut",()=>new[]{TextResources.Get("workSettingsPanel.workSettingsPanel.itemsSource.alternativeF"),TextResources.Get("workSettingsPanel.workSettingsPanel.itemsSource.alternativeG")});input.Children.Add(Ui.SettingRow(()=>TextResources.Get("workSettingsPanel.workSettingsPanel.settingRow.alternativeAN"),()=>TextResources.Get("workSettingsPanel.workSettingsPanel.settingRow.alternativeAO"),sendShortcut));
            followUp=Options("FollowUpBehavior",()=>new[]{TextResources.Get("workSettingsPanel.workSettingsPanel.itemsSource.alternativeH"),TextResources.Get("workSettingsPanel.workSettingsPanel.itemsSource.alternativeI")});input.Children.Add(Ui.SettingRow(()=>TextResources.Get("workSettingsPanel.workSettingsPanel.settingRow.alternativeAP"),()=>TextResources.Get("workSettingsPanel.workSettingsPanel.settingRow.alternativeAQ"),followUp));
            predicted=Toggle("ShowPredictedMessages");input.Children.Add(Ui.SettingRow(()=>TextResources.Get("workSettingsPanel.workSettingsPanel.settingRow.alternativeAH"),()=>TextResources.Get("workSettingsPanel.workSettingsPanel.settingRow.alternativeAI"),predicted));plainText=Toggle("PlainTextEditor");input.Children.Add(Ui.SettingRow(()=>TextResources.Get("workSettingsPanel.workSettingsPanel.settingRow.alternativeAJ"),()=>TextResources.Get("workSettingsPanel.workSettingsPanel.settingRow.alternativeAK"),plainText));
            autoPolish=Toggle("AutoPolishDictation");input.Children.Add(Ui.SettingRow(()=>TextResources.Get("dictationPolish.setting"),()=>TextResources.Get("dictationPolish.help"),autoPolish));
            AddGroup(inputContent,()=>TextResources.Get("settingsLayout.inputGroup"),input);
            var display=new StackPanel();showContext=Toggle("ShowContextUsage");display.Children.Add(Ui.SettingRow(()=>TextResources.Get("workSettingsPanel.workSettingsPanel.settingRow.alternativeAL"),()=>TextResources.Get("workSettingsPanel.workSettingsPanel.settingRow.alternativeAM"),showContext));readReplies=Toggle("ReadReplies");display.Children.Add(Ui.SettingRow(()=>TextResources.Get("settingsLayout.readReplies"),()=>TextResources.Get("settingsLayout.readRepliesHelp"),readReplies));detailed=Toggle("AgentDetailedProcess");display.Children.Add(Ui.SettingRow(()=>TextResources.Get("workSettingsPanel.workSettingsPanel.settingRow.alternativeAF"),()=>TextResources.Get("workSettingsPanel.workSettingsPanel.settingRow.alternativeAG"),detailed));AddGroup(displayContent,()=>TextResources.Get("settingsLayout.displayGroup"),display);
            pages=new[]{SettingsSurface.Scroll(defaultContent,24),SettingsSurface.Scroll(inputContent,24),SettingsSurface.Scroll(displayContent,24)};var bodyHost=new Grid();for(int index=0;index<pages.Length;index++){pages[index].Name="ConversationSettingsScroll"+index;pages[index].Visibility=index==0?Visibility.Visible:Visibility.Collapsed;bodyHost.Children.Add(pages[index]);}shell.Children.Add(bodyHost);Content=shell;
            header.SelectionChanged+=index=>{for(int page=0;page<pages.Length;page++)pages[page].Visibility=page==index?Visibility.Visible:Visibility.Collapsed;if(SelectionChanged!=null)SelectionChanged();};
            AddHandler(ToggleButton.CheckedEvent,new RoutedEventHandler(delegate{DraftChanged();}));AddHandler(ToggleButton.UncheckedEvent,new RoutedEventHandler(delegate{DraftChanged();}));AddHandler(Selector.SelectionChangedEvent,new SelectionChangedEventHandler(delegate{DraftChanged();}));RefreshState();
            Loaded+=delegate{pet.ReplySpeechChanged+=RefreshReplySpeech;RefreshReplySpeech();};
            Unloaded+=delegate{pet.ReplySpeechChanged-=RefreshReplySpeech;};
        }
        Button BuildThinkingLevels()
        {
            var button=new Button{Name="ThinkingStrengthLevels",MinHeight=36,MinWidth=128,Padding=new Thickness(12,7,30,7),Background=ThemeManager.FieldSurface,BorderBrush=ThemeManager.Brush("#DCE5F4","#52637C"),Foreground=Ui.Ink,Cursor=System.Windows.Input.Cursors.Hand,HorizontalContentAlignment=HorizontalAlignment.Left};
            button.Template=(ControlTemplate)ThemeManager.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Grid><Border x:Name='surface' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='9'/><Border x:Name='highlight' Background='Transparent' CornerRadius='9'/><Path x:Name='chevron' Data='M0,0 L4,4 L8,0' Stroke='#72839B' StrokeThickness='1.3' IsHitTestVisible='False' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,12,0'/><ContentPresenter Margin='{TemplateBinding Padding}' VerticalAlignment='Center' HorizontalAlignment='Left'/></Grid><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='highlight' Property='Background' Value='#10000000'/></Trigger><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='highlight' Property='Background' Value='#10000000'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='highlight' Property='Background' Value='#18000000'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter TargetName='surface' Property='Opacity' Value='0.45'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
            thinkingLevelsText=Ui.InlineText("",13,Ui.Ink);thinkingLevelsText.Name="ThinkingStrengthLevelsText";
            button.Content=thinkingLevelsText;
            LocalizedUi.Set(thinkingLevelsText,"Text",()=>TextResources.Format("thinkingStrength.selectedCount",thinkingSelection.Count));
            var card=new Border{Width=236,Background=ThemeManager.Surface,BorderBrush=ThemeManager.Brush("#DCE5F4","#52637C"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Padding=new Thickness(4),Margin=new Thickness(4)};
            card.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=12,ShadowDepth=2,Opacity=.12};
            var list=new StackPanel();
            var reset=ThinkingRow(()=>TextResources.Get("thinkingStrength.useDefault"),null);reset.Name="ThinkingStrengthUseDefault";reset.Margin=new Thickness(0,0,0,2);
            reset.Click+=delegate{LoadThinkingSelection(ThinkingStrengthSetting.DefaultOptions);DraftChanged();};
            list.Children.Add(reset);
            foreach(string value in ThinkingStrengthSetting.All)
            {
                string captured=value;
                var check=CheckGlyph();
                var row=ThinkingRow(()=>ThinkingStrengthSetting.Label(captured),check);row.Name="ThinkingStrengthOption_"+captured;row.Tag=captured;
                row.Click+=delegate
                {
                    string current=String.Join(",",ThinkingStrengthSetting.All.Where(thinkingSelection.Contains));
                    LoadThinkingSelection(ThinkingStrengthSetting.Toggle(current,captured));DraftChanged();
                };
                thinkingChecks[value]=check;list.Children.Add(row);
            }
            card.Child=list;
            thinkingLevelsPopup=new Popup{Name="ThinkingStrengthLevelsPopup",Placement=PlacementMode.Bottom,AllowsTransparency=true,StaysOpen=false,VerticalOffset=2,HorizontalOffset=0,PlacementTarget=button,Child=card};
            button.Tag=thinkingLevelsPopup;
            button.Click+=delegate
            {
                thinkingLevelsPopup.HorizontalOffset=Math.Min(0,button.ActualWidth-card.Width);
                thinkingLevelsPopup.IsOpen=!thinkingLevelsPopup.IsOpen;
            };
            return button;
        }
        static Button ThinkingRow(Func<string> label,Path check)
        {
            var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var text=LocalizedUi.Text(label,13,Ui.Ink);text.VerticalAlignment=VerticalAlignment.Center;grid.Children.Add(text);
            if(check!=null){Grid.SetColumn(check,1);check.VerticalAlignment=VerticalAlignment.Center;check.Margin=new Thickness(14,0,2,0);grid.Children.Add(check);}
            var row=new Button{Height=32,Padding=new Thickness(8,0,8,0),Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,HorizontalContentAlignment=HorizontalAlignment.Stretch,Cursor=System.Windows.Input.Cursors.Hand,Content=grid};
            row.Template=(ControlTemplate)ThemeManager.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Border x:Name='row' Background='Transparent' CornerRadius='6' Padding='{TemplateBinding Padding}'><ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Stretch'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='row' Property='Background' Value='#EFEFEF'/></Trigger><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='row' Property='Background' Value='#EFEFEF'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
            return row;
        }
        static Path CheckGlyph()
        {
            return new Path{Data=Geometry.Parse("M0,4 L3,7 L9,0"),Stroke=Ui.Brush("#202124"),StrokeThickness=1.6,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Visibility=Visibility.Collapsed,HorizontalAlignment=HorizontalAlignment.Right};
        }
        string DraftThinkingOptions()
        {
            return String.Join(",",ThinkingStrengthSetting.All.Where(thinkingSelection.Contains));
        }
        void LoadThinkingSelection(string options)
        {
            thinkingSelection.Clear();
            foreach(string value in ThinkingStrengthSetting.Values(options))thinkingSelection.Add(value);
            RefreshThinkingChecks();
        }
        void RefreshThinkingChecks()
        {
            foreach(var pair in thinkingChecks)pair.Value.Visibility=thinkingSelection.Contains(pair.Key)?Visibility.Visible:Visibility.Collapsed;
            if(thinkingLevelsText!=null)LocalizedUi.Set(thinkingLevelsText,"Text",()=>TextResources.Format("thinkingStrength.selectedCount",thinkingSelection.Count));
        }
        static CheckBox Toggle(string name){var value=Ui.Toggle("",false,delegate{});value.Name=name;return value;}
        static ComboBox Options(string name,Func<string[]> labels){return LocalizedUi.Options(new ComboBox{Name=name,ItemsSource=labels(),MinHeight=36},labels);}
        static void AddGroup(StackPanel parent,Func<string> title,StackPanel body)
        {
            SettingsSurface.Section(parent,title,body);
        }
        void DraftChanged(){if(!refreshing)LocalizedUi.Set(notice,"Text",()=>(HasUnsavedChanges?TextResources.Get("settingsLayout.unsaved"):TextResources.Get("settingsLayout.saved")));}
        void RefreshReplySpeech()
        {
            if(baseline==null)return;
            bool hasDraft=readReplies.IsChecked!=baseline.ReadReplies;
            baseline.ReadReplies=pet.Settings.ReadReplies;
            refreshing=true;
            try{if(!hasDraft)readReplies.IsChecked=baseline.ReadReplies;}
            finally{refreshing=false;}
            DraftChanged();
        }
        public void RefreshState()
        {
            if(HasUnsavedChanges)return;refreshing=true;
            try{baseline=pet.Settings.Copy();defaultMode.SelectedIndex=baseline.AgentEnabled?1:0;predicted.IsChecked=baseline.ShowPredictedMessages;plainText.IsChecked=baseline.PlainTextEditor;autoPolish.IsChecked=baseline.AutoPolishDictation;showContext.IsChecked=baseline.ShowContextUsage;readReplies.IsChecked=baseline.ReadReplies;detailed.IsChecked=baseline.AgentDetailedProcess;sendShortcut.SelectedIndex=baseline.SendOnEnter?0:1;followUp.SelectedIndex=baseline.FollowUpBehavior=="steer"?1:0;LoadThinkingSelection(baseline.ThinkingStrengthOptions);}
            finally{refreshing=false;}DraftChanged();
        }
        public void RefreshRestoredPreferences()
        {
            refreshing=true;
            try{
                predicted.IsChecked=pet.Settings.ShowPredictedMessages;plainText.IsChecked=pet.Settings.PlainTextEditor;showContext.IsChecked=pet.Settings.ShowContextUsage;sendShortcut.SelectedIndex=pet.Settings.SendOnEnter?0:1;followUp.SelectedIndex=pet.Settings.FollowUpBehavior=="steer"?1:0;LoadThinkingSelection(pet.Settings.ThinkingStrengthOptions);
                baseline.ShowPredictedMessages=pet.Settings.ShowPredictedMessages;baseline.PlainTextEditor=pet.Settings.PlainTextEditor;baseline.ShowContextUsage=pet.Settings.ShowContextUsage;baseline.SendOnEnter=pet.Settings.SendOnEnter;baseline.FollowUpBehavior=pet.Settings.FollowUpBehavior;baseline.ThinkingStrengthOptions=pet.Settings.ThinkingStrengthOptions;baseline.ThinkingStrengthLevels=pet.Settings.ThinkingStrengthLevels;
                baseline.AutoPolishDictation=pet.Settings.AutoPolishDictation;autoPolish.IsChecked=baseline.AutoPolishDictation;
            }finally{refreshing=false;}DraftChanged();
        }
        public bool Save(){return SaveCoreAsync(change=>Task.FromResult(pet.CommitSettingsNow(change))).GetAwaiter().GetResult();}
        public Task<bool> SaveAsync(){return pet.RunSettingsEditAsync(this,()=>SaveCoreAsync(change=>pet.PersistSettingsAsync(change)));}
        async Task<bool> SaveCoreAsync(Func<Action<PetSettings>,Task<bool>> commit)
        {
            var original=baseline.Copy();var submitted=baseline.Copy();submitted.AgentEnabled=defaultMode.SelectedIndex==1;submitted.ShowPredictedMessages=predicted.IsChecked==true;submitted.PlainTextEditor=plainText.IsChecked==true;submitted.ShowContextUsage=showContext.IsChecked==true;submitted.ReadReplies=readReplies.IsChecked==true;submitted.AgentDetailedProcess=detailed.IsChecked==true;submitted.SendOnEnter=sendShortcut.SelectedIndex==0;submitted.FollowUpBehavior=followUp.SelectedIndex==1?"steer":"queue";submitted.ThinkingStrengthOptions=DraftThinkingOptions();
            submitted.AutoPolishDictation=autoPolish.IsChecked==true;
            bool previousReadReplies=pet.Settings.ReadReplies;
            if(!await commit(target=>{
                if(submitted.AgentEnabled!=original.AgentEnabled)target.AgentEnabled=submitted.AgentEnabled;
                if(submitted.ShowPredictedMessages!=original.ShowPredictedMessages)target.ShowPredictedMessages=submitted.ShowPredictedMessages;
                if(submitted.PlainTextEditor!=original.PlainTextEditor)target.PlainTextEditor=submitted.PlainTextEditor;
                if(submitted.AutoPolishDictation!=original.AutoPolishDictation)target.AutoPolishDictation=submitted.AutoPolishDictation;
                if(submitted.ShowContextUsage!=original.ShowContextUsage)target.ShowContextUsage=submitted.ShowContextUsage;
                if(submitted.ReadReplies!=original.ReadReplies)target.ReadReplies=submitted.ReadReplies;
                if(submitted.AgentDetailedProcess!=original.AgentDetailedProcess)target.AgentDetailedProcess=submitted.AgentDetailedProcess;
                if(submitted.SendOnEnter!=original.SendOnEnter)target.SendOnEnter=submitted.SendOnEnter;
                if(submitted.FollowUpBehavior!=original.FollowUpBehavior)target.FollowUpBehavior=submitted.FollowUpBehavior;
                if(ThinkingStrengthSetting.NormalizeOptions(submitted.ThinkingStrengthOptions)!=ThinkingStrengthSetting.NormalizeOptions(original.ThinkingStrengthOptions))
                {
                    target.ThinkingStrengthOptions=ThinkingStrengthSetting.NormalizeOptions(submitted.ThinkingStrengthOptions);
                    target.ThinkingStrengthLevels=ThinkingStrengthSetting.Count(target.ThinkingStrengthOptions);
                    target.ThinkingStrength=ThinkingStrengthSetting.Normalize(target.ThinkingStrength,target.ThinkingStrengthOptions);
                    target.Text.ThinkingStrength=target.ThinkingStrength;
                }
            })){notice.Text=pet.Notice;return false;}
            var saved=pet.Settings.Copy();refreshing=true;
            try{
                if((defaultMode.SelectedIndex==1)==submitted.AgentEnabled)defaultMode.SelectedIndex=saved.AgentEnabled?1:0;
                if(predicted.IsChecked==submitted.ShowPredictedMessages)predicted.IsChecked=saved.ShowPredictedMessages;
                if(plainText.IsChecked==submitted.PlainTextEditor)plainText.IsChecked=saved.PlainTextEditor;
                if(autoPolish.IsChecked==submitted.AutoPolishDictation)autoPolish.IsChecked=saved.AutoPolishDictation;
                if(showContext.IsChecked==submitted.ShowContextUsage)showContext.IsChecked=saved.ShowContextUsage;
                if(readReplies.IsChecked==submitted.ReadReplies)readReplies.IsChecked=saved.ReadReplies;
                if(detailed.IsChecked==submitted.AgentDetailedProcess)detailed.IsChecked=saved.AgentDetailedProcess;
                if((sendShortcut.SelectedIndex==0)==submitted.SendOnEnter)sendShortcut.SelectedIndex=saved.SendOnEnter?0:1;
                if((followUp.SelectedIndex==1?"steer":"queue")==submitted.FollowUpBehavior)followUp.SelectedIndex=saved.FollowUpBehavior=="steer"?1:0;
                if(ThinkingStrengthSetting.NormalizeOptions(submitted.ThinkingStrengthOptions)==saved.ThinkingStrengthOptions)LoadThinkingSelection(saved.ThinkingStrengthOptions);
                baseline=saved;
            }finally{refreshing=false;}
            if(submitted.ReadReplies!=original.ReadReplies&&saved.ReadReplies!=previousReadReplies)pet.NotifyReplySpeechChanged();
            pet.RefreshChatAppearance();DraftChanged();return true;
        }
    }
}
