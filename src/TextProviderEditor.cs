using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Dafeiyu
{
    // A private draft per provider keeps unfinished edits out of the running conversation.
    public sealed partial class TextProviderEditor : Grid
    {
        const double ModelInset=17;
        static Style itemStyle,modelStyle;
        readonly string kind,prefix;
        internal static Style ProviderItemStyle {get{return itemStyle??(itemStyle=RowStyle(true));}}
        static Style ModelItemStyle {get{return modelStyle??(modelStyle=RowStyle(false));}}
        static Style RowStyle(bool provider)
        {
            string corners=provider?"8":"0",edges=provider?"1":"0,1,0,0";
            string markup="<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ListBoxItem'>"+
                "<Setter Property='FocusVisualStyle' Value='{x:Null}'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/>"+
                "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'><Border x:Name='surface' Background='#FFFFFF' CornerRadius='"+corners+
                "' BorderBrush='#E1E7F0' BorderThickness='"+edges+"' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border><ControlTemplate.Triggers>"+
                "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='surface' Property='Background' Value='#F3F6FF'/></Trigger>"+
                "<Trigger Property='IsSelected' Value='True'><Setter TargetName='surface' Property='Background' Value='"+(provider?"#EDF2FF":"#F5F7FF")+"'/>"+
                "<Setter TargetName='surface' Property='BorderBrush' Value='#CCDBFF'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>";
            foreach(string color in new[]{"#E1E7F0","#EDF2FF","#F5F7FF","#F3F6FF","#CCDBFF"})
                markup=markup.Replace("'"+color+"'","'{DynamicResource ModelRow"+color.Substring(1)+"}'");
            var style=(Style)ThemeManager.Parse(markup);
            style.Resources["ModelRowE1E7F0"]=ThemeManager.Brush("#E1E7F0","#40506A");
            style.Resources["ModelRowEDF2FF"]=ThemeManager.Brush("#EDF2FF","#334763");
            style.Resources["ModelRowF5F7FF"]=ThemeManager.Brush("#F5F7FF","#303E56");
            style.Resources["ModelRowF3F6FF"]=ThemeManager.Brush("#F3F6FF","#2D394D");
            style.Resources["ModelRowCCDBFF"]=ThemeManager.Brush("#CCDBFF","#6385B1");
            return style;
        }
        readonly List<TextProviderSettings> drafts=new List<TextProviderSettings>();
        readonly ListBox providers;ListBox models;
        readonly ContentControl connectionHost=new ContentControl();
        TextBox providerName,search;TextBox newModel,modelDisplayName;
        TextBox contextCapacity;TextBlock contextDetected;
        TextBlock modelCount,emptyModels;
        Button refreshModels;
        ProgressBar loading;
        ListBox discovered;
        StackPanel discoveryPanel;
        readonly HashSet<string> emptyInitialIds=new HashSet<string>();
        readonly HashSet<string> unsavedProviders=new HashSet<string>();
        readonly Dictionary<string,IList<string>> catalogs=new Dictionary<string,IList<string>>();
        readonly Dictionary<string,ConnectionSettings> catalogConnections=new Dictionary<string,ConnectionSettings>();
        internal Action<StackPanel,Func<TextProviderSettings>,TextBlock> AddModelActions;
        internal Action AcceptModelOptions;
        internal bool UsesSystemSpeech {get{return kind=="speech" && Read().Protocol=="system-speech";}}
        public Action<ConnectionSettings> ModelsRefreshed {get;set;}
        public Func<Task<bool>> SaveConnectionAsync {get;set;}
        public readonly StackPanel Options=new StackPanel();
        public readonly StackPanel Extras=new StackPanel();


        string N(string name){return kind=="text"?name:name.Replace("Text",kind=="asr"?"Asr":kind=="speech"?"Speech":"Live");}
        ConnectionSettings CatalogDraft(){return connection.Draft();}
        readonly DispatcherTimer fetchDelay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(800)};
        readonly Dictionary<string,ConnectionSettings> attempted=new Dictionary<string,ConnectionSettings>();
        CancellationTokenSource fetching;
        string fetchingProviderId;

        ServiceProviderSettings baseline;
        TextBlock feedback;
        StackPanel modelForm;Window modelDialog;FrameworkElement providerDetail;StackPanel providerDetailHost;TextBlock modelDialogNotice;
        DockPanel modelToolbar;
        Button customModel;
        TextBlock applied,appliedCaption,appliedState,providerCount;Border appliedBadge;string activeId;ComboBox modelVoice;
        ConnectionSettingsPanel.ConnectionEditor connection;
        TextProviderSettings selected;
        bool updating;
        internal Action<TextProviderSettings,bool> SharedAccountChanged;
        internal Func<TextProviderSettings,string,string,bool> ConfirmSubscriptionRemoval;
        internal Func<FrameworkElement,TextProviderSettings,Task> ReuseSubscriptionAccountAsync;
        internal Func<FrameworkElement,TextProviderSettings,AuthorizationAccount,Task> SaveSubscriptionAccountAsync;
        internal Func<FrameworkElement,TextProviderSettings,AuthorizationAccount,System.Threading.CancellationToken,Task> DisconnectSubscriptionAccountAsync;
        public event Action Changed;
        public string SelectedProviderId {get{return activeId;}}
        public TextProviderEditor(PetSettings settings,string serviceKind="text")
        {
            SettingsConstructionTrace.Mark("provider.ctor.enter");
            kind=serviceKind;prefix=kind=="text"?"TextService":kind=="asr"?"Transcription":kind=="speech"?"Speech":"LiveService";
            Name=N("GuideTextProviderSection");
            settings=ViewForEditor(settings);settings.EnsureTextProviders();baseline=settings.ProviderSnapshot("text");foreach(var provider in settings.TextProviders){drafts.Add(provider.Copy());if(!IsSubscription(provider)&&String.IsNullOrWhiteSpace(provider.Connection.BaseUrl)&&String.IsNullOrWhiteSpace(provider.Connection.ApiKey)&&provider.Models.Count==0)emptyInitialIds.Add(provider.Id);}
            SettingsConstructionTrace.Mark("provider.snapshot.ready");
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(280)});
            RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            applied=Ui.InlineText("",14);applied.Name=N("TextAppliedModel");applied.FontWeight=FontWeights.Bold;
            var appliedRow=new DockPanel();appliedState=Ui.InlineText("",11,Ui.Blue);appliedState.VerticalAlignment=VerticalAlignment.Center;
            appliedBadge=new Border{CornerRadius=new CornerRadius(6),Background=ThemeManager.Brush("#EAF6EF","#233E35"),Padding=new Thickness(7,3,7,3),VerticalAlignment=VerticalAlignment.Center,Child=appliedState};
            DockPanel.SetDock(appliedBadge,Dock.Right);appliedRow.Children.Add(appliedBadge);
            var featureIcon=Glyph(kind=="text"?0xE8BD:kind=="asr"?0xE720:kind=="speech"?0xE767:0xE90F,17,Ui.Blue);
            featureIcon.Width=featureIcon.Height=18;
            var featureTile=new Border{Width=36,Height=36,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),BorderBrush=Ui.Line,Background=Ui.Pale,Child=featureIcon,Margin=new Thickness(0,0,12,0)};
            DockPanel.SetDock(featureTile,Dock.Left);appliedRow.Children.Add(featureTile);
            var appliedLabels=new StackPanel();appliedCaption=Ui.InlineText("",11.5,Ui.Muted);appliedCaption.Margin=new Thickness(0,0,0,3);appliedLabels.Children.Add(appliedCaption);appliedLabels.Children.Add(applied);appliedRow.Children.Add(appliedLabels);
            var banner=Glass(appliedRow,0);banner.Padding=new Thickness(16,13,16,13);banner.CornerRadius=new CornerRadius(10);banner.Background=ThemeManager.Brush("#F3F6FF","#222E48");banner.Margin=new Thickness(0,0,0,15);Grid.SetColumnSpan(banner,2);Children.Add(banner);
            var rail=new StackPanel();
            var heading=LocalizedUi.Text(()=>TextResources.Get("modelSettings.providers"),15);
            heading.FontWeight=FontWeights.Bold;var railHeading=new DockPanel();providerCount=Ui.Text("",11,Ui.Muted);
            DockPanel.SetDock(providerCount,Dock.Right);railHeading.Children.Add(providerCount);railHeading.Children.Add(heading);rail.Children.Add(railHeading);
            providers=new ListBox{Name=N("TextProviderList"),BorderThickness=new Thickness(0),Background=Brushes.Transparent,Margin=new Thickness(0,9,0,10),MaxHeight=480,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            ScrollViewer.SetHorizontalScrollBarVisibility(providers,ScrollBarVisibility.Disabled);rail.Children.Add(providers);
            var add=AddButton(()=>TextResources.Get("modelSettings.addProvider"));add.Name=N("AddTextProvider");add.Click+=delegate{AddProvider();};rail.Children.Add(add);
            var railCard=Glass(rail,13);railCard.Background=ThemeManager.Brush("#F7F9FC","#202A39");railCard.Margin=new Thickness(13,0,0,0);railCard.VerticalAlignment=VerticalAlignment.Top;Grid.SetColumn(railCard,1);Grid.SetRow(railCard,1);Children.Add(railCard);
            RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            SizeChanged+=delegate{
                bool narrow=ActualWidth<620;
                ColumnDefinitions[1].Width=narrow?new GridLength(0):new GridLength(Math.Max(216,Math.Min(280,ActualWidth*.31)));
                Grid.SetColumn(railCard,narrow?0:1);railCard.Margin=narrow?new Thickness(0,0,0,10):new Thickness(13,0,0,0);
                if(providerDetail!=null)Grid.SetRow(providerDetail,narrow?2:1);
                providers.MaxHeight=Double.PositiveInfinity;
            };
            activeId=settings.ActiveTextProviderId;
            selected=drafts.Find(p=>p.Id==settings.ActiveTextProviderId) ?? drafts[0];RefreshApplied();Show(selected);
        }
        PetSettings ViewForEditor(PetSettings original)
        {
            var view=original.ProviderView(kind);
            if(kind!="speech" || original.UseCloudVoice)return view;
            view=view.Copy();view.EnsureTextProviders();
            var local=view.TextProviders.Find(p=>p.Connection.Protocol=="system-speech");
            if(local==null){
                local=TextProviderSettings.CreateSystemSpeechProvider();if(view.TextProviders.Exists(p=>p.Id==local.Id))local.Id=Guid.NewGuid().ToString("N");view.TextProviders.Add(local);
            }
            view.ActiveTextProviderId=local.Id;view.Text=local.Connection.Copy();return view;
        }
        void EnsureDetails()
        {
            if(providerDetail!=null)return;
            var detail=new StackPanel();providerDetailHost=detail;detail.Children.Add(Options);providerName=Ui.Field();providerName.Name=N("TextProviderName");providerName.MaxLength=80;
            connectionHost.Margin=new Thickness(0);detail.Children.Add(connectionHost);
            var modelHeading=LocalizedUi.Text(()=>TextResources.Get("modelSettings.models"),16);
            modelHeading.FontWeight=FontWeights.Bold;modelHeading.Margin=new Thickness(ModelInset,15,ModelInset,0);detail.Children.Add(modelHeading);
            modelCount=Ui.Text("",11,Ui.Muted);modelCount.Name=N("TextModelCount");modelCount.Margin=new Thickness(ModelInset,4,ModelInset,13);detail.Children.Add(modelCount);
            modelToolbar=new DockPanel{Margin=new Thickness(ModelInset,0,ModelInset,11)};
            refreshModels=LocalizedUi.Button(()=>TextResources.Get("codexOAuth.loadModels"));
            refreshModels.Name=N("FetchTextModels");refreshModels.Margin=new Thickness(9,0,0,0);refreshModels.MinHeight=refreshModels.Height=34;refreshModels.FontSize=13;refreshModels.Padding=new Thickness(10,3,10,3);DockPanel.SetDock(refreshModels,Dock.Right);modelToolbar.Children.Add(refreshModels);
            search=Ui.Field();search.Name=N("TextModelSearch");search.MaxLength=256;
            modelToolbar.Children.Add(Ui.SearchField(search,()=>TextResources.Get("textProviderEditor.textProviderEditor.text.alternativeO"),34));detail.Children.Add(modelToolbar);
            loading=new ProgressBar{Name=N("TextModelsLoading"),Height=2,IsIndeterminate=true,Foreground=Ui.Blue,Visibility=Visibility.Collapsed,Margin=new Thickness(0,6,0,0)};detail.Children.Add(loading);
            models=new ListBox{Name=N("TextProviderModels"),MinHeight=42,MaxHeight=345,Background=ThemeManager.Surface,BorderThickness=new Thickness(0),Margin=new Thickness(0),SelectedValuePath="Tag",HorizontalContentAlignment=HorizontalAlignment.Stretch};ScrollViewer.SetHorizontalScrollBarVisibility(models,ScrollBarVisibility.Disabled);detail.Children.Add(models);
            emptyModels=Ui.Text("",12,Ui.Muted);emptyModels.Name=N("TextModelsEmpty");emptyModels.Margin=new Thickness(ModelInset,18,ModelInset,20);detail.Children.Add(emptyModels);
            discoveryPanel=new StackPanel{Margin=new Thickness(0,8,0,14),Visibility=Visibility.Collapsed};
            var discoveryTitle=LocalizedUi.Text(()=>(TextResources.Get("textProviderEditor.textProviderEditor.text.alternativeP")),13);discoveryTitle.Margin=new Thickness(ModelInset,0,ModelInset,0);discoveryTitle.FontWeight=FontWeights.SemiBold;discoveryPanel.Children.Add(discoveryTitle);
            var discoveryHint=LocalizedUi.Text(()=>(TextResources.Get("textProviderEditor.textProviderEditor.text.alternativeQ")),11,Ui.Muted);
            discoveryHint.Margin=new Thickness(ModelInset,0,ModelInset,0);discoveryPanel.Children.Add(discoveryHint);
            discovered=new ListBox{Name=N("DiscoveredTextModels"),MaxHeight=190,HorizontalContentAlignment=HorizontalAlignment.Stretch,BorderThickness=new Thickness(0),Background=ThemeManager.Surface,Margin=new Thickness(0,7,0,7)};ScrollViewer.SetHorizontalScrollBarVisibility(discovered,ScrollBarVisibility.Disabled);discoveryPanel.Children.Add(discovered);
            detail.Children.Add(discoveryPanel);
            var manualRow=new DockPanel{Margin=new Thickness(ModelInset,10,ModelInset,10)};
            customModel=AddButton(()=>TextResources.Get("textProviderEditor.textProviderEditor.text.alternativeG").TrimStart('＋','+',' '));
            customModel.Name=N("CustomTextModel");customModel.MinHeight=30;customModel.BorderBrush=Brushes.Transparent;customModel.Background=Brushes.Transparent;customModel.BorderThickness=new Thickness(0);customModel.Foreground=Ui.Blue;customModel.Click+=delegate{OpenModelEditor(null);};DockPanel.SetDock(customModel,Dock.Right);manualRow.Children.Add(customModel);
            var manualHint=LocalizedUi.Text(()=>TextResources.Get("modelSettings.manualAdd"),11,Ui.Muted);manualHint.VerticalAlignment=VerticalAlignment.Center;manualRow.Children.Add(manualHint);
            detail.Children.Add(new Border{BorderBrush=Ui.Line,BorderThickness=new Thickness(0,1,0,0),Child=manualRow});
            feedback=Ui.Text("",11,Ui.Blue);feedback.Name=N("TextProviderNotice");feedback.Margin=new Thickness(ModelInset,4,ModelInset,6);
            feedback.SetBinding(VisibilityProperty,new System.Windows.Data.Binding("Text"){Source=feedback,Converter=new NoticeVisibility()});detail.Children.Add(feedback);detail.Children.Add(Extras);
            var detailCard=Glass(detail,0);detailCard.VerticalAlignment=VerticalAlignment.Top;providerDetail=detailCard;Grid.SetRow(detailCard,ActualWidth>0&&ActualWidth<620?2:1);Children.Add(detailCard);
            providers.SelectionChanged+=delegate {if(updating)return;var item=providers.SelectedItem as ListBoxItem;if(item==null||!(item.Tag is TextProviderSettings))return;Capture();Show((TextProviderSettings)item.Tag);};
            models.SelectionChanged+=delegate {if(updating || connection==null)return;var item=models.SelectedItem as ListBoxItem;string value=item==null?null:item.Tag as string;if(value!=null){activeId=selected.Id;connection.SetModel(value);selected.Connection.Model=value;updating=true;RefreshModelForm(value);updating=false;RefreshModelLabels();RaiseChanged();}};

            search.TextChanged+=delegate{if(!updating && selected!=null)RefreshModels();};
            refreshModels.Click+=async delegate{await FetchModelsAsync(true);};
            fetchDelay.Tick+=async delegate{fetchDelay.Stop();await FetchModelsAsync();};
            Loaded+=delegate{ScheduleFetch();};Unloaded+=delegate{CancelFetch();};
            IsVisibleChanged+=delegate{if(IsVisible)ScheduleFetch();else CancelFetch();};
            SettingsConstructionTrace.Mark("provider.controls.ready");
            SettingsConstructionTrace.Mark("provider.ctor.done");
        }

        void RefreshModelForm(string id)
        {if(modelForm==null)return;newModel.Text=id;modelDisplayName.Text=selected.ModelDisplayNames.ContainsKey(id)?selected.ModelDisplayNames[id]:"";RefreshContextField();}
        void EnsureModelForm()
        {
            if(modelForm!=null)return;modelForm=new StackPanel{Visibility=Visibility.Collapsed};
            newModel=Ui.Field();newModel.Name=N("TextProviderNewModel");newModel.MaxLength=256;
            modelDisplayName=Ui.Field();modelDisplayName.Name=N("TextModelDisplayName");modelDisplayName.MaxLength=80;
            var identity=new Grid();identity.ColumnDefinitions.Add(new ColumnDefinition());identity.ColumnDefinitions.Add(new ColumnDefinition());
            AddFormCell(identity,0,0,()=>TextResources.Get("textProviderEditor.textProviderEditor.text.alternativeR"),newModel);
            AddFormCell(identity,1,0,()=>TextResources.Get("modelSettings.displayName"),modelDisplayName);modelForm.Children.Add(identity);
            if(kind=="text"){
                AddCapabilityFields();
                var capacityGroup=new StackPanel();contextCapacity=Ui.Field();contextCapacity.Name="TextModelContextCapacity";contextCapacity.MaxLength=8;
                LocalizedUi.Label(capacityGroup,()=>TextResources.Get("textProviderEditor.textProviderEditor.text.alternativeU"),contextCapacity);
                contextDetected=Ui.Text("",11,Ui.Muted);contextDetected.Name="DetectedModelContextCapacity";capacityGroup.Children.Add(contextDetected);modelForm.Children.Add(FormSection(capacityGroup));
            }
            if(kind=="speech"||kind=="live"){modelVoice=new ComboBox{IsEditable=true,IsTextSearchEnabled=true,MinHeight=36,Padding=new Thickness(7,4,7,4)};TextSearch.SetTextPath(modelVoice,"Id");modelVoice.Name=N("TextModelVoice");LocalizedUi.Label(modelForm,()=>TextResources.Get("modelSettings.voice"),modelVoice);}
            newModel.TextChanged+=delegate{
                if(updating||selected==null)return;string id=newModel.Text.Trim();
                updating=true;modelDisplayName.Text=selected.ModelDisplayNames.ContainsKey(id)?selected.ModelDisplayNames[id]:"";RefreshContextField();updating=false;
            };
        }
        static Border FormSection(UIElement fields)
        {
            var border=Glass(fields,12);border.CornerRadius=new CornerRadius(9);border.Margin=new Thickness(0,13,0,0);
            border.Background=ThemeManager.Brush("#F7F9FC","#202A39");return border;
        }
        static void AddFormCell(Grid grid,int column,int row,Func<string> label,FrameworkElement field)
        {
            var cell=new StackPanel{Margin=new Thickness(column==0?0:6,0,column==0?6:0,0)};
            LocalizedUi.Label(cell,label,field);Grid.SetRow(cell,row);Grid.SetColumn(cell,column);grid.Children.Add(cell);
        }
        internal static Border Glass(UIElement child,int padding)
        {
            return new Border{Child=child,Padding=new Thickness(padding),CornerRadius=new CornerRadius(12),
                BorderBrush=ThemeManager.Brush("#D6E2FC","#43526D"),BorderThickness=new Thickness(1),Background=ThemeManager.CardSurface};
        }
        sealed class NoticeVisibility:System.Windows.Data.IValueConverter
        {
            public object Convert(object value,Type target,object parameter,System.Globalization.CultureInfo culture){return String.IsNullOrEmpty(value as string)?Visibility.Collapsed:Visibility.Visible;}
            public object ConvertBack(object value,Type target,object parameter,System.Globalization.CultureInfo culture){throw new NotSupportedException();}
        }
        void RaiseChanged(){RefreshApplied();if(Changed!=null)Changed();}
        void Capture(bool includeCurrentModel=true)
        {
            if(selected==null || connection==null)return;
            selected.Name=providerName.Text.Trim();selected.Connection=connection.Draft();
            selected.ApplyModelCapabilities(selected.Connection);

        }
        void Show(TextProviderSettings provider)
        {
            EnsureDetails();
            CancelFetch();

            updating=true;selected=provider;providerName.Text=provider.Name;
            bool hasProvider=!IsEmptyInitial(provider);
            connection=hasProvider?new ConnectionSettingsPanel.ConnectionEditor("",prefix,kind,provider.Connection,true):null;
            modelToolbar.IsEnabled=customModel.IsEnabled=hasProvider;
            connectionHost.Content=null;
            RefreshModelForm(provider.Connection.Model);feedback.Text="";refreshModels.Visibility=provider.Connection.Protocol=="system-speech"?Visibility.Collapsed:Visibility.Visible;
            SettingsConstructionTrace.Mark("provider.refresh.before");
            search.Text="";RefreshModels();RefreshProviders();RefreshContextField();updating=false;ScheduleFetch();
        }
        void RefreshProviders()
        {
            bool previous=updating;updating=true;providers.Items.Clear();
            LocalizedUi.Set(providerCount,"Text",()=>TextResources.Format("modelSettings.count",drafts.FindAll(p=>!IsEmptyInitial(p)).Count));
            AddProviderGroup(false);
            AddProviderGroup(true);
            updating=previous;
        }
        CodexConnectionPanel codexPanel;
        internal void DisposeCodexDrafts()
        {
            if(codexPanel!=null)codexPanel.Cancel();
        }
        void RefreshModels()
        {
            bool previous=updating;updating=true;models.Items.Clear();string query=search.Text.Trim();
            foreach(string id in selected.Models)
            {
                if(query.Length>0 && id.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0 && selected.DisplayName(id).IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
                models.Items.Add(new ListBoxItem{Style=ModelItemStyle,Tag=id,Content=ModelContent(id),ToolTip=id,MinHeight=57,VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(ModelInset-1,8,13,8)});
            }
            models.SelectedValue=selected.Id==activeId?selected.Connection.Model:null;
            LocalizedUi.Set(modelCount,"Text",()=>{
                if(connection==null)return "";
                if(query.Length>0)return models.Items.Count+" / "+selected.Models.Count;
                return ProviderIdentity.DisplayName(selected)+" \u00b7 "+TextResources.Format("textProviderEditor.refreshModels.selectedModelsCount",selected.Models.Count);
            });
            LocalizedUi.Set(emptyModels,"Text",()=>{
                if(connection==null)return TextResources.Get("modelSettings.emptyModels");
                return query.Length>0?TextResources.Get("textProviderEditor.refreshModels.emptyModelsQueryLength"):
                    TextResources.Get("textProviderEditor.refreshModels.emptyModelsQueryLength.alternativeA");
            });
            emptyModels.Visibility=models.Items.Count==0?Visibility.Visible:Visibility.Collapsed;models.Visibility=models.Items.Count==0?Visibility.Collapsed:Visibility.Visible;updating=previous;
            RefreshDiscovery();
        }
        void RefreshDiscovery()
        {
            IList<string> found;discovered.Items.Clear();string query=search.Text.Trim();
            if(catalogs.TryGetValue(selected.Id,out found))foreach(string id in found)
            {
                if(selected.Models.Contains(id) || (query.Length>0 && id.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0))continue;
                discovered.Items.Add(new ListBoxItem{Style=ModelItemStyle,Content=DiscoveryModelRow(id),Tag=id,Padding=new Thickness(ModelInset-1,6,13,6)});
            }
            discoveryPanel.Visibility=discovered.Items.Count>0?Visibility.Visible:Visibility.Collapsed;
        }
        UIElement ModelContent(string id)
        {
            var row=new DockPanel();var edit=GlyphButton(0xE712,()=>(TextResources.Get("textProviderEditor.modelContent.uiIcons")));edit.Name="EditConfiguredModel";edit.Width=edit.Height=26;edit.MinHeight=26;edit.Padding=new Thickness(4);edit.Margin=new Thickness(6,0,0,0);edit.Click+=delegate{OpenModelEditor(id);};DockPanel.SetDock(edit,Dock.Right);row.Children.Add(edit);
            Func<string> removeLabel=()=>TextResources.Get("providerEditor.providerEditor.text.alternativeC")+" · "+id;
            var remove=GlyphButton(0xE74D,removeLabel);
            remove.Name="RemoveConfiguredModel";
            remove.Width=remove.Height=remove.MinHeight=26;
            remove.Padding=new Thickness(4);
            remove.Margin=new Thickness(6,0,0,0);
            LocalizedUi.Set(remove,"ToolTip",removeLabel);
            remove.Click+=delegate{
                string dialogTitle=TextResources.Get("modelSettings.removeModel"),description=selected.DisplayName(id);
                bool accepted=kind=="text" && selected.Models.Count==1
                    ? ConfirmRemoval(selected,dialogTitle,description)
                    : PermissionChangeDialog.Confirm(Window.GetWindow(this),dialogTitle,description);
                if(accepted)RemoveModel(id);
            };
            DockPanel.SetDock(remove,Dock.Right);
            row.Children.Add(remove);
            if(selected.Id!=activeId || id!=selected.Connection.Model){
                var use=LocalizedUi.Button(()=>TextResources.Get("modelSettings.use"));use.Name="UseConfiguredModel";use.MinHeight=26;use.Padding=new Thickness(6,2,6,2);
                use.Click+=delegate{activeId=selected.Id;selected.Connection.Model=id;connection.SetModel(id);RefreshModels();RaiseChanged();};DockPanel.SetDock(use,Dock.Right);row.Children.Add(use);
            }
            var provider=selected;
            var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center};var title=LocalizedUi.InlineText(()=>provider.DisplayName(id),13);title.FontWeight=FontWeights.SemiBold;title.TextWrapping=TextWrapping.NoWrap;title.TextTrimming=TextTrimming.CharacterEllipsis;labels.Children.Add(title);
            if(selected.DisplayName(id)!=id && selected.Connection.Protocol!="system-speech"){var identifier=Ui.Text(id,11,Ui.Muted);identifier.Margin=new Thickness(0,3,0,0);identifier.TextWrapping=TextWrapping.NoWrap;identifier.TextTrimming=TextTrimming.CharacterEllipsis;labels.Children.Add(identifier);}
            int capacity=selected.ContextCapacity(id);if(kind=="text")labels.Children.Add(LocalizedUi.Text(()=>(capacity>0?TextResources.Format("modelSettings.contextTokens",capacity.ToString("N0")):TextResources.Get("textProviderEditor.modelContent.text.alternativeA")),11,Ui.Muted));
            if(kind=="speech"||kind=="live"){
                string voice;selected.ModelVoices.TryGetValue(id,out voice);
                if(selected.Connection.Protocol=="system-speech")labels.Children.Add(LocalizedUi.Text(()=>TextResources.Get("modelSettings.localVoice"),11,Ui.Muted));
                else if(!String.IsNullOrEmpty(voice))labels.Children.Add(LocalizedUi.Text(()=>TextResources.Format("modelSettings.voiceCaption",voice),11,Ui.Muted));
            }
            var modelTitle=new Grid{HorizontalAlignment=HorizontalAlignment.Left};
            modelTitle.ColumnDefinitions.Add(new ColumnDefinition());modelTitle.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            modelTitle.Children.Add(labels);
            if(selected.Id==activeId && id==selected.Connection.Model){
                var badge=new Border{Child=LocalizedUi.Text(()=>"\u25cf  "+TextResources.Get("modelSettings.applied"),10,Ui.Blue),Background=Ui.Pale,
                    CornerRadius=new CornerRadius(5),Padding=new Thickness(6,3,6,3),Margin=new Thickness(10,0,0,0),VerticalAlignment=VerticalAlignment.Center};
                Grid.SetColumn(badge,1);modelTitle.Children.Add(badge);
            }
            row.Children.Add(modelTitle);return row;
        }
        void RefreshModelLabels(){foreach(ListBoxItem item in models.Items)item.Content=ModelContent((string)item.Tag);}
        static bool SameCatalog(ConnectionSettings a,ConnectionSettings b)
        {
            return a.BaseUrl==b.BaseUrl && a.Protocol==b.Protocol && a.ApiKey==b.ApiKey &&
                a.UseProxy==b.UseProxy && (!a.UseProxy || a.ProxyAddress==b.ProxyAddress) &&
                a.AccountProviderId==b.AccountProviderId && AuthorizationAccounts.SameBinding(a,b);
        }
        bool ValidCatalog(ConnectionSettings draft)
        {
            try{if(selected.Connection.Protocol=="system-speech")return false;if(IsSubscription(selected))return true;var probe=draft.Copy();probe.Model="catalog";ApiClient.ValidateConnection(probe,"models");if(probe.UseProxy)ProxyConfiguration.Endpoint(probe.ProxyAddress);return true;}
            catch(ApiException){return false;}catch(InvalidOperationException){return false;}
        }
        void CancelFetch()
        {if(refreshModels==null)return;fetchDelay.Stop();var current=fetching;string providerId=fetchingProviderId;fetching=null;fetchingProviderId=null;if(current!=null){attempted.Remove(providerId);current.Cancel();LocalizedUi.Set(feedback,"Text",()=>(TextResources.Get("textProviderEditor.cancelFetch.feedback")));}refreshModels.IsEnabled=true;LocalizedUi.Set(refreshModels,"Content",()=>(TextResources.Get("codexOAuth.loadModels")));loading.Visibility=Visibility.Collapsed;}
        void UpdateCatalogUi(Action update)
        {
            if(Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)return;
            try{if(Dispatcher.CheckAccess())update();else Dispatcher.Invoke(update);}
            catch(OperationCanceledException){if(!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)throw;}
        }
        void ScheduleFetch()
        {

            ConnectionSettings cached;
            if(connection!=null && catalogConnections.TryGetValue(selected.Id,out cached) && !SameCatalog(cached,CatalogDraft())){catalogs.Remove(selected.Id);catalogConnections.Remove(selected.Id);RefreshDiscovery();}
            if(connection==null || !IsLoaded || !IsVisible || unsavedProviders.Contains(selected.Id) || IsSubscription(selected))return;
            var draft=CatalogDraft();ConnectionSettings previous;
            if(attempted.TryGetValue(selected.Id,out previous) && SameCatalog(previous,draft))return;
            CancelFetch();if(!ValidCatalog(draft))return;fetchDelay.Start();
        }
        async Task FetchModelsAsync(bool reveal=false)
        {
            if(connection==null || !IsLoaded || !IsVisible)return;

            var draft=CatalogDraft();if(!ValidCatalog(draft)){LocalizedUi.Set(feedback,"Text",()=>(TextResources.Get("textProviderEditor.fetchModelsAsync.feedback.alternativeA")));return;}
            CancelFetch();Capture(false);var provider=selected;var cancel=new CancellationTokenSource();fetching=cancel;fetchingProviderId=provider.Id;attempted[provider.Id]=draft.Copy();
            refreshModels.IsEnabled=false;LocalizedUi.Set(refreshModels,"Content",()=>(TextResources.Get("textProviderEditor.fetchModelsAsync.refreshModelsContent")));loading.Visibility=Visibility.Visible;feedback.Foreground=Ui.Muted;LocalizedUi.Set(feedback,"Text",()=>(TextResources.Get("textProviderEditor.fetchModelsAsync.feedback.alternativeB")));
            try
            {
                var capacities=new Dictionary<string,int>();var capabilityMetadata=new Dictionary<string,ModelCapabilitySetting>();IList<string> found;using(var api=new ApiClient(TimeSpan.FromSeconds(15)))found=await api.ListModelsAsync(draft,cancel.Token,capacities,capabilityMetadata).ConfigureAwait(false);
                UpdateCatalogUi(delegate {
                if(cancel.IsCancellationRequested || selected!=provider || !SameCatalog(draft,CatalogDraft()) || !IsLoaded || !IsVisible)return;
                foreach(var pair in capacities)provider.ModelContextWindows[pair.Key]=pair.Value;provider.ServerCapabilities=capabilityMetadata;provider.ApplyModelCapabilities(provider.Connection);RefreshContextDescription();RaiseChanged();
                catalogs[provider.Id]=found;catalogConnections[provider.Id]=draft.Copy();RefreshModels();feedback.Foreground=Ui.Muted;LocalizedUi.Set(feedback,"Text",()=>(found.Count==0?TextResources.Get("textProviderEditor.fetchModelsAsync.countFoundCount.alternativeA"):TextResources.Format("textProviderEditor.fetchModelsAsync.countFoundCount",found.Count)));
                var details=connectionHost.Content as Expander;if(details!=null)details.IsExpanded=false;
                if(reveal && ModelsRefreshed!=null)ModelsRefreshed(draft);
                if(reveal && discovered.Items.Count>0)Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate{if(IsVisible && selected==provider)discoveryPanel.BringIntoView();}));
                });
            }
            catch(OperationCanceledException){}
            catch(Exception e)
            {
                UpdateCatalogUi(delegate {if(!cancel.IsCancellationRequested && selected==provider && SameCatalog(draft,CatalogDraft())){feedback.Foreground=Ui.Brush("#AC425D");LocalizedUi.Set(feedback,"Text",()=>((e is ApiException?e.Message:TextResources.Get("textProviderEditor.fetchModelsAsync.feedback.alternativeC"))+TextResources.Get("textProviderEditor.fetchModelsAsync.feedback.alternativeD")));}});
            }
            finally{try{UpdateCatalogUi(delegate {if(fetching==cancel){fetching=null;fetchingProviderId=null;refreshModels.IsEnabled=true;LocalizedUi.Set(refreshModels,"Content",()=>(TextResources.Get("codexOAuth.loadModels")));loading.Visibility=Visibility.Collapsed;}});}finally{cancel.Dispose();}}
        }
        void ValidateContextCapacity(){if(kind!="text"||contextCapacity==null||String.IsNullOrWhiteSpace(contextCapacity.Text))return;int value;if(!Int32.TryParse(contextCapacity.Text,out value)||value!=0 && (value<1024||value>ModelContextCapacity.Maximum))throw new InvalidOperationException(TextResources.Get("textProviderEditor.validateContextCapacity.text"));}
        void RefreshContextField(){if(modelVoice!=null){var voiceConnection=selected.Connection.Copy();voiceConnection.Model=newModel.Text.Trim();if(voiceConnection.Protocol=="system-speech"){modelVoice.ItemsSource=SystemVoiceNames();TextSearch.SetTextPath(modelVoice,"");}
                else{modelVoice.ItemsSource=VoicePresets.For(kind,voiceConnection);TextSearch.SetTextPath(modelVoice,"Id");}string voice;modelVoice.Text=selected.ModelVoices.TryGetValue(newModel.Text.Trim(),out voice)?voice:"";}RefreshCapabilityFields();if(contextCapacity==null||selected==null)return;int value;contextCapacity.Text=selected.ModelContextOverrides.TryGetValue(newModel.Text.Trim(),out value)?value.ToString():"";RefreshContextDescription();}
        static IList<string> SystemVoiceNames()
        {
            var names=new List<string>();
            try{using(var synthesizer=new System.Speech.Synthesis.SpeechSynthesizer())
                foreach(var installed in synthesizer.GetInstalledVoices())if(installed.Enabled)names.Add(installed.VoiceInfo.Name);}
            catch(InvalidOperationException){}catch(System.Runtime.InteropServices.COMException){}
            // System.Speech can fail inside DefaultDeviceOut when the session has no audio endpoint.
            // Keep the editable voice field usable in remote and device-free sessions.
            catch(NullReferenceException){}
            return names;
        }
        void RefreshContextDescription(){if(contextDetected==null||selected==null)return;int value;contextDetected.Text=selected.ModelContextWindows.TryGetValue(newModel.Text.Trim(),out value)?TextResources.Format("textProviderEditor.refreshContextDescription.selectedModelContextWindowsTryGetValue",value.ToString("N0")):TextResources.Get("textProviderEditor.refreshContextDescription.selectedModelContextWindowsTryGetValue.alternativeA");}
        void SetDisplayName(string id){string label=modelDisplayName.Text.Trim();if(label.Length==0)selected.ModelDisplayNames.Remove(id);else selected.ModelDisplayNames[id]=label;}
        void AddProvider()
        {
            var picker=new ProviderPickerWindow(Window.GetWindow(this),kind);if(picker.ShowDialog()!=true)return;Capture();var preset=picker.SelectedProvider;
            if(preset.Protocol=="system-speech"){
                var found=drafts.Find(p=>p.Connection.Protocol=="system-speech");if(found!=null){Show(found);return;}
            }
            if(preset.Protocol!="system-speech" && drafts.FindAll(p=>!IsEmptyInitial(p)&&p.Connection.Protocol!="system-speech").Count>=32){
                LocalizedUi.Set(feedback,"Text",()=>TextResources.Get("textProviderEditor.addProvider.feedback"));return;
            }
            var added=CreateProviderDraft(preset);
            if(added==null)return;
            if(!IsSubscription(added)){
                bool first=drafts.TrueForAll(p=>IsEmptyInitial(p)||IsSubscription(p)&&p.Models.Count==0);
                drafts.RemoveAll(p=>IsEmptyInitial(p)&&(first||p.Id!=activeId));
                if(first)activeId=added.Id;
            }
            int existing=drafts.FindIndex(p=>p.Id==added.Id);
            if(existing>=0)drafts[existing]=added;
            else{drafts.Add(added);unsavedProviders.Add(added.Id);}
            if(!String.IsNullOrEmpty(added.Connection.Model)&&!added.Models.Contains(added.Connection.Model))added.Models.Add(added.Connection.Model);
            Show(added);if(IsSubscription(added) && SharedAccountChanged!=null)SharedAccountChanged(added,false);RaiseChanged();
        }
        internal TextProviderSettings CreateProviderDraft(ServicePreset preset)
        {
            if(preset.Protocol=="system-speech")return TextProviderSettings.CreateSystemSpeechProvider();
            var draft=new ConnectionSettings{BaseUrl=preset.Url,Protocol=kind=="text"&&preset.Id=="custom"?"openai":preset.Protocol,Model=preset.Model??""};
            var added=new TextProviderSettings{BrandId=preset.BrandId,Name=ProviderIdentity.UniqueName(preset.Name,drafts),Connection=draft};
            if(IsSubscription(added)){
                added.Connection.AccountProviderId=added.Id;
                if(!CodexOAuth.IsCodex(added.Connection))
                    added.Connection.AuthorizationProviderId=AuthorizationAccounts.DefaultProvider(added.Connection.Protocol).Id;
            }
            return EditConnection(added)?added:null;
        }
        void RemoveProvider(TextProviderSettings target)
        {
            if(!ConfirmRemoval(target,TextResources.Get("textProviderEditor.textProviderEditor.text.alternativeC"),ProviderIdentity.DisplayName(target)))return;
            Capture(false);
            if(IsSubscription(target) && SharedAccountChanged!=null)SharedAccountChanged(target,true);
            drafts.Remove(target);
            if(drafts.Count==0){var blank=new TextProviderSettings();drafts.Add(blank);emptyInitialIds.Add(blank.Id);}
            if(activeId==target.Id)activeId=drafts[0].Id;
            Show(selected==target?drafts[0]:selected);RaiseChanged();
        }
        bool ConfirmRemoval(TextProviderSettings target,string title,string description)
        {
            return IsSubscription(target) && ConfirmSubscriptionRemoval!=null
                ? ConfirmSubscriptionRemoval(target,title,description)
                : PermissionChangeDialog.Confirm(Window.GetWindow(this),title,description);
        }
        bool AddModel()
        {
            string value=newModel.Text.Trim();if(modelVoice!=null && modelVoice.Text.Trim().Length>512)throw new InvalidOperationException(TextResources.Get("connectionSettingsPanel.saveVoiceDrafts.text"));if(value.Length==0){LocalizedUi.Set(feedback,"Text",()=>(TextResources.Get("textProviderEditor.addModel.feedback")));return false;}Capture(false);
            if(selected.Models.Count>=TextProviderSettings.MaximumModels && !selected.Models.Contains(value)){LocalizedUi.Set(feedback,"Text",()=>(TextResources.Format("textProviderEditor.addModel.feedbackTextProviderSettingsMaximumModels",TextProviderSettings.MaximumModels)));return false;}
            bool first=selected.Models.Count==0;
            if(!selected.Models.Contains(value))selected.Models.Add(value);
            SetDisplayName(value);SaveCapabilityFields(value);
            if(contextCapacity!=null){int capacity;if(Int32.TryParse(contextCapacity.Text,out capacity)&&capacity!=0)selected.ModelContextOverrides[value]=capacity;else selected.ModelContextOverrides.Remove(value);}
            if(modelVoice!=null){if(modelVoice.Text.Trim().Length==0)selected.ModelVoices.Remove(value);else selected.ModelVoices[value]=modelVoice.Text.Trim();}
            if(first){selected.Connection.Model=value;connection.SetModel(value);}
            selected.ApplyModelCapabilities(selected.Connection);RefreshModels();LocalizedUi.Set(feedback,"Text",()=>(TextResources.Get("textProviderEditor.addModel.feedback.alternativeA")));RaiseChanged();return true;
        }
        void RemoveModel(string id)
        {
            if(!selected.Models.Remove(id))return;
            selected.ModelDisplayNames.Remove(id);
            selected.ModelContextWindows.Remove(id);
            selected.ModelContextOverrides.Remove(id);
            selected.ModelCapabilities.Remove(id);selected.ModelVoices.Remove(id);

            if(selected.Connection.Model==id||connection.Draft().Model==id)
            {
                selected.Connection.Model=selected.Models.Count==0?"":selected.Models[0];
                updating=true;
                connection.SetModel(selected.Connection.Model);
                RefreshModelForm(selected.Connection.Model);
                updating=false;
            }
            RefreshModels();
            RaiseChanged();
        }
        public ConnectionSettings Preview(){return connection==null?selected.Connection.Copy():connection.Preview();}
        internal List<TextProviderSettings> PreviewProviders()
        {
            var result=new List<TextProviderSettings>();
            foreach(var provider in drafts){
                var copy=provider.Copy();
                if(provider==selected && connection!=null){copy.Name=providerName.Text.Trim();copy.Connection=connection.Draft();}
                if(IsEmptyInitial(copy))continue;
                // Normalization adds the current model, so preview only confirmed IDs.
                if(!copy.Models.Contains(copy.Connection.Model))copy.Connection.Model=copy.Models.Count==0?"":copy.Models[0];
                result.Add(copy);
            }return result;
        }
        public void ExpandConnection(){EnsureDetails();if(EditConnection(selected)){Show(selected);RaiseChanged();}}
        public ConnectionSettings Read(){if(codexPanel==null)ValidateContextCapacity();Capture();var provider=drafts.Find(p=>p.Id==activeId)??selected;var result=provider.Connection.Copy();result.ContextWindowTokens=provider.ContextCapacity(result.Model);provider.ApplyModelCapabilities(result);return result;}
        public TextProviderSettings ReadConnectionProvider(){Capture(false);if(String.IsNullOrWhiteSpace(selected.Name))throw new InvalidOperationException(TextResources.Get("textProviderEditor.readConnectionProvider.text"));return selected.Copy();}
        public void ConnectionSaved(PetSettings settings){baseline=settings.ProviderSnapshot(kind);RefreshApplied();}
        internal string DraftFingerprint()
        {
            Capture(false);
            return ProviderBytes(new ServiceProviderSettings{Providers=drafts,ActiveProviderId=activeId});
        }
        internal void AcceptSaved(PetSettings settings,string submitted)
        {
            string browsed=selected.Id;baseline=ViewForEditor(settings).ProviderSnapshot("text");
            if(submitted!=DraftFingerprint()){RefreshApplied();return;}
            drafts.Clear();foreach(var provider in baseline.Providers)drafts.Add(provider.Copy());
            activeId=baseline.ActiveProviderId;unsavedProviders.Clear();sharedViews.Clear();
            selected=drafts.Find(p=>p.Id==browsed)??drafts.Find(p=>p.Id==activeId)??drafts[0];
            Show(selected);RefreshApplied();
        }
        public List<TextProviderSettings> ReadProviders()
        {
            Capture();var result=new List<TextProviderSettings>();
            foreach(var provider in drafts){
                if(IsEmptyInitial(provider) && (provider.Id!=activeId || !drafts.Exists(IsSubscription)))continue;
                if(String.IsNullOrWhiteSpace(provider.Name))throw new InvalidOperationException(TextResources.Get("textProviderEditor.readProviders.text"));
                if(provider.Models.Count>TextProviderSettings.MaximumModels || provider.Models.Exists(m=>m.Length>256))throw new InvalidOperationException(TextResources.Format("textProviderEditor.readProviders.template",TextProviderSettings.MaximumModels));
                if(CodexOAuth.IsCodex(provider.Connection)){if(CodexOAuth.Mode(provider.Connection)=="manual")ProxyConfiguration.Endpoint(provider.Connection.ProxyAddress);var oauth=provider.Copy();oauth.Normalize();result.Add(oauth);continue;}
                if(provider.Connection.UseProxy)ProxyConfiguration.Endpoint(ProxyConfiguration.Normalize(provider.Connection.ProxyAddress));
                if(provider.Connection.ApiKey.IndexOfAny(new[]{'\r','\n'})>=0)throw new InvalidOperationException(TextResources.Get("textProviderEditor.readProviders.text.alternativeA"));
                if(!IsSubscription(provider) && !String.IsNullOrWhiteSpace(provider.Connection.BaseUrl)){var probe=provider.Connection.Copy();probe.Model="validation";if(kind=="live"){probe.ApiKey="validation";GeminiLiveSocket.Endpoint(probe);}else ApiClient.Endpoint(probe,ApiClient.ChatPath(probe));}
                var copy=provider.Copy();copy.Normalize();result.Add(copy);
            }return result;
        }
        internal bool HasDraftChanges(){return !MatchesProviders(baseline.Providers,baseline.ActiveProviderId);}
        static string ProviderBytes(ServiceProviderSettings value){var copy=value.Copy();using(var stream=new System.IO.MemoryStream()){new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(ServiceProviderSettings)).WriteObject(stream,copy);return Convert.ToBase64String(stream.ToArray());}}
        public bool Matches(PetSettings settings)
        {
            return MatchesView(ViewForEditor(settings));
        }
        bool MatchesView(PetSettings settings)
        {return MatchesProviders(settings.TextProviders,settings.ActiveTextProviderId);}
        bool MatchesProviders(System.Collections.Generic.List<TextProviderSettings> saved,string activeProviderId)
        {
            Capture(false);
            var visible=new List<TextProviderSettings>();
            foreach(var draft in drafts){
                string original;
                if(draft.Id!=activeId && !saved.Exists(p=>p.Id==draft.Id) && sharedViews.TryGetValue(draft.Id,out original) && original==AccountFingerprint(draft))continue;
                visible.Add(draft);
            }
            return ProviderBytes(new ServiceProviderSettings{Providers=visible,ActiveProviderId=activeId})==
                ProviderBytes(new ServiceProviderSettings{Providers=saved,ActiveProviderId=activeProviderId});
        }
        public bool RefreshSaved(PetSettings settings)
        {
            // Saving this draft advances the baseline; external changes only replace a clean draft.
            settings=ViewForEditor(settings);
            MergeSavedAuthorization(settings);
            if(MatchesView(settings)){baseline=settings.ProviderSnapshot("text");foreach(var saved in settings.TextProviders)unsavedProviders.Remove(saved.Id);RefreshApplied();ScheduleFetch();return false;}
            if(!MatchesProviders(baseline.Providers,baseline.ActiveProviderId))return false;
            settings.EnsureTextProviders();drafts.Clear();foreach(var provider in settings.TextProviders)drafts.Add(provider.Copy());
            baseline=settings.ProviderSnapshot("text");activeId=settings.ActiveTextProviderId;selected=drafts.Find(p=>p.Id==settings.ActiveTextProviderId) ?? drafts[0];Show(selected);RaiseChanged();return true;
        }
        void MergeSavedAuthorization(PetSettings settings)
        {
            bool changed=false;
            foreach(var draft in drafts){
                if(!IsSubscription(draft))continue;
                var saved=settings.TextProviders.Find(item=>item.Id==draft.Id && item.Connection.Protocol==draft.Connection.Protocol);
                var original=baseline.Providers.Find(item=>item.Id==draft.Id && item.Connection.Protocol==draft.Connection.Protocol);
                if(saved==null || original==null || AuthorizationAccounts.SameBinding(saved.Connection,original.Connection))continue;
                if(AuthorizationAccounts.SameBinding(draft.Connection,original.Connection)){
                    AuthorizationAccounts.CopyBinding(draft.Connection,saved.Connection);
                    if(draft==selected && connection!=null){
                        CancelFetch();
                        connection.UpdateAuthorizationBinding(saved.Connection);
                        ScheduleFetch();
                    }
                    changed=true;
                }
                AuthorizationAccounts.CopyBinding(original.Connection,saved.Connection);
            }
            if(kind=="text"){
                foreach(var saved in settings.TextProviders.FindAll(IsSubscription)){
                    if(baseline.Providers.Exists(provider=>provider.Id==saved.Id))continue;
                    if(!drafts.Exists(provider=>provider.Id==saved.Id))drafts.Add(saved.Copy());
                    baseline.Providers.Add(saved.Copy());
                    unsavedProviders.Remove(saved.Id);
                    changed=true;
                }
            }
            if(changed)RefreshProviders();
        }
        internal void RemoveDraftSubscriptionBinding(string protocol,AuthorizationAccount account)
        {
            bool changed=false;
            foreach(var draft in drafts){
                if(!AuthorizationAccounts.RemoveBinding(draft,protocol,account))continue;
                if(draft==selected && connection!=null){
                    CancelFetch();
                    connection.UpdateAuthorizationBinding(draft.Connection);
                    ScheduleFetch();
                }
                changed=true;
            }
            if(changed)RaiseChanged();
        }
    }
}
