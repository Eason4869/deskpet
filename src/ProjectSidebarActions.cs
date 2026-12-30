using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Dafeiyu
{
    internal sealed partial class ProjectSidebar
    {
        bool SectionIsExpanded(string id){bool expanded;if(!catalog.SidebarSectionExpansion.TryGetValue(id,out expanded)){expanded=true;catalog.SidebarSectionExpansion[id]=true;}return expanded;}
        string FixedSectionKey(string id){return (workEntry==false?"chat:":"work:")+id;}
        string SectionLabel(string id,string fallback){string label;return catalog.SidebarSectionLabels.TryGetValue(FixedSectionKey(id),out label)&&!String.IsNullOrWhiteSpace(label)?label:fallback;}
        internal void RenameFixedSection(string id,string name)
        {
            if(id!="quick"&&id!="recent"&&id!="pinned")throw new ArgumentException(TextResources.Get("projectSidebarActions.renameFixedSection.text"));name=(name??"").Trim();if(name.Length<1||name.Length>40)throw new ArgumentException(TextResources.Get("projectSidebarActions.renameFixedSection.text.alternativeA"));
            string key=FixedSectionKey(id),previous;bool existed=catalog.SidebarSectionLabels.TryGetValue(key,out previous);catalog.SidebarSectionLabels[key]=name;try{store.Save(catalog);}catch{if(existed)catalog.SidebarSectionLabels[key]=previous;else catalog.SidebarSectionLabels.Remove(key);throw;}Refresh();
        }
        void FixedSectionMenu(Button title,string id,string name)
        {
            var menu=ChatUi.Menu();var rename=LocalizedUi.With(new MenuItem{Header=TextResources.Get("projectSidebarActions.fixedSectionMenu.header")},"Header",()=>(TextResources.Get("projectSidebarActions.fixedSectionMenu.header")));rename.Click+=delegate{var dialog=new ConversationRenameDialog(SectionLabel(id,name),TextResources.Get("projectSidebarActions.fixedSectionMenu.dialogConversationRenameDialog"),TextResources.Get("projectSidebarActions.fixedSectionMenu.dialogConversationRenameDialog.alternativeA"),true);if(dialog.ShowDialog()==true)try{RenameFixedSection(id,dialog.ConversationName);}catch(Exception error){DialogUi.Alert(error.Message,()=>TextResources.Get("projectSidebarActions.fixedSectionMenu.messageBoxShow"));}};menu.Items.Add(rename);
            if(id=="recent"){
                menu.Items.Add(new Separator());var display=LocalizedUi.With(new MenuItem{Header=TextResources.Get("chatAppShell.layoutAppSidebar.shellSidebarToolTip.alternativeA"),IsEnabled=false},"Header",()=>(TextResources.Get("chatAppShell.layoutAppSidebar.shellSidebarToolTip.alternativeA")));menu.Items.Add(display);
                var projects=LocalizedUi.With(new MenuItem{Name="RecentShowProjects",Header=TextResources.Get("projectCatalog.sections.name"),IsCheckable=true,IsChecked=catalog.RecentShowProjectConversations},"Header",()=>(TextResources.Get("projectCatalog.sections.name")));projects.Click+=delegate{bool previous=catalog.RecentShowProjectConversations;catalog.RecentShowProjectConversations=!previous;try{store.Save(catalog);Refresh();}catch(Exception error){catalog.RecentShowProjectConversations=previous;projects.IsChecked=previous;DialogUi.Alert(error.Message,()=>TextResources.Get("projectSidebarActions.fixedSectionMenu.messageBoxShow"));}};menu.Items.Add(projects);
            }
            menu.Items.Add(new Separator());menu.Items.Add(NewSectionMenuItem());title.ContextMenu=menu;
        }
        Button SectionToggle(string id,string name)
        {
            bool expanded=SectionIsExpanded(id);var button=AgentUi.Nav("","ToggleSection_"+id);button.MinHeight=24;button.Height=24;button.Padding=new Thickness(0);button.Margin=new Thickness(0);button.HorizontalAlignment=HorizontalAlignment.Left;
            var content=new StackPanel{Orientation=Orientation.Horizontal};var title=Ui.InlineText(SectionLabel(id,name),12,AgentUi.Muted);title.Name="SidebarSectionTitle";title.Tag=id;title.VerticalAlignment=VerticalAlignment.Center;content.Children.Add(title);var arrow=UiIcons.Image("down",AgentUi.Muted);arrow.Name="SidebarSectionArrow";arrow.Opacity=0;arrow.Width=arrow.Height=11;arrow.Margin=new Thickness(5,0,0,0);arrow.VerticalAlignment=VerticalAlignment.Center;if(!expanded){arrow.RenderTransformOrigin=new Point(.5,.5);arrow.RenderTransform=new RotateTransform(-90);}content.Children.Add(arrow);button.Content=content;Action updateArrow=delegate{arrow.Opacity=button.IsMouseOver?1:0;};button.MouseEnter+=delegate{updateArrow();};button.MouseLeave+=delegate{updateArrow();};button.Click+=delegate{catalog.SidebarSectionExpansion[id]=!SectionIsExpanded(id);Refresh();};if(id=="quick"||id=="recent"||id=="pinned")FixedSectionMenu(button,id,name);return button;
        }
        internal void ToggleConversationPin(ConversationDefinition conversation){bool previous=conversation.Pinned;conversation.Pinned=!previous;try{store.Save(catalog);}catch{conversation.Pinned=previous;throw;}Refresh();}
        internal void ToggleProjectPin(ProjectDefinition project){bool previous=project.Pinned;project.Pinned=!previous;try{store.Save(catalog);}catch{project.Pinned=previous;throw;}Refresh();}
        void AddPinned()
        {
            var projects=catalog.Projects.Where(p=>!p.Archived&&p.Pinned&&workEntry!=false).ToArray();var unassigned=ProjectCatalogStore.UnassignedProject(catalog);var conversations=catalog.Projects.Where(p=>!p.Archived).SelectMany(p=>p.Conversations.Where(c=>c.Pinned&&!c.Archived&&Visible(c)).Select(c=>new{Project=p,Conversation=c})).Concat(catalog.UnassignedConversations.Where(c=>c.Pinned&&!c.Archived&&Visible(c)).Select(c=>new{Project=unassigned,Conversation=c})).Concat(catalog.QuickConversations.Where(c=>c.Pinned&&!c.Archived&&Visible(c)).Select(c=>new{Project=ProjectCatalogStore.QuickProject(catalog),Conversation=c})).ToArray();if(projects.Length==0&&conversations.Length==0)return;
            var header=SectionToggle("pinned",TextResources.Get("projectSidebarActions.addPinned.sectionToggle"));header.Margin=new Thickness(12,18,12,6);Children.Add(header);if(!SectionIsExpanded("pinned"))return;foreach(var project in projects)AddProject(project);foreach(var pair in OrderedRows(conversations,x=>x.Conversation,"pinned"))AddConversation(pair.Project,pair.Conversation,true,true);
        }
        static Button SidebarAction(string icon,string hint,string name)
        {
            var button=UiIcons.Button(icon,hint);var glyph=(FrameworkElement)button.Content;glyph.Width=glyph.Height=14;button.HorizontalContentAlignment=HorizontalAlignment.Center;button.VerticalContentAlignment=VerticalAlignment.Center;button.Name=name;button.ToolTip=new ToolTip{Content=hint,Placement=System.Windows.Controls.Primitives.PlacementMode.Top};ToolTipService.SetInitialShowDelay(button,350);return button;
        }
        void HookConversationHover(Control row,ProjectDefinition project,ConversationDefinition conversation)
        {
            row.MouseEnter+=delegate{Window window;Rect anchor;if(hoverLatched||!TryGetHoverPlacement(row,out window,out anchor))return;hoverClose.Stop();if(hover.IsOpen&&ReferenceEquals(hoverAnchor,row))return;CloseHover();var body=new StackPanel{Margin=new Thickness(13),Width=280};var title=Ui.Text(conversation.Name,14,AgentUi.Ink);title.Name="ConversationHoverName";title.FontWeight=FontWeights.SemiBold;title.TextWrapping=TextWrapping.Wrap;body.Children.Add(title);var owner=new Grid{Margin=new Thickness(0,8,0,0)};owner.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});owner.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});owner.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});var folder=UiIcons.Image(conversation.Mode=="work"?"folder":"list",AgentUi.Muted);folder.Width=folder.Height=15;folder.Margin=new Thickness(0,0,8,0);folder.VerticalAlignment=VerticalAlignment.Center;owner.Children.Add(folder);var ownerLabel=Ui.InlineText(ConversationOwnerLabel(project,conversation),12,AgentUi.Muted);ownerLabel.TextTrimming=TextTrimming.CharacterEllipsis;Grid.SetColumn(ownerLabel,1);owner.Children.Add(ownerLabel);if(ConversationWorkspaceMissing(project,conversation)){var warning=Ui.InlineText(()=>TextResources.Get("conversationWorkspace.missing"),11,Ui.Brush("#C4574F"));warning.Name="ConversationHoverWorkspaceWarning";warning.HorizontalAlignment=HorizontalAlignment.Right;warning.Margin=new Thickness(10,0,2,0);Grid.SetColumn(warning,2);owner.Children.Add(warning);}body.Children.Add(owner);if(project.Id==ProjectCatalogStore.UnassignedProjectId){string directory=!String.IsNullOrEmpty(conversation.WorkDirectory)?conversation.WorkDirectory:conversation.UnassignedWorkspace;if(!String.IsNullOrWhiteSpace(directory)){var workspacePath=Ui.InlineText(directory,11,AgentUi.Muted);workspacePath.Name="ConversationHoverWorkspacePath";workspacePath.TextTrimming=TextTrimming.CharacterEllipsis;workspacePath.ToolTip=directory;workspacePath.Margin=new Thickness(23,4,0,0);body.Children.Add(workspacePath);}}var card=new Border{Child=body,Background=ThemeManager.Surface,BorderBrush=AgentUi.Line,CornerRadius=new CornerRadius(12)};Ui.AddHoverShadow(card);var cardPopup=hover;card.MouseEnter+=delegate{if(!ReferenceEquals(hover,cardPopup))return;hoverPinned=true;hoverClose.Stop();};card.MouseLeave+=delegate{if(!ReferenceEquals(hover,cardPopup))return;hoverPinned=false;HideHover();};PlaceHover(row,window,anchor,card);};row.MouseLeave+=delegate{HideHover();};row.MouseLeftButtonDown+=delegate{CloseHover();};
        }
        internal bool ConversationWorkspaceMissing(ProjectDefinition project,ConversationDefinition conversation)
        {
            if(project==null||conversation==null||project.Id==ProjectCatalogStore.QuickProjectId)return false;
            if(!String.IsNullOrEmpty(conversation.Mode)&&conversation.Mode!="work")return false;
            string folder=conversation.WorkDirectory;
            if(String.IsNullOrEmpty(folder)&&project.Id==ProjectCatalogStore.UnassignedProjectId)folder=conversation.UnassignedWorkspace;
            if(String.IsNullOrEmpty(folder)&&project.Id!=ProjectCatalogStore.UnassignedProjectId)folder=project.Workspace;
            if(String.IsNullOrEmpty(folder))return false;
            try{return !System.IO.Directory.Exists(System.IO.Path.GetFullPath(folder));}
            catch(Exception){return true;}
        }
static Button SidebarAction(string icon,System.Func<string> hint,string name){return LocalizedUi.Caption(SidebarAction(icon,hint(),name),hint);}}
}
