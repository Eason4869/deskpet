using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dafeiyu
{
    public sealed partial class TextProviderEditor
    {
        static TextBlock Glyph(int code,double size,Brush color)
        {
            return new TextBlock{Text=Char.ConvertFromUtf32(code),FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize=size,Foreground=color,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        }
        static Button GlyphButton(int code,Func<string> label)
        {
            var button=Ui.Button("");button.Content=Glyph(code,14,Ui.Muted);button.BorderThickness=new Thickness(0);
            button.BorderBrush=Brushes.Transparent;button.Background=Brushes.Transparent;LocalizedUi.Set(button,"ToolTip",label);
            System.Windows.Automation.AutomationProperties.SetName(button,label());return button;
        }
        static Button AddButton(Func<string> text)
        {
            var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            row.Children.Add(Glyph(0xE710,13,Ui.Blue));
            var label=LocalizedUi.Text(text,13);label.Margin=new Thickness(6,0,0,0);row.Children.Add(label);
            var button=Ui.Button("");button.Content=row;return button;
        }
        static bool IsSubscription(TextProviderSettings provider)
        {
            return AuthorizationAccounts.Protocols.Contains(provider.Connection.Protocol);
        }

        readonly Dictionary<string,string> sharedViews=new Dictionary<string,string>();
        internal static string AccountFingerprint(TextProviderSettings value)
        {
            return ProviderBytes(new ServiceProviderSettings{Providers=new List<TextProviderSettings>{value}});
        }
        internal void SyncSharedAccount(TextProviderSettings shared,bool remove)
        {
            var existing=drafts.Find(p=>p.Id==shared.Id||p.Connection.AccountProviderId==shared.Id);
            if(existing==null){
                if(remove)return;
                var copy=SharedProviderWithoutModels(shared);
                drafts.Add(copy);sharedViews[copy.Id]=AccountFingerprint(copy);RefreshProviders();return;
            }
            if(remove){
                drafts.Remove(existing);sharedViews.Remove(existing.Id);
                if(drafts.Count==0){var blank=new TextProviderSettings();drafts.Add(blank);emptyInitialIds.Add(blank.Id);}
                if(activeId==existing.Id)activeId=drafts[0].Id;
                if(selected==existing)Show(drafts[0]);else RefreshProviders();
            }else{
                string original;
                bool unmodified=sharedViews.TryGetValue(existing.Id,out original) && original==AccountFingerprint(existing);
                existing.Name=shared.Name;
                CopySharedAuthentication(shared,existing.Connection);
                if(unmodified)sharedViews[existing.Id]=AccountFingerprint(existing);
                if(selected==existing)Show(existing);else RefreshProviders();
            }
            RefreshApplied();
        }

        internal static TextProviderSettings SharedProviderWithoutModels(TextProviderSettings shared)
        {
            var source=shared.Connection;
            var provider=new TextProviderSettings{Id=shared.Id,Name=shared.Name,BrandId=shared.BrandId,
                Connection=new ConnectionSettings{BaseUrl=source.BaseUrl,Protocol=source.Protocol,EncryptedKey=source.EncryptedKey}};
            CopySharedAuthentication(shared,provider.Connection);
            provider.Normalize();
            return provider;
        }

        internal static void CopySharedAuthentication(TextProviderSettings shared,ConnectionSettings destination)
        {
            var source=shared.Connection;
            destination.AccountProviderId=shared.Id;AuthorizationAccounts.CopyBinding(destination,source);
            destination.OAuthProxyMode=source.OAuthProxyMode;destination.UseProxy=source.UseProxy;destination.ProxyAddress=source.ProxyAddress;
        }
        void RefreshApplied()
        {
            var saved=baseline.Providers.Find(p=>p.Id==baseline.ActiveProviderId);
            var pending=drafts.Find(p=>p.Id==activeId);
            LocalizedUi.Set(appliedCaption,"Text",()=>TextResources.Get("modelSettings.applied")+
                (saved==null||String.IsNullOrEmpty(saved.Connection.Model)?"":" \u00b7 "+ProviderIdentity.DisplayName(saved)));
            LocalizedUi.Set(applied,"Text",()=>ModelLabel(saved));
            bool pendingChange=saved==null || pending==null || saved.Id!=pending.Id || ModelLabel(saved)!=ModelLabel(pending);
            bool hasApplied=saved!=null && !String.IsNullOrWhiteSpace(saved.Connection.Model);
            appliedBadge.Visibility=hasApplied||pendingChange?Visibility.Visible:Visibility.Collapsed;
            appliedBadge.Background=pendingChange?Ui.Pale:ThemeManager.Brush("#EAF6EF","#233E35");
            appliedState.Foreground=pendingChange?Ui.Blue:ThemeManager.Brush("#247453","#8DD3AB");
            LocalizedUi.Set(appliedState,"Text",()=>{
                if(saved==null||pending==null||saved.Id!=pending.Id||ModelLabel(saved)!=ModelLabel(pending))
                    return TextResources.Get("modelSettings.pending")+" \u00b7 "+ModelLabel(pending);
                return String.IsNullOrEmpty(saved.Connection.Model)?"":"\u25cf  "+TextResources.Get("modelSettings.inUse");
            });
        }
        static string ModelLabel(TextProviderSettings provider)
        {
            if(provider==null || String.IsNullOrEmpty(provider.Connection.Model))return TextResources.Get("modelSettings.unset");
            return provider.DisplayName(provider.Connection.Model);
        }

        void AddProviderGroup(bool subscription)
        {
            if(subscription && !drafts.Exists(p=>IsSubscription(p)))return;
            var title=LocalizedUi.Text(()=>subscription?TextResources.Get("modelSettings.subscriptions"):TextResources.Get("modelSettings.apiProviders"),11,Ui.Muted);
            if(subscription){
                title.Margin=new Thickness(2,8,0,4);
                var divider=new Border{BorderBrush=ThemeManager.Brush("#E1E7F0","#43526D"),BorderThickness=new Thickness(0,1,0,0),Child=title};
                providers.Items.Add(new ListBoxItem{Content=divider,IsEnabled=false,Focusable=false,Padding=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch});
            }
            foreach(var provider in drafts)
            {
                if(IsEmptyInitial(provider) || IsSubscription(provider)!=subscription)continue;
                var row=new DockPanel();
                var remove=GlyphButton(0xE74D,()=>TextResources.Get("textProviderEditor.textProviderEditor.text.alternativeC"));
                remove.Name=N("RemoveTextProvider");remove.Width=remove.Height=remove.MinHeight=24;remove.Padding=new Thickness(3);
                remove.Click+=delegate{RemoveProvider(provider);};DockPanel.SetDock(remove,Dock.Right);
                var edit=GlyphButton(0xE713,()=>TextResources.Get("textProviderEditor.show.text.alternativeA"));
                edit.Name=N("EditTextProvider");edit.Width=edit.Height=edit.MinHeight=24;edit.Padding=new Thickness(3);
                edit.Click+=delegate{Capture(false);if(EditConnection(provider)){Show(provider);if(IsSubscription(provider)&&SharedAccountChanged!=null)SharedAccountChanged(provider,false);RaiseChanged();}};
                DockPanel.SetDock(edit,Dock.Right);row.Children.Add(edit);row.Children.Add(remove);
                var logo=ProviderLogo.Create(provider.Connection.BaseUrl,provider.Name,26,provider.BrandId);logo.Margin=new Thickness(4,0,9,0);
                DockPanel.SetDock(logo,Dock.Left);row.Children.Add(logo);
                var name=LocalizedUi.Text(()=>ProviderIdentity.DisplayName(provider),13);name.FontWeight=FontWeights.Bold;name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;name.VerticalAlignment=VerticalAlignment.Center;
                var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center};labels.Children.Add(name);
                labels.Children.Add(LocalizedUi.Text(()=>provider.Id==activeId?TextResources.Get("modelSettings.inUse"):
                    unsavedProviders.Contains(provider.Id)?TextResources.Get("modelSettings.pending"):
                    IsSubscription(provider)?(String.IsNullOrEmpty(provider.Connection.OAuthRegistrationId)?TextResources.Get("apps.disconnected"):TextResources.Get("modelSettings.accountAuthorization")):
                    TextResources.Get("modelSettings.media.pendingConnection"),10,Ui.Muted));
                row.Children.Add(labels);
                var item=new ListBoxItem{Tag=provider,Style=ProviderItemStyle,Content=row,MinHeight=51,Padding=new Thickness(3,6,3,6),Margin=new Thickness(0,0,0,6)};
                LocalizedUi.Set(item,"ToolTip",()=>ProviderIdentity.DisplayName(provider));
                providers.Items.Add(item);if(provider==selected)item.IsSelected=true;
            }
        }

        internal bool EditConnection(TextProviderSettings provider)
        {
            if(CodexOAuth.IsCodex(provider.Connection))
            {
                var draft=provider.Copy();
                var owner=Window.GetWindow(this);
                var dialog=new Window{Name="CodexConnectionDialog",ShowInTaskbar=false};
                Ui.Window(dialog,"Codex",530,640);
                if(owner!=null){dialog.Owner=owner;dialog.WindowStartupLocation=WindowStartupLocation.CenterOwner;}
                var body=new DockPanel();
                var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
                var cancel=LocalizedUi.Button(()=>TextResources.Get("common.cancel"));cancel.IsCancel=true;actions.Children.Add(cancel);
                var save=LocalizedUi.Button(()=>TextResources.Get("common.save"),true);save.Click+=delegate{dialog.DialogResult=true;};actions.Children.Add(save);
                DockPanel.SetDock(actions,Dock.Bottom);body.Children.Add(actions);
                codexPanel=new CodexConnectionPanel(draft,()=>{},ReuseSubscriptionAccountAsync,SaveSubscriptionAccountAsync,DisconnectSubscriptionAccountAsync);
                body.Children.Add(Ui.Scroll(codexPanel));DialogUi.ApplyTitled(dialog,body,true);
                bool accepted;try{accepted=dialog.ShowDialog()==true;}finally{codexPanel.Cancel();codexPanel=null;}
                if(!accepted)return false;
                provider.Name=ProviderIdentity.UniqueName(draft.Name,drafts,provider.Id);provider.Connection=draft.Connection;provider.Models=draft.Models;
                provider.Connection.AccountProviderId=provider.Id;return true;
            }
            return EditProviderConnection(Window.GetWindow(this),provider,kind,prefix,drafts,ReuseSubscriptionAccountAsync,SaveSubscriptionAccountAsync,DisconnectSubscriptionAccountAsync);
        }

        internal static bool EditProviderConnection(Window owner,TextProviderSettings provider,string kind,string prefix,IEnumerable<TextProviderSettings> peers,
            Func<FrameworkElement,TextProviderSettings,Task> reuseAccountAsync=null,
            Func<FrameworkElement,TextProviderSettings,AuthorizationAccount,Task> saveAccountAsync=null,
            Func<FrameworkElement,TextProviderSettings,AuthorizationAccount,CancellationToken,Task> disconnectAccountAsync=null)
        {
            var dialog=new Window{Name=prefix+"ConnectionDialog",ShowInTaskbar=false};
            var subscription=IsSubscription(provider)
                ? ServicePresets.Subscriptions().First(p=>p.Protocol==provider.Connection.Protocol) : null;
            Ui.Window(dialog,subscription==null?TextResources.Get("textProviderEditor.show.text.alternativeA"):subscription.Name,520,subscription==null?600:520);
            if(subscription!=null){dialog.MinWidth=340;dialog.MinHeight=340;dialog.SizeToContent=SizeToContent.Height;}
            if(owner!=null){dialog.Owner=owner;dialog.WindowStartupLocation=WindowStartupLocation.CenterOwner;}
            var body=new Grid();body.RowDefinitions.Add(new RowDefinition());body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var fields=new StackPanel();var name=Ui.Field(provider.Name);name.Name=prefix+"ConnectionName";name.MaxLength=80;
            if(subscription!=null){
                fields.Margin=new Thickness(8,0,8,6);
                var header=new DockPanel{Margin=new Thickness(0,0,24,6)};
                var logo=ProviderLogo.Create("",subscription.Name,32,subscription.BrandId);
                logo.Margin=new Thickness(0,2,10,0);logo.VerticalAlignment=VerticalAlignment.Top;header.Children.Add(logo);
                var titles=new StackPanel();
                var title=LocalizedUi.Text(()=>subscription.Name+" · "+TextResources.Get("modelSettings.subscriptions"),17);
                title.Name=prefix+"SubscriptionTitle";title.FontWeight=FontWeights.SemiBold;titles.Children.Add(title);
                var subtitle=LocalizedUi.Text(()=>AuthorizationAccounts.Text("description"),12,Ui.Muted);
                subtitle.Name=prefix+"SubscriptionHelp";subtitle.TextWrapping=TextWrapping.Wrap;titles.Children.Add(subtitle);
                header.Children.Add(titles);fields.Children.Add(header);
            }
            LocalizedUi.Label(fields,()=>TextResources.Get("textProviderEditor.textProviderEditor.text.alternativeE"),name);
            var editor=new ConnectionSettingsPanel.ConnectionEditor("",prefix,kind,provider.Connection,true);
            var notice=Ui.Text("",12,Ui.Muted);
            Func<ConnectionSettings> read=editor.Read;
            var draft=provider.Copy();
            var operation=new CancellationTokenSource();dialog.Closed+=delegate{operation.Cancel();};
            if(IsSubscription(provider))
            {
                var proxyAddress=Ui.Field(ProxyConfiguration.Normalize(provider.Connection.ProxyAddress));
                proxyAddress.Name=prefix+"ProxyAddress";
                var proxyLabel=new StackPanel();
                LocalizedUi.Label(proxyLabel,()=>TextResources.Get("connectionSettingsPanel.connectionEditor.text.alternativeI"),proxyAddress);
                proxyLabel.Visibility=provider.Connection.UseProxy?Visibility.Visible:Visibility.Collapsed;
                var proxy=SettingsSurface.Toggle(()=>TextResources.Get("connectionSettingsPanel.connectionEditor.toggle"),provider.Connection.UseProxy,
                    enabled=>proxyLabel.Visibility=enabled?Visibility.Visible:Visibility.Collapsed);
                proxy.Name=prefix+"Proxy";fields.Children.Add(proxy);fields.Children.Add(proxyLabel);
                read=delegate{
                    var result=draft.Connection.Copy();result.UseProxy=proxy.IsChecked==true;result.ProxyAddress=ProxyConfiguration.Normalize(proxyAddress.Text);
                    if(result.UseProxy)ProxyConfiguration.Endpoint(result.ProxyAddress);return result;
                };
                var runtime=Ui.Text("",12,Ui.Muted);runtime.Name=prefix+"CliStatus";runtime.TextWrapping=TextWrapping.Wrap;
                Action refreshRuntime=delegate{
                    if(!SubscriptionCli.IsCli(provider.Connection.Protocol))return;
                    if(provider.Connection.Protocol=="copilot-cli"){
                        runtime.Text=AuthorizationAccounts.Text("copilotRuntime");runtime.ToolTip=null;return;
                    }
                    try{
                        var start=SubscriptionCli.StartInfo(provider.Connection.Protocol,Environment.CurrentDirectory);
                        runtime.Text=TextResources.Get("pluginsPage.pluginsPage.text.alternativeC")+" · "+System.IO.Path.GetFileName(start.FileName);
                        runtime.ToolTip=start.FileName+" "+start.Arguments;
                    }catch(ApiException ex){runtime.Text=ex.Message;runtime.ToolTip=null;}
                };
                refreshRuntime();
                if(SubscriptionCli.IsCli(provider.Connection.Protocol))
                    LocalizedUi.Label(fields,()=>AuthorizationAccounts.Text("runtime"),runtime);
                var accountPicker=new ComboBox{MinHeight=31,DisplayMemberPath="Label"};
                var disconnect=LocalizedUi.Button(()=>AuthorizationAccounts.Text("disconnect"));disconnect.Name=prefix+"Disconnect";
                accountPicker.Name=prefix+"SubscriptionAccount";
                LocalizedUi.Label(fields,()=>AuthorizationAccounts.Text("chooseAccount"),accountPicker);
                bool updatingAccounts=false;
                Action refreshAccounts=delegate{
                    updatingAccounts=true;
                    try {
                        var choices=AuthorizationAccounts.Default.Accounts(draft).Where(item=>item.SignedIn && item.PlanAllowed).ToArray();
                        AuthorizationAccounts.TryBindUnassigned(draft,draft.Connection.Protocol,AuthorizationAccounts.OnlyEligibleAccount(choices));
                        accountPicker.ItemsSource=choices;
                        accountPicker.SelectedItem=choices.FirstOrDefault(item=>AuthorizationAccounts.IsBound(draft,item));
                        disconnect.IsEnabled=accountPicker.SelectedItem is AuthorizationAccount;
                    } finally { updatingAccounts=false; }
                };
                accountPicker.SelectionChanged+=delegate{
                    if(!updatingAccounts && accountPicker.SelectedItem is AuthorizationAccount){
                        AuthorizationAccounts.Bind(draft,(AuthorizationAccount)accountPicker.SelectedItem);
                        disconnect.IsEnabled=true;
                    }
                };
                Action accountChange=()=>dialog.Dispatcher.BeginInvoke(new Action(()=>{if(dialog.IsLoaded&&!operation.IsCancellationRequested)refreshAccounts();}));
                dialog.Loaded+=delegate{AuthorizationAccounts.Default.Changed+=accountChange;};
                dialog.Closed+=delegate{AuthorizationAccounts.Default.Changed-=accountChange;};
                if(provider.Connection.Protocol=="copilot-cli" || provider.Connection.Protocol=="grok-cli" || provider.Connection.Protocol==XaiDeviceOAuth.Protocol){
                    var reopen=LocalizedUi.Button(()=>TextResources.Get("codexOAuth.reopen"));
                    reopen.Name=prefix+"ReopenBrowser";
                    reopen.Visibility=Visibility.Collapsed;
                    reopen.HorizontalAlignment=HorizontalAlignment.Left;
                    reopen.Click+=delegate{
                        var prompt=AuthorizationAccounts.Default.DevicePrompt;
                        if(prompt!=null && prompt.Protocol==draft.Connection.Protocol && prompt.VerificationUri!=null)
                            MarkdownLinkMenu.OpenExternally(prompt.VerificationUri);
                    };
                    fields.Children.Add(reopen);
                    Action showCode=()=>dialog.Dispatcher.BeginInvoke(new Action(()=>{
                        var prompt=AuthorizationAccounts.Default.DevicePrompt;
                        bool relevant=prompt!=null && prompt.Protocol==draft.Connection.Protocol;
                        if(relevant)notice.Text=prompt.Label();
                        reopen.Visibility=relevant && prompt.VerificationUri!=null?Visibility.Visible:Visibility.Collapsed;
                    }));
                    dialog.Loaded+=delegate{AuthorizationAccounts.Default.DeviceCodeChanged+=showCode;};
                    dialog.Closed+=delegate{AuthorizationAccounts.Default.DeviceCodeChanged-=showCode;};
                }
                refreshAccounts();
                if(reuseAccountAsync!=null)dialog.Loaded+=async delegate{
                    try{await reuseAccountAsync(dialog,draft);}
                    catch(Exception ex){if(!operation.IsCancellationRequested)notice.Text=ex.Message;}
                };
                var buttons=new WrapPanel{Margin=new Thickness(0,8,0,0)};
                if(provider.Connection.Protocol==XaiDeviceOAuth.Protocol){
                    var billing=LocalizedUi.Text(()=>TextResources.Get("authorizationCenter.xaiApiBilling"),12,Ui.Muted);
                    billing.Name=prefix+"XaiApiBilling";billing.TextWrapping=TextWrapping.Wrap;fields.Children.Add(billing);
                }
                var login=LocalizedUi.Button(()=>TextResources.Get("modelSettings.login"),true);login.Name=prefix+"Login";
                var list=LocalizedUi.Button(()=>TextResources.Get("codexOAuth.loadModels"));list.Name=prefix+"CliModels";
                var test=LocalizedUi.Button(()=>TextResources.Get("codexOAuth.test"));test.Name=prefix+"TestConnection";
                foreach(var button in new[]{login,disconnect,list,test}){
                    button.MinHeight=30;button.Padding=new Thickness(10,4,10,4);button.Margin=new Thickness(0,0,6,4);buttons.Children.Add(button);
                }
                login.Click+=async delegate{
                    buttons.IsEnabled=false;
                    try {
                        draft.Connection=read();
                        notice.Text=AuthorizationAccounts.Text("signInProgress");
                        var account=await AuthorizationAccounts.Default.LoginAsync(draft,true,uri=>dialog.Dispatcher.Invoke(
                            new Action(()=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true}))),
                            operation.Token,code=>AuthorizationCenterPanel.CopyDeviceCodeAsync(dialog.Dispatcher,code));
                        if(String.IsNullOrEmpty(draft.Connection.OAuthRegistrationId) && account.SignedIn && account.PlanAllowed){
                            AuthorizationAccounts.Bind(draft,account);
                        }
                        if(account.SignedIn && account.PlanAllowed && saveAccountAsync!=null)await saveAccountAsync(dialog,draft,account);
                        refreshAccounts();notice.Text=AuthorizationAccounts.Text("signedIn");
                    }
                    catch(Exception ex){if(!operation.IsCancellationRequested)notice.Text=ex.Message;}
                    finally { buttons.IsEnabled=true;refreshRuntime(); }
                };
                disconnect.Click+=async delegate{
                    var account=accountPicker.SelectedItem as AuthorizationAccount;
                    if(account==null || !PermissionChangeDialog.Confirm(dialog,AuthorizationAccounts.Text("disconnect"),
                        TextResources.Format("authorizationCenter.disconnectConfirm",account.Label)))return;
                    buttons.IsEnabled=false;
                    try{
                        if(disconnectAccountAsync!=null)await disconnectAccountAsync(dialog,draft.Copy(),account,operation.Token);
                        else if(!await AuthorizationAccounts.Default.DisconnectAsync(draft.Copy(),account.Id,operation.Token))
                            throw new ApiException(AuthorizationAccounts.LocalDisconnectNotice(draft.Connection.Protocol));
                        notice.Text=AuthorizationAccounts.Text("signedOut");
                    }catch(Exception ex){if(!operation.IsCancellationRequested)notice.Text=ex.Message;}
                    finally{
                        try{
                            if(!AuthorizationAccounts.Default.Accounts(draft).Any(item=>item.Id==account.Id && item.ProviderId==account.ProviderId))
                                AuthorizationAccounts.RemoveBinding(draft,draft.Connection.Protocol,account);
                            refreshAccounts();
                        }catch(Exception ex){if(!operation.IsCancellationRequested)notice.Text=ex.Message;}
                        finally{buttons.IsEnabled=true;}
                    }
                };
                Func<bool,System.Threading.Tasks.Task> check=async discover=>{
                    buttons.IsEnabled=false;
                    try{
                        notice.Text=discover?TextResources.Get("codexOAuth.loading"):TextResources.Get("codexOAuth.testing");
                        using(var api=new ApiClient(TimeSpan.FromSeconds(45))){
                            var active=read();
                            if(discover){
                                var found=await api.ListModelsAsync(active,operation.Token);
                                draft.Models=found.Take(TextProviderSettings.MaximumModels).ToList();
                                if(!draft.Models.Contains(draft.Connection.Model))draft.Connection.Model=draft.Models.FirstOrDefault()??"";
                                notice.Text=TextResources.Format("modelSettings.media.fetched",found.Count);
                            }else{
                                await api.ChatAsync(active,new[]{new ChatMessage("user","Reply OK.")},operation.Token);
                                notice.Text=TextResources.Get("codexOAuth.testOK");
                            }
                        }
                    }catch(Exception ex){if(!operation.IsCancellationRequested)notice.Text=ex.Message;}
                    finally{buttons.IsEnabled=true;refreshRuntime();}
                };
                list.Click+=async delegate{await check(true);};test.Click+=async delegate{await check(false);};
                fields.Children.Add(buttons);
            }
            else if(provider.Connection.Protocol!="system-speech"){editor.EnsureFields();fields.Children.Add(editor);}
            fields.Children.Add(notice);body.Children.Add(Ui.Scroll(fields));
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
            var cancel=LocalizedUi.Button(()=>TextResources.Get("common.cancel"));cancel.IsCancel=true;actions.Children.Add(cancel);
            var save=LocalizedUi.Button(()=>TextResources.Get("common.save"),true);save.Name=prefix+"ConfirmConnection";save.IsDefault=true;actions.Children.Add(save);
            save.Click+=delegate{
                try{
                    if(String.IsNullOrWhiteSpace(name.Text))throw new InvalidOperationException(TextResources.Get("textProviderEditor.readConnectionProvider.text"));
                    var value=read();
                    if(!IsSubscription(provider) && !String.IsNullOrWhiteSpace(value.BaseUrl)){
                        var probe=value.Copy();probe.Model="validation";
                        if(kind=="live"){probe.ApiKey="validation";GeminiLiveSocket.Endpoint(probe);}
                        else ApiClient.Endpoint(probe,ApiClient.ChatPath(probe));
                    }
                    provider.Name=ProviderIdentity.UniqueName(name.Text.Trim(),peers,provider.Id);provider.Connection=value;
                    if(subscription!=null)provider.Models=draft.Models;
                    dialog.DialogResult=true;
                }catch(Exception ex){notice.Text=ex.Message;}
            };
            Grid.SetRow(actions,1);body.Children.Add(actions);
            if(subscription==null)DialogUi.ApplyTitled(dialog,body,true);
            else DialogUi.Apply(dialog,new Border{Padding=new Thickness(24,22,24,20),Child=body},true);
            return dialog.ShowDialog()==true;
        }
    }
}
