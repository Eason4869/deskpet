using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dafeiyu
{
    internal sealed class SkillDiscoveryPanel : UserControl, IDisposable
    {
        sealed class Result
        {
            internal string SourceId;
            internal SkillRepositorySnapshot Snapshot;
            internal RepositorySkill Skill;
            internal bool FromZip;
        }

        static readonly string[] presetRepositories={"ComposioHQ/awesome-claude-skills","JimLiu/baoyu-skills","cexll/myclaude","anthropics/skills"};
        readonly ManagedSkillLibrary library;
        readonly SkillRepositoryCatalog catalog;
        readonly SkillRepositoryClient client;
        readonly Dictionary<string,string> errors=new Dictionary<string,string>();
        readonly StackPanel repositoryControls=new StackPanel(),zipPicker=new StackPanel(),preview=new StackPanel();
        readonly TextBox search=Ui.Field(),repository=Ui.Field(),branch=Ui.Field();
        readonly TextBox proxyAddress=Ui.Field();
        readonly TextBlock status=Ui.Text("",12,Ui.Muted),count=Ui.Text("",12,Ui.Muted),empty=Ui.Text("",12,Ui.Muted);
        readonly ComboBox sourcePicker=new ComboBox();
        readonly CheckBox proxyToggle;
        readonly ListBox results=new ListBox();
        readonly Button refresh,cancel,more,closeArchive;
        readonly Border customCard,previewPane;
        readonly Expander sourceManager;
        readonly Grid panes=new Grid();
        SkillRepositorySource activeSource;
        SkillRepositorySnapshot snapshot;
        SkillArchive archive;
        Result selected;
        CancellationTokenSource running;
        bool archiveMode,changingSources,changingResults,disposed;
        int shown=40;
        internal bool IsBusy {get{return running!=null;}}

        internal SkillDiscoveryPanel(ManagedSkillLibrary library,SkillRepositoryCatalog catalog,SkillRepositoryClient client)
        {
            this.library=library;
            this.catalog=catalog;
            this.client=client;
            Name="SkillDiscoveryPanel";
            Background=ThemeManager.Surface;
            Foreground=Ui.PageInk;
            var body=new StackPanel();

            repositoryControls.Children.Add(FieldLabel(()=>TextResources.Get("skillDiscoveryPanel.sourceLabel"),sourcePicker));
            var sourceRow=new Grid{Margin=new Thickness(0,0,0,10)};
            sourceRow.ColumnDefinitions.Add(new ColumnDefinition());
            sourceRow.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            sourceRow.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            sourceRow.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            sourceRow.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            sourcePicker.Name="SkillRepositorySource";
            sourcePicker.MinHeight=36;
            sourcePicker.SelectionChanged+=SourceChanged;
            sourceRow.Children.Add(sourcePicker);
            var proxySettings=new SkillRepositoryCatalog.ProxySettings{Address=ProxyConfiguration.DefaultAddress};
            Local(()=>proxySettings=catalog.Proxy);
            proxyToggle=Ui.Toggle(()=>TextResources.Get("skillDiscoveryPanel.useProxy"),proxySettings.UseProxy,ChangeProxy);
            proxyToggle.Name="UseSkillRepositoryProxy";
            proxyToggle.Margin=new Thickness(0,0,8,0);
            proxyToggle.VerticalAlignment=VerticalAlignment.Center;
            proxyAddress.Name="SkillRepositoryProxyAddress";
            proxyAddress.Text=proxySettings.Address;
            proxyAddress.MinHeight=36;
            proxyAddress.Width=190;
            proxyAddress.Padding=new Thickness(10,0,10,0);
            proxyAddress.MaxLength=2048;
            LocalizedUi.Automation(proxyAddress,()=>TextResources.Get("gitHubApp.management.pushProxyAddress"));
            proxyAddress.LostKeyboardFocus+=delegate{if(proxyToggle.IsChecked==true)Local(()=>catalog.SetProxy(true,proxyAddress.Text));};
            var proxyGroup=new DockPanel{Margin=new Thickness(10,0,0,0)};
            DockPanel.SetDock(proxyToggle,Dock.Left);
            proxyGroup.Children.Add(proxyToggle);
            proxyGroup.Children.Add(proxyAddress);
            Grid.SetColumn(proxyGroup,1);
            sourceRow.Children.Add(proxyGroup);
            ShowProxyState(proxySettings.UseProxy);
            refresh=Button(()=>TextResources.Get("skillDiscoveryPanel.renderSources.text.alternativeB"),"RefreshSkillRepositories",RefreshSource);
            refresh.Margin=new Thickness(8,0,0,0);
            Grid.SetColumn(refresh,2);
            sourceRow.Children.Add(refresh);
            sourceRow.SizeChanged+=delegate(object sender,SizeChangedEventArgs args)
            {
                bool stacked=args.NewSize.Width<615;
                if(stacked==(Grid.GetRow(proxyGroup)==1))return;
                Grid.SetColumnSpan(sourcePicker,stacked?2:1);
                Grid.SetRow(proxyGroup,stacked?1:0);
                Grid.SetColumn(proxyGroup,stacked?0:1);
                Grid.SetColumnSpan(proxyGroup,stacked?3:1);
                proxyGroup.Margin=stacked?new Thickness(0,8,0,0):new Thickness(10,0,0,0);
                proxyAddress.Width=stacked?Double.NaN:190;
            };
            repositoryControls.Children.Add(sourceRow);

            repository.Name="SkillRepositoryInput";
            branch.Name="SkillRepositoryBranch";
            LocalizedUi.Set(repository,"ToolTip",()=>TextResources.Get("skillDiscoveryPanel.skillDiscoveryPanel.repositoryToolTip"));
            customCard=new Border{Child=BuildCustomForm(),Padding=new Thickness(12),Margin=new Thickness(0,0,0,10),CornerRadius=new CornerRadius(9),
                BorderBrush=ThemeManager.CardBorder,BorderThickness=new Thickness(1),Background=ThemeManager.CardSurface};
            repositoryControls.Children.Add(customCard);
            body.Children.Add(repositoryControls);

            zipPicker.Margin=new Thickness(0,0,0,10);
            zipPicker.Children.Add(LocalizedUi.Text(()=>TextResources.Get("skillDiscoveryPanel.skillDiscoveryPanel.text.alternativeF"),12,Ui.Muted));
            zipPicker.Children.Add(Button(()=>TextResources.Get("skillDiscoveryPanel.skillDiscoveryPanel.text.alternativeG"),"ChooseSkillZip",ChooseZip));
            closeArchive=Button(()=>TextResources.Get("skillDiscoveryPanel.renderResults.text.alternativeI"),"CloseSkillArchive",CloseArchive);
            zipPicker.Children.Add(closeArchive);
            body.Children.Add(zipPicker);

            search.Name="SkillDiscoverySearch";
            LocalizedUi.Set(search,"ToolTip",()=>TextResources.Get("skillDiscoveryPanel.skillDiscoveryPanel.searchToolTip"));
            body.Children.Add(FieldLabel(()=>TextResources.Get("skillDiscoveryPanel.searchLabel"),search));
            search.TextChanged+=delegate{shown=40;RenderResults();};
            body.Children.Add(search);
            var statusRow=new Grid{Margin=new Thickness(0,8,0,6)};
            statusRow.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            statusRow.ColumnDefinitions.Add(new ColumnDefinition());
            count.Name="SkillDiscoveryCount";
            count.VerticalAlignment=VerticalAlignment.Center;
            statusRow.Children.Add(count);
            status.Name="SkillDiscoveryStatus";
            status.Margin=new Thickness(8,0,0,0);
            status.TextAlignment=TextAlignment.Right;
            status.VerticalAlignment=VerticalAlignment.Center;
            Grid.SetColumn(status,1);
            statusRow.Children.Add(status);
            body.Children.Add(statusRow);
            cancel=Button(()=>TextResources.Get("common.cancel"),"CancelSkillDiscovery",CancelWork);
            body.Children.Add(cancel);

            var resultPane=new StackPanel{Margin=new Thickness(7)};
            results.Name="SkillDiscoveryResults";
            results.MaxHeight=400;
            results.BorderThickness=new Thickness(0);
            results.Background=Brushes.Transparent;
            results.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            results.ItemContainerStyle=ResultItemStyle();
            ScrollViewer.SetHorizontalScrollBarVisibility(results,ScrollBarVisibility.Disabled);
            VirtualizingPanel.SetIsVirtualizing(results,false);
            results.SelectionChanged+=ResultChanged;
            resultPane.Children.Add(results);
            empty.Margin=new Thickness(7,4,7,4);
            resultPane.Children.Add(empty);
            more=Button(()=>TextResources.Get("skillDiscoveryPanel.renderResults.text.alternativeH"),"MoreDiscoveredSkills",delegate{shown+=40;RenderResults();});
            more.Margin=new Thickness(4,6,4,2);
            resultPane.Children.Add(more);
            panes.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            panes.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
            panes.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            panes.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            panes.Children.Add(resultPane);
            previewPane=new Border{Name="SkillDiscoveryDetail",Child=preview,Padding=new Thickness(15,12,15,10),BorderBrush=ThemeManager.CardBorder,BorderThickness=new Thickness(1,0,0,0)};
            Grid.SetColumn(previewPane,1);
            panes.Children.Add(previewPane);
            panes.SizeChanged+=PaneSizeChanged;
            body.Children.Add(new Border{Child=panes,Background=ThemeManager.CardSurface,BorderBrush=ThemeManager.CardBorder,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10)});

            sourceManager=new Expander{Name="SkillRepositoryManager",Foreground=Ui.PageInk,Margin=new Thickness(0,10,0,0)};
            LocalizedUi.Set(sourceManager,"Header",()=>TextResources.Get("skillDiscoveryPanel.manageSource"));
            body.Children.Add(sourceManager);
            Content=Ui.Scroll(body);

            library.Changed+=LibraryChanged;
            UpdateBusyControls();
            Reload();
            if(activeSource!=null)SetSourceStatus();
        }

        void ShowProxyState(bool enabled)
        {
            proxyAddress.IsEnabled=enabled;
            proxyAddress.Background=enabled?ThemeManager.CardSurface:ThemeManager.SelectedSurface;
            proxyAddress.Opacity=enabled?1:0.60;
        }

        void ChangeProxy(bool enabled)
        {
            ShowProxyState(enabled);
            Local(delegate
            {
                if(!enabled)proxyAddress.Text=catalog.Proxy.Address;
                catalog.SetProxy(enabled,proxyAddress.Text);
            });
        }

        async Task<T> UseRepositoryClient<T>(Func<SkillRepositoryClient,Task<T>> operation)
        {
            using(var proxy=proxyToggle.IsChecked==true?SkillRepositoryClient.WithProxy(proxyAddress.Text):null)
            {
                if(proxy!=null)catalog.SetProxy(true,proxyAddress.Text);
                return await operation(proxy??client);
            }
        }

        Grid BuildCustomForm()
        {
            var repoField=new StackPanel();
            repoField.Children.Add(FieldLabel(()=>TextResources.Get("skillDiscoveryPanel.skillDiscoveryPanel.text.alternativeB"),repository));
            repoField.Children.Add(repository);
            var branchField=new StackPanel();
            branchField.Children.Add(FieldLabel(()=>TextResources.Get("skillDiscoveryPanel.skillDiscoveryPanel.text.alternativeC"),branch));
            branchField.Children.Add(branch);
            var use=Button(()=>TextResources.Get("skillDiscoveryPanel.useSource"),"AddSkillRepository",AddRepository,true);
            use.VerticalAlignment=VerticalAlignment.Bottom;
            var form=new Grid();
            form.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
            form.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            form.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            foreach(var control in new FrameworkElement[]{repoField,branchField,use})
            {
                form.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                Grid.SetColumn(control,form.Children.Count);
                form.Children.Add(control);
            }
            branchField.Margin=new Thickness(8,0,8,0);
            use.Margin=new Thickness(0,0,0,1);
            form.SizeChanged+=delegate(object sender,SizeChangedEventArgs args)
            {
                bool stacked=args.NewSize.Width<570;
                if(stacked==(Grid.GetRow(use)==2))return;
                foreach(FrameworkElement child in form.Children)
                {
                    int index=form.Children.IndexOf(child);
                    Grid.SetColumn(child,stacked?0:index);
                    Grid.SetColumnSpan(child,stacked?3:1);
                    Grid.SetRow(child,stacked?index:0);
                }
                branchField.Margin=stacked?new Thickness(0,8,0,8):new Thickness(8,0,8,0);
            };
            return form;
        }

        void PaneSizeChanged(object sender,SizeChangedEventArgs e)
        {
            bool stacked=e.NewSize.Width<570;
            if(stacked==(Grid.GetRow(previewPane)==1))return;
            panes.ColumnDefinitions[1].Width=stacked?new GridLength(0):new GridLength(2,GridUnitType.Star);
            Grid.SetColumn(previewPane,stacked?0:1);
            Grid.SetRow(previewPane,stacked?1:0);
            previewPane.BorderThickness=stacked?new Thickness(0,1,0,0):new Thickness(1,0,0,0);
            results.MaxHeight=stacked?146:400;
        }

        static Style ResultItemStyle()
        {
            var surface=new FrameworkElementFactory(typeof(Border));
            surface.SetValue(Border.CornerRadiusProperty,new CornerRadius(7));
            surface.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
            surface.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
            surface.SetValue(Border.BorderThicknessProperty,new Thickness(1));
            var content=new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.MarginProperty,new Thickness(9,5,9,5));
            surface.AppendChild(content);
            var style=new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(Control.TemplateProperty,new ControlTemplate(typeof(ListBoxItem)){VisualTree=surface}));
            style.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderBrushProperty,Brushes.Transparent));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty,System.Windows.Input.Cursors.Hand));
            style.Triggers.Add(new Trigger{Property=UIElement.IsMouseOverProperty,Value=true,Setters={new Setter(Control.BackgroundProperty,ThemeManager.SelectedSurface)}});
            style.Triggers.Add(new Trigger{Property=ListBoxItem.IsSelectedProperty,Value=true,Setters={new Setter(Control.BackgroundProperty,ThemeManager.SelectedSurface)}});
            style.Triggers.Add(new Trigger{Property=UIElement.IsKeyboardFocusedProperty,Value=true,Setters={new Setter(Control.BorderBrushProperty,Ui.Blue)}});
            return style;
        }

        static Button Button(Func<string> text,string name,Action action,bool primary=false)
        {
            var button=Ui.Button(text,primary);
            button.Name=name;
            button.Margin=new Thickness(0,0,8,6);
            button.HorizontalAlignment=HorizontalAlignment.Left;
            button.FontSize=12;
            LocalizedUi.Automation(button,text);
            button.Click+=delegate{action();};
            return button;
        }

        static Label FieldLabel(Func<string> text,Control target)
        {
            var label=new Label{Target=target,Foreground=Ui.PageInk,FontSize=12,FontWeight=FontWeights.SemiBold,Padding=new Thickness(0,0,0,5)};
            LocalizedUi.Set(label,"Content",text);
            AutomationProperties.SetLabeledBy(target,label);
            return label;
        }

        void SetStatus(string message){if(!disposed)status.Text=message;}
        static bool Expected(Exception e){return e is IOException||e is UnauthorizedAccessException||e is InvalidOperationException||e is ArgumentException||e is NotSupportedException||e is System.Security.SecurityException;}
        void Local(Action action){try{action();}catch(Exception e){if(!Expected(e))throw;SetStatus(e.Message);}}
        internal void CancelWork(){if(running!=null)running.Cancel();}

        internal void SetMode(bool zip)
        {
            if(IsBusy)return;
            archiveMode=zip;
            selected=null;
            if(!zip&&archive!=null){archive.Dispose();archive=null;}
            search.Text="";
            RenderSourceManager();
            UpdateBusyControls();
            RenderResults();
            SetSourceStatus();
        }

        void Reload(string selectedKey=null)
        {
            Local(delegate
            {
                var choices=catalog.Sources.ToList();
                string activeKey=selectedKey??SourceKey(activeSource);
                bool keepCustom=selectedKey==null&&IsCustom;
                foreach(string preset in presetRepositories)
                    if(!choices.Any(source=>String.IsNullOrEmpty(source.Branch)&&String.Equals(source.Repository,preset,StringComparison.OrdinalIgnoreCase)))
                        choices.Add(new SkillRepositorySource{Repository=preset,Enabled=true});
                activeSource=choices.FirstOrDefault(source=>SourceKey(source)==activeKey)
                    ??choices.FirstOrDefault(source=>source.Enabled)??choices[0];

                changingSources=true;
                try
                {
                    sourcePicker.Items.Clear();
                    foreach(var choice in choices)
                        sourcePicker.Items.Add(new ComboBoxItem{Content=SourceLabel(choice),Tag=choice});
                    var custom=LocalizedUi.With(new ComboBoxItem(),"Content",()=>TextResources.Get("skillDiscoveryPanel.customSource"));
                    sourcePicker.Items.Add(custom);
                    sourcePicker.SelectedItem=keepCustom?custom:sourcePicker.Items.Cast<ComboBoxItem>().First(item=>ReferenceEquals(item.Tag,activeSource));
                }
                finally{changingSources=false;}
                UpdateSourceDisplay();
            });
        }

        static string SourceKey(SkillRepositorySource source){return source==null?null:source.Id??source.Repository;}
        static string SourceLabel(SkillRepositorySource source)
        {
            if(!String.IsNullOrEmpty(source.Branch))return source.Repository+" · "+source.Branch;
            return source.Repository;
        }

        bool IsCustom
        {
            get
            {
                var choice=sourcePicker.SelectedItem as ComboBoxItem;
                return choice!=null&&choice.Tag==null;
            }
        }

        void SourceChanged(object sender,SelectionChangedEventArgs args)
        {
            if(changingSources||disposed||args.OriginalSource!=sourcePicker)return;
            var choice=sourcePicker.SelectedItem as ComboBoxItem;
            if(choice!=null&&choice.Tag!=null)
            {
                activeSource=(SkillRepositorySource)choice.Tag;
                selected=null;
                shown=40;
            }
            sourceManager.IsExpanded=false;
            UpdateSourceDisplay();
            SetSourceStatus();
        }

        void UpdateSourceDisplay()
        {
            snapshot=null;
            if(activeSource!=null&&activeSource.Id!=null)
            {
                try{snapshot=catalog.ReadSnapshot(activeSource.Id);}
                catch(Exception e)
                {
                    if(!Expected(e))throw;
                    errors[activeSource.Id]=TextResources.Format("skillDiscoveryPanel.reload.idEMessage",e.Message);
                }
            }
            RenderSourceManager();
            UpdateBusyControls();
            RenderResults();
        }

        void SetSourceStatus()
        {
            string error;
            SetStatus(!archiveMode&&!IsCustom&&activeSource!=null&&activeSource.Id!=null&&errors.TryGetValue(activeSource.Id,out error)?error:"");
        }

        void RenderSourceManager()
        {
            sourceManager.Content=null;
            var source=activeSource;
            if(source==null||source.Id==null||archiveMode||IsCustom)return;
            var block=new StackPanel{Margin=new Thickness(0,8,0,0)};
            var toggle=Ui.Toggle("",source.Enabled,enabled=>Local(delegate
            {
                catalog.SetEnabled(source.Id,enabled);
                Reload();
            }));
            toggle.Name="SkillRepositoryEnabled";
            toggle.Tag=source.Id;
            LocalizedUi.Set(toggle,"ToolTip",()=>TextResources.Format("skillDiscoveryPanel.renderSources.toolTipSourceRepository",source.Repository));
            LocalizedUi.Automation(toggle,()=>TextResources.Format("skillDiscoveryPanel.renderSources.automationAutomationPropertiesSetName",source.Repository));
            block.Children.Add(toggle);
            string details=snapshot==null?TextResources.Get("skillDiscoveryPanel.renderSources.detailsSnapshotNull.alternativeA")+
                (String.IsNullOrEmpty(source.Branch)?TextResources.Get("skillDiscoveryPanel.renderSources.detailsSnapshotNull.alternativeB"):source.Branch)
                :TextResources.Format("skillDiscoveryPanel.renderSources.detailsSnapshotNull",snapshot.Branch,snapshot.Skills.Count);
            DateTime scanned;
            if(snapshot!=null&&DateTime.TryParse(snapshot.ScannedUtc,null,System.Globalization.DateTimeStyles.RoundtripKind,out scanned))
                details+=TextResources.Format("skillDiscoveryPanel.renderSources.detailsScannedToLocalTime",scanned.ToLocalTime().ToString("MM-dd HH:mm"));
            if(snapshot!=null&&snapshot.InvalidCount>0)
                details+=TextResources.Format("skillDiscoveryPanel.renderSources.detailsSnapshotInvalidCount",snapshot.InvalidCount);
            block.Children.Add(Ui.Text(details,11,Ui.Muted));

            var edit=Ui.Field(source.Branch??"");
            edit.Name="EditSkillRepositoryBranch";
            edit.Tag=source.Id;
            LocalizedUi.Set(edit,"ToolTip",()=>TextResources.Get("skillDiscoveryPanel.renderSources.editToolTip"));
            LocalizedUi.Automation(edit,()=>TextResources.Format("skillDiscoveryPanel.renderSources.automationAutomationPropertiesSetName.alternativeA",source.Repository));
            edit.Margin=new Thickness(0,6,0,6);
            block.Children.Add(edit);
            var actions=new WrapPanel();
            actions.Children.Add(Button(()=>TextResources.Get("skillDiscoveryPanel.renderSources.text.alternativeA"),"SaveSkillRepositoryBranch",()=>Local(delegate
            {
                catalog.SetBranch(source.Id,edit.Text);
                errors.Remove(source.Id);
                Reload();
                SetStatus(TextResources.Get("skillDiscoveryPanel.renderSources.setStatus"));
            })));
            actions.Children.Add(Button(()=>TextResources.Get("skillDiscoveryPanel.renderSources.text.alternativeC"),"RemoveSkillRepository",()=>Local(delegate
            {
                catalog.Remove(source.Id);
                errors.Remove(source.Id);
                sourceManager.IsExpanded=false;
                Reload();
                SetStatus(TextResources.Get("skillDiscoveryPanel.renderSources.setStatus.alternativeA"));
            })));
            block.Children.Add(actions);
            sourceManager.Content=block;
        }

        void AddRepository()
        {
            if(IsBusy||!IsCustom)return;
            Local(delegate
            {
                var source=catalog.Add(repository.Text,branch.Text);
                repository.Clear();
                branch.Clear();
                Refresh(source);
            });
        }

        void RefreshSource()
        {
            if(IsBusy||archiveMode||IsCustom||activeSource==null)return;
            Local(delegate{Refresh(activeSource.Id==null?catalog.Add(activeSource.Repository,""):activeSource);});
        }

        void Refresh(SkillRepositorySource source)
        {
            Reload(source.Id);
            Run(async delegate(CancellationToken token,IProgress<string> progress)
            {
                try
                {
                    var refreshed=await UseRepositoryClient(repositoryClient=>repositoryClient.ScanAsync(source,token,progress));
                    token.ThrowIfCancellationRequested();
                    catalog.SaveSnapshot(source.Id,refreshed);
                    errors.Remove(source.Id);
                    return TextResources.Get("skillDiscoveryPanel.refreshSources.run.alternativeA");
                }
                catch(Exception e)
                {
                    if(!Expected(e))throw;
                    errors[source.Id]=e.Message;
                    return TextResources.Format("skillDiscoveryPanel.refreshSources.run",1,e.Message);
                }
            });
        }

        IEnumerable<Result> Available()
        {
            if(archiveMode)
            {
                if(archive!=null)
                    foreach(var skill in archive.Skills)yield return new Result{FromZip=true,Skill=skill};
                yield break;
            }
            if(snapshot!=null&&activeSource!=null&&activeSource.Enabled)
                foreach(var skill in snapshot.Skills)yield return new Result{SourceId=activeSource.Id,Snapshot=snapshot,Skill=skill};
        }

        static string Origin(Result result){return result.FromZip?TextResources.Get("skillDiscoveryPanel.origin.text"):result.Snapshot.Repository;}
        static bool SameResult(Result left,Result right)
        {
            return left!=null&&right!=null&&left.FromZip==right.FromZip&&left.SourceId==right.SourceId&&left.Skill.Path==right.Skill.Path;
        }

        static bool SameOrigin(ManagedSkillInfo installed,Result result)
        {
            return installed.Origin!=null&&(result.FromZip?installed.Origin.Kind=="zip":
                installed.Origin.Kind=="github"&&installed.Origin.Repository==result.Snapshot.Repository&&installed.Origin.Path==result.Skill.Path);
        }

        void RenderResults()
        {
            string query=search.Text.Trim();
            var matches=Available().Where(result=>new[]{result.Skill.Name,result.Skill.Description,result.Skill.Path,Origin(result)}
                .Any(value=>value!=null&&value.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
            LocalizedUi.Set(count,"Text",()=>(archiveMode?TextResources.Get("skillDiscoveryPanel.renderResults.count")
                :TextResources.Get("skillDiscoveryPanel.renderResults.count.alternativeA"))+" · "+matches.Length+
                TextResources.Get("skillDiscoveryPanel.renderResults.count.alternativeB"));
            var visible=matches.Take(shown).ToArray();
            var installed=library.List().ToDictionary(skill=>skill.Name,StringComparer.Ordinal);

            changingResults=true;
            try
            {
                results.Items.Clear();
                foreach(var result in visible)
                {
                    var item=CreateResultItem(result,installed);
                    results.Items.Add(item);
                    if(SameResult(result,selected))results.SelectedItem=item;
                }
                if(results.SelectedIndex<0&&visible.Length>0)results.SelectedIndex=0;
            }
            finally{changingResults=false;}
            results.Visibility=visible.Length==0?Visibility.Collapsed:Visibility.Visible;
            empty.Visibility=visible.Length==0?Visibility.Visible:Visibility.Collapsed;
            LocalizedUi.Set(empty,"Text",()=>query.Length>0?TextResources.Get("skillDiscoveryPanel.renderResults.text.alternativeD")
                :!archiveMode?TextResources.Get("skillDiscoveryPanel.emptySource")
                :archive==null?TextResources.Get("skillDiscoveryPanel.renderResults.text.alternativeE"):TextResources.Get("skillDiscoveryPanel.renderResults.text.alternativeF"));
            more.Visibility=matches.Length>shown?Visibility.Visible:Visibility.Collapsed;
            UpdateSelectedResult();
        }

        static ListBoxItem CreateResultItem(Result result,Dictionary<string,ManagedSkillInfo> installed)
        {
            var content=new StackPanel();
            var title=Ui.InlineText(result.Skill.Name,13,Ui.PageInk);
            title.FontWeight=FontWeights.SemiBold;
            content.Children.Add(title);
            var description=Ui.InlineText(result.Skill.Description,11,Ui.Muted);
            description.Margin=new Thickness(0,3,0,0);
            content.Children.Add(description);
            ManagedSkillInfo existing;
            if(installed.TryGetValue(result.Skill.Name,out existing))
            {
                bool sameOrigin=SameOrigin(existing,result);
                content.Children.Add(LocalizedUi.Text(()=>sameOrigin?TextResources.Get("skillDiscoveryPanel.renderResults.text.alternativeB")
                    :TextResources.Get("skillDiscoveryPanel.renderResults.text.alternativeC"),11,Ui.Muted));
            }
            var item=new ListBoxItem{Content=new Border{Name="DiscoveredSkillRow",Tag=result.Skill.Name,Child=content},Tag=result};
            AutomationProperties.SetName(item,result.Skill.Name);
            return item;
        }

        void ResultChanged(object sender,SelectionChangedEventArgs args)
        {
            if(!changingResults&&args.OriginalSource==results)UpdateSelectedResult();
        }

        void UpdateSelectedResult()
        {
            var item=results.SelectedItem as ListBoxItem;
            selected=item==null?null:(Result)item.Tag;
            RenderPreview();
        }

        void RenderPreview()
        {
            preview.Children.Clear();
            previewPane.Visibility=selected==null?Visibility.Collapsed:Visibility.Visible;
            if(selected==null)return;
            var result=selected;
            var title=Ui.Text(result.Skill.Name,19,Ui.PageInk);
            title.FontWeight=FontWeights.SemiBold;
            preview.Children.Add(title);
            var description=Ui.Text(result.Skill.Description,12,Ui.Muted);
            description.Margin=new Thickness(0,3,0,6);
            preview.Children.Add(description);
            string path=String.IsNullOrEmpty(result.Skill.Path)?TextResources.Get("skillDiscoveryPanel.renderResults.text"):result.Skill.Path;
            var origin=LocalizedUi.Text(()=>result.FromZip?TextResources.Format("skillDiscoveryPanel.renderPreview.template",path)
                :TextResources.Format("skillDiscoveryPanel.renderPreview.template.alternativeA",result.Snapshot.Repository,result.Snapshot.Branch,path,result.Snapshot.Commit),11,Ui.Muted);
            origin.Name="SkillPreviewOrigin";
            preview.Children.Add(origin);

            var content=Ui.Field(result.Skill.Content,true);
            content.Name="SkillPreviewContent";
            content.IsReadOnly=true;
            content.Height=216;
            content.FontFamily=new FontFamily("Consolas, Microsoft YaHei UI");
            content.FontSize=12;
            content.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
            content.ContextMenu=ChatUi.EditorMenu(content,true);
            content.Margin=new Thickness(0,9,0,9);
            AutomationProperties.SetName(content,"SKILL.md");
            preview.Children.Add(content);

            var existing=library.List().FirstOrDefault(skill=>skill.Name==result.Skill.Name);
            bool sameOrigin=existing!=null&&SameOrigin(existing,result);
            var install=Button(()=>existing==null?TextResources.Get("skillDiscoveryPanel.renderPreview.text")
                :sameOrigin?TextResources.Get("skillDiscoveryPanel.renderPreview.text.alternativeA")
                :TextResources.Get("skillDiscoveryPanel.renderPreview.text.alternativeB"),"InstallDiscoveredSkill",Install,true);
            install.IsEnabled=existing==null&&!IsBusy;
            install.HorizontalAlignment=HorizontalAlignment.Right;
            install.Margin=new Thickness(0,0,0,4);
            preview.Children.Add(install);
            preview.Children.Add(LocalizedUi.Text(()=>existing==null?TextResources.Get("skillDiscoveryPanel.renderPreview.text.alternativeD")
                :sameOrigin?TextResources.Get("skillDiscoveryPanel.renderPreview.text.alternativeE")
                :TextResources.Get("skillDiscoveryPanel.renderPreview.text.alternativeF"),11,Ui.Muted));
        }

        void Install()
        {
            if(IsBusy||selected==null)return;
            var result=selected;
            Run(async delegate(CancellationToken token,IProgress<string> progress)
            {
                ManagedSkillInfo item;
                if(result.FromZip)
                    item=await Task.Run(delegate{token.ThrowIfCancellationRequested();return archive.Install(result.Skill,library);},token);
                else
                    item=await UseRepositoryClient(repositoryClient=>repositoryClient.InstallAsync(result.Snapshot,result.Skill,library,token,progress));
                return TextResources.Format("skillDiscoveryPanel.install.run",item.Name);
            });
        }

        void ChooseZip()
        {
            var dialog=new Microsoft.Win32.OpenFileDialog
            {
                Title=TextResources.Get("skillDiscoveryPanel.skillDiscoveryPanel.title"),
                Filter=TextResources.Get("skillDiscoveryPanel.skillDiscoveryPanel.filter"),
                CheckFileExists=true
            };
            if(dialog.ShowDialog()==true)OpenZip(dialog.FileName);
        }

        void CloseArchive()
        {
            if(IsBusy||archive==null)return;
            archive.Dispose();
            archive=null;
            selected=null;
            UpdateBusyControls();
            RenderResults();
            SetStatus(TextResources.Get("skillDiscoveryPanel.renderResults.setStatus"));
        }

        internal void OpenZip(string path)
        {
            if(IsBusy){SetStatus(TextResources.Get("skillDiscoveryPanel.openZip.setStatus"));return;}
            SetMode(true);
            Run(async delegate(CancellationToken token,IProgress<string> progress)
            {
                var opened=await Task.Run(()=>new SkillArchive(path),token);
                if(token.IsCancellationRequested||disposed){opened.Dispose();token.ThrowIfCancellationRequested();return "";}
                if(archive!=null)archive.Dispose();
                archive=opened;
                selected=null;
                return TextResources.Get("skillDiscoveryPanel.openZip.run.alternativeA")+
                    (opened.InvalidCount>0?TextResources.Format("skillDiscoveryPanel.openZip.run",opened.InvalidCount):"");
            });
        }

        async void Run(Func<CancellationToken,IProgress<string>,Task<string>> operation)
        {
            if(IsBusy||disposed)return;
            var cts=new CancellationTokenSource();
            running=cts;
            UpdateBusyControls();
            RenderPreview();
            SetStatus(TextResources.Get("skillDiscoveryPanel.run.setStatus"));
            var progress=new Progress<string>(value=>{Dispatcher.BeginInvoke(new Action(delegate{if(!disposed&&ReferenceEquals(running,cts))SetStatus(value);}));});
            string message="";
            try{message=await operation(cts.Token,progress);}
            catch(OperationCanceledException){message=TextResources.Get("skillDiscoveryPanel.run.message");}
            catch(Exception e){if(!disposed&&!Expected(e))throw;message=e.Message;}
            finally
            {
                running=null;
                cts.Dispose();
                if(!disposed){UpdateBusyControls();Reload();SetStatus(message);}
                else if(archive!=null)archive.Dispose();
            }
        }

        void UpdateBusyControls()
        {
            repositoryControls.Visibility=archiveMode?Visibility.Collapsed:Visibility.Visible;
            repositoryControls.IsEnabled=!IsBusy;
            customCard.Visibility=IsCustom?Visibility.Visible:Visibility.Collapsed;
            refresh.IsEnabled=activeSource!=null&&!IsCustom;
            sourceManager.Visibility=archiveMode||IsCustom||activeSource==null||activeSource.Id==null?Visibility.Collapsed:Visibility.Visible;
            sourceManager.IsEnabled=!IsBusy;
            zipPicker.Visibility=archiveMode?Visibility.Visible:Visibility.Collapsed;
            zipPicker.IsEnabled=!IsBusy;
            closeArchive.Visibility=archive==null?Visibility.Collapsed:Visibility.Visible;
            cancel.Visibility=IsBusy?Visibility.Visible:Visibility.Collapsed;
        }

        void LibraryChanged()
        {
            if(disposed)return;
            if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(LibraryChanged));return;}
            RenderResults();
        }

        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            CancelWork();
            library.Changed-=LibraryChanged;
            if(running==null&&archive!=null)archive.Dispose();
            client.Dispose();
        }
    }
}
