using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;using System.Windows.Media;
namespace Dafeiyu
{
    internal sealed partial class ProjectSidebar : StackPanel,IDisposable
    {
        readonly ProjectCatalogStore store;readonly ProjectCatalog catalog;
        readonly Action<ProjectDefinition> projectActivated;readonly Action<ProjectDefinition,ConversationDefinition> conversationActivated;
        readonly Action<ProjectDefinition> editProject,openWorkspace;readonly Action<ProjectDefinition> newConversation;readonly Action<ProjectDefinition,ConversationDefinition> renameConversation;readonly Action<ProjectDefinition> renameProject;readonly Action<ProjectDefinition> archiveProject,deleteProject,restoreProject;readonly Action<ProjectDefinition,ConversationDefinition> archiveConversation,deleteConversation,restoreConversation;readonly Func<ProjectDefinition,ProjectDefinition,ConversationDefinition,bool> moveConversation;readonly Action<string> newChatConversation;string activeConversationId="",renderedSignature="";
        string personaId="";bool? workEntry;internal void SetEntry(bool work){workEntry=work;Refresh();}
        readonly ContentControl currentTaskHost=new ContentControl{Name="CurrentProjectTaskHost",HorizontalContentAlignment=HorizontalAlignment.Stretch};bool currentTaskAvailable,activeConversationRendered;
        Dictionary<string,AgentQuestionRequest> pendingQuestions=new Dictionary<string,AgentQuestionRequest>(StringComparer.Ordinal);
        internal Action<AgentQuestionRequest> PendingQuestionRequested;
        internal void SetPendingQuestions(Dictionary<string,AgentQuestionRequest> requests){pendingQuestions=requests;}
        internal void SetCurrentTaskShortcut(FrameworkElement shortcut,bool available){currentTaskHost.Content=shortcut;currentTaskAvailable=available;RefreshCurrentTaskShortcut();}
        void RefreshCurrentTaskShortcut(){currentTaskHost.Visibility=currentTaskAvailable&&!activeConversationRendered&&workEntry!=false&&SectionIsExpanded("projects")?Visibility.Visible:Visibility.Collapsed;}
        internal void SetPersona(string id){personaId=id??"";}
        bool Visible(ConversationDefinition conversation){return (!workEntry.HasValue||(conversation.Mode=="work")==workEntry.Value)&&ProjectCatalogStore.VisibleForPet(conversation,personaId);}
        public void SetActiveConversation(string id){activeConversationId=id??"";}
        // Row/card leave handlers own dismissal. Capturing the mouse here causes
        // leave/re-enter loops and consumes clicks intended for the conversation.
        static Popup NewHover(){return new Popup{Name="ProjectHoverDetails",Placement=PlacementMode.Right,HorizontalOffset=-1,VerticalOffset=-15,StaysOpen=true,AllowsTransparency=true};}
        Popup hover=NewHover();ProjectDefinition hovered;Control hoverAnchor;
        // A short close delay keeps the details open while the pointer crosses the
        // gap between the row and the popup; without it the popup flickers.
        readonly System.Windows.Threading.DispatcherTimer hoverClose=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};bool hoverPinned;bool hoverLatched;
        public ProjectSidebar(ProjectCatalogStore store,ProjectCatalog catalog,Action<ProjectDefinition> projectActivated,Action<ProjectDefinition,ConversationDefinition> conversationActivated,Action<ProjectDefinition> editProject,Action<ProjectDefinition> openWorkspace,Action<ProjectDefinition> newConversation,Action<ProjectDefinition,ConversationDefinition> renameConversation=null,Action<ProjectDefinition> renameProject=null,Action<ProjectDefinition> archiveProject=null,Action<ProjectDefinition> deleteProject=null,Action<ProjectDefinition> restoreProject=null,Action<ProjectDefinition,ConversationDefinition> archiveConversation=null,Action<ProjectDefinition,ConversationDefinition> deleteConversation=null,Action<ProjectDefinition,ConversationDefinition> restoreConversation=null,Func<ProjectDefinition,ProjectDefinition,ConversationDefinition,bool> moveConversation=null,Action<string> newChatConversation=null)
        {
            ProjectCatalogStore.NormalizeDefaults(catalog);this.store=store;this.catalog=catalog;this.newChatConversation=newChatConversation;this.projectActivated=projectActivated;this.conversationActivated=conversationActivated;this.editProject=editProject;this.openWorkspace=openWorkspace;this.newConversation=newConversation;this.renameConversation=renameConversation;this.renameProject=renameProject;this.archiveProject=archiveProject;this.deleteProject=deleteProject;this.restoreProject=restoreProject;this.archiveConversation=archiveConversation;this.deleteConversation=deleteConversation;this.restoreConversation=restoreConversation;this.moveConversation=moveConversation;
            hoverClose.Tick+=delegate{hoverClose.Stop();bool latched=hoverLatched;hoverLatched=false;if(latched)return;if(!hoverPinned)CloseHover();};
            Unloaded+=delegate{CloseHover();};
            Refresh();
        }
        internal Popup HoverDetails {get{return hover;}}
        internal void RefreshIfNeeded(){if(renderedSignature!=Signature())Refresh();}
        internal Action<ProjectDefinition> BackgroundJobsRequested;
        internal Action<ProjectDefinition,ConversationDefinition> EditConversationDirectoryRequested;
        ContextMenu ProjectMenu(ProjectDefinition project)
        {
            var menu=ChatUi.Menu();
            if(BackgroundJobsRequested!=null){var jobs=LocalizedUi.With(new MenuItem{Name="ProjectBackgroundJobs",Header=TextResources.Get("agent.jobs.ui.title")},"Header",()=>(TextResources.Get("agent.jobs.ui.title")));jobs.Click+=delegate{BackgroundJobsRequested(project);};menu.Items.Add(jobs);}
            if(!project.Archived){var pin=LocalizedUi.With(new MenuItem{Name="PinProject",Header=project.Pinned?TextResources.Get("projectSidebar.projectMenu.headerProjectPinned"):TextResources.Get("projectSidebar.projectMenu.headerProjectPinned.alternativeA"),Icon=UiIcons.Image("pin",AgentUi.Muted)},"Header",()=>(project.Pinned?TextResources.Get("projectSidebar.projectMenu.headerProjectPinned"):TextResources.Get("projectSidebar.projectMenu.headerProjectPinned.alternativeA")));pin.Click+=delegate{try{ToggleProjectPin(project);}catch(Exception e){DialogUi.Alert(e.Message,()=>TextResources.Get("projectSidebar.projectMenu.messageBoxShow"));}};menu.Items.Add(pin);}
            if(project.Archived){if(restoreProject!=null){var restore=LocalizedUi.With(new MenuItem{Header=TextResources.Get("projectSidebar.projectMenu.header"),Icon=UiIcons.Image("folder-open",AgentUi.Muted)},"Header",()=>(TextResources.Get("projectSidebar.projectMenu.header")));restore.Click+=delegate{restoreProject(project);};menu.Items.Add(restore);}}
            else{
                var edit=LocalizedUi.With(new MenuItem{Name="EditProjectDirectories",Header=TextResources.Get("workDirectories.edit"),Icon=UiIcons.Image("settings",AgentUi.Muted)},"Header",()=>TextResources.Get("workDirectories.edit"));edit.Click+=delegate{editProject(project);};menu.Items.Add(edit);
                if(renameProject!=null){var rename=LocalizedUi.With(new MenuItem{Header=TextResources.Get("projectSidebar.projectMenu.header.alternativeB"),Icon=UiIcons.Image("edit",AgentUi.Muted)},"Header",()=>(TextResources.Get("projectSidebar.projectMenu.header.alternativeB")));rename.Click+=delegate{renameProject(project);};menu.Items.Add(rename);}
                var add=LocalizedUi.With(new MenuItem{Header=TextResources.Get("projectSidebar.projectMenu.header.alternativeC"),Icon=UiIcons.Image("chat",AgentUi.Muted)},"Header",()=>(TextResources.Get("projectSidebar.projectMenu.header.alternativeC")));add.Click+=delegate{newConversation(project);};menu.Items.Add(add);menu.Items.Add(new Separator());
            }
            var moveSection=LocalizedUi.With(new MenuItem{Header=TextResources.Get("projectSidebar.projectMenu.header.alternativeD"),Name="MoveProjectSection",Icon=UiIcons.Image("list",AgentUi.Muted)},"Header",()=>(TextResources.Get("projectSidebar.projectMenu.header.alternativeD")));foreach(var section in catalog.Sections.Where(s=>s.Mode=="work")){var target=section;var item=new MenuItem{Header=section.Name,IsCheckable=true,IsChecked=project.SectionId==section.Id};item.Click+=delegate{try{MoveProjectToSection(project,target.Id);}catch(Exception e){DialogUi.Alert(e.Message,()=>TextResources.Get("projectSidebar.projectMenu.messageBoxShow.alternativeA"));}};moveSection.Items.Add(item);}menu.Items.Add(moveSection);
            var open=LocalizedUi.With(new MenuItem{Header=TextResources.Get("projectSidebar.projectMenu.header.alternativeE"),Icon=UiIcons.Image("folder-open",AgentUi.Muted)},"Header",()=>(TextResources.Get("projectSidebar.projectMenu.header.alternativeE")));open.Click+=delegate{openWorkspace(project);};menu.Items.Add(open);
            if(!project.Archived&&archiveProject!=null){menu.Items.Add(new Separator());var archive=LocalizedUi.With(new MenuItem{Header=TextResources.Get("projectSidebar.projectMenu.header.alternativeF"),Icon=UiIcons.Image("folder",AgentUi.Muted)},"Header",()=>(TextResources.Get("projectSidebar.projectMenu.header.alternativeF")));archive.Click+=delegate{archiveProject(project);};menu.Items.Add(archive);}
            if(deleteProject!=null){menu.Items.Add(new Separator());var delete=LocalizedUi.With(new MenuItem{Header=TextResources.Get("projectSidebar.projectMenu.header.alternativeG"),Icon=UiIcons.Image("trash",AgentUi.Muted)},"Header",()=>(TextResources.Get("projectSidebar.projectMenu.header.alternativeG")));delete.Click+=delegate{deleteProject(project);};menu.Items.Add(delete);}return menu;
        }
        ContextMenu ConversationMenu(ProjectDefinition project,ConversationDefinition conversation)
        {
            var menu=ChatUi.Menu();if(!conversation.Archived){var pin=LocalizedUi.With(new MenuItem{Header=conversation.Pinned?TextResources.Get("projectSidebar.conversationMenu.headerConversationPinned"):TextResources.Get("projectSidebar.conversationMenu.headerConversationPinned.alternativeA"),Icon=UiIcons.Image("pin",AgentUi.Muted)},"Header",()=>(conversation.Pinned?TextResources.Get("projectSidebar.conversationMenu.headerConversationPinned"):TextResources.Get("projectSidebar.conversationMenu.headerConversationPinned.alternativeA")));pin.Click+=delegate{try{ToggleConversationPin(conversation);}catch(Exception e){DialogUi.Alert(e.Message,()=>TextResources.Get("projectSidebar.conversationMenu.messageBoxShow"));}};menu.Items.Add(pin);}if(conversation.Archived){if(restoreConversation!=null){var restore=LocalizedUi.With(new MenuItem{Header=TextResources.Get("projectSidebar.conversationMenu.header"),Icon=UiIcons.Image("chat",AgentUi.Muted)},"Header",()=>(TextResources.Get("projectSidebar.conversationMenu.header")));restore.Click+=delegate{restoreConversation(project,conversation);};menu.Items.Add(restore);}}else{if(renameConversation!=null){var rename=LocalizedUi.With(new MenuItem{Header=TextResources.Get("projectSidebar.conversationMenu.header.alternativeA"),Icon=UiIcons.Image("edit",AgentUi.Muted)},"Header",()=>(TextResources.Get("projectSidebar.conversationMenu.header.alternativeA")));rename.Click+=delegate{renameConversation(project,conversation);};menu.Items.Add(rename);}
                if(EditConversationDirectoryRequested!=null&&conversation.Mode!="chat"&&!project.IsQuickChatDefault){
                    var edit=LocalizedUi.With(new MenuItem{Name="EditConversationDirectory",Header=TextResources.Get("workDirectories.title"),Icon=UiIcons.Image("folder",AgentUi.Muted)},"Header",()=>TextResources.Get("workDirectories.title"));
                    edit.Click+=delegate{EditConversationDirectoryRequested(project,conversation);};menu.Items.Add(edit);
                }
                var open=LocalizedUi.With(new MenuItem{Header=TextResources.Get("projectSidebar.conversationMenu.header.alternativeB"),Icon=UiIcons.Image("chat",AgentUi.Muted)},"Header",()=>(TextResources.Get("projectSidebar.conversationMenu.header.alternativeB")));open.Click+=delegate{conversationActivated(project,conversation);};menu.Items.Add(open);if(archiveConversation!=null){var archive=LocalizedUi.With(new MenuItem{Header=TextResources.Get("projectSidebar.conversationMenu.header.alternativeC"),Icon=UiIcons.Image("folder",AgentUi.Muted)},"Header",()=>(TextResources.Get("projectSidebar.conversationMenu.header.alternativeC")));archive.Click+=delegate{archiveConversation(project,conversation);};menu.Items.Add(archive);}}if(deleteConversation!=null){var delete=LocalizedUi.With(new MenuItem{Header=TextResources.Get("projectSidebar.conversationMenu.header.alternativeD"),Icon=UiIcons.Image("trash",AgentUi.Muted)},"Header",()=>(TextResources.Get("projectSidebar.conversationMenu.header.alternativeD")));delete.Click+=delegate{deleteConversation(project,conversation);};menu.Items.Add(delete);}return menu;
        }        internal const string DragFormat="DeskPet.Conversation";
        static string[] ParseDrag(IDataObject data)
        {
            if(data==null || !data.GetDataPresent(DragFormat))return null;string value=data.GetData(DragFormat) as string;
            if(String.IsNullOrEmpty(value))return null;int split=value.IndexOf('/');if(split<=0 || split>=value.Length-1)return null;
            return new[]{value.Substring(0,split),value.Substring(split+1)};
        }
        void HookHover(Control row,ProjectDefinition project)
        {
            row.MouseEnter+=delegate{ShowHover(row,project);};row.MouseLeave+=delegate{HideHover();};row.GotKeyboardFocus+=delegate{ShowHover(row,project);};row.LostKeyboardFocus+=delegate{HideHover();};
            row.MouseLeftButtonDown+=delegate{CloseHover();};
        }
        // The sidebar and its rows are replaced when switching conversations. Keep
        // the native popup placed against the surviving window if WPF repositions
        // it while an old row is leaving that window's visual tree.
        static bool TryGetHoverPlacement(Control row,out Window owner,out Rect anchor)
        {
            owner=Window.GetWindow(row);
            anchor=Rect.Empty;
            if(owner==null||!owner.IsVisible||!row.IsLoaded||!row.IsVisible||!row.IsArrangeValid)return false;
            var source=PresentationSource.FromVisual(row);
            if(source==null||!ReferenceEquals(source,PresentationSource.FromVisual(owner)))return false;
            anchor=new Rect(row.TranslatePoint(new Point(0,0),owner),row.RenderSize);
            return true;
        }
        void PlaceHover(Control row,Window owner,Rect anchor,Border card)
        {
            hoverAnchor=row;
            hover.Child=card;
            hover.PlacementTarget=owner;
            hover.PlacementRectangle=anchor;
            hover.IsOpen=true;
        }
        void ShowHover(Control row,ProjectDefinition project)
        {
            // A rebuild just happened under the cursor: stay closed so the card
            // does not flash open again immediately.
            Window owner;Rect anchor;
            if(hoverLatched||!TryGetHoverPlacement(row,out owner,out anchor))return;
            hoverClose.Stop();hoverPinned=false;
            // Already showing this project: keep the existing card so a re-enter
            // does not rebuild (and re-flash) the popup.
            if(hover.IsOpen && hovered!=null && hovered.Id==project.Id && ReferenceEquals(hoverAnchor,row))return;
            CloseHover();hovered=project;var body=new StackPanel{Margin=new Thickness(11),Width=250};var name=Ui.Text(project.Name,15,AgentUi.Ink);name.Name="ProjectHoverName";body.Children.Add(name);
            var count=Ui.Text(TextResources.Format("projectSidebar.showHover.template",project.Conversations.Count,project.Conversations.Count(c=>c.Status=="running")),11,AgentUi.Muted);count.Name="ProjectHoverCount";body.Children.Add(count);
            var workspace=Ui.Text(project.Workspace,11,AgentUi.Muted);workspace.Name="ProjectHoverWorkspace";workspace.TextWrapping=TextWrapping.Wrap;body.Children.Add(workspace);
            var actions=new WrapPanel();var edit=AgentUi.Nav(()=> (TextResources.Get("projectSidebar.showHover.agentUiNav")),"EditProject");edit.Click+=delegate{editProject(project);};var open=AgentUi.Nav(()=> (TextResources.Get("projectSidebar.showHover.agentUiNav.alternativeA")),"OpenProjectWorkspace");open.Click+=delegate{openWorkspace(project);};var add=AgentUi.Nav(()=> (TextResources.Get("projectSidebar.showHover.agentUiNav.alternativeB")),"NewProjectConversation");add.Click+=delegate{newConversation(project);};actions.Children.Add(edit);actions.Children.Add(open);actions.Children.Add(add);body.Children.Add(actions);
            body.Background=ThemeManager.Surface;var card=new Border{Child=body,Background=ThemeManager.Surface,BorderBrush=AgentUi.Line,CornerRadius=new CornerRadius(10),Padding=new Thickness(2)};
            Ui.AddHoverShadow(card);
            // Pointer over the card must count as still hovering the row, otherwise
            // moving toward the details closes and reopens them in a loop.
            var cardPopup=hover;card.MouseEnter+=delegate{if(!ReferenceEquals(hover,cardPopup))return;hoverPinned=true;hoverClose.Stop();};
            card.MouseLeave+=delegate{if(!ReferenceEquals(hover,cardPopup))return;hoverPinned=false;HideHover();};
            PlaceHover(row,owner,anchor,card);
        }
        void HideHover(){if(hover==null || !hover.IsOpen)return;hoverClose.Stop();hoverClose.Start();}
        void CloseHover(){hoverClose.Stop();hoverPinned=false;hoverLatched=false;hovered=null;hoverAnchor=null;if(hover==null||hover.Child==null&&!hover.IsOpen)return;
            // Native Popup teardown completes later. Never replace its visual child
            // while its old HWND can still process a queued resize/layout event.
            var retiring=hover;hover=NewHover();retiring.IsOpen=false;
        }
        public void Dispose(){CloseHover();}
        // Suppresses the next open after a rebuild so a refresh under the cursor
        // does not immediately pop the card back up.
        void LatchHover(){hoverLatched=true;hoverClose.Stop();hoverClose.Start();}
        internal void NewProjectRequested(string sectionId="projects")
        {
            var dialog=new NewProjectDialog();if(dialog.ShowDialog()!=true)return;try{CreateProject(dialog.ProjectName,dialog.Workspace,sectionId,dialog.WorkDirectories);}catch(Exception error){DialogUi.Alert(error.Message,()=>TextResources.Get("projectSidebar.newProjectRequested.messageBoxShow"));}
        }
        internal void CreateProject(string name,string workspace,string sectionId="projects",System.Collections.Generic.IEnumerable<string> directories=null)
        {
            var previous=catalog.Copy();ProjectDefinition project;try{project=ProjectCatalogStore.CreateProject(catalog,name,workspace,sectionId);if(directories!=null)ProjectCatalogStore.SetWorkDirectories(project,directories);store.Save(catalog);}catch(Exception){catalog.Projects.Clear();catalog.Projects.AddRange(previous.Projects);catalog.ActiveProjectId=previous.ActiveProjectId;throw;}Refresh();projectActivated(project);
        }
    }
    internal sealed class ConversationRenameDialog : Window
    {
        readonly TextBox name=Ui.Field();
        public string ConversationName {get{return name.Text.Trim();}}
        public ConversationRenameDialog(string initial,string title=null,string label=null,bool section=false)
        {
            title=title??TextResources.Get("projectSidebar.conversationRenameDialog.titleTitle");label=label??TextResources.Get("projectSidebar.conversationRenameDialog.labelLabel");
            Ui.Window(this,title,520,258);MinWidth=420;MinHeight=240;ResizeMode=ResizeMode.NoResize;var root=new Grid{Margin=new Thickness(26,22,26,22)};root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});root.RowDefinitions.Add(new RowDefinition());root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var heading=new StackPanel{Margin=new Thickness(0,0,36,14)};var caption=Ui.Text(title,21,Ui.Brush("#25282D"));caption.FontWeight=FontWeights.SemiBold;heading.Children.Add(caption);var hint=LocalizedUi.Text(()=>(section?TextResources.Get("projectSidebar.conversationRenameDialog.text"):TextResources.Get("projectSidebar.conversationRenameDialog.text.alternativeA")),12,Ui.Brush("#96999E"));hint.Margin=new Thickness(0,5,0,0);heading.Children.Add(hint);root.Children.Add(heading);
            name.Name="ConversationTitle";name.MaxLength=80;name.Text=initial??"";name.MinHeight=44;name.VerticalAlignment=VerticalAlignment.Top;Grid.SetRow(name,1);root.Children.Add(name);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,16,0,0)};var cancel=LocalizedUi.Button(()=>(TextResources.Get("common.cancel")));cancel.Name="CancelConversationTitle";cancel.IsCancel=true;cancel.Margin=new Thickness(0,0,10,0);cancel.Click+=delegate{DialogResult=false;Close();};var save=LocalizedUi.Button(()=>(TextResources.Get("common.save")));save.Name="SaveConversationTitle";save.IsDefault=true;save.Background=ThemeManager.ActionSurface;save.Foreground=Brushes.White;save.BorderBrush=save.Background;save.Click+=delegate{if(ConversationName.Length<1){name.Focus();return;}DialogResult=true;Close();};actions.Children.Add(cancel);actions.Children.Add(save);Grid.SetRow(actions,2);root.Children.Add(actions);DialogUi.Apply(this,root);Loaded+=delegate{name.Focus();name.SelectAll();};
        }
    }
    internal sealed class NewProjectDialog : Window
    {
        readonly TextBox name=new TextBox{MaxLength=80,BorderThickness=new Thickness(0),Background=Brushes.Transparent};
        readonly WorkDirectoryList folders;
        readonly TextBlock notice=Ui.Text("",11,AgentUi.Muted);
        public string ProjectName {get{return name.Text.Trim();}}
        public string Workspace {get{return folders.Primary;}}
        public System.Collections.Generic.IList<string> WorkDirectories {get{return folders.Directories;}}
        public bool RemoveRequested {get;private set;}public bool WorkSettingsRequested {get;private set;}
        public NewProjectDialog(ProjectDefinition initial=null)
        {
            LocalizedUi.Window(this,()=>(initial==null?TextResources.Get("projectSidebar.newProjectDialog.window"):TextResources.Get("projectSidebar.newProjectDialog.window.alternativeA")),520,420);ResizeMode=ResizeMode.NoResize;
            var root=new Grid{Margin=new Thickness(22,18,22,20)};
            for(int i=0;i<6;i++)root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            root.RowDefinitions[3].Height=new GridLength(1,GridUnitType.Star);

            var nameLabel=LocalizedUi.Text(()=>(initial==null?TextResources.Get("projectSidebar.newProjectDialog.text"):TextResources.Get("projectSidebar.newProjectDialog.text.alternativeA")),20,AgentUi.Ink);nameLabel.FontWeight=FontWeights.SemiBold;nameLabel.Margin=new Thickness(0,0,0,10);Grid.SetRow(nameLabel,0);root.Children.Add(nameLabel);

            // Name field: folder glyph sits inside the field, the prompt fades in
            // the same way the composer placeholder does.
            var nameField=new Border{BorderBrush=AgentUi.Line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Background=ThemeManager.Surface,Padding=new Thickness(11,0,11,0),Margin=new Thickness(0,6,0,0),Height=42};
            var nameGrid=new Grid();nameGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(24)});nameGrid.ColumnDefinitions.Add(new ColumnDefinition());
            var glyph=UiIcons.Image("folder",AgentUi.Muted);glyph.Width=glyph.Height=17;glyph.VerticalAlignment=VerticalAlignment.Center;nameGrid.Children.Add(glyph);
            var nameHost=new Grid();name.Name="NewProjectName";name.FontSize=13;name.VerticalContentAlignment=VerticalAlignment.Center;
            var namePrompt=LocalizedUi.Text(()=>(TextResources.Get("projectSidebar.newProjectDialog.text.alternativeB")),13,Ui.Brush("#B8BCC2"));namePrompt.IsHitTestVisible=false;namePrompt.VerticalAlignment=VerticalAlignment.Center;
            nameHost.Children.Add(name);nameHost.Children.Add(namePrompt);Grid.SetColumn(nameHost,1);nameGrid.Children.Add(nameHost);
            nameField.Child=nameGrid;Grid.SetRow(nameField,1);root.Children.Add(nameField);
            Action syncPrompt=delegate{namePrompt.Visibility=String.IsNullOrEmpty(name.Text)?Visibility.Visible:Visibility.Collapsed;};
            name.TextChanged+=delegate{syncPrompt();};syncPrompt();

            var sourceLabel=LocalizedUi.Text(()=>(TextResources.Get("projectSidebar.newProjectDialog.text.alternativeC")),12,AgentUi.Muted);sourceLabel.Margin=new Thickness(0,16,0,0);Grid.SetRow(sourceLabel,2);root.Children.Add(sourceLabel);

            folders=new WorkDirectoryList(initial==null?null:ProjectCatalogStore.WorkDirectories(initial));
            folders.Changed+=delegate{notice.Text="";};
            Grid.SetRow(folders,3);root.Children.Add(folders);

            notice.Name="NewProjectNotice";notice.Margin=new Thickness(0,8,0,0);notice.MaxHeight=34;notice.TextWrapping=TextWrapping.Wrap;Grid.SetRow(notice,4);root.Children.Add(notice);

            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,18,0,0)};
            var cancel=LocalizedUi.Button(()=>(TextResources.Get("common.cancel")));cancel.Name="CancelCreateProject";cancel.IsCancel=true;cancel.Background=Brushes.Transparent;cancel.BorderBrush=Brushes.Transparent;cancel.Foreground=AgentUi.Muted;cancel.Margin=new Thickness(0,0,10,0);cancel.Click+=delegate{DialogResult=false;Close();};
            var create=LocalizedUi.Button(()=>(initial==null?TextResources.Get("projectSidebar.newProjectDialog.text"):TextResources.Get("common.save")),true);create.Name="CreateProject";create.IsDefault=true;create.Background=ThemeManager.ActionSurface;create.BorderBrush=create.Background;create.Foreground=Brushes.White;create.FontWeight=FontWeights.SemiBold;
            create.Click+=delegate{
                if(ProjectName.Length<1 || ProjectName.Length>80){LocalizedUi.Set(notice,"Text",()=>(TextResources.Get("projectSidebar.newProjectDialog.notice")));return;}
                if(WorkDirectories.Count==0||WorkDirectories.Any(path=>!Path.IsPathRooted(path)||!Directory.Exists(path))){LocalizedUi.Set(notice,"Text",()=>(TextResources.Get("projectSidebar.newProjectDialog.notice.alternativeA")));return;}
                DialogResult=true;Close();
            };
            actions.Children.Add(cancel);actions.Children.Add(create);
            var footer=new Grid();footer.ColumnDefinitions.Add(new ColumnDefinition());footer.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});Grid.SetColumn(actions,1);footer.Children.Add(actions);
            if(initial!=null){var extras=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Bottom};var remove=LocalizedUi.Button(()=>(TextResources.Get("projectSidebar.newProjectDialog.text.alternativeE")));remove.Name="RemoveEditedProject";remove.Background=Ui.Brush("#FBE9E9");remove.Foreground=Ui.Brush("#D34646");remove.BorderBrush=Brushes.Transparent;remove.Click+=delegate{RemoveRequested=true;DialogResult=false;Close();};extras.Children.Add(remove);var advanced=LocalizedUi.Button(()=>(TextResources.Get("projectSidebar.newProjectDialog.text.alternativeF")));advanced.Name="ProjectAdvancedSettings";advanced.Click+=delegate{WorkSettingsRequested=true;DialogResult=false;Close();};extras.Children.Add(advanced);footer.Children.Add(extras);}
            Grid.SetRow(footer,5);root.Children.Add(footer);
            if(initial!=null)name.Text=initial.Name;
            DialogUi.Apply(this,root);Loaded+=delegate{name.Focus();name.SelectAll();};
        }
    }
}
