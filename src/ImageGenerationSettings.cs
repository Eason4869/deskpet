using System.Threading.Tasks;
using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Dafeiyu
{
    // Uses the same provider rail, cards and picker as the text model editor.
    internal sealed class ImageGenerationSettings:Grid,IDisposable
    {
        readonly TextBlock applied=Ui.Text("",13,Ui.Blue);
        readonly StackPanel modelRows=new StackPanel();readonly DockPanel toolbar=new DockPanel();
        readonly TextBlock modelCount=Ui.Text("",12,Ui.Muted),providerCount=Ui.Text("",11,Ui.Muted);
        readonly TextBlock appliedHint=Ui.Text("",11.5,Ui.Muted);
        readonly Border appliedLogo=new Border{Width=36,Height=36,Margin=new Thickness(0,0,12,0),CornerRadius=new CornerRadius(9),BorderThickness=new Thickness(1),BorderBrush=ThemeManager.Brush("#DCE6FB","#42516E"),Background=ThemeManager.Brush("#EDF2FD","#2C3954")};
        readonly TextBlock appliedState=Ui.Text("",11,ThemeManager.Brush("#247453","#A4D7BB"));
        readonly Border stateBadge=new Border{CornerRadius=new CornerRadius(6),Padding=new Thickness(8,4,8,4),VerticalAlignment=VerticalAlignment.Center};


        readonly Dictionary<string,IList<string>> discoveries=new Dictionary<string,IList<string>>();
        internal event Action DraftChanged;
        string activeId;
        readonly PetWindow pet;readonly List<ImageGenerationProvider> draft;
        readonly ListBox providers=new ListBox{Name="ImageProviderPicker",BorderThickness=new Thickness(0),Background=Brushes.Transparent,MinHeight=76,MaxHeight=340,HorizontalContentAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(0,12,0,10)};
        readonly TextBox search=Ui.Field();
        readonly TextBlock notice=Ui.Text("",11,Ui.Muted),empty=LocalizedUi.Text(()=>TextResources.Get("imageGenerationSettings.imageGenerationSettings.text.alternativeR"),13,Ui.Muted);
        readonly StackPanel result=new StackPanel{Name="ImageTestResult",Margin=new Thickness(17,0,17,0),HorizontalAlignment=HorizontalAlignment.Stretch,Visibility=Visibility.Collapsed};
        readonly TextBlock testStatus=Ui.Text("",11,Ui.Muted);
        bool testing;
        IEnumerable<TextProviderSettings> sharedAccounts;
        public Action<TextProviderSettings> EditSharedAccount {get;set;}
        public Action<TextProviderSettings> RemoveSharedAccount {get;set;}
        public Func<ServicePreset,TextProviderSettings> CreateSharedAccount {get;set;}
        public void SetSharedAccounts(IEnumerable<TextProviderSettings> accounts){
            sharedAccounts=(accounts??Enumerable.Empty<TextProviderSettings>()).ToList();
            foreach(var entry in draft.Where(p=>!String.IsNullOrEmpty(p.Connection.AccountProviderId)).ToList()){
                var account=sharedAccounts.FirstOrDefault(a=>a.Id==entry.Connection.AccountProviderId);
                if(account==null){draft.Remove(entry);continue;}
                string model=entry.Connection.Model;entry.Connection=account.Connection.Copy();entry.Connection.AccountProviderId=account.Id;entry.Connection.Model=model;
                if(CodexOAuth.IsCodex(entry.Connection))entry.Connection.BaseUrl="https://api.openai.com/v1";entry.Name=account.Name;
            }
            if(!draft.Any(e=>e.Id==activeId))activeId=draft.Count==0?"":draft[0].Id;
            var visibleAccount=selected==null?null:sharedAccounts.FirstOrDefault(a=>a.Id==selected.Connection.AccountProviderId);
            if(visibleAccount!=null)UseAccount(visibleAccount);else Reload(selected==null?activeId:selected.Id);
        }
        ImageGenerationProvider selected;bool loading,disposed;string saved;
        sealed class ServiceDefaultChoice{public override string ToString(){return TextResources.Get("imageGenerationSettings.defaultChoices.text");}}
        internal static ComboBox DefaultChoices(string[] choices){var box=new ComboBox{IsEditable=true,MinHeight=38,Padding=new Thickness(8)};ConfigureChoices(box,choices);return box;}
        static void ConfigureChoices(ComboBox box,string[] choices)
        {
            box.ItemsSource=new object[]{new ServiceDefaultChoice()}.Concat(choices.Cast<object>()).ToArray();box.SelectedIndex=0;
            LocalizedUi.Options(box,()=>new[]{TextResources.Get("imageGenerationSettings.defaultChoices.text")}.Concat(choices));
            LiveTextBindings.Bind(box,"OptionalDisplay",()=>box.SelectedIndex==0?TextResources.Get("imageGenerationSettings.defaultChoices.text"):box.Text,target=>((ComboBox)target).Text,(target,value)=>{var control=(ComboBox)target;if(control.Text!=(string)value)control.Text=(string)value;},false);
        }
        internal static string Optional(ComboBox box){return box.SelectedIndex==0?"":box.Text.Trim();}
        internal ImageGenerationSettings(PetWindow owner)
        {
            pet=owner;pet.Settings.EnsureImageProviders();activeId=pet.Settings.ActiveImageProviderId;draft=pet.Settings.ImageProviders.Select(p=>p.Copy()).ToList();Name="ImageGenerationSettings";
            sharedAccounts=pet.Settings.TextProviders??new List<TextProviderSettings>();
            ColumnDefinitions.Add(new ColumnDefinition());ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(218)});
            for(int i=0;i<3;i++)RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            applied.Name="ImageAppliedModel";applied.FontSize=14;applied.Foreground=Ui.Ink;applied.FontWeight=FontWeights.SemiBold;
            var current=new DockPanel();stateBadge.Child=appliedState;DockPanel.SetDock(stateBadge,Dock.Right);current.Children.Add(stateBadge);
            appliedLogo.Child=Glyph(0xEB9F,17,ThemeManager.Brush("#3454AC","#A9BFFF"));DockPanel.SetDock(appliedLogo,Dock.Left);current.Children.Add(appliedLogo);var currentText=new StackPanel();
            currentText.Children.Add(appliedHint);currentText.Children.Add(applied);current.Children.Add(currentText);
            var banner=Card(current,13);banner.Background=ThemeManager.Brush("#F3F6FF","#26384F");banner.BorderBrush=ThemeManager.Brush("#D6E2FC","#40506D");banner.Margin=new Thickness(0,0,0,13);Grid.SetColumnSpan(banner,2);Children.Add(banner);
            var rail=new StackPanel();var serviceHeading=new DockPanel();DockPanel.SetDock(providerCount,Dock.Right);serviceHeading.Children.Add(providerCount);
            var title=LocalizedUi.Text(()=>TextResources.Get("textProviderEditor.textProviderEditor.text"),15);title.FontWeight=FontWeights.SemiBold;serviceHeading.Children.Add(title);rail.Children.Add(serviceHeading);
            ScrollViewer.SetHorizontalScrollBarVisibility(providers,ScrollBarVisibility.Disabled);rail.Children.Add(providers);
            var add=PlusButton(TextResources.Get("modelSettings.addProvider"),"AddImageProvider");add.Click+=delegate{ChooseProvider();};rail.Children.Add(add);
            var railCard=Card(rail,13);railCard.Name="ImageProviderRail";railCard.VerticalAlignment=VerticalAlignment.Top;Children.Add(railCard);
            var detail=new StackPanel();var head=new StackPanel{Margin=new Thickness(17,14,17,11)};
            var heading=LocalizedUi.Text(()=>TextResources.Get("modelSettings.models"),15);heading.FontWeight=FontWeights.SemiBold;head.Children.Add(heading);head.Children.Add(modelCount);detail.Children.Add(head);
            search.Name="ImageModelSearch";search.FontSize=12;search.MinHeight=34;search.Height=34;search.Padding=new Thickness(8,4,8,4);search.ToolTip=TextResources.Get("textProviderEditor.textProviderEditor.text.alternativeO");
            search.TextChanged+=delegate{RefreshImageModels();};toolbar.Margin=new Thickness(17,0,17,11);detail.Children.Add(toolbar);detail.Children.Add(modelRows);
            empty.Name="ImageProvidersEmpty";empty.Margin=new Thickness(17,0,17,0);detail.Children.Add(empty);
            notice.Name="ImageProviderNotice";notice.Margin=new Thickness(17,0,17,0);detail.Children.Add(notice);
            testStatus.Margin=new Thickness(0);testStatus.TextAlignment=TextAlignment.Center;testStatus.TextWrapping=TextWrapping.Wrap;detail.Children.Add(result);
            var detailCard=Card(detail,0);detailCard.Name="ImageProviderDetails";detailCard.VerticalAlignment=VerticalAlignment.Top;Children.Add(detailCard);
            providers.SelectionChanged+=delegate{if(loading)return;var item=providers.SelectedItem as ListBoxItem;var account=item==null?null:item.Tag as TextProviderSettings;if(account!=null){UseAccount(account);return;}var provider=item==null?null:item.Tag as ImageGenerationProvider;if(provider!=null){selected=provider;notice.Text="";Load();}};
            SizeChanged+=delegate{bool narrow=ActualWidth<620;ColumnDefinitions[1].Width=narrow?new GridLength(0):new GridLength(0.45,GridUnitType.Star);
                Grid.SetColumn(railCard,narrow?0:1);Grid.SetRow(railCard,1);railCard.Margin=narrow?new Thickness(0,0,0,10):new Thickness(12,0,0,0);
                Grid.SetRow(detailCard,narrow?2:1);providers.MaxHeight=narrow?Double.PositiveInfinity:480;ScrollViewer.SetVerticalScrollBarVisibility(providers,narrow?ScrollBarVisibility.Disabled:ScrollBarVisibility.Auto);};
            Grid.SetColumn(railCard,1);Grid.SetRow(railCard,1);Grid.SetRow(detailCard,1);
            Reload(activeId);saved=Signature();
        }
        static Border Card(UIElement child,double inset){return new Border{Child=child,Padding=new Thickness(inset),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Background=ThemeManager.CardSurface,BorderBrush=Ui.Line};}
        static ListBoxItem ProviderRow(DockPanel row,object tag,string name){
            var card=Card(row,5);card.CornerRadius=new CornerRadius(8);card.MinHeight=51;card.Margin=new Thickness(0,0,0,6);
            var style=new Style(typeof(Border));card.ClearValue(Border.BackgroundProperty);card.ClearValue(Border.BorderBrushProperty);
            style.Setters.Add(new Setter(Border.BackgroundProperty,ThemeManager.CardSurface));style.Setters.Add(new Setter(Border.BorderBrushProperty,Ui.Line));
            var chosen=new DataTrigger{Binding=new System.Windows.Data.Binding("IsSelected"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,typeof(ListBoxItem),1)},Value=true};
            chosen.Setters.Add(new Setter(Border.BackgroundProperty,ThemeManager.Brush("#EDF2FF","#2D415F")));chosen.Setters.Add(new Setter(Border.BorderBrushProperty,ThemeManager.Brush("#CCDBFF","#48648B")));
            style.Triggers.Add(chosen);card.Style=style;
            var factory=new FrameworkElementFactory(typeof(ContentPresenter));factory.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Stretch);
            return new ListBoxItem{Content=card,Tag=tag,ToolTip=name,HorizontalContentAlignment=HorizontalAlignment.Stretch,Template=new ControlTemplate(typeof(ListBoxItem)){VisualTree=factory}};
        }
        static StackPanel ProviderLabel(string title,string subtitle){
            var stack=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,0,0)};
            var name=Ui.Text(title,13);name.FontWeight=FontWeights.SemiBold;name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;stack.Children.Add(name);
            if(!String.IsNullOrEmpty(subtitle))stack.Children.Add(Ui.Text(subtitle,10.5,Ui.Muted));return stack;
        }
        void ChooseProvider(){try{if(draft.Select(p=>p.GroupId).Distinct().Count()>=32)throw new InvalidOperationException(TextResources.Get("imageGenerationSettings.chooseProvider.text"));var picker=new ProviderPickerWindow(Window.GetWindow(this),"image");if(picker.ShowDialog()==true){if(picker.SelectedImageProvider!=null)AddProvider(picker.SelectedImageProvider);else if(picker.SelectedProvider!=null)AddAccount(picker.SelectedProvider);}}catch(Exception e){LocalizedUi.Set(notice,"Text",()=>(e is InvalidOperationException?e.Message:TextResources.Get("imageGenerationSettings.chooseProvider.invalidOperationExceptionEMessage")));}}
        IEnumerable<TextProviderSettings> Peers(){return draft.GroupBy(p=>p.GroupId??p.Id).Select(g=>new TextProviderSettings{Id=g.Key,Name=g.First().Name,Connection=g.First().Connection});}
        void AddProvider(ImageServicePreset preset){
            var next=preset.CreateProvider();next.Normalize();
            var editor=new TextProviderSettings{Id=next.GroupId,Name=ProviderIdentity.UniqueName(next.Name,Peers(),next.GroupId),Connection=next.Connection.Copy()};
            editor.Connection.Protocol=next.Protocol;
            if(!TextProviderEditor.EditProviderConnection(Window.GetWindow(this),editor,"image","ImageService",Peers()))return;
            next.Connection=editor.Connection;next.Name=editor.Name;next.Protocol=editor.Connection.Protocol;
            draft.Add(next);if(String.IsNullOrEmpty(activeId))activeId=next.Id;Reload(next.Id);notice.Text=preset.Notes;
        }
        void AddAccount(ServicePreset preset){
            var account=sharedAccounts.FirstOrDefault(p=>p.Connection.Protocol==preset.Protocol);
            if(account==null && CreateSharedAccount!=null)account=CreateSharedAccount(preset);
            if(account==null)return;
            UseAccount(account);
        }
        void UseAccount(TextProviderSettings account){
            var existing=draft.FirstOrDefault(p=>p.Connection.AccountProviderId==account.Id);
            if(existing==null){
                var connection=account.Connection.Copy();connection.AccountProviderId=account.Id;connection.BaseUrl=CodexOAuth.IsCodex(connection)?"https://api.openai.com/v1":connection.BaseUrl;
                connection.Model="";
                existing=new ImageGenerationProvider{Name=account.Name,GroupId=account.Id,Protocol="openai",Connection=connection,AutoReferenceSupport=true,AutoReferenceLimit=true};
                existing.Normalize();
            }
            selected=existing;notice.Text="";RefreshProviderRows();Load();
        }
        void Reload(string id){selected=draft.FirstOrDefault(p=>p.Id==id)??draft.FirstOrDefault();RefreshProviderRows();Load();if(DraftChanged!=null)DraftChanged();}
        void RefreshProviderRows(){
            loading=true;
            try{
                providers.Items.Clear();
                providerCount.Text=TextResources.Format("modelSettings.count",draft.Where(p=>String.IsNullOrEmpty(p.Connection.AccountProviderId)).Select(p=>p.GroupId).Distinct().Count()+sharedAccounts.Count(a=>CodexOAuth.IsCodex(a.Connection)||SubscriptionCli.IsCli(a.Connection.Protocol)));
                foreach(var group in draft.Where(p=>String.IsNullOrEmpty(p.Connection.AccountProviderId)).GroupBy(p=>p.GroupId)){
                    var first=group.First();var row=new DockPanel();
                    var minus=Icon("trash",TextResources.Get("textProviderEditor.textProviderEditor.text.alternativeC"),"RemoveImageProvider");
                    minus.Click+=async delegate{var ids=group.Select(x=>x.Id).ToList();int count=pet.ImageTasks.List().Count(t=>ids.Contains(t.ProviderId)&&!t.IsTerminal);if(!ConfirmRemoveProvider(count))return;foreach(var id in ids)await pet.ImageTasks.CancelProviderAsync(id);draft.RemoveAll(x=>ids.Contains(x.Id));if(ids.Contains(activeId))activeId=draft.Count==0?"":draft[0].Id;Reload(activeId);};DockPanel.SetDock(minus,Dock.Right);
                    var edit=Icon("settings",TextResources.Get("textProviderEditor.show.text.alternativeA"),"EditImageConnection");
                    edit.Click+=delegate{var temp=new TextProviderSettings{Id=first.GroupId,Name=first.Name,Connection=first.Connection.Copy()};temp.Connection.Protocol=first.Protocol;
                        if(!TextProviderEditor.EditProviderConnection(Window.GetWindow(this),temp,"image","ImageService",Peers()))return;
                        foreach(var entry in group){string model=entry.Connection.Model;entry.Connection=temp.Connection.Copy();entry.Connection.Model=model;entry.Name=temp.Name;entry.Protocol=temp.Connection.Protocol;entry.Normalize();}Reload(first.Id);};
                    DockPanel.SetDock(edit,Dock.Right);row.Children.Add(edit);row.Children.Add(minus);var logo=ProviderLogo.Create(first.Connection.BaseUrl,first.Name,22);DockPanel.SetDock(logo,Dock.Left);row.Children.Add(logo);string status=group.Any(p=>p.Id==pet.Settings.ActiveImageProviderId)?TextResources.Get("modelSettings.inUse"):group.Any(p=>p.Id==activeId)?TextResources.Get("modelSettings.pending"):String.IsNullOrEmpty(first.Connection.EncryptedKey)?TextResources.Get("modelSettings.media.pendingConnection"):"";
                    row.Children.Add(ProviderLabel(first.Name,status));var item=ProviderRow(row,first,first.Name);providers.Items.Add(item);if(selected!=null && selected.GroupId==group.Key)item.IsSelected=true;
                }
                if(sharedAccounts.Any(a=>CodexOAuth.IsCodex(a.Connection)||SubscriptionCli.IsCli(a.Connection.Protocol)))providers.Items.Add(new ListBoxItem{Content=new Border{BorderThickness=new Thickness(0,1,0,0),BorderBrush=Ui.Line,Padding=new Thickness(0,9,0,5),Child=LocalizedUi.Text(()=>TextResources.Get("modelSettings.subscriptions"),12,Ui.Muted)},IsEnabled=false,Focusable=false});
                foreach(var account in sharedAccounts.Where(a=>CodexOAuth.IsCodex(a.Connection)||SubscriptionCli.IsCli(a.Connection.Protocol))){
                    var row=new DockPanel();var remove=Icon("trash",TextResources.Get("modelSettings.media.removeAccount"),"RemoveImageAccount");
                    remove.Click+=delegate{if(ConfirmRemoveProvider(0)&&RemoveSharedAccount!=null)RemoveSharedAccount(account);};
                    DockPanel.SetDock(remove,Dock.Right);var edit=Icon("settings",TextResources.Get("modelSettings.media.accountSettings"),"EditImageAccount");edit.Click+=delegate{if(EditSharedAccount!=null)EditSharedAccount(account);};
                    DockPanel.SetDock(edit,Dock.Right);row.Children.Add(edit);row.Children.Add(remove);
                    var logo=ProviderLogo.Create(account.Connection.BaseUrl,account.Name,22,String.IsNullOrWhiteSpace(account.BrandId)?null:account.BrandId);DockPanel.SetDock(logo,Dock.Left);row.Children.Add(logo);
                    row.Children.Add(ProviderLabel(account.Name,TextResources.Get("modelSettings.subscriptions")));var item=ProviderRow(row,account,account.Name);providers.Items.Add(item);
                    if(selected!=null&&selected.Connection.AccountProviderId==account.Id)item.IsSelected=true;
                }
            }finally{loading=false;}
        }
        static TextBlock Glyph(int code,double size,Brush color){return new TextBlock{Text=Char.ConvertFromUtf32(code),FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=size,Foreground=color,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};}
        static Button Icon(string icon,string title,string name){
            var button=Ui.Button("");button.Name=name;button.ToolTip=title;button.Content=Glyph(icon=="trash"?0xE74D:icon=="more"?0xE712:0xE713,14,Ui.Muted);
            button.Background=Brushes.Transparent;button.BorderBrush=Brushes.Transparent;button.Width=button.Height=button.MinHeight=29;button.Padding=new Thickness(0);button.Margin=new Thickness(2,0,0,0);return button;
        }
        static Button PlusButton(string text,string name){
            var button=Ui.Button("");button.Name=name;var line=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            line.Children.Add(Glyph(0xE710,13,Ui.Blue));var caption=Ui.Text(text,13);caption.Margin=new Thickness(6,0,0,0);line.Children.Add(caption);button.Content=line;return button;
        }
        void RefreshImageModels(){
            modelRows.Children.Clear();
            var current=pet.Settings.ImageProviders.FirstOrDefault(p=>p.Id==pet.Settings.ActiveImageProviderId);
            appliedHint.Text=TextResources.Get("modelSettings.applied")+(current==null?"":" · "+current.Name);
            applied.Text=current==null?TextResources.Get("modelSettings.unset"):String.IsNullOrEmpty(current.ModelDisplayName)?current.Connection.Model:current.ModelDisplayName;
            stateBadge.Background=current==null?ThemeManager.FieldSurface:ThemeManager.Brush("#EAF6EF","#233E35");appliedState.Text=current==null?"●  "+TextResources.Get("modelSettings.unset"):"●  "+TextResources.Get("modelSettings.inUse");
            appliedState.Foreground=current==null?Ui.Muted:ThemeManager.Brush("#247453","#A4D7BB");
            bool restoreFocus=search.IsKeyboardFocusWithin;int caret=search.CaretIndex;var oldSearchParent=search.Parent as Panel;if(oldSearchParent!=null)oldSearchParent.Children.Remove(search);toolbar.Children.Clear();modelCount.Text=selected==null?"":selected.Name+" · "+TextResources.Format("textProviderEditor.refreshModels.selectedModelsCount",draft.Count(p=>p.GroupId==selected.GroupId&&p.Connection.Model.Length>0));
            empty.Visibility=selected==null?Visibility.Visible:Visibility.Collapsed;
            if(selected==null)return;
            var pending=draft.Find(p=>p.Id==activeId);if(pending!=null&&(current==null||current.Id!=pending.Id||current.Connection.Model!=pending.Connection.Model)){stateBadge.Background=Ui.Pale;appliedState.Foreground=Ui.Blue;appliedState.Text=TextResources.Get("modelSettings.pending")+" · "+pending.Connection.Model;}
            foreach(var entry in draft.Where(p=>p.GroupId==selected.GroupId && p.Connection.Model.Length>0 && (p.Connection.Model.IndexOf(search.Text,StringComparison.OrdinalIgnoreCase)>=0||(p.ModelDisplayName??"").IndexOf(search.Text,StringComparison.OrdinalIgnoreCase)>=0))){
                var row=new DockPanel{LastChildFill=true};var choose=LocalizedUi.Button(()=>TextResources.Get("modelSettings.use"));choose.MinHeight=25;choose.FontSize=11;choose.Padding=new Thickness(6,2,6,2);choose.VerticalAlignment=VerticalAlignment.Center;
                choose.Click+=delegate{activeId=entry.Id;Reload(entry.Id);};
                var remove=Icon("trash",TextResources.Get("common.delete"),"RemoveImageModel");remove.Click+=delegate{
                    if(!ConfirmModelRemoval(entry))return;
                    if(draft.Count(p=>p.GroupId==entry.GroupId)==1){entry.Connection.Model="";entry.ModelDisplayName="";}else draft.Remove(entry);
                    if(activeId==entry.Id)activeId=draft.FirstOrDefault(p=>p.Connection.Model.Length>0)==null?"":draft.First(p=>p.Connection.Model.Length>0).Id;
                    Reload(draft.First(p=>p.GroupId==entry.GroupId).Id);
                };
                var edit=Icon("more",TextResources.Get("modelSettings.modelOptions"),"EditImageModel");edit.Click+=delegate{Reload(entry.Id);EditModel(entry,false);};DockPanel.SetDock(edit,Dock.Right);row.Children.Add(edit);DockPanel.SetDock(remove,Dock.Right);row.Children.Add(remove);var test=TestImageButton(entry,testStatus);DockPanel.SetDock(test,Dock.Right);row.Children.Add(test);if(entry.Id!=activeId){DockPanel.SetDock(choose,Dock.Right);row.Children.Add(choose);}
                var info=new StackPanel();var titleRow=new DockPanel();
                if(entry.Id==activeId){var badge=new Border{Child=Ui.Text(entry.Id==pet.Settings.ActiveImageProviderId?TextResources.Get("modelSettings.applied"):TextResources.Get("modelSettings.pending"),10,Ui.Blue),Background=ThemeManager.Brush("#EAF0FF","#304768"),CornerRadius=new CornerRadius(4),Padding=new Thickness(5,2,5,2),Margin=new Thickness(6,0,6,0)};DockPanel.SetDock(badge,Dock.Right);titleRow.Children.Add(badge);}
                var title=Ui.Text(String.IsNullOrWhiteSpace(entry.ModelDisplayName)?entry.Connection.Model:entry.ModelDisplayName,13);
                title.FontWeight=FontWeights.SemiBold;title.TextTrimming=TextTrimming.CharacterEllipsis;title.TextWrapping=TextWrapping.NoWrap;title.ToolTip=entry.Connection.Model;titleRow.Children.Add(title);info.Children.Add(titleRow);
                string sizeLabel=String.IsNullOrEmpty(entry.Size)?TextResources.Get("modelSettings.media.defaultSize"):entry.Size;
                string qualityLabel=String.IsNullOrEmpty(entry.Quality)?TextResources.Get("modelSettings.media.defaultQuality"):entry.Quality;
                string reference=entry.SupportsEdits?TextResources.Format("modelSettings.media.maxRefs",entry.ReferenceLimit):entry.AutoReferenceSupport?TextResources.Get("modelSettings.media.unknownRefs"):TextResources.Get("modelSettings.media.noRefs");
                var caption=Ui.Text(sizeLabel+" · "+qualityLabel+" · "+reference,11,Ui.Muted);caption.TextWrapping=TextWrapping.Wrap;info.Children.Add(caption);row.Children.Add(info);
                modelRows.Children.Add(new Border{Child=row,MinHeight=57,Background=entry.Id==activeId?ThemeManager.Brush("#F5F7FF","#26374C"):ThemeManager.CardSurface,BorderThickness=new Thickness(0,1,0,0),BorderBrush=Ui.Line,Padding=new Thickness(16,8,13,8)});
            }
            var commands=new DockPanel{Margin=new Thickness(17,10,17,11)};
            var add=PlusButton(TextResources.Get("modelConfigurationUi.openModelEditor.text"),"AddImageModel");add.BorderBrush=Brushes.Transparent;add.Background=Brushes.Transparent;add.Click+=delegate{EditModel(NewModel(selected,""),true);};DockPanel.SetDock(add,Dock.Right);commands.Children.Add(add);
            var fetch=LocalizedUi.Button(()=>TextResources.Get("codexOAuth.loadModels"));fetch.Name="FetchImageModels";fetch.Click+=async delegate{
                var target=selected;fetch.IsEnabled=false;
                try{using(var api=new ApiClient(TimeSpan.FromSeconds(20))){
                    var models=await api.ListModelsAsync(target.Connection.Copy(),CancellationToken.None);
                    discoveries[target.GroupId]=models;RefreshImageModels();notice.Text=TextResources.Format("modelSettings.media.fetched",models.Count);
                }}catch(Exception ex){notice.Text=ex.Message;}finally{fetch.IsEnabled=true;}
            };fetch.MinHeight=34;fetch.Padding=new Thickness(8,3,8,3);fetch.Margin=new Thickness(8,0,0,0);DockPanel.SetDock(fetch,Dock.Right);toolbar.Children.Add(fetch);
            var searchBox=new Grid();search.Padding=new Thickness(28,4,8,4);searchBox.Children.Add(search);
            var lens=Glyph(0xE721,13,Ui.Muted);lens.HorizontalAlignment=HorizontalAlignment.Left;lens.Margin=new Thickness(9,0,0,0);lens.IsHitTestVisible=false;searchBox.Children.Add(lens);
            var placeholder=Ui.Text(TextResources.Get("textProviderEditor.textProviderEditor.text.alternativeO"),12,Ui.Muted);placeholder.IsHitTestVisible=false;placeholder.VerticalAlignment=VerticalAlignment.Center;placeholder.Margin=new Thickness(28,0,0,0);
            if(String.IsNullOrEmpty(search.Text))searchBox.Children.Add(placeholder);toolbar.Children.Add(searchBox);if(restoreFocus){search.Focus();search.CaretIndex=caret;}
            IList<string> found;if(discoveries.TryGetValue(selected.GroupId,out found)){
                var available=found.Where(id=>!draft.Any(p=>p.GroupId==selected.GroupId&&p.Connection.Model==id) && id.IndexOf(search.Text,StringComparison.OrdinalIgnoreCase)>=0).ToList();
                if(available.Count>0){
                    var choices=new ComboBox{ItemsSource=available,SelectedIndex=0,MinWidth=130};var discovery=new DockPanel{Name="ImageDiscovery",Margin=new Thickness(17,8,17,0)};
                    var import=Ui.Button(TextResources.Get("modelConfigurationUi.discoveryModelRow.uiIcons"));import.Click+=delegate{string id=choices.SelectedItem as string;if(String.IsNullOrEmpty(id))return;
                        EditModel(NewModel(selected,id),true);};DockPanel.SetDock(import,Dock.Right);discovery.Children.Add(import);discovery.Children.Add(choices);modelRows.Children.Add(discovery);
                }
            }
            var footer=LocalizedUi.Text(()=>TextResources.Get("modelSettings.manualAdd"),11,Ui.Muted);footer.VerticalAlignment=VerticalAlignment.Center;commands.Children.Add(footer);modelRows.Children.Add(commands);
        }
        Button TestImageButton(ImageGenerationProvider model,TextBlock feedback,Func<ImageGenerationProvider> readForm=null){
            var test=Ui.Button(TextResources.Get("imageGenerationSettings.imageGenerationSettings.text.alternativeP"));test.Name="TestImageGeneration";test.Tag=model.Id;test.IsEnabled=!testing&&!String.IsNullOrWhiteSpace(model.Connection.Model);
            test.MinHeight=26;test.FontSize=11;test.Padding=new Thickness(6,2,6,2);test.VerticalAlignment=VerticalAlignment.Center;
            test.Click+=async delegate{
                if(testing)return;
                var target=readForm==null?model.Copy():readForm();if(target==null)return;
                testing=true;test.IsEnabled=false;RefreshImageModels();
                result.Children.Clear();testStatus.Text="";feedback.Text="";result.Children.Add(testStatus);result.Visibility=Visibility.Visible;
                try{
                    var submission=new ImageGenerationTaskSubmission(Guid.NewGuid().ToString("N"),new ImageGenerationRequest{Provider=target,Prompt="A blue ceramic cup.",SessionId="settings-test",Persistent=pet.Settings.SaveChatHistory},new ImageTaskOrigin{Source=ImageGenerationSource.SettingsTest});
                    var handle=await pet.ImageTasks.EnqueueAsync(submission,CancellationToken.None);
                    if(!disposed){
                        var card=ImageGenerationPendingCard.Create(pet,Window.GetWindow(this),handle.Id);
                        card.CenterPreview();result.Children.Insert(0,card);card.BringIntoView();
                    }
                    await handle.Completion;if(!disposed)testStatus.Text=feedback.Text=TextResources.Get("modelSettings.media.imageSuccess");
                }catch(OperationCanceledException){}catch(Exception ex){if(!disposed)testStatus.Text=feedback.Text=ex.Message;}
                finally{testing=false;if(!disposed){test.IsEnabled=true;RefreshImageModels();}}
            };
            return test;
        }
        static ImageGenerationProvider NewModel(ImageGenerationProvider provider,string id){
            var model=new ImageGenerationProvider{GroupId=provider.GroupId,Name=provider.Name,Protocol=provider.Protocol,Connection=provider.Connection.Copy(),TimeoutSeconds=provider.TimeoutSeconds,AutoReferenceLimit=true,AutoReferenceSupport=true};
            model.Connection.Model=id;model.Normalize();return model;
        }
        static Grid FieldsPair(string first,UIElement firstControl,string second,UIElement secondControl){
            var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(12)});grid.ColumnDefinitions.Add(new ColumnDefinition());
            var left=new StackPanel();Ui.Label(left,first,firstControl);grid.Children.Add(left);var right=new StackPanel();Ui.Label(right,second,secondControl);Grid.SetColumn(right,2);grid.Children.Add(right);return grid;
        }
        static StackPanel AddModelSection(StackPanel host,string heading){
            var section=new StackPanel();var title=Ui.Text(heading,13);title.FontWeight=FontWeights.SemiBold;section.Children.Add(title);
            var card=Card(section,13);card.Background=ThemeManager.Brush("#F8FAFC","#253142");card.Margin=new Thickness(0,10,0,0);host.Children.Add(card);return section;
        }
        void EditModel(ImageGenerationProvider target,bool adding){
            var dialog=new Window{Name="ImageModelOptionsDialog",Owner=Window.GetWindow(this)};Ui.Window(dialog,adding?TextResources.Get("modelSettings.media.customModel"):TextResources.Get("modelSettings.modelOptions"),560,614);
            var fields=new StackPanel();var id=Ui.Field(target.Connection.Model);id.Name="ImageProviderModel";id.Height=38;id.FontSize=13;id.Padding=new Thickness(9,4,9,4);id.IsReadOnly=!adding;var display=Ui.Field(target.ModelDisplayName??"");display.Name="ImageModelDisplayName";display.Height=38;display.FontSize=13;display.Padding=new Thickness(9,4,9,4);
            fields.Children.Add(FieldsPair(TextResources.Get("imageGenerationSettings.imageGenerationSettings.text.alternativeN"),id,TextResources.Get("modelSettings.displayName"),display));
            var generation=AddModelSection(fields,TextResources.Get("modelSettings.media.generationDefaults"));
            var dimensions=DefaultChoices(ImageServicePresets.Sizes(target.Protocol));if(target.Size.Length>0)dimensions.Text=target.Size;dimensions.Name="ImageProviderSize";
            var fidelity=DefaultChoices(ImageServicePresets.Qualities(target.Protocol));if(target.Quality.Length>0)fidelity.Text=target.Quality;fidelity.Name="ImageProviderQuality";fidelity.IsEnabled=ImageServicePresets.Qualities(target.Protocol).Length>0;generation.Children.Add(FieldsPair(TextResources.Get("imageGenerationSettings.imageGenerationSettings.pair.alternativeB"),dimensions,TextResources.Get("imageGenerationSettings.imageGenerationSettings.pair.alternativeC"),fidelity));
            var references=AddModelSection(fields,TextResources.Get("modelSettings.media.refs"));
            var support=new ComboBox{ItemsSource=new[]{TextResources.Get("modelSettings.media.auto"),TextResources.Get("modelCapabilityUi.capabilityField.itemsSource.alternativeA"),TextResources.Get("modelCapabilityUi.capabilityField.itemsSource.alternativeB")},SelectedIndex=target.AutoReferenceSupport?0:target.SupportsEdits?1:2};Ui.Label(references,TextResources.Get("modelSettings.media.refSupport"),support);
            var limit=Ui.Field(target.AutoReferenceLimit?"":target.ReferenceLimit.ToString());limit.Name="ImageReferenceLimit";limit.Height=38;limit.FontSize=13;limit.Padding=new Thickness(9,4,9,4);var limitGroup=new StackPanel();Ui.Label(limitGroup,TextResources.Get("modelSettings.media.refLimit"),limit);references.Children.Add(limitGroup);
            var hint=Ui.Text("",12,Ui.Muted);references.Children.Add(hint);
            Action detection=delegate{
                int known=ImageGenerationProvider.DetectedLimit(target.Protocol,id.Text);
                bool supported=ImageGenerationProvider.DetectedSupport(target.Protocol,id.Text);
                hint.Text=known>0?TextResources.Format("modelSettings.media.refsDetectedLimit",known):supported?TextResources.Get("modelSettings.media.refsDetected"):TextResources.Get("modelSettings.media.refInfoMissing");
                limit.IsEnabled=support.SelectedIndex==1 || support.SelectedIndex==0 && supported;limitGroup.Visibility=limit.IsEnabled?Visibility.Visible:Visibility.Collapsed;
            };
            support.SelectionChanged+=delegate{detection();};id.TextChanged+=delegate{detection();};detection();
            var status=Ui.Text("",12,Ui.Muted);fields.Children.Add(status);
            Func<ImageGenerationProvider> readForm=delegate{
                string modelId=id.Text.Trim();if(modelId.Length==0 || draft.Any(x=>x.Id!=target.Id && x.GroupId==target.GroupId && x.Connection.Model==modelId)){status.Text=TextResources.Get("modelSettings.media.uniqueModel");return null;}
                int count=0;int maximum=ImageGenerationProvider.DetectedLimit(target.Protocol,modelId);bool auto=String.IsNullOrWhiteSpace(limit.Text);
                if(!auto && (!Int32.TryParse(limit.Text,out count)||count<1||count>(maximum==0?16:maximum))){status.Text=TextResources.Get("modelSettings.media.invalidRefCount");return null;}
                var model=target.Copy();model.Connection.Model=modelId;model.ModelDisplayName=display.Text.Trim();model.AutoReferenceSupport=support.SelectedIndex==0;model.SupportsEdits=support.SelectedIndex==1;
                model.AutoReferenceLimit=auto;model.ReferenceLimit=count;model.Size=Optional(dimensions);model.Quality=Optional(fidelity);model.Normalize();return model;
            };
            var test=TestImageButton(target,status,readForm);
            test.IsEnabled=!testing && !String.IsNullOrWhiteSpace(id.Text);
            id.TextChanged+=delegate{test.IsEnabled=!testing && !String.IsNullOrWhiteSpace(id.Text);};
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};actions.Children.Add(test);var cancel=LocalizedUi.Button(()=>TextResources.Get("common.cancel"));cancel.IsCancel=true;cancel.Margin=new Thickness(6,0,6,0);cancel.Click+=delegate{dialog.DialogResult=false;};actions.Children.Add(cancel);var save=Ui.Button(adding?TextResources.Get("modelConfigurationUi.discoveryModelRow.uiIcons"):TextResources.Get("modelSettings.applyEdits"),true);save.Name="SaveImageModel";actions.Children.Add(save);
            ImageGenerationProvider edited=null;
            save.Click+=delegate{edited=readForm();if(edited!=null)dialog.DialogResult=true;};
            var body=new DockPanel();DockPanel.SetDock(actions,Dock.Bottom);body.Children.Add(actions);body.Children.Add(Ui.Scroll(fields));
            DialogUi.ApplyTitled(dialog,body,true);if(dialog.ShowDialog()!=true)return;
            if(adding){
                var placeholder=draft.FirstOrDefault(p=>p.GroupId==target.GroupId && p.Connection.Model.Length==0);
                if(placeholder!=null){edited.Id=placeholder.Id;draft.Remove(placeholder);}draft.Add(edited);
                if(String.IsNullOrEmpty(activeId))activeId=edited.Id;
            }else draft[draft.IndexOf(target)]=edited;
            Reload(edited.Id);
        }
        void Load(){RefreshImageModels();}
        string Signature(){return String.Join("|",draft.Select(p=>p.Id+":"+p.Name+":"+p.Protocol+":"+p.Connection.BaseUrl+":"+p.Connection.Model+":"+p.Connection.ApiKey+":"+p.Connection.UseProxy+":"+p.Connection.ProxyAddress+":"+p.Size+":"+p.Quality+":"+p.TimeoutSeconds+":"+p.SupportsEdits+":"+p.ReferenceLimit+":"+p.AutoReferenceSupport+":"+p.AutoReferenceLimit+":"+p.ModelDisplayName)) +"/"+activeId;}
        internal bool HasUnsavedChanges{get{try{return Signature()!=saved;}catch(InvalidOperationException){return true;}}}
        internal Action<PetSettings> PrepareSave(out Action acknowledge)
        {
            var submitted=draft.Select(p=>p.Copy()).ToList();string active=activeId;string submittedSignature=Signature();acknowledge=()=>{saved=submittedSignature;RefreshProviderRows();RefreshImageModels();LocalizedUi.Set(notice,"Text",()=>(TextResources.Get("imageGenerationSettings.save.notice")));};
            return target=>{target.ImageProviders=submitted.Select(p=>p.Copy()).ToList();target.ActiveImageProviderId=active;target.EnsureImageProviders();};
        }

        internal System.Threading.Tasks.Task<bool> SaveAsync(){return pet.RunSettingsEditAsync(this,()=>SaveCoreAsync());}
        async System.Threading.Tasks.Task<bool> SaveCoreAsync()
        {
            try{Action acknowledge;var change=PrepareSave(out acknowledge);if(!await pet.PersistSettingsAsync(change)){notice.Text=pet.Notice;return false;}acknowledge();return true;}
            catch(Exception e){LocalizedUi.Set(notice,"Text",()=>(e is InvalidOperationException||e is ApiException||e is TimeoutException||e is IOException?e.Message:TextResources.Get("imageGenerationSettings.save.iOExceptionEMessage")));return false;}
        }

        bool ConfirmModelRemoval(ImageGenerationProvider entry){
            var dialog=new Window{Name="RemoveImageModelDialog",Owner=Window.GetWindow(this)};Ui.Window(dialog,TextResources.Get("modelSettings.removeModel"),460,225);
            var body=new StackPanel();body.Children.Add(Ui.Text(entry.Connection.Model,15));body.Children.Add(Ui.Text(TextResources.Get("modelSettings.media.removeOnSave"),12,Ui.Muted));
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
            var cancel=LocalizedUi.Button(()=>TextResources.Get("common.cancel"));cancel.IsCancel=true;cancel.Click+=delegate{dialog.DialogResult=false;};actions.Children.Add(cancel);
            var remove=Ui.Button(TextResources.Get("modelSettings.removeModel"));remove.Click+=delegate{dialog.DialogResult=true;};actions.Children.Add(remove);body.Children.Add(actions);
            DialogUi.ApplyTitled(dialog,body);return dialog.ShowDialog()==true;
        }
        bool ConfirmRemoveProvider(int count)
        {
            var dialog=new Window{Owner=Window.GetWindow(this),SizeToContent=SizeToContent.Height,Name="RemoveImageProviderDialog"};LocalizedUi.Window(dialog,()=>(TextResources.Get("imageGenerationSettings.confirmRemoveProvider.window")),480,210);
            var body=new StackPanel{Margin=new Thickness(24)};body.Children.Add(LocalizedUi.Text(()=>(TextResources.Get("imageGenerationSettings.confirmRemoveProvider.text")),21));var text=LocalizedUi.Text(()=>(TextResources.Format("imageGenerationSettings.confirmRemoveProvider.template",count)),14,Ui.Muted);text.TextWrapping=TextWrapping.Wrap;body.Children.Add(text);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,18,0,0)};var cancel=LocalizedUi.Button(()=>(TextResources.Get("common.cancel")));cancel.IsCancel=true;cancel.Click+=delegate{dialog.DialogResult=false;};var remove=LocalizedUi.Button(()=>(TextResources.Get("imageGenerationSettings.confirmRemoveProvider.text.alternativeA")));remove.Name="ConfirmRemoveImageProvider";remove.Click+=delegate{dialog.DialogResult=true;};actions.Children.Add(cancel);actions.Children.Add(remove);body.Children.Add(actions);DialogUi.Apply(dialog,body);return dialog.ShowDialog()==true;
        }
        public void Dispose(){disposed=true;}
    }
}
