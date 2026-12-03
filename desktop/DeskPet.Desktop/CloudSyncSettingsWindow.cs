using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Dafeiyu;

namespace DeskPet.Desktop;

internal sealed class CloudSyncSettingsWindow : Window
{
    const string NutstoreEndpoint="https://dav.jianguoyun.com/dav/";
    readonly CloudSyncService service;
    readonly CancellationTokenSource lifetime=new();
    readonly ComboBox profiles=new(){Name="CloudSyncProfiles",HorizontalAlignment=HorizontalAlignment.Stretch};
    readonly UniformGrid cards=new(){Name="CloudProviderCards",Columns=2};
    readonly StackPanel picker,editor;
    readonly StackPanel identity=new(){Orientation=Orientation.Horizontal,Spacing=10};
    readonly Button back;
    string providerId="nextcloud";
    bool picking;
    readonly TextBox label=new(){Name="CloudSyncProfileName",MaxLength=100};
    readonly TextBox endpoint=new(){Name="CloudSyncEndpoint",MaxLength=2048,PlaceholderText="https://"};
    readonly TextBox account=new(){Name="CloudSyncAccount",MaxLength=320};
    readonly TextBox secret=new(){Name="CloudSyncSecret"};
    readonly TextBox token=new(){Name="CloudSyncToken"};
    readonly TextBox directory=new(){Name="CloudSyncDirectory",MaxLength=512};
    readonly TextBox bucket=new(){Name="CloudSyncBucket",MaxLength=63};
    readonly TextBox region=new(){Name="CloudSyncRegion",MaxLength=48};
    readonly CheckBox automatic=new(){Name="CloudSyncAutomatic"};
    readonly StackPanel form,accountRow,secretRow,conflictRows;
    readonly Border activationCard,conflictCard;
    readonly Control endpointRow,objectStoreRows,tokenRow,providerHelp;
    readonly TextBlock status,notice,previewSummary,previewValues;
    readonly Button test,enable,merge,useCloud,syncNow,remove,resolve;
    readonly Dictionary<string,bool> decisions=new(StringComparer.Ordinal);
    CloudSyncConflict[] shownConflicts=Array.Empty<CloudSyncConflict>();
    CloudSyncPreview? preview;
    CloudConnection? selected;
    bool refreshing,dirty,busy,closed;
    string? noticeCode;

    internal Task PendingOperation {get;private set;}=Task.CompletedTask;
    string ProviderId=>providerId;
    bool IsObjectStore=>ProviderId is "s3" or "r2";
    bool IsActiveProfile=>selected!=null&&selected.Id==service.Active?.Id;

