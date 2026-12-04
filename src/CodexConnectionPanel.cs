using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Dafeiyu
{
    internal sealed class CodexConnectionPanel : StackPanel
    {
        readonly TextProviderSettings provider;
        readonly Action changed;
        readonly Func<FrameworkElement,TextProviderSettings,Task> reuseAccountAsync;
        readonly Func<FrameworkElement,TextProviderSettings,AuthorizationAccount,Task> saveAccountAsync;
        readonly Func<FrameworkElement,TextProviderSettings,AuthorizationAccount,CancellationToken,Task> disconnectAccountAsync;
        readonly ComboBox mode, accounts, models;
        readonly TextBox address;
        readonly TextBlock status, browserHelp;
        readonly WrapPanel actions;
        readonly Button reopen, cancel, test, load, disconnect;
        readonly List<Control> inputs=new List<Control>();
        CancellationTokenSource operation;
        Uri pendingBrowser;
        bool updating;
        static string T(string key) { return CodexOAuth.Text(key); }

        internal CodexConnectionPanel(TextProviderSettings provider,Action changed,Func<FrameworkElement,TextProviderSettings,Task> reuseAccountAsync=null,
            Func<FrameworkElement,TextProviderSettings,AuthorizationAccount,Task> saveAccountAsync=null,
            Func<FrameworkElement,TextProviderSettings,AuthorizationAccount,CancellationToken,Task> disconnectAccountAsync=null)
        {
            this.provider=provider; this.changed=changed;this.reuseAccountAsync=reuseAccountAsync;
            this.saveAccountAsync=saveAccountAsync;this.disconnectAccountAsync=disconnectAccountAsync;
            Margin=new Thickness(10,4,12,12);
            var heading=LocalizedUi.Text(()=> "Codex · "+T("subscription"),17); heading.FontWeight=FontWeights.SemiBold;Children.Add(heading);
            Children.Add(LocalizedUi.Text(()=>T("modes"),11,Ui.Muted));
            var name=Ui.Field(provider.Name);name.Name="CodexProviderName"; name.MaxLength=80;
            LocalizedUi.Label(this,()=>TextResources.Get("textProviderEditor.textProviderEditor.text.alternativeE"),name);
            name.TextChanged+=delegate{provider.Name=name.Text.Trim();changed();};
            mode=new ComboBox { Name="CodexProxyMode", MinHeight=32 };
            foreach(string option in new[]{"system","manual","direct"}) {
                string key=option; var item=new ComboBoxItem {Tag=key};
                LocalizedUi.Set(item,"Content",()=>T(key)); mode.Items.Add(item);
            }
            mode.SelectedValuePath="Tag"; mode.SelectedValue=CodexOAuth.Mode(provider.Connection);
            LocalizedUi.Label(this,()=>T("proxyLabel"),mode);
            address=Ui.Field(provider.Connection.ProxyAddress); address.Name="CodexProxyAddress"; address.MaxLength=1024;
            Children.Add(address);
            browserHelp=Ui.Text("",11,Ui.Muted); Children.Add(browserHelp);
            mode.SelectionChanged+=delegate{
                var item=mode.SelectedItem as ComboBoxItem;if(item==null)return;
                provider.Connection.OAuthProxyMode=(string)item.Tag;
                UpdateProxy(); status.Text="";changed();
            };
            address.TextChanged+=delegate {provider.Connection.ProxyAddress=address.Text;status.Text="";changed();};
            UpdateProxy();
            accounts=new ComboBox { Name="CodexAccount", MinHeight=30 };
            LocalizedUi.Label(this,()=>T("account"),accounts);
            accounts.SelectionChanged+=delegate{
                if(updating || accounts.SelectedItem==null)return;
                var item=accounts.SelectedItem as ComboBoxItem;
                var choice=item==null?null:item.Tag as AuthorizationAccount;
                if(choice==null)return;
                SetRegistration(choice);
                SetEnabled();
                status.Text=T("loadModels");
            };
            actions=new WrapPanel {Margin=new Thickness(0,6,0,6)};
            Children.Add(actions);
            inputs.Add(Button("probeButton","CodexProbe",()=>RunAsync(t=>CodexOAuth.Default.ProbeAsync(provider.Connection.Copy(),t),"probing","probeOK")));
            inputs.Add(Button("login","CodexLogin",()=>LoginAsync(false)));
            inputs.Add(Button("switch","CodexSwitch",()=>LoginAsync(true)));
            reopen=Button("reopen","CodexReopen",()=>{if(pendingBrowser!=null)Open(pendingBrowser);return Task.FromResult(0);});
            cancel=Button("cancel","CodexCancel",()=>{Cancel();return Task.FromResult(0);});
            disconnect=Button("disconnectButton","CodexDisconnect",DisconnectAsync);inputs.Add(disconnect);
            models=new ComboBox {Name="CodexModelList",MinHeight=32,DisplayMemberPath="Value",SelectedValuePath="Key"};
            LocalizedUi.Label(this,()=>T("models"),models);
            models.SelectionChanged+=delegate{
                if(updating || models.SelectedItem==null)return;
                provider.Connection.Model=((KeyValuePair<string,string>)models.SelectedItem).Key;status.Text="";changed();
            };
            var modelActions=new WrapPanel();Children.Add(modelActions);
            load=Button("loadModels","CodexModels",()=>RunAsync(LoadModelsAsync,"loading","modelsOK"),modelActions);inputs.Add(load);
            test=Button("test","CodexTest",()=>RunAsync(t=>CodexOAuth.Default.TestInferenceAsync(provider.Copy(),provider.Connection.Model,t),"testing","testOK"),modelActions);inputs.Add(test);
            Button("usage","CodexUsage",()=>{Open(new Uri(CodexOAuth.UsageUrl));return Task.FromResult(0);},modelActions);
            status=Ui.Text("",12,Ui.Muted);status.Name="CodexStatus";Children.Add(status);
            inputs.Add(mode);inputs.Add(address);inputs.Add(accounts);inputs.Add(models);
            RefreshAccounts(); RefreshModels();SetEnabled();
            Loaded+=async delegate{
                AuthorizationAccounts.Default.Changed+=AuthorizationChanged;
                if(reuseAccountAsync==null)return;
                try{await reuseAccountAsync(this,provider);}
                catch(ApiException ex){status.Text=ex.Message;}
                catch(Exception){status.Text=T("Storage");}
            };
            Unloaded+=delegate{AuthorizationAccounts.Default.Changed-=AuthorizationChanged;Cancel();};
        }
        void AuthorizationChanged()
        {
            Dispatcher.BeginInvoke(new Action(()=>{if(IsLoaded && operation==null){RefreshAccounts();SetEnabled();}}));
        }
        Button Button(string key,string name,Func<Task> click,Panel row=null)
        {
            var button=LocalizedUi.Button(()=>T(key));button.Name=name;button.Padding=new Thickness(8,4,8,4);button.MinHeight=29;button.Margin=new Thickness(0,4,6,0);
            button.Click+=async delegate{try{await click();}catch(Exception ex){status.Text=ex is CodexOAuthException?ex.Message:T("Browser");}};
            (row??actions).Children.Add(button);return button;
        }
        void UpdateProxy()
        {
            bool manual=CodexOAuth.Mode(provider.Connection)=="manual";
            address.Visibility=manual?Visibility.Visible:Visibility.Collapsed;
            LocalizedUi.Set(browserHelp,"Text",()=>T(manual?"manualHelp":"systemHelp"));
        }
        void SetEnabled()
        {
            bool busy=operation!=null;
            var selected=accounts.SelectedItem as ComboBoxItem;
            var choice=selected==null?null:selected.Tag as AuthorizationAccount;
            bool signedIn=choice!=null&&choice.SignedIn;
            foreach(var input in inputs)input.IsEnabled=!busy;
            accounts.IsEnabled=!busy && accounts.Items.Count>0 && ((ComboBoxItem)accounts.Items[0]).Tag!=null;
            disconnect.IsEnabled=!busy&&choice!=null;
            load.IsEnabled=!busy&&signedIn&&choice.PlanAllowed;
            test.IsEnabled=load.IsEnabled&&!String.IsNullOrEmpty(provider.Connection.Model);
            reopen.Visibility=busy&&pendingBrowser!=null?Visibility.Visible:Visibility.Collapsed;
            cancel.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
        }
        void RefreshAccounts()
        {
            updating=true;accounts.Items.Clear();
            try {
                var choices=AuthorizationAccounts.Default.Accounts(provider);
                AuthorizationAccounts.TryBindUnassigned(provider,provider.Connection.Protocol,AuthorizationAccounts.OnlyEligibleAccount(choices));
                foreach(var entry in choices) {
                    string label=entry.Label+" · "+T("workspace")+" "+entry.Id.Substring(0,8);
                    if(!entry.SignedIn)label+=" · "+T("signedOut");
                    var item=new ComboBoxItem {Tag=entry,Content=label,IsEnabled=entry.SignedIn && entry.PlanAllowed};accounts.Items.Add(item);
                    if(AuthorizationAccounts.IsBound(provider,entry))accounts.SelectedItem=item;
                }
                if(accounts.Items.Count==0){var empty=new ComboBoxItem {Content=T("signedOut")};accounts.Items.Add(empty);accounts.SelectedItem=empty;}
            } catch(Exception) {status.Text=T("Storage");}finally{updating=false;}
        }
        void RefreshModels()
        {
            updating=true;
            models.ItemsSource=provider.Models.Select(id=>new KeyValuePair<string,string>(id,provider.DisplayName(id))).ToArray();
            models.SelectedValue=provider.Connection.Model;updating=false;
        }
        void SetRegistration(AuthorizationAccount account)
        {
            if(AuthorizationAccounts.IsBound(provider,account))return;
            AuthorizationAccounts.Bind(provider,account);
            provider.Models.Clear();provider.ModelDisplayNames.Clear();provider.ModelContextWindows.Clear();provider.Connection.Model="";
            RefreshModels();changed();
        }
        async Task LoadModelsAsync(CancellationToken token)
        {
            var capacities=new Dictionary<string,int>();
            var found=await CodexOAuth.Default.ModelsAsync(provider.Copy(),token,capacities);token.ThrowIfCancellationRequested();
            string model=provider.Connection.Model;
            provider.Models=found.Take(TextProviderSettings.MaximumModels).Select(p=>p.Key).ToList();
            provider.ModelDisplayNames=found.Take(TextProviderSettings.MaximumModels).ToDictionary(p=>p.Key,p=>p.Value);
            provider.ModelContextWindows=ModelContextCapacity.Clean(capacities,provider.Models);
            provider.Connection.Model=provider.Models.Contains(model)?model:provider.Models.FirstOrDefault()??"";
            RefreshModels();changed();
        }
        Task LoginAsync(bool fresh)
        {
            return RunAsync(async token=>{
                var entry=await AuthorizationAccounts.Default.LoginAsync(provider.Copy(),fresh,uri=>{
                    Dispatcher.Invoke(delegate {token.ThrowIfCancellationRequested();pendingBrowser=uri;SetEnabled();Open(uri);});
                },token);
                token.ThrowIfCancellationRequested(); pendingBrowser=null;
                if(!entry.PlanAllowed)throw new CodexOAuthException(CodexOAuthError.PlanPermission,"scope");
                SetRegistration(entry);
                if(saveAccountAsync!=null)await saveAccountAsync(this,provider,entry);
                RefreshAccounts();
                await LoadModelsAsync(token);
            },"authorizing","modelsOK");
        }
        Task DisconnectAsync()
        {
            var item=accounts.SelectedItem as ComboBoxItem;
            var account=item==null?null:item.Tag as AuthorizationAccount;
            if(account==null)return Task.FromResult(0);
            if(!PermissionChangeDialog.Confirm(Window.GetWindow(this),T("disconnectButton"),T("disconnectConfirm")))return Task.FromResult(0);
            return RunAsync(async token=>{
                try{
                    if(disconnectAccountAsync!=null)await disconnectAccountAsync(this,provider.Copy(),account,token);
                    else if(!await AuthorizationAccounts.Default.DisconnectAsync(provider.Copy(),account.Id,token))
                        throw new ApiException(AuthorizationAccounts.LocalDisconnectNotice(provider.Connection.Protocol));
                }finally{
                    if(!AuthorizationAccounts.Default.Accounts(provider).Any(entry=>entry.Id==account.Id && entry.ProviderId==account.ProviderId)){
                        AuthorizationAccounts.RemoveBinding(provider,provider.Connection.Protocol,account);
                        changed();
                    }
                    RefreshAccounts();
                }
                status.Text=T("signedOut");
            },"disconnect",null);
        }
        static void Open(Uri uri)
        { Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true}); }
        internal void Cancel() { if(operation!=null)operation.Cancel(); }
        async Task RunAsync(Func<CancellationToken,Task> run,string pending,string complete)
        {
            if(operation!=null)return;
            using(var cts=new CancellationTokenSource()) {
                operation=cts; status.Text=T(pending);SetEnabled();
                try {
                    if(CodexOAuth.Mode(provider.Connection)=="manual")ProxyConfiguration.Endpoint(provider.Connection.ProxyAddress);
                    await run(cts.Token);cts.Token.ThrowIfCancellationRequested();
                    if(complete!=null)status.Text=T(complete);
                } catch(OperationCanceledException) { status.Text=T(cts.IsCancellationRequested?"cancelled":"Timeout"); }
                catch(CodexOAuthException error) { status.Text=error.Message; }
                catch(ApiException error) { status.Text=error.Message; }
                catch(InvalidOperationException error) { status.Text=error.Message; }
                catch(Exception) { status.Text=T(cts.IsCancellationRequested?"cancelled":"Network"); }
                finally { pendingBrowser=null;operation=null;SetEnabled(); }
            }
        }
    }
}
