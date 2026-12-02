using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dafeiyu
{
    internal sealed class PluginListPanel : Grid,IDisposable
    {
        readonly PetWindow pet;
        readonly PluginLibrary library;
        readonly StackPanel rows=new StackPanel();
        readonly Grid page=new Grid();
        readonly SkillAddOverlay overlay=new SkillAddOverlay();
        readonly TextBox search=Ui.Field();
        string draftRequest="";
        TextBlock overlayNotice;
        IInputElement returnFocus;
        readonly TextBlock notice=Ui.Text("",12,Ui.Muted);
        PluginPreview preview;
        CancellationTokenSource generation;
        InstalledPlugin editing;
        bool disposed;
        internal static string T(string key){switch(key){
            case "tab":return TextResources.Get("plugins.tab");
            case "add":return TextResources.Get("plugins.add");
            case "local":return TextResources.Get("plugins.local");
            case "create":return TextResources.Get("plugins.create");
            case "folder":return TextResources.Get("plugins.folder");
            case "zip":return TextResources.Get("plugins.zip");
            case "search":return TextResources.Get("plugins.search");
            case "manage":return TextResources.Get("plugins.manage");
            case "enabled":return TextResources.Get("plugins.enabled");
            case "disabled":return TextResources.Get("plugins.disabled");
            case "enable":return TextResources.Get("plugins.enable");
            case "empty":return TextResources.Get("plugins.empty");
            case "preview":return TextResources.Get("plugins.preview");
            case "install":return TextResources.Get("plugins.install");
            case "update":return TextResources.Get("plugins.update");
            case "cancel":return TextResources.Get("plugins.cancel");
            case "done":return TextResources.Get("plugins.done");
            case "remove":return TextResources.Get("plugins.remove");
            case "removeHint":return TextResources.Get("plugins.removeHint");
            case "source":return TextResources.Get("plugins.source");
            case "export":return TextResources.Get("plugins.export");
            case "scope":return TextResources.Get("plugins.scope");
            case "companionScope":return TextResources.Get("plugins.companionScope");
            case "permissions":return TextResources.Get("plugins.permissions");
            case "noPermissions":return TextResources.Get("plugins.noPermissions");
            case "previewOnly":return TextResources.Get("plugins.previewOnly");
            case "request":return TextResources.Get("plugins.request");
            case "model":return TextResources.Get("plugins.model");
            case "generate":return TextResources.Get("plugins.generate");
            case "generating":return TextResources.Get("plugins.generating");
            case "draftHint":return TextResources.Get("plugins.draftHint");
            case "files":return TextResources.Get("plugins.files");
            case "save":return TextResources.Get("plugins.save");
            case "footer":return TextResources.Get("plugins.footer");
            case "preview.placeholder":return TextResources.Get("plugins.preview.placeholder");
            case "version":return TextResources.Get("plugins.version");
            case "origin":return TextResources.Get("plugins.origin");
            case "bundled":return TextResources.Get("plugins.bundled");
            case "ai":return TextResources.Get("plugins.ai");
            case "localOrigin":return TextResources.Get("plugins.localOrigin");
            case "revise":return TextResources.Get("plugins.revise");
            case "installed":return TextResources.Get("plugins.installed");
            case "error":return TextResources.Get("plugins.error");
            case "run":return TextResources.Get("plugins.run");
            case "aiInput":return TextResources.Get("plugins.aiInput");
            default:throw new ArgumentException("Unknown plugin text key.");}}
        internal PluginListPanel(PetWindow pet,Grid overlayParent)
        {
            this.pet=pet;library=pet.Plugins;Name="PluginListPanel";
            page.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});page.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});page.RowDefinitions.Add(new RowDefinition());
            var toolbar=new DockPanel{Margin=new Thickness(0,0,0,16)};var add=Button("add",ShowAdd);add.Name="AddPlugin";add.Background=ThemeManager.ActionSurface;add.Foreground=Brushes.White;DockPanel.SetDock(add,Dock.Right);toolbar.Children.Add(add);
            search.Name="SearchPlugins";search.Width=240;search.MaxWidth=290;search.HorizontalAlignment=HorizontalAlignment.Left;search.ToolTip=T("search");search.Margin=new Thickness(0,0,12,0);search.TextChanged+=delegate{Refresh();};LocalizedUi.Automation(search,()=>T("search"));
            var searchBox=new Grid{HorizontalAlignment=HorizontalAlignment.Left};
            searchBox.Children.Add(search);
            var placeholder=LocalizedUi.Text(()=>T("search"),13,Ui.Muted);
            placeholder.Name="SearchPluginsPlaceholder";
            searchBox.Children.Add(placeholder);
            Ui.AlignFieldPlaceholder(searchBox,search,placeholder);
            toolbar.Children.Add(searchBox);page.SizeChanged+=delegate{search.Width=Math.Min(240,Math.Max(100,page.ActualWidth-120));};page.Children.Add(toolbar);
            notice.Margin=new Thickness(0,0,0,8);Grid.SetRow(notice,1);page.Children.Add(notice);var scroll=Ui.Scroll(rows);Grid.SetRow(scroll,2);page.Children.Add(scroll);Children.Add(page);Panel.SetZIndex(overlay,10);overlayParent.Children.Add(overlay);
            overlay.Closed+=Closed;library.Changed+=Refresh;Refresh();
        }
        internal static Button Button(string key,Action action,bool primary=false){var button=LocalizedUi.Button(()=>T(key),primary);button.Margin=new Thickness(5,0,0,0);button.Click+=delegate{action();};return button;}
        void Guard(Action action){try{action();}catch(Exception e){if(!(e is IOException||e is UnauthorizedAccessException||e is ArgumentException||e is InvalidOperationException||e is System.Net.Http.HttpRequestException))throw;notice.Text=T("error")+e.Message;if(overlay.IsOpen&&overlayNotice!=null){overlayNotice.Text=notice.Text;overlayNotice.Visibility=Visibility.Visible;}}}
        CheckBox EnableToggle(string id,bool initial,string label)
        {
            bool changing=false;CheckBox toggle=null;
            toggle=Ui.Toggle(label,initial,value=>{if(changing)return;Guard(()=>library.SetEnabled(id,value));changing=true;toggle.IsChecked=library.List().Any(p=>p.Id==id&&p.Enabled);changing=false;});return toggle;
        }
        internal void Refresh()
        {
            if(disposed)return;if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(Refresh));return;}
            Guard(delegate{
                rows.Children.Clear();var items=library.List().Where(p=>(p.Name+" "+p.Description).IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0).ToArray();
                foreach(var plugin in items){
                    var row=new Grid{MinHeight=80};row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(48)});row.ColumnDefinitions.Add(new ColumnDefinition());row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                    UIElement icon=ShellIcons.Image("mcp",Ui.Muted,22);if(plugin.Manifest!=null&&plugin.Manifest.DeskPet.composerCompanion!=null){var bitmap=new System.Windows.Media.Imaging.BitmapImage();using(var stream=File.OpenRead(PluginPackageReader.Reference(plugin.DirectoryPath,plugin.Manifest.DeskPet.composerCompanion.image))){bitmap.BeginInit();bitmap.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;bitmap.StreamSource=stream;bitmap.EndInit();}icon=new Image{Source=bitmap,Width=36,Height=40,Stretch=Stretch.Uniform};}row.Children.Add(new Border{Width=40,Height=40,CornerRadius=new CornerRadius(10),BorderBrush=Ui.Line,BorderThickness=new Thickness(1),Child=icon,VerticalAlignment=VerticalAlignment.Center});
                    var copy=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,12,0)};var title=Ui.Text(plugin.Name,16,Ui.PageInk);title.FontWeight=FontWeights.SemiBold;copy.Children.Add(title);copy.Children.Add(Ui.Text(plugin.Description,12,Ui.Muted));copy.Children.Add(Ui.Text(plugin.Error??T(plugin.Enabled?"enabled":"disabled"),12,Ui.Muted));Grid.SetColumn(copy,1);row.Children.Add(copy);
                    var toggle=EnableToggle(plugin.Id,plugin.Enabled,"");toggle.Name="PluginEnabled";toggle.Tag=plugin.Id;toggle.VerticalAlignment=VerticalAlignment.Center;toggle.Margin=new Thickness(0,0,12,0);LocalizedUi.Automation(toggle,()=>T("enable")+" "+plugin.Name);Grid.SetColumn(toggle,2);row.Children.Add(toggle);
                    var manage=Button("manage",()=>Manage(plugin.Id));manage.Name="ManagePlugin";manage.Tag=plugin.Id;manage.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(manage,3);row.Children.Add(manage);
                    rows.Children.Add(new Border{Name="InstalledPluginRow",Tag=plugin.Id,BorderBrush=ThemeManager.CardBorder,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(18),Padding=new Thickness(20),Margin=new Thickness(0,0,0,12),Child=row});
                }
                if(items.Length==0)rows.Children.Add(Ui.Text(T("empty"),14,Ui.Muted));
            });
        }
        void Open(string title,UIElement body,UIElement footer=null,double? compactWidth=null)
        {
            if(!overlay.IsOpen)returnFocus=System.Windows.Input.Keyboard.FocusedElement;
            page.IsEnabled=false;
            var content=new StackPanel();
            overlayNotice=Ui.Text("",12,Ui.Muted);
            overlayNotice.Visibility=Visibility.Collapsed;
            overlayNotice.Margin=new Thickness(0,0,0,10);
            content.Children.Add(overlayNotice);
            content.Children.Add(body);
            UIElement view=Ui.Scroll(content);
            if(footer!=null)
            {
                var layout=new Grid();
                layout.RowDefinitions.Add(new RowDefinition());
                layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                layout.Children.Add(view);
                Grid.SetRow(footer,1);
                layout.Children.Add(footer);
                view=layout;
            }
            overlay.Open(()=>title,()=>"",view,compactWidth);
        }
        void Closed(){page.IsEnabled=true;if(generation!=null){generation.Cancel();generation.Dispose();generation=null;}if(preview!=null){preview.Dispose();preview=null;}
            var focus=returnFocus as UIElement;returnFocus=null;
            if(focus==null||!focus.IsVisible||!focus.IsEnabled||!focus.Focus())search.Focus();
        }
        void ShowAdd()
        {
            var menu=ChatUi.Menu();foreach(var key in new[]{"local","create"}){string option=key;var item=new MenuItem{Header=T(option)};item.Click+=delegate{if(option=="local")Local();else Draft(null);};menu.Items.Add(item);}menu.PlacementTarget=this;menu.IsOpen=true;
        }
        void Local()
        {
            var folder=Button("folder",delegate{
                using(var picker=new System.Windows.Forms.FolderBrowserDialog())
                    if(picker.ShowDialog()==System.Windows.Forms.DialogResult.OK)Prepare(picker.SelectedPath);
            });
            var zip=Button("zip",delegate{
                var picker=new Microsoft.Win32.OpenFileDialog{Filter="ZIP|*.zip"};
                if(picker.ShowDialog()==true)Prepare(picker.FileName);
            });
            var choices=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Left};
            foreach(var choice in new[]{folder,zip}){
                choice.Margin=new Thickness(0,0,8,6);
                choices.Children.Add(choice);
            }
            Open(T("local"),choices,compactWidth:420);
        }
        internal void Prepare(string source){Guard(delegate{if(preview!=null)preview.Dispose();preview=new PluginPackageReader().Prepare(source,CancellationToken.None);editing=null;Preview("local");});}
        internal bool TryPreviewWorkDraft(PluginPreview draft)
        {
            if(disposed||overlay.IsOpen||generation!=null||library.Find(draft.Manifest.name)!=null)return false;
            preview=draft;editing=null;
            try{Preview("ai",true);return true;}
            catch{
                if(overlay.IsOpen)overlay.Close();
                preview=null;page.IsEnabled=true;
                throw;
            }
        }
        internal void Preview(string origin,bool newPluginOnly=false)
        {
            var body=Describe(preview.Manifest,preview.DirectoryPath);body.Children.Add(SourceFiles(preview.DirectoryPath,preview.Files));
            var prior=library.Find(preview.Manifest.name);
            if(newPluginOnly&&prior!=null)throw new InvalidOperationException("A plugin with this ID is already installed. Use a new plugin ID.");
            if(prior!=null){
                body.Children.Add(Ui.Text(T("version")+"  "+prior.Version+" → "+preview.Manifest.version,13,Ui.PageInk));
                if(prior.Manifest!=null){
                    var snapshot=PluginPackageReader.Inspect(prior.DirectoryPath);
                    string[] changes=preview.ChangesFrom(snapshot);
                    if(changes.Length>0)body.Children.Add(Ui.Text(String.Join("\n",changes),12,Ui.PageInk));
                    body.Children.Add(new Expander{Header=T("installed"),Content=Describe(prior.Manifest,prior.DirectoryPath)});
                }
            }
            body.Children.Add(Button("export",()=>Guard(delegate{var picker=new Microsoft.Win32.SaveFileDialog{Filter="ZIP|*.zip",FileName=preview.Manifest.name+".zip"};if(picker.ShowDialog()==true)PluginLibrary.ExportDirectory(preview.DirectoryPath,picker.FileName);})));
            if(origin=="ai"&&!newPluginOnly)body.Children.Add(Button("generate",()=>Draft(editing)));
            var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,20,0,0)};buttons.Children.Add(Button("cancel",()=>overlay.Close()));
            var install=Button(prior!=null?"update":"install",()=>Guard(delegate{
                var current=library.Find(preview.Manifest.name);
                string generation=current==null?null:current.Generation;
                if(generation!=(prior==null?null:prior.Generation)||editing!=null&&generation!=editing.Generation)
                    throw new InvalidOperationException("The selected plugin changed. Preview it again.");
                if(newPluginOnly)library.InstallNewDraft(preview);else library.Install(preview,origin);
                overlay.Close();notice.Text=T("installed");}));install.Name="ConfirmPluginInstall";buttons.Children.Add(install);body.Children.Add(buttons);Open(T("preview"),body);
        }
        static Expander SourceFiles(string directory,IEnumerable<string> files,bool expanded=false)
        {
            var contents=new StackPanel{Margin=new Thickness(16,6,0,0)};
            foreach(string relative in files){
                var text=Ui.Field(Path.GetExtension(relative).Equals(".png",StringComparison.OrdinalIgnoreCase)?relative:File.ReadAllText(PluginPackageReader.Reference(directory,relative)),true);
                text.IsReadOnly=true;
                text.MaxHeight=240;
                contents.Children.Add(new Expander{Header=relative,Content=text,Margin=new Thickness(0,0,0,5)});
            }
            return new Expander{Header=T("files"),Content=contents,IsExpanded=expanded};
        }
        static Border Footer(UIElement actions)
        {return new Border{Child=actions,BorderBrush=ThemeManager.CardBorder,BorderThickness=new Thickness(0,1,0,0),Margin=new Thickness(0,12,0,0),Padding=new Thickness(0,10,0,0)};}
        static StackPanel Describe(PluginManifest manifest,string directory)
        {
            var body=new StackPanel();body.Children.Add(Ui.Text(manifest.DeskPet.displayName,18,Ui.PageInk));body.Children.Add(Ui.Text(manifest.description,13,Ui.Muted));
            if(manifest.DeskPet.composerCompanion!=null){body.Children.Add(ComposerCompanionSlot.Preview(PluginPackageReader.Reference(directory,manifest.DeskPet.composerCompanion.image)));body.Children.Add(Ui.Text(T("previewOnly"),12,Ui.Muted));}
            var actions=manifest.DeskPet.actions??new PluginAction[0];body.Children.Add(Ui.Text(T("scope")+"  "+String.Join(", ",(manifest.DeskPet.composerCompanion!=null?new[]{T("companionScope")}:new string[0]).Concat(actions.Select(a=>a.title))),13,Ui.PageInk));
            foreach(var action in actions){var preset=Ui.Field(File.ReadAllText(PluginPackageReader.Reference(directory,action.preset)),true);preset.IsReadOnly=true;preset.MaxHeight=180;body.Children.Add(new Expander{Header=action.title+" · "+action.input,Content=preset});}
            var tools=actions.SelectMany(a=>a.tools??new string[0]).Distinct().ToArray();body.Children.Add(Ui.Text(T("permissions")+"  "+(tools.Length==0?T("noPermissions"):String.Join(", ",tools)),12,Ui.Muted));return body;
        }
        void Manage(string id)
        {
            Guard(delegate{var plugin=library.List().First(p=>p.Id==id);var body=plugin.Manifest==null?new StackPanel():Describe(plugin.Manifest,plugin.DirectoryPath);if(plugin.Manifest!=null)body.Children.RemoveAt(0);if(plugin.Error!=null)body.Children.Add(Ui.Text(plugin.Error,13,Ui.Muted));
                var enabled=EnableToggle(id,plugin.Enabled,T("enable"));enabled.Name="PluginDetailEnabled";enabled.Margin=new Thickness(0,18,0,18);body.Children.Add(enabled);
                body.Children.Add(Ui.Text(T("version")+"  "+plugin.Version+"\n"+T("origin")+"  "+T(plugin.Origin=="bundled"?"bundled":plugin.Origin=="ai"?"ai":"localOrigin"),12,Ui.Muted));
                var settings=new Dictionary<string,Func<string>>();foreach(var definition in plugin.Manifest==null?new PluginSetting[0]:plugin.Manifest.DeskPet.settings??new PluginSetting[0]){
                    body.Children.Add(Ui.Text(definition.title??definition.id,12,Ui.Muted));string value=plugin.Settings[definition.id];
                    if(definition.type=="toggle"){var field=Ui.Toggle("",value=="true",v=>{});body.Children.Add(field);settings[definition.id]=()=>field.IsChecked==true?"true":"false";}
                    else if(definition.type=="select"){var field=new ComboBox{ItemsSource=definition.options,SelectedItem=value};body.Children.Add(field);settings[definition.id]=()=>field.SelectedItem as string;}
                    else{var field=Ui.Field(value);body.Children.Add(field);settings[definition.id]=()=>field.Text;}
                }
                if(settings.Count>0)body.Children.Add(Button("save",()=>Guard(()=>library.SaveSettings(id,settings.ToDictionary(p=>p.Key,p=>p.Value())))));
                var buttons=new WrapPanel{Margin=new Thickness(0,0,12,0)};
                buttons.Children.Add(Button("source",()=>Guard(delegate{
                    using(var source=new PluginPackageReader().Prepare(plugin.DirectoryPath,CancellationToken.None))
                        Open(T("source"),SourceFiles(source.DirectoryPath,source.Files,true),compactWidth:620);
                })));
                buttons.Children.Add(Button("export",()=>Guard(delegate{var picker=new Microsoft.Win32.SaveFileDialog{Filter="ZIP|*.zip",FileName=plugin.Id+".zip"};if(picker.ShowDialog()==true)library.Export(id,picker.FileName);})));buttons.Children.Add(Button("update",Local));if(plugin.Manifest!=null)buttons.Children.Add(Button("revise",()=>Guard(()=>Draft(plugin))));
                buttons.Children.Add(Button("remove",delegate{var confirmation=new StackPanel();confirmation.Children.Add(Ui.Text(T("removeHint"),14,Ui.PageInk));confirmation.Children.Add(Button("cancel",()=>Manage(id)));confirmation.Children.Add(Button("remove",()=>Guard(delegate{library.Remove(id);overlay.Close();})));Open(T("remove"),confirmation);}));
                foreach(Button button in buttons.Children)button.Margin=new Thickness(0,0,6,6);

                var actions=new Grid();
                actions.ColumnDefinitions.Add(new ColumnDefinition());
                actions.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                actions.Children.Add(buttons);
                var done=Button("done",()=>overlay.Close(),true);
                done.MinWidth=84;
                done.Margin=new Thickness(0,0,0,6);
                done.VerticalAlignment=VerticalAlignment.Bottom;
                Grid.SetColumn(done,1);
                actions.Children.Add(done);
                Open(plugin.Name,body,Footer(actions));
            });
        }
        internal void Draft(InstalledPlugin selected)
        {
            editing=selected;
            var body=new StackPanel();
            body.Children.Add(Ui.Text(T("request"),14,Ui.PageInk));
            var request=Ui.Field(draftRequest,true);
            request.MinHeight=120;
            request.Margin=new Thickness(0,6,0,12);
            request.Name="PluginDraftRequest";
            body.Children.Add(request);
            request.TextChanged+=delegate{draftRequest=request.Text;};
            if(selected!=null){
                body.Children.Add(Ui.Text(T("aiInput"),12,Ui.Muted));
                using(var source=new PluginPackageReader().Prepare(selected.DirectoryPath,CancellationToken.None)){
                    var files=SourceFiles(source.DirectoryPath,source.Files.Where(f=>!f.EndsWith(".png",StringComparison.OrdinalIgnoreCase)));
                    files.Margin=new Thickness(0,6,0,12);
                    body.Children.Add(files);
                }
            }
            body.Children.Add(Ui.Text(T("model"),12,Ui.Muted));
            var choices=ScheduledTaskAi.Models(pet.Settings).ToArray();
            var model=new ComboBox{ItemsSource=choices,SelectedIndex=0,Margin=new Thickness(0,6,0,12)};
            body.Children.Add(model);
            var state=Ui.Text(T("draftHint"),12,Ui.Muted);
            body.Children.Add(state);
            var generate=LocalizedUi.Button(()=>T("generate"),true);
            generate.Name="GeneratePlugin";
            generate.Click+=async delegate{
                if(generation!=null)return;var cancellation=new CancellationTokenSource();generation=cancellation;generate.IsEnabled=false;state.Text=T("generating");
                try{var choice=model.SelectedItem as ScheduledModelChoice;var connection=pet.Settings.Text.Copy();if(choice!=null&&!String.IsNullOrEmpty(choice.ProviderId)){var provider=pet.Settings.TextProviders.First(p=>p.Id==choice.ProviderId);connection=provider.Connection.Copy();connection.Model=choice.Model;provider.ApplyModelCapabilities(connection);}ApiClient.ValidateConnection(connection,ApiClient.ChatPath(connection));
                    var result=await new PluginDraftService(new ApiClient()).GenerateAsync(request.Text,connection,cancellation.Token,selected);if(disposed||cancellation.IsCancellationRequested){result.Dispose();return;}
                    if(selected==null&&library.Find(result.Manifest.name)!=null){
                        result.Dispose();
                        throw new InvalidOperationException("A plugin with this ID is already installed. Generate a new draft.");
                    }
                    if(preview!=null)preview.Dispose();preview=result;Preview("ai");
                }catch(OperationCanceledException){state.Text=T("draftHint");}catch(Exception e){state.Text=T("error")+e.Message;}finally{generate.IsEnabled=true;if(generation==cancellation){generation=null;cancellation.Dispose();}}
            };
            var cancel=Button("cancel",()=>overlay.Close());
            var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            cancel.Margin=new Thickness(0,0,8,6);
            generate.Margin=new Thickness(0,0,0,6);
            actions.Children.Add(cancel);
            actions.Children.Add(generate);
            Open(T(selected==null?"create":"revise"),body,Footer(actions),620);
        }
        public void Dispose(){disposed=true;library.Changed-=Refresh;overlay.Close();Closed();}
    }
}