    internal CloudSyncSettingsWindow(CloudSyncService service)
    {
        this.service=service;
        Name="CloudSyncSettingsWindow";
        LocalizedUi.Set(this,"Title",()=>TextResources.Get("cloudSync.title"));
        Width=620;Height=690;MinWidth=360;MinHeight=340;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        status=SettingsVisual.Text(()=>CloudSyncPresentation.Status(service),13,true);
        status.Name="CloudSyncStatus";
        notice=SettingsVisual.Text(NoticeText,13,true);
        notice.Name="CloudSyncNotice";


        endpointRow=Field(()=>TextResources.Get("cloudSync.endpoint"),endpoint);
        var objectStore=new Grid{ColumnDefinitions=new ColumnDefinitions("2*,*"),ColumnSpacing=10};
        var regionRow=Field(()=>TextResources.Get("cloudSync.region"),region);
        objectStore.Children.Add(Field(()=>TextResources.Get("cloudSync.bucket"),bucket));
        Grid.SetColumn(regionRow,1);objectStore.Children.Add(regionRow);
        objectStoreRows=objectStore;
        tokenRow=Field(()=>TextResources.Get("cloudSync.token"),ProtectedField(token));
        providerHelp=SettingsVisual.Text(()=>CloudSyncPresentation.SetupHelp(ProviderId),12,true);
        accountRow=Field(AccountCaption,account);
        secretRow=Field(SecretCaption,ProtectedField(secret));
        form=Ui.Column(Field(()=>TextResources.Get("cloudSync.profileName"),label),
            providerHelp,endpointRow,objectStoreRows,accountRow,secretRow,
            tokenRow,Field(()=>TextResources.Get("cloudSync.directory"),directory),
            SettingsVisual.CheckRow(()=>TextResources.Get("cloudSync.automatic"),automatic));

        test=SettingsVisual.Button(()=>TextResources.Get("cloudSync.test"),()=>Start(TestAsync));
        test.Name="CloudSyncTest";
        syncNow=SettingsVisual.Button(()=>TextResources.Get("cloudSync.syncNow"),()=>Start(SyncAsync));
        syncNow.Name="CloudSyncNow";
        remove=SettingsVisual.Button(()=>TextResources.Get("cloudSync.remove"),()=>{_=ConfirmRemoveAsync();},true);
        remove.Name="CloudSyncRemove";
        enable=Primary(()=>TextResources.Get("cloudSync.enable"),()=>Start(cancel=>ActivateAsync(false,cancel)));
        enable.Name="CloudSyncEnable";
        merge=Primary(()=>TextResources.Get("cloudSync.merge"),()=>Start(cancel=>ActivateAsync(false,cancel)));
        merge.Name="CloudSyncMerge";
        useCloud=SettingsVisual.Button(()=>TextResources.Get("cloudSync.useCloud"),()=>Start(cancel=>ActivateAsync(true,cancel)));
        useCloud.Name="CloudSyncUseCloud";
        previewSummary=SettingsVisual.Text("",14);
        previewSummary.Name="CloudSyncPreviewSummary";
        previewValues=SettingsVisual.Text("",12,true);
        previewValues.Name="CloudSyncPreviewDetails";
        activationCard=SettingsVisual.Card(Ui.Column(previewSummary,previewValues,SettingsVisual.Wrap(merge,useCloud,enable)));

        resolve=Primary(()=>TextResources.Get("cloudSync.resolve"),()=>Start(ResolveAsync));
        resolve.Name="CloudSyncResolve";
        conflictRows=new StackPanel{Spacing=9,Name="CloudSyncConflictRows"};
        conflictCard=SettingsVisual.Card(Ui.Column(SettingsVisual.Header("warning",()=>CloudSyncPresentation.Status("conflict")),conflictRows,resolve));
        conflictCard.Name="CloudSyncConflictSection";

        var close=SettingsVisual.Button(()=>TextResources.Get("common.close"),Close);
        close.Name="CloseCloudSyncSettings";
        close.VerticalAlignment=VerticalAlignment.Top;
        var footer=new DockPanel{Margin=new Thickness(0,12,0,0)};
        DockPanel.SetDock(close,Dock.Right);footer.Children.Add(close);
        footer.Children.Add(SettingsVisual.Wrap(test,syncNow,remove));
        var heading=SettingsVisual.Header("cloud",()=>TextResources.Get("cloudSync.title"),21);
        foreach(var id in CloudSyncPresentation.Providers){
            var card=SettingsVisual.Button("",()=>LoadProfile(null,id));
            card.Name="ChooseCloud_"+id;card.Padding=new Thickness(18,8,14,8);card.Margin=new Thickness(3);card.MinHeight=66;
            card.HorizontalAlignment=card.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var caption=SettingsVisual.Text(()=>CloudSyncPresentation.Provider(id),14);
            var type=SettingsVisual.Text(()=>id is "s3" or "r2"?"S3 API":id=="webdav"?"HTTPS":"WebDAV",11,true);
            var content=new Grid{ColumnDefinitions=new ColumnDefinitions("32,12,*")};
            var logo=CloudLogo(id);logo.HorizontalAlignment=HorizontalAlignment.Center;content.Children.Add(logo);
            var labels=Ui.Column(caption,type);labels.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(labels,2);content.Children.Add(labels);
            card.Content=content;LocalizedUi.Automation(card,()=>CloudSyncPresentation.Provider(id));
            cards.Children.Add(card);
        }
        back=SettingsVisual.Button(()=>TextResources.Get("common.back"),()=>{profiles.SelectedIndex=0;LoadProfile(null);});back.Name="CloudProviderBack";
        back.HorizontalAlignment=HorizontalAlignment.Left;
        picker=Ui.Column(profiles,SettingsVisual.Text(()=>TextResources.Get("cloudSync.provider"),16),SettingsVisual.Text(()=>TextResources.Get("cloudSync.scope"),13,true),cards);
        editor=Ui.Column(back,identity,SettingsVisual.Card(form),activationCard,conflictCard);
        var body=Ui.Column(picker,editor);
        SizeChanged+=(_,e)=>{cards.Columns=e.NewSize.Width>=520?2:1;};
        LocalizedUi.Automation(profiles,()=>TextResources.Get("cloudSync.profileName"));
        body.Margin=new Thickness(0,0,6,0);
        var scroll=new ScrollViewer{Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var layout=new Grid{Margin=new Thickness(22),RowDefinitions=new RowDefinitions("Auto,*,Auto")};
        layout.Children.Add(Ui.Column(heading,status,notice));
        layout.Children[0].Margin=new Thickness(0,0,34,14);
        Grid.SetRow(scroll,1);layout.Children.Add(scroll);
        Grid.SetRow(footer,2);layout.Children.Add(footer);
        DialogUi.Apply(this,layout,true);

        profiles.SelectionChanged+=(_,_)=>{if(!refreshing)LoadProfile((profiles.SelectedItem as ComboBoxItem)?.Tag as CloudConnection);};
        foreach(var input in new[]{label,endpoint,account,secret,token,directory,bucket,region})
            input.PropertyChanged+=(_,change)=>{if(change.Property==TextBox.TextProperty)EditDraft();};
        Closed+=(_,_)=>
        {
            closed=true;
            service.Changed-=ServiceChanged;
            lifetime.Cancel();lifetime.Dispose();
            secret.Text=token.Text="";
        };
        service.Changed+=ServiceChanged;
        LoadProfiles(service.Active?.Id);
    }

    static readonly Dictionary<string,Avalonia.Media.Imaging.Bitmap> logos=new();
    static Control CloudLogo(string id){
        if(id=="webdav")return new TextBlock{Text="DAV",FontSize=11,VerticalAlignment=VerticalAlignment.Center};
        if(!logos.TryGetValue(id,out var bitmap)){
            using var file=SpriteAssets.OpenAsset("provider-logos.json");
            using var artwork=System.Text.Json.JsonDocument.Parse(file);
            var encoded=artwork.RootElement.GetProperty("icons").GetProperty("cloud_"+id).GetProperty("bitmap").GetString()!;
            using var data=new MemoryStream(Convert.FromBase64String(encoded));logos[id]=bitmap=new Avalonia.Media.Imaging.Bitmap(data);
        }
        return new Image{Source=bitmap,Width=30,Height=30,Stretch=Stretch.Uniform,VerticalAlignment=VerticalAlignment.Center};
    }

    static ComboBoxItem Choice(object? value,Func<string> caption)=>
        new(){Tag=value,Content=SettingsVisual.Text(caption,13)};

    static StackPanel Field(Func<string> caption,Control field)
    {
        LocalizedUi.Automation(field,caption);
        return new StackPanel{Spacing=4,Children={SettingsVisual.Text(caption,13),field}};
    }

    static Control ProtectedField(TextBox input)=>new SecretField(input);
    string AccountCaption()=>IsObjectStore?TextResources.Get("cloudSync.accessKey"):TextResources.Get("cloudSync.account");
    string SecretCaption()=>IsObjectStore?TextResources.Get("cloudSync.secretKey"):TextResources.Get("cloudSync.applicationPassword");

    static Button Primary(Func<string> caption,Action click)
    {
        var button=SettingsVisual.Button(caption,click);
        button.Background=DesktopTheme.Brush("#466CFF");
        button.BorderBrush=button.Background;
        button.Foreground=Brushes.White;
        ((TextBlock)button.Content!).Foreground=Brushes.White;
        return button;
    }

    void LoadProfiles(string? id)
    {
        refreshing=true;
        var items=new[]{Choice(null,()=>TextResources.Get("cloudSync.newProfile"))}.Concat(service.Profiles.Select(profile=>
            Choice(profile,()=>String.IsNullOrWhiteSpace(profile.Label)?CloudSyncPresentation.Provider(profile.Provider):profile.Label))).ToArray();
        profiles.ItemsSource=items;
        profiles.SelectedItem=items.FirstOrDefault(item=>item.Tag is CloudConnection profile&&profile.Id==id)??items[0];
        refreshing=false;
        LoadProfile((profiles.SelectedItem as ComboBoxItem)?.Tag as CloudConnection);
    }

    void LoadProfile(CloudConnection? connection,string? newProvider=null)
    {
        refreshing=true;
        selected=connection;
        picking=connection==null&&newProvider==null;
        providerId=connection?.Provider??newProvider??"nextcloud";
        profiles.IsVisible=service.Profiles.Count>0;
        picker.IsVisible=picking;editor.IsVisible=!picking;
        identity.Children.Clear();if(!picking){identity.Children.Add(CloudLogo(providerId));identity.Children.Add(SettingsVisual.Text(()=>CloudSyncPresentation.Provider(ProviderId),18));}
        secret.RevealPassword=token.RevealPassword=false;
        label.Text=connection?.Label??"";
        endpoint.Text=ProviderId=="nutstore"?NutstoreEndpoint:connection?.Endpoint??"";
        account.Text=connection?.User??"";
        secret.Text=token.Text="";
        directory.Text=connection?.Directory??"DeskPet";
        bucket.Text=connection?.Bucket??"";
        region.Text=connection?.Region??(ProviderId=="s3"?"us-east-1":ProviderId=="r2"?"auto":"");
        automatic.IsChecked=IsActiveProfile&&service.Automatic;
        refreshing=dirty=false;
        preview=null;
        SetNotice(null);
        decisions.Clear();
        shownConflicts=Array.Empty<CloudSyncConflict>();
        conflictRows.Children.Clear();
        ShowProviderFields();
        ServiceChanged();
    }

    void ShowProviderFields()
    {
        endpoint.IsReadOnly=ProviderId=="nutstore";
        endpointRow.IsVisible=ProviderId is not ("s3" or "nutstore");
        objectStoreRows.IsVisible=tokenRow.IsVisible=IsObjectStore;
        LocalizedUi.Set(providerHelp,"Text",()=>CloudSyncPresentation.SetupHelp(ProviderId));
        LocalizedUi.Set(accountRow.Children[0],"Text",AccountCaption);
        LocalizedUi.Set(secretRow.Children[0],"Text",SecretCaption);
        LocalizedUi.Automation(account,AccountCaption);
        LocalizedUi.Automation(secret,SecretCaption);
    }

    void EditDraft()
    {
        if(refreshing||closed)return;
        preview=null;
        dirty=true;
        SetNotice(null);
        UpdateControls();
    }

    CloudConnection ReadProfile()
    {
        var draft=new CloudConnection{
            Id=selected?.Id,Label=label.Text?.Trim(),Provider=ProviderId,
            Endpoint=ProviderId is "s3" or "nutstore"?"":endpoint.Text?.Trim(),User=account.Text?.Trim(),
            Directory=directory.Text?.Trim(),Bucket=IsObjectStore?bucket.Text?.Trim():"",Region=IsObjectStore?region.Text?.Trim():""
        };
        draft.SetCredentials(selected,secret.Text??"",IsObjectStore?token.Text??"":"");
        return draft;
    }

    bool SameCredentialScope()=>selected!=null&&selected.Provider==ProviderId&&
        (selected.Endpoint??"")==((ProviderId is "s3" or "nutstore")?"":endpoint.Text?.Trim()??"")&&
        (selected.User??"")== (account.Text?.Trim()??"")&&(!IsObjectStore||
        (selected.Bucket??"")== (bucket.Text?.Trim()??"")&&(selected.Region??"")== (region.Text?.Trim()??""));

    void UpdateControls()
    {
        profiles.IsEnabled=form.IsEnabled=back.IsEnabled=!busy;test.IsVisible=!picking;
        bool ready=!busy&&!service.Busy;
        test.IsEnabled=ready;
        syncNow.IsEnabled=ready&&IsActiveProfile&&!dirty;
        remove.IsEnabled=ready&&selected!=null;
        syncNow.IsVisible=IsActiveProfile;
        remove.IsVisible=selected!=null;
        enable.IsVisible=preview!=null&&preview.Remote==null;
        merge.IsVisible=useCloud.IsVisible=preview?.Remote!=null;
        enable.IsEnabled=merge.IsEnabled=useCloud.IsEnabled=ready&&preview!=null;
        activationCard.IsVisible=preview!=null;
        conflictCard.IsVisible=IsActiveProfile&&!dirty&&shownConflicts.Length>0;
        conflictRows.IsEnabled=ready;
        resolve.IsEnabled=ready&&decisions.Count>0;
        LocalizedUi.Set(previewSummary,"Text",()=>preview==null?"":CloudSyncPresentation.Preview(preview));
        LocalizedUi.Set(previewValues,"Text",()=>preview==null?"":CloudSyncPresentation.PreviewDetails(preview));
        LocalizedUi.Set(secret,"PlaceholderText",()=>SameCredentialScope()&&!String.IsNullOrEmpty(selected?.ProtectedSecret)?TextResources.Get("cloudSync.savedCredential"):"");
        LocalizedUi.Set(token,"PlaceholderText",()=>SameCredentialScope()&&!String.IsNullOrEmpty(selected?.ProtectedToken)?TextResources.Get("cloudSync.savedCredential"):"");
    }

    void ServiceChanged()
    {
        if(closed)return;
        if(!Dispatcher.UIThread.CheckAccess()){Dispatcher.UIThread.Post(ServiceChanged);return;}
        LocalizedUi.Set(status,"Text",()=>CloudSyncPresentation.Status(service));
        var conflicts=IsActiveProfile?service.Conflicts.ToArray():Array.Empty<CloudSyncConflict>();
        if(shownConflicts.Length!=conflicts.Length||shownConflicts.Where((shown,index)=>
            shown.Key!=conflicts[index].Key||shown.Local!=conflicts[index].Local||shown.Remote!=conflicts[index].Remote).Any())
        {
            decisions.Clear();
            shownConflicts=conflicts;
            conflictRows.Children.Clear();
            foreach(var conflict in shownConflicts)conflictRows.Children.Add(ConflictRow(conflict));
        }
        UpdateControls();
    }

    Control ConflictRow(CloudSyncConflict conflict)
    {
        var field=SettingsVisual.Text(()=>CloudSyncPresentation.Field(conflict.Key),13);
        field.FontWeight=FontWeight.SemiBold;
        var cells=new Grid{ColumnDefinitions=new ColumnDefinitions("*,*"),ColumnSpacing=8};
        var local=ConflictOption(conflict,false,()=>TextResources.Get("cloudSync.local"));
        var remote=ConflictOption(conflict,true,()=>TextResources.Get("cloudSync.remote"));
        cells.Children.Add(local);Grid.SetColumn(remote,1);cells.Children.Add(remote);
        return SettingsVisual.Card(Ui.Column(field,cells));
    }

    RadioButton ConflictOption(CloudSyncConflict conflict,bool remote,Func<string> caption)
    {
        Func<string> value=()=>CloudSyncPresentation.Value(conflict.Key,remote?conflict.Remote:conflict.Local);
        var choice=new RadioButton{GroupName=conflict.Key,
            Content=Ui.Column(SettingsVisual.Text(caption,13),SettingsVisual.Text(value,12,true))};
        LocalizedUi.Automation(choice,()=>caption()+" · "+value());
        choice.IsCheckedChanged+=(_,_)=>{if(choice.IsChecked==true){decisions[conflict.Key]=remote;UpdateControls();}};
        return choice;
    }

    string NoticeText()=>noticeCode==null?"":noticeCode=="verified"?TextResources.Get("cloudSync.verified"):CloudSyncPresentation.Status(noticeCode);
    void SetNotice(string? code){noticeCode=code;LocalizedUi.Set(notice,"Text",NoticeText);notice.IsVisible=code!=null;}
    void Start(Func<CancellationToken,Task> action){if(!busy&&!closed)PendingOperation=RunAsync(action);}

    async Task RunAsync(Func<CancellationToken,Task> action)
    {
        busy=true;
        SetNotice("syncing");
        UpdateControls();
        try{await action(lifetime.Token);}
        catch(OperationCanceledException){if(!closed)SetNotice(null);}
        catch(CloudSyncException error){if(!closed){preview=null;SetNotice(error.Code);}}
        catch(Exception error)when(error is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {if(!closed)SetNotice("storage");}
        finally{busy=false;if(!closed)ServiceChanged();}
    }

    async Task TestAsync(CancellationToken cancel)
    {
        preview=null;
        var result=await service.PrepareAsync(ReadProfile(),cancel);
        if(closed)return;
        preview=result;
        SetNotice("verified");
        Dispatcher.UIThread.Post(()=>{if(!closed&&preview==result)activationCard.BringIntoView();},DispatcherPriority.Loaded);
    }

    async Task ActivateAsync(bool selectCloud,CancellationToken cancel)
    {
        var confirmed=preview;
        if(confirmed==null)return;
        await service.ActivateAsync(confirmed,automatic.IsChecked==true,selectCloud,cancel);
        if(!closed)LoadProfiles(confirmed.Profile.Id);
    }

    async Task SyncAsync(CancellationToken cancel){await service.SyncNowAsync(cancel);if(!closed)SetNotice(null);}
    async Task ResolveAsync(CancellationToken cancel)
    {
        await service.ResolveAsync(new Dictionary<string,bool>(decisions),cancel);
        if(!closed)SetNotice(null);
    }

    async Task ConfirmRemoveAsync()
    {
        var id=selected?.Id;
        if(id==null||busy||service.Busy)return;
        var dialog=new DataActionConfirmationWindow(TextResources.Get("cloudSync.remove"),TextResources.Get("cloudSync.removeNote"),()=>
        {
            service.Remove(id);
            LoadProfiles(service.Active?.Id);
            return Task.FromResult(CloudSyncPresentation.Status(service));
        });
        await dialog.ShowDialog(this);
    }
}
