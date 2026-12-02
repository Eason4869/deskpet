using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Dafeiyu
{
    internal sealed class CloudSyncSettingsWindow : Window
    {
        readonly CloudSyncService service;
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        readonly ComboBox profiles=new ComboBox{Name="CloudSyncProfiles",MinHeight=34};
        readonly ComboBox providers=new ComboBox{Name="CloudSyncProvider",MinHeight=34};
        readonly TextBox label=Ui.Field(""),endpoint=Ui.Field(""),account=Ui.Field(""),directory=Ui.Field(""),bucket=Ui.Field(""),region=Ui.Field("");
        readonly PasswordBox secret=new PasswordBox{Name="CloudSyncSecret",MinHeight=34,MaxLength=4096};
        readonly PasswordBox token=new PasswordBox{Name="CloudSyncToken",MinHeight=34,MaxLength=16384};
        readonly CheckBox automatic=new CheckBox{Name="CloudSyncAutomatic",Margin=new Thickness(0,12,0,3)};
        readonly CheckBox useCloud=new CheckBox{Name="CloudSyncUseCloud",Margin=new Thickness(0,6,0,3)};
        readonly TextBlock status=Ui.Text("",13),previewText=Ui.Text("",13),previewValues=Ui.Text("",12);
        readonly StackPanel form=new StackPanel(),conflicts=new StackPanel(),previewPanel=new StackPanel();
        readonly Button test,activate,sync,remove,close,resolve;
        readonly FrameworkElement endpointRow,accountRow,secretRow,bucketRow,regionRow,tokenRow;
        readonly Dictionary<string,ComboBox> choices=new Dictionary<string,ComboBox>();
        CloudConnection selected;
        CloudSyncPreview preview;
        string lastConflicts;
        bool populating,working;

        internal CloudSyncSettingsWindow(CloudSyncService service)
        {
            this.service=service;
            LocalizedUi.Window(this,()=>TextResources.Get("cloudSync.title"),620,680);
            Name="CloudSyncSettings";MinWidth=400;MinHeight=420;ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
            LocalizedUi.SetOptions(providers,()=>CloudSyncPresentation.Providers.Select(CloudSyncPresentation.Provider));
            var body=new StackPanel();
            var heading=DataManagementVisual.Header("cloud",()=>TextResources.Get("cloudSync.title"),20);
            heading.Margin=new Thickness(0,0,38,12);
            var scope=LocalizedUi.Text(()=>TextResources.Get("cloudSync.scope"),13,Ui.Muted);
            scope.Margin=new Thickness(0,0,0,10);body.Children.Add(scope);
            status.Name="CloudSyncStatus";status.Margin=new Thickness(0,0,0,10);body.Children.Add(status);
            LocalizedUi.Label(body,()=>TextResources.Get("cloudSync.settings"),profiles);
            body.Children.Add(form);
            LocalizedUi.Label(form,()=>TextResources.Get("cloudSync.provider"),providers);
            LocalizedUi.Label(form,()=>TextResources.Get("cloudSync.profileName"),label);
            endpointRow=Field(()=>TextResources.Get("cloudSync.endpoint"),endpoint);
            accountRow=Field(()=>ObjectStore?TextResources.Get("cloudSync.accessKey"):TextResources.Get("cloudSync.account"),account);
            secretRow=Field(()=>ObjectStore?TextResources.Get("cloudSync.secretKey"):TextResources.Get("cloudSync.applicationPassword"),secret);
            bucketRow=Field(()=>TextResources.Get("cloudSync.bucket"),bucket);
            regionRow=Field(()=>TextResources.Get("cloudSync.region"),region);
            tokenRow=Field(()=>TextResources.Get("cloudSync.token"),token);
            Field(()=>TextResources.Get("cloudSync.directory"),directory);
            form.Children.Add(LocalizedUi.Text(()=>TextResources.Get("cloudSync.savedCredential"),12,Ui.Muted));
            LocalizedUi.Set(automatic,"Content",()=>TextResources.Get("cloudSync.automatic"));form.Children.Add(automatic);
            automatic.Click+=delegate{
                if(!populating&&preview==null&&selected!=null&&service.Active!=null&&selected.Id==service.Active.Id&&MatchesActive())
                    Run(()=>{service.SetAutomatic(automatic.IsChecked==true);return Task.FromResult(0);});
            };
            previewPanel.Margin=new Thickness(0,12,0,0);
            previewPanel.Children.Add(previewText);
            LocalizedUi.Set(useCloud,"Content",()=>TextResources.Get("cloudSync.useCloud"));previewPanel.Children.Add(useCloud);
            var details=new Expander{Content=new ScrollViewer{Content=previewValues,MaxHeight=210,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
            LocalizedUi.Set(details,"Header",()=>TextResources.Get("cloudSync.merge"));
            previewPanel.Children.Add(details);body.Children.Add(previewPanel);
            body.Children.Add(conflicts);
            resolve=LocalizedUi.Button(()=>TextResources.Get("cloudSync.resolve"),true);
            resolve.Click+=delegate{Run(async delegate{
                var decisions=choices.Where(item=>item.Value.SelectedIndex>=0).ToDictionary(item=>item.Key,item=>item.Value.SelectedIndex==1);
                if(decisions.Count>0)await service.ResolveAsync(decisions,lifetime.Token);
            });};
            body.Children.Add(resolve);

            close=LocalizedUi.Button(()=>TextResources.Get("common.close"));close.IsCancel=true;close.Click+=delegate{Close();};
            remove=LocalizedUi.Button(()=>TextResources.Get("cloudSync.remove"));remove.Click+=delegate{
                if(selected==null)return;
                if(MessageBox.Show(this,TextResources.Get("cloudSync.removeNote"),TextResources.Get("cloudSync.remove"),MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
                Run(()=>{service.Remove(selected.Id);ReloadProfiles();return Task.FromResult(0);});
            };
            test=LocalizedUi.Button(()=>TextResources.Get("cloudSync.test"));test.Name="TestCloudSync";
            test.Click+=delegate{Run(async delegate{
                var configuration=Draft();
                preview=await service.PrepareAsync(configuration,lifetime.Token);
                previewText.Text=CloudSyncPresentation.Preview(preview);
                previewValues.Text=CloudSyncPresentation.PreviewDetails(preview);
                details.Visibility=preview.Remote==null?Visibility.Collapsed:Visibility.Visible;
                useCloud.Visibility=details.Visibility;useCloud.IsChecked=false;
                status.Text=TextResources.Get("cloudSync.verified");
            });};
            sync=LocalizedUi.Button(()=>TextResources.Get("cloudSync.syncNow"));sync.Name="CloudSyncNow";
            sync.Click+=delegate{Run(()=>service.SyncNowAsync(lifetime.Token));};
            activate=LocalizedUi.Button(()=>TextResources.Get("cloudSync.enable"),true);activate.Name="ActivateCloudSync";
            activate.Click+=delegate{Run(async delegate{
                await service.ActivateAsync(preview,automatic.IsChecked==true,useCloud.IsChecked==true,lifetime.Token);
                ReloadProfiles();
            });};
            var footer=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
            foreach(var button in new[]{remove,sync,test,close,activate}){button.Margin=new Thickness(5,3,0,3);footer.Children.Add(button);}
            var grid=new Grid{Margin=new Thickness(20)};
            grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var scroll=Ui.Scroll(body);scroll.Name="CloudSyncScroll";
            grid.Children.Add(heading);
            Grid.SetRow(scroll,1);grid.Children.Add(scroll);
            Grid.SetRow(footer,2);grid.Children.Add(footer);
            DialogUi.Apply(this,grid);
            profiles.SelectionChanged+=delegate{if(!populating)LoadProfile();};
            providers.SelectionChanged+=delegate{
                if(populating)return;
                region.Text=Provider=="r2"?"auto":Provider=="s3"?"us-east-1":"";
                InvalidatePreview();RefreshProvider();
            };
            foreach(var input in new[]{label,endpoint,account,directory,bucket,region})input.TextChanged+=delegate{if(!populating)InvalidatePreview();};
            secret.PasswordChanged+=delegate{if(!populating)InvalidatePreview();};
            token.PasswordChanged+=delegate{if(!populating)InvalidatePreview();};
            service.Changed+=ServiceChanged;
            Closed+=delegate{service.Changed-=ServiceChanged;lifetime.Cancel();lifetime.Dispose();};
            ReloadProfiles();
        }

        FrameworkElement Field(Func<string> caption,FrameworkElement input)
        {
            var section=new StackPanel();LocalizedUi.Label(section,caption,input);LocalizedUi.Automation(input,caption);form.Children.Add(section);
            return section;
        }
        string Provider{get{int index=providers.SelectedIndex;return index<0?"nextcloud":CloudSyncPresentation.Providers[index];}}
        bool ObjectStore{get{return Provider=="s3"||Provider=="r2";}}
        bool Current{get{return selected!=null&&service.Active!=null&&selected.Id==service.Active.Id;}}

        void ReloadProfiles()
        {
            populating=true;
            profiles.ItemsSource=new[]{TextResources.Get("cloudSync.newProfile")}.Concat(service.Profiles.Select(profile=>String.IsNullOrWhiteSpace(profile.Label)?CloudSyncPresentation.Provider(profile.Provider):profile.Label)).ToArray();
            profiles.SelectedIndex=service.Active==null?0:service.Profiles.IndexOf(service.Active)+1;
            populating=false;
            LoadProfile();
        }
        void LoadProfile()
        {
            int index=profiles.SelectedIndex-1;
            selected=index>=0&&index<service.Profiles.Count?service.Profiles[index]:null;
            populating=true;
            providers.SelectedIndex=selected==null?0:Math.Max(0,Array.IndexOf(CloudSyncPresentation.Providers,selected.Provider));
            label.Text=selected==null?"":selected.Label??"";
            endpoint.Text=selected==null?"":selected.Endpoint??"";
            account.Text=selected==null?"":selected.User??"";
            directory.Text=selected==null?"DeskPet":selected.Directory??"";
            bucket.Text=selected==null?"":selected.Bucket??"";
            region.Text=selected==null?"":selected.Region??"";
            secret.Clear();token.Clear();automatic.IsChecked=Current&&service.Automatic;
            populating=false;
            InvalidatePreview();RefreshProvider();ServiceChanged();
        }
        void RefreshProvider()
        {
            endpointRow.Visibility=Provider=="webdav"||Provider=="nextcloud"||Provider=="r2"?Visibility.Visible:Visibility.Collapsed;
            bucketRow.Visibility=regionRow.Visibility=tokenRow.Visibility=ObjectStore?Visibility.Visible:Visibility.Collapsed;
            LocalizedUi.Set(((StackPanel)accountRow).Children[0],"Text",()=>ObjectStore?TextResources.Get("cloudSync.accessKey"):TextResources.Get("cloudSync.account"));
            LocalizedUi.Set(((StackPanel)secretRow).Children[0],"Text",()=>ObjectStore?TextResources.Get("cloudSync.secretKey"):TextResources.Get("cloudSync.applicationPassword"));
        }
        CloudConnection Draft()
        {
            var configuration=new CloudConnection{Id=selected==null?null:selected.Id,Provider=Provider,Label=label.Text.Trim(),
                Endpoint=endpointRow.Visibility==Visibility.Visible?endpoint.Text.Trim():"",User=account.Text.Trim(),Directory=directory.Text.Trim(),
                Region=ObjectStore?region.Text.Trim():"",Bucket=ObjectStore?bucket.Text.Trim():""};
            configuration.SetCredentials(selected,secret.Password,token.Password);
            return configuration;
        }
        bool MatchesActive()
        {
            if(!Current||!String.IsNullOrEmpty(secret.Password)||!String.IsNullOrEmpty(token.Password))return false;
            var draft=Draft();
            return draft.Provider==selected.Provider&&draft.Endpoint==selected.Endpoint&&draft.User==selected.User&&
                draft.Directory==selected.Directory&&draft.Region==selected.Region&&draft.Bucket==selected.Bucket;
        }

        void InvalidatePreview(){preview=null;RefreshActions();}
        void RefreshActions()
        {
            bool ready=!working&&!service.Busy;
            form.IsEnabled=profiles.IsEnabled=!working;
            test.IsEnabled=ready;
            activate.IsEnabled=ready&&preview!=null;
            sync.IsEnabled=ready&&Current&&MatchesActive();
            remove.IsEnabled=ready&&selected!=null;
            resolve.IsEnabled=ready;
            previewPanel.Visibility=preview==null?Visibility.Collapsed:Visibility.Visible;
        }
        async void Run(Func<Task> action)
        {
            if(working)return;
            working=true;RefreshActions();
            string error=null;
            try{await action();}
            catch(OperationCanceledException){}
            catch(CloudSyncException failure){error=CloudSyncPresentation.Status(failure.Code);}
            catch(System.IO.IOException){error=TextResources.Get("cloudSync.failed");}
            catch(UnauthorizedAccessException){error=TextResources.Get("cloudSync.failed");}
            finally{working=false;}
            if(!IsLoaded)return;
            if(error!=null){preview=null;status.Text=error;}
            else if(preview==null)status.Text=CloudSyncPresentation.Status(service);
            RefreshActions();
        }
        void ServiceChanged()
        {
            if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(ServiceChanged));return;}
            if(!working&&preview==null)status.Text=CloudSyncPresentation.Status(service);
            var list=Current?service.Conflicts:new List<CloudSyncConflict>();
            string identity=String.Join("|",list.Select(item=>CloudSyncJson.Hash(item.Key+"\n"+item.Local+"\n"+item.Remote)));
            if(lastConflicts!=identity){
                lastConflicts=identity;
                conflicts.Children.Clear();choices.Clear();
                foreach(var item in list){
                    var choice=new ComboBox{MinHeight=32};
                    LocalizedUi.SetOptions(choice,()=>new[]{TextResources.Get("cloudSync.local")+" · "+CloudSyncPresentation.Value(item.Key,item.Local),
                        TextResources.Get("cloudSync.remote")+" · "+CloudSyncPresentation.Value(item.Key,item.Remote)});
                    LocalizedUi.Label(conflicts,()=>CloudSyncPresentation.Field(item.Key),choice);choices.Add(item.Key,choice);
                }
            }
            resolve.Visibility=choices.Count==0?Visibility.Collapsed:Visibility.Visible;
            RefreshActions();
        }

        internal static FrameworkElement Card(PetWindow pet)
        {
            var service=pet.CloudSync;
            var button=LocalizedUi.Button(()=>TextResources.Get("cloudSync.settings"));
            button.Name="CloudSyncSettingsButton";DataManagementVisual.Button(button);
            button.Click+=delegate{new CloudSyncSettingsWindow(service){Owner=Window.GetWindow(button)}.ShowDialog();};
            var row=DataManagementVisual.ActionRow("cloud",()=>TextResources.Get("cloudSync.title"),()=>CloudSyncPresentation.Status(service),button);
            var card=DataManagementVisual.Card(row);card.Name="CloudSyncCard";
            // ActionRow's text is localized. Rebind its status line when the
            // background synchronization state changes as well.
            var grid=(Grid)row;
            var status=((StackPanel)grid.Children.Cast<UIElement>().First(item=>item is StackPanel)).Children[1] as TextBlock;
            Action refresh=()=>{if(status!=null)LocalizedUi.Set(status,"Text",()=>CloudSyncPresentation.Status(service));};
            card.Loaded+=delegate{service.Changed+=refresh;refresh();};
            card.Unloaded+=delegate{service.Changed-=refresh;};
            return card;
        }
    }
}
