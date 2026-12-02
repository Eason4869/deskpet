using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Dafeiyu
{
    internal sealed class WorkDirectoryList : Border
    {
        readonly List<string> paths=new List<string>();
        readonly StackPanel rows=new StackPanel();
        readonly Button add;
        readonly bool single;
        internal IList<string> Directories {get{return paths.AsReadOnly();}}
        internal string Primary {get{return paths.Count==0?"":paths[0];}}
        internal event Action Changed;

        internal WorkDirectoryList(IEnumerable<string> initial,bool single=false)
        {
            this.single=single;
            Name="ProjectSourceFolder";
            BorderBrush=AgentUi.Line;BorderThickness=new Thickness(1);CornerRadius=new CornerRadius(12);
            Background=ThemeManager.Surface;Margin=new Thickness(0,7,0,0);
            var content=new DockPanel();
            add=AgentUi.Nav(()=>TextResources.Get("workDirectories.add"),"AddProjectSourceFolder");
            add.HorizontalAlignment=HorizontalAlignment.Stretch;add.HorizontalContentAlignment=HorizontalAlignment.Left;add.Margin=new Thickness(4);
            add.Click+=delegate{Browse();};DockPanel.SetDock(add,Dock.Bottom);content.Children.Add(add);
            var scroll=new ScrollViewer{Content=rows,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            content.Children.Add(scroll);Child=content;
            if(initial!=null)foreach(string path in initial.Where(p=>!String.IsNullOrWhiteSpace(p)))
                if(!paths.Contains(path,StringComparer.OrdinalIgnoreCase))paths.Add(path);
            AllowDrop=true;
            DragOver+=delegate(object sender,DragEventArgs e){
                e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Link:DragDropEffects.None;e.Handled=true;
            };
            Drop+=delegate(object sender,DragEventArgs e){
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];if(files==null)return;
                foreach(string file in files)if(Directory.Exists(file)){AddDirectory(file);if(single)break;}
                e.Handled=true;
            };
            Render();
        }

        internal void AddDirectory(string path)
        {
            if(!Path.IsPathRooted(path)||!Directory.Exists(path))return;
            string full=new DirectoryInfo(path).FullName;
            if(single)paths.Clear();
            if(paths.Contains(full,StringComparer.OrdinalIgnoreCase))return;
            paths.Add(full);Update();
        }
        internal void SetPrimary(string path)
        {
            int index=paths.IndexOf(path);
            if(index<=0)return;
            paths.RemoveAt(index);paths.Insert(0,path);Update();
        }
        internal void RemoveDirectory(string path){if(paths.Remove(path))Update();}

        void Browse()
        {
            using(var picker=new System.Windows.Forms.FolderBrowserDialog{ShowNewFolderButton=true}){
                if(Directory.Exists(Primary))picker.SelectedPath=Primary;
                if(picker.ShowDialog()==System.Windows.Forms.DialogResult.OK)AddDirectory(picker.SelectedPath);
            }
        }

        void Update(){Render();var changed=Changed;if(changed!=null)changed();}
        void Render()
        {
            rows.Children.Clear();
            foreach(string path in paths){
                var row=new DockPanel{Margin=new Thickness(10,5,8,5),LastChildFill=true};
                var remove=UiIcons.Button("close",()=>TextResources.Get("projectSidebar.newProjectDialog.text.alternativeD"));
                remove.Name="RemoveProjectSourceFolder";remove.Width=28;remove.Height=28;remove.Margin=new Thickness(6,0,0,0);
                remove.Click+=delegate{RemoveDirectory(path);};DockPanel.SetDock(remove,Dock.Right);row.Children.Add(remove);
                if(paths.Count>1){
                    if(path==Primary){
                        var main=LocalizedUi.Text(()=>TextResources.Get("workDirectories.primary"),12,AgentUi.Muted);
                        main.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(main,Dock.Right);row.Children.Add(main);
                    }else{
                        var makePrimary=LocalizedUi.Button(()=>TextResources.Get("workDirectories.setPrimary"));
                        makePrimary.Name="SetPrimaryWorkDirectory";makePrimary.Margin=new Thickness(7,0,0,0);
                        makePrimary.Click+=delegate{SetPrimary(path);};DockPanel.SetDock(makePrimary,Dock.Right);row.Children.Add(makePrimary);
                    }
                }
                var icon=UiIcons.Image("folder",AgentUi.Muted);icon.Width=17;icon.Height=17;icon.Margin=new Thickness(0,0,9,0);
                DockPanel.SetDock(icon,Dock.Left);row.Children.Add(icon);
                var folder=new StackPanel{VerticalAlignment=VerticalAlignment.Center,ToolTip=path};
                string leaf=Path.GetFileName(path.TrimEnd('\\','/'));
                var name=Ui.InlineText(String.IsNullOrEmpty(leaf)?path:leaf,13,AgentUi.Ink);
                name.TextTrimming=TextTrimming.CharacterEllipsis;folder.Children.Add(name);
                bool exists=Directory.Exists(path);
                var detail=LocalizedUi.InlineText(()=>exists?path:TextResources.Get("workDirectories.missing"),11,AgentUi.Muted);
                detail.TextTrimming=TextTrimming.CharacterEllipsis;folder.Children.Add(detail);row.Children.Add(folder);
                rows.Children.Add(row);
                rows.Children.Add(new Border{Background=AgentUi.Line,Height=1});
            }
        }
    }

    internal sealed class WorkConversationDirectoryDialog : Window
    {
        readonly ComboBox choices=new ComboBox{Name="SavedWorkDirectories",MinHeight=34};
        readonly WorkDirectoryList folders;
        string selected;
        internal string SelectedDirectory {get{return selected;}}
        internal bool WasEdited {get;private set;}

        internal WorkConversationDirectoryDialog(string title,string current,string pinned,IEnumerable<string> projectDirectories,bool unassigned,bool defaultEditor=false)
        {
            Func<string> heading=()=>defaultEditor?TextResources.Get("workSettingsPanel.changeDirectory.pickFolder"):TextResources.Get("workDirectories.title");
            LocalizedUi.Window(this,heading,520,440);
            Name=defaultEditor?"EditDefaultWorkDirectory":"EditWorkConversationDirectory";MinWidth=390;MinHeight=380;ShowInTaskbar=false;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            var panel=new StackPanel{Margin=new Thickness(18)};
            panel.Children.Add(LocalizedUi.Text(heading,20,AgentUi.Ink));
            if(!String.IsNullOrWhiteSpace(title))panel.Children.Add(Ui.Text(title,14,AgentUi.Muted));
            var available=(projectDirectories??Enumerable.Empty<string>()).ToArray();
            bool savedPin=!String.IsNullOrEmpty(pinned)&&!available.Contains(pinned,StringComparer.OrdinalIgnoreCase);
            if(!savedPin&&!String.IsNullOrEmpty(current)){
                var currentPath=Ui.Text(current,12,AgentUi.Muted);currentPath.Margin=new Thickness(0,6,0,10);panel.Children.Add(currentPath);
            }
            var note=Ui.Text("",12,AgentUi.Muted);
            folders=new WorkDirectoryList(savedPin?new[]{pinned}:null,true);
            folders.MaxHeight=122;
            folders.Changed+=delegate{WasEdited=true;};
            if(!unassigned){
                choices.ItemsSource=new[]{TextResources.Get("workDirectories.useDefault")}.Concat(available).ToArray();
                int index=Array.FindIndex(available,value=>String.Equals(value,pinned,StringComparison.OrdinalIgnoreCase));
                choices.SelectedIndex=index+1;
                LocalizedUi.Label(panel,()=>TextResources.Get("workDirectories.choose"),choices);
                choices.SelectionChanged+=delegate{WasEdited=true;if(folders.Primary.Length>0)folders.RemoveDirectory(folders.Primary);};
            }else{
                var useDefault=LocalizedUi.Button(()=>TextResources.Get("workDirectories.useDefault"));
                useDefault.Click+=delegate{WasEdited=true;if(folders.Primary.Length>0)folders.RemoveDirectory(folders.Primary);};
                useDefault.HorizontalAlignment=HorizontalAlignment.Left;panel.Children.Add(useDefault);
            }
            panel.Children.Add(folders);panel.Children.Add(note);
            var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
            var cancel=LocalizedUi.Button(()=>TextResources.Get("common.cancel"));cancel.IsCancel=true;cancel.Click+=delegate{Close();};
            var save=LocalizedUi.Button(()=>TextResources.Get("common.save"),true);save.Name="SaveWorkDirectory";
            save.Click+=delegate {
                selected=!WasEdited?pinned:folders.Primary.Length>0?folders.Primary:(!unassigned&&choices.SelectedIndex>0?available[choices.SelectedIndex-1]:null);
                if(selected!=null&&!Directory.Exists(selected)){LocalizedUi.Set(note,"Text",()=>TextResources.Get("workDirectories.missing"));return;}
                DialogResult=true;
            };
            actions.Children.Add(cancel);actions.Children.Add(save);panel.Children.Add(actions);
            DialogUi.Apply(this,Ui.Scroll(panel));
        }
    }
}
