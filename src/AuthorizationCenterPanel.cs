using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Dafeiyu
{
    internal sealed class AuthorizationCenterPanel : StackPanel
    {
        readonly PetWindow pet;
        readonly StackPanel cards = new StackPanel();
        readonly TextBlock notice = Ui.Text("",12,Ui.Muted);
        readonly TextBlock working;
        readonly StackPanel devicePrompt = new StackPanel { Visibility=Visibility.Collapsed };
        readonly TextBlock deviceCode = Ui.Text("",13,Ui.PageInk);
        readonly Button cancel,reopenDevice;
        CheckBox deepSeekPersonaToggle;
        readonly AuthorizationAccounts accounts = AuthorizationAccounts.Default;
        CancellationTokenSource operation;
        bool initialRefresh;

        internal AuthorizationCenterPanel(PetWindow pet)
        {
            this.pet=pet;
            Name="AuthorizationCenter";
            Margin=new Thickness(16,6,16,24);
            var header=new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition());
            var title=LocalizedUi.Text(()=>AuthorizationAccounts.Text("title"),26);
            title.FontWeight=FontWeights.Bold;
            title.ClearValue(TextBlock.LineHeightProperty);
            var heading=new WrapPanel { VerticalAlignment=VerticalAlignment.Center };
            heading.Children.Add(title);
            var betaBadge=new Border {
                Name="AuthorizationCenterBetaBadge", Child=Ui.InlineText("Beta",11,Ui.Ink),
                Margin=new Thickness(10,0,0,0), Padding=new Thickness(6,1,6,1),
                CornerRadius=new CornerRadius(10), BorderThickness=new Thickness(1),
                BorderBrush=ThemeManager.CardBorder, Background=Brushes.Transparent, VerticalAlignment=VerticalAlignment.Center
            };
            LocalizedUi.Tooltip(betaBadge,AuthorizationAccounts.BetaTooltip);
            heading.Children.Add(betaBadge);
            header.Children.Add(heading);
            var toolbar=new WrapPanel { HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center };
            working=LocalizedUi.InlineText(()=>AuthorizationAccounts.Text("working"),12,Ui.Muted);
            working.Visibility=Visibility.Collapsed;
            toolbar.Children.Add(working);
            cancel=Button("cancelSignIn",()=>{if(operation!=null)operation.Cancel();return Task.CompletedTask;});
            cancel.Margin=new Thickness(8,0,0,0);
            cancel.Visibility=Visibility.Collapsed;
            toolbar.Children.Add(cancel);
            var refresh=Button("refreshAll",()=>RefreshAllAsync(false));
            refresh.Name="AuthorizationCenterRefreshAll";
            refresh.Margin=new Thickness(8,0,0,0);
            toolbar.Children.Add(refresh);
            Grid.SetColumn(toolbar,1);
            header.Children.Add(toolbar);
            Children.Add(header);
            Children.Add(LocalizedUi.Text(()=>AuthorizationAccounts.Text("description"),12,Ui.Muted));
            notice.Visibility=Visibility.Collapsed;
            Children.Add(notice);
            Children.Add(new CopilotRuntimeProgressView());
            devicePrompt.Children.Add(deviceCode);
            reopenDevice=Button(()=>TextResources.Get("codexOAuth.reopen"),()=>{
                var prompt=accounts.DevicePrompt;
                if(prompt!=null && prompt.VerificationUri!=null)Open(prompt.VerificationUri);
                return Task.CompletedTask;
            });
            reopenDevice.HorizontalAlignment=HorizontalAlignment.Left;
            reopenDevice.Visibility=Visibility.Collapsed;
            devicePrompt.Children.Add(reopenDevice);
            Children.Add(devicePrompt);
            Children.Add(cards);
            Loaded+=async delegate {
                accounts.Changed+=Update;
                accounts.DeviceCodeChanged+=ShowDeviceCode;
                pet.DeepSeekWeb.Changed+=Update;
                ShowDeviceCode();
                Render();
                if(!initialRefresh){initialRefresh=true;await RefreshAllAsync(true);}
            };
            Unloaded+=delegate{accounts.Changed-=Update;accounts.DeviceCodeChanged-=ShowDeviceCode;pet.DeepSeekWeb.Changed-=Update;if(operation!=null)operation.Cancel();};
        }

        void Update()
        {
            Dispatcher.BeginInvoke(new Action(()=>{if(IsLoaded && operation==null)Render();}));
        }
        void ShowDeviceCode()
        {
            Dispatcher.BeginInvoke(new Action(()=>{
                if(!IsLoaded)return;
                var prompt=accounts.DevicePrompt;
                LocalizedUi.Set(deviceCode,"Text",()=>prompt==null?"":prompt.Label());
                reopenDevice.Visibility=prompt!=null && prompt.VerificationUri!=null ? Visibility.Visible : Visibility.Collapsed;
                devicePrompt.Visibility=prompt!=null?Visibility.Visible:Visibility.Collapsed;
            }));
        }

        internal static Task CopyDeviceCodeAsync(Dispatcher dispatcher,string code)
        {
            return dispatcher.InvokeAsync(new Action(()=>Clipboard.SetText(code))).Task;
        }
        void Render()
        {
            cards.Children.Clear();
            AddDeepSeekWebCard();
            foreach(string protocol in AuthorizationAccounts.Protocols.OrderBy(protocol=>protocol!=DeepSeekHarnessAuth.Protocol))
            {
                var provider=FindProvider(protocol);
                var section=new StackPanel();
                var tools=new WrapPanel { HorizontalAlignment=HorizontalAlignment.Right };
                tools.Children.Add(Button("addAccount",()=>RunAsync(async token=>{
                    var account=await accounts.LoginAsync(provider,true,Open,token,code=>CopyDeviceCodeAsync(Dispatcher,code));
                    await ConnectionSettingsPanel.BindAuthorizedSubscriptionAsync(pet,this,protocol,account);
                })));
                tools.Children.Add(Button(()=>AuthorizationAccounts.OfficialLabel(protocol),
                    ()=>{Open(AuthorizationAccounts.Help(protocol));return Task.CompletedTask;}));
                if(protocol=="antigravity-cli" || protocol=="grok-cli")
                    tools.Children.Add(Button("runtimeHelp",()=>{
                        string url=SubscriptionCli.InstallUrl(protocol);
                        if(!String.IsNullOrEmpty(url))Open(new Uri(url));
                        return Task.CompletedTask;
                    }));
                var title=new DockPanel { LastChildFill=true };
                DockPanel.SetDock(tools,Dock.Right);
                title.Children.Add(tools);
                var branding=AuthorizationAccounts.DefaultProvider(protocol);
                var logo=ProviderLogo.Create(branding.Connection.BaseUrl,branding.Name,26,branding.BrandId);
                logo.Margin=new Thickness(0,0,9,0);
                DockPanel.SetDock(logo,Dock.Left);
                title.Children.Add(logo);
                var name=Ui.Text(branding.Name,16);
                name.FontWeight=FontWeights.SemiBold;
                name.VerticalAlignment=VerticalAlignment.Center;
                title.Children.Add(name);
                section.Children.Add(title);
                if(protocol==XaiDeviceOAuth.Protocol)
                {
                    if(!XaiDeviceOAuth.IsConfigured)section.Children.Add(LocalizedUi.Text(()=>TextResources.Get("authorizationCenter.xaiClientMissing"),12,Ui.Muted));
                    section.Children.Add(LocalizedUi.Text(()=>TextResources.Get("authorizationCenter.xaiApiBilling"),12,Ui.Muted));
                }
                try
                {
                    var entries=accounts.Accounts(provider);
                    if(entries.Length==0)section.Children.Add(LocalizedUi.Text(()=>AuthorizationAccounts.Text("noAccounts"),12,Ui.Muted));
                    foreach(var account in entries) AddAccount(section,provider,account);
                }
                catch(Exception) { section.Children.Add(LocalizedUi.Text(()=>AuthorizationAccounts.Text("refreshFailed"),12,Ui.Muted)); }
                AddCard(section);
            }
        }
        void AddDeepSeekWebCard()
        {
            var account=pet.DeepSeekWeb;
            var section=new StackPanel { Name="DeepSeekWebAuthorization" };
            var heading=new DockPanel { Margin=new Thickness(0,0,0,8) };
            var logo=ProviderLogo.Create("https://chat.deepseek.com","DeepSeek",26,"deepseek");
            var logoBorder=logo as Border;
            var logoImage=logoBorder==null?logo:logoBorder.Child as FrameworkElement;
            if(logoImage!=null)logoImage.Name="ProviderLogo_deepseek_web";
            logo.Margin=new Thickness(0,0,9,0);
            logo.VerticalAlignment=VerticalAlignment.Center;
            heading.Children.Add(logo);
            var identity=new StackPanel();
            var name=LocalizedUi.Text(()=>TextResources.Get("deepSeekWeb.name"),16);
            name.FontWeight=FontWeights.SemiBold;
            identity.Children.Add(name);
            identity.Children.Add(LocalizedUi.Text(()=>AuthorizationAccounts.Text(account.Connected?"signedIn":"signedOut"),12,Ui.Muted));
            heading.Children.Add(identity);
            section.Children.Add(heading);

            Func<string> enabledLabel=()=>TextResources.Get("deepSeekWeb.enable");
            Func<string> privacy=()=>TextResources.Get("deepSeekWeb.privacy");
            CheckBox enabledToggle=null;
            Button primaryAction=null;
            enabledToggle=Ui.Toggle("",pet.Settings.DeepSeekWebEnabled,async value=>{
                if(value==pet.Settings.DeepSeekWebEnabled)return;
                await pet.RunSettingsEditAsync(enabledToggle,
                    ()=>pet.PersistSettingsAsync(settings=>settings.DeepSeekWebEnabled=value),"deepseek-web-enabled");
                bool enabled=pet.Settings.DeepSeekWebEnabled;
                enabledToggle.IsChecked=enabled;
                deepSeekPersonaToggle.IsEnabled=enabled;
                if(primaryAction!=null)primaryAction.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
                notice.Text=pet.Notice??"";
                notice.Visibility=String.IsNullOrWhiteSpace(notice.Text)?Visibility.Collapsed:Visibility.Visible;
            });
            enabledToggle.Name="DeepSeekWebEnabled";
            LocalizedUi.HelpText(enabledToggle,privacy);
            var enabledRow=Ui.SettingRow(enabledLabel,privacy,enabledToggle);
            enabledRow.Margin=new Thickness(0,0,0,6);
            section.Children.Add(enabledRow);

            Func<string> personaLabel=()=>TextResources.Get("deepSeekWeb.usePersona");
            Func<string> personaHelp=()=>TextResources.Get("deepSeekWeb.usePersonaHelp");
            deepSeekPersonaToggle=Ui.Toggle("",pet.Settings.DeepSeekWebUsePersona,async value=>{
                if(value==pet.Settings.DeepSeekWebUsePersona)return;
                await pet.RunSettingsEditAsync(deepSeekPersonaToggle,
                    ()=>pet.PersistSettingsAsync(settings=>settings.DeepSeekWebUsePersona=value),"deepseek-web-persona");
                deepSeekPersonaToggle.IsChecked=pet.Settings.DeepSeekWebUsePersona;
                if(operation==null)
                {
                    notice.Text=pet.Notice??"";
                    notice.Visibility=String.IsNullOrWhiteSpace(notice.Text)?Visibility.Collapsed:Visibility.Visible;
                }
            });
            deepSeekPersonaToggle.Name="DeepSeekWebUsePersona";
            deepSeekPersonaToggle.IsEnabled=pet.Settings.DeepSeekWebEnabled;
            LocalizedUi.HelpText(deepSeekPersonaToggle,personaHelp);
            var personaRow=Ui.SettingRow(personaLabel,personaHelp,deepSeekPersonaToggle);
            personaRow.Margin=new Thickness(0,0,0,10);
            section.Children.Add(personaRow);

            var actions=new WrapPanel();
            if(account.Connected)
                primaryAction=Button(()=>TextResources.Get("projectSidebar.conversationMenu.header.alternativeB"),()=>{pet.ShowChat();return Task.CompletedTask;});
            else primaryAction=Button(()=>TextResources.Get("deepSeekWeb.signIn"),()=>RunAsync(
                token=>account.EnsureSignedInAsync(Window.GetWindow(this)),cancellable:false));
            primaryAction.Visibility=pet.Settings.DeepSeekWebEnabled?Visibility.Visible:Visibility.Collapsed;
            actions.Children.Add(primaryAction);
            actions.Children.Add(Button(()=>TextResources.Get("deepSeekWeb.openWebsite"),()=>RunAsync(token=>account.OpenWebsiteAsync(Window.GetWindow(this)),cancellable:false)));
            actions.Children.Add(Button(()=>TextResources.Get("deepSeekWeb.disconnect"),()=>RunAsync(token=>account.DisconnectAsync(),cancellable:false)));
            section.Children.Add(actions);
            AddCard(section);
        }
        void AddCard(StackPanel section)
        {
            var card=GlassSurface.Card(section);
            card.Padding=new Thickness(14);
            card.Margin=new Thickness(0,12,0,0);
            cards.Children.Add(card);
        }
        TextProviderSettings FindProvider(string protocol)
        {
            return pet.Settings.TextProviders.FirstOrDefault(item=>item.Connection.Protocol==protocol) ??
                AuthorizationAccounts.DefaultProvider(protocol);
        }
        void AddAccount(StackPanel section,TextProviderSettings provider,AuthorizationAccount account)
        {
            var selected=provider.Copy();
            AuthorizationAccounts.Bind(selected,account);
            var usage=accounts.Usage(selected,account.Id);
            var row=new StackPanel { Margin=new Thickness(0,10,0,5) };
            var heading=new DockPanel();
            if(account.SignedIn)heading.Children.Add(CreateAvatar(provider.Connection.Protocol,account));
            var labels=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
            var label=Ui.Text(account.Label,14);
            label.FontWeight=FontWeights.SemiBold;
            labels.Children.Add(label);
            string plan=String.IsNullOrWhiteSpace(usage.Plan)?account.Plan:usage.Plan;
            labels.Children.Add(LocalizedUi.Text(()=>AuthorizationAccounts.Text(account.SignedIn?
                (account.PlanAllowed?"signedIn":"noEntitlement"):"signedOut")+(String.IsNullOrWhiteSpace(plan)?"":" · "+plan),12,Ui.Muted));
            heading.Children.Add(labels);
            row.Children.Add(heading);
            var providers=pet.Settings.TextProviders.Where(item=>item.Connection.Protocol==provider.Connection.Protocol).ToArray();
            string[] bound=providers.Where(item=>item.Connection.OAuthRegistrationId==account.Id &&
                AuthorizationAccounts.Owner(item)==account.ProviderId).Select(item=>item.Name).ToArray();
            row.Children.Add(LocalizedUi.Text(()=>bound.Length==0?AuthorizationAccounts.Text("notBound"):
                TextResources.Format("authorizationCenter.bindings",String.Join(", ",bound)),12,Ui.Muted));
            if(!String.IsNullOrEmpty(usage.CodexUsageWorkspace))
                row.Children.Add(LocalizedUi.Text(()=>TextResources.Format("authorizationCenter.codexUsageWorkspace",usage.CodexUsageWorkspace),12,Ui.Muted));
            foreach(var allowance in usage.Rows)row.Children.Add(QuotaRow(allowance));
            if(usage.ResetCards.HasValue)row.Children.Add(LocalizedUi.Text(()=>TextResources.Format("authorizationCenter.resetCards",usage.ResetCards.Value),12));
            if(usage.ResetCardExpiry.HasValue)row.Children.Add(LocalizedUi.Text(()=>TextResources.Format("authorizationCenter.resetCardExpiry",Date(usage.ResetCardExpiry.Value)),12,Ui.Muted));
            if(!String.IsNullOrEmpty(usage.StatusKey))row.Children.Add(LocalizedUi.Text(()=>usage.Status,12,Ui.Muted));
            if(usage.RefreshedAt.HasValue)row.Children.Add(LocalizedUi.Text(()=>TextResources.Format("authorizationCenter.refreshedAt",
                Date(usage.RefreshedAt.Value))+(usage.Stale?" · "+AuthorizationAccounts.Text("staleData"):""),11,Ui.Muted));
            var actions=new WrapPanel();
            bool codex=CodexOAuth.IsCodex(provider.Connection);
            if(account.SignedIn)
            {
                if(!codex || account.CanConnectCodexUsage)
                    actions.Children.Add(Button("refresh",()=>RunAsync(token=>accounts.RefreshAsync(selected,account.Id,token,true))));
            }
            actions.Children.Add(Button("disconnect",()=> {
                if(!PermissionChangeDialog.Confirm(Window.GetWindow(this),AuthorizationAccounts.Text("disconnect"),
                    TextResources.Format("authorizationCenter.disconnectConfirm",account.Label))) return Task.CompletedTask;
                return RunAsync(token=>ConnectionSettingsPanel.DisconnectSubscriptionAsync(pet,this,selected,account,token));
            }));
            actions.Children.Add(Button("reauthorize",()=>RunAsync(async token=>{
                var authorized=await accounts.LoginAsync(selected,false,Open,token,code=>CopyDeviceCodeAsync(Dispatcher,code));
                await ConnectionSettingsPanel.BindAuthorizedSubscriptionAsync(pet,this,selected.Connection.Protocol,authorized);
            })));
            if(codex && account.SignedIn && account.CanConnectCodexUsage)
                actions.Children.Add(Button("connectCodexUsage",()=>RunAsync(token=>accounts.ConnectCodexUsageAsync(selected,account.Id,Open,token))));
            if(account.SignedIn && account.PlanAllowed && providers.Length!=0)
            {
                var target=new ComboBox { Width=190, MinHeight=30, ItemsSource=providers, DisplayMemberPath="Name", SelectedIndex=0,
                    Margin=new Thickness(0,5,6,0) };
                actions.Children.Add(target);
                actions.Children.Add(Button("bind",()=>RunAsync(_=>BindAsync((TextProviderSettings)target.SelectedItem,account))));
            }
            row.Children.Add(actions);
            section.Children.Add(row);
        }

        internal static Grid QuotaRow(AuthorizationUsageRow allowance)
        {
            var line=new Grid { Margin=new Thickness(0,6,0,2) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(3,GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(2,GridUnitType.Star) });
            var amount=allowance.RemainingPercent;
            var detail=LocalizedUi.Text(()=>String.Join(" · ",new[]{allowance.Label,
                amount.HasValue?TextResources.Format("authorizationCenter.remainingPercent",(amount.Value/100).ToString("P0",CultureInfo.CurrentCulture)):"",
                allowance.ResetsAt.HasValue?TextResources.Format("authorizationCenter.resetsAt",Date(allowance.ResetsAt.Value)):""}
                .Where(item=>!String.IsNullOrEmpty(item))),12);
            line.Children.Add(detail);
            if(amount.HasValue)
            {
                var progress=new ProgressBar { Minimum=0,Maximum=100,Value=amount.Value,Height=5,Foreground=Ui.Blue,
                    Background=ThemeManager.CardBorder,Margin=new Thickness(14,0,0,0),VerticalAlignment=VerticalAlignment.Center };
                Grid.SetColumn(progress,1);
                AutomationProperties.SetLabeledBy(progress,detail);
                line.Children.Add(progress);
            }
            else if(!String.IsNullOrEmpty(allowance.Amount))
            {
                var value=Ui.Text(allowance.Amount,12);
                value.HorizontalAlignment=HorizontalAlignment.Right;
                value.FontWeight=FontWeights.SemiBold;
                Grid.SetColumn(value,1);
                line.Children.Add(value);
            }
            else Grid.SetColumnSpan(detail,2);
            return line;
        }

        FrameworkElement CreateAvatar(string protocol,AuthorizationAccount account)
        {
            var avatar=new Grid { Width=34,Height=34,Margin=new Thickness(0,0,10,0),
                VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false };
            DockPanel.SetDock(avatar,Dock.Left);
            var circle=new Ellipse { Fill=ThemeManager.FieldSurface,Stroke=ThemeManager.CardBorder,StrokeThickness=1 };
            var name=(account.Label??"").Trim();
            var initials=Ui.InlineText(name.Length==0?"?":StringInfo.GetNextTextElement(name).ToUpperInvariant(),13,Ui.Muted);
            initials.HorizontalAlignment=HorizontalAlignment.Center;
            initials.FontWeight=FontWeights.SemiBold;
            avatar.Children.Add(circle);
            avatar.Children.Add(initials);

            var avatarUrl=account.AvatarUrl;
            if(String.IsNullOrWhiteSpace(avatarUrl))return avatar;
            CancellationTokenSource pending=null;
            avatar.Loaded+=async delegate
            {
                if(pending!=null||initials.Visibility==Visibility.Collapsed)return;
                using(var request=new CancellationTokenSource())
                {
                    pending=request;
                    try
                    {
                        var bytes=await AuthorizationAvatar.LoadAsync(protocol,avatarUrl,request.Token);
                        if(bytes==null||request.IsCancellationRequested||!avatar.IsLoaded||!avatar.IsDescendantOf(cards))return;
                        int width,height;
                        bool limited;
                        var image=ChatImagePreview.DecodeImage(bytes,68,out width,out height,out limited);
                        circle.Fill=new ImageBrush(image) { Stretch=Stretch.UniformToFill };
                        initials.Visibility=Visibility.Collapsed;
                    }
                    catch(OperationCanceledException) { }
                    catch(Exception error)
                    {
                        if(!(error is IOException||error is FormatException||error is NotSupportedException||error is ArgumentException||
                            error is InvalidOperationException||error is System.Runtime.InteropServices.ExternalException))throw;
                    }
                    finally { if(ReferenceEquals(pending,request))pending=null; }
                }
            };
            avatar.Unloaded+=delegate
            {
                if(pending==null)return;
                var request=pending;
                pending=null;
                request.Cancel();
            };
            return avatar;
        }

        Task BindAsync(TextProviderSettings provider, AuthorizationAccount account)
        {
            return provider==null?Task.CompletedTask:ConnectionSettingsPanel.PersistSubscriptionBindingAsync(pet,this,provider.Connection.Protocol,account,provider.Id);
        }
        Task RefreshAllAsync(bool initial)
        {
            return RunAsync(async token=>{
                foreach(string protocol in AuthorizationAccounts.Protocols)
                {
                    var provider=FindProvider(protocol);
                    foreach(var account in accounts.Accounts(provider).Where(item=>item.SignedIn))
                    {
                        if(initial && accounts.Usage(provider,account.Id).RefreshedAt.HasValue)continue;
                        await accounts.RefreshAsync(provider,account.Id,token,!initial);
                    }
                }
            },initial);
        }
        async Task RunAsync(Func<CancellationToken,Task> action,bool quiet=false,bool cancellable=true)
        {
            if(operation!=null || !IsLoaded)return;
            using(var cancellation=new CancellationTokenSource())
            {
                operation=cancellation;
                cards.IsEnabled=false;
                cancel.Visibility=cancellable?Visibility.Visible:Visibility.Collapsed;
                working.Visibility=quiet?Visibility.Collapsed:Visibility.Visible;
                notice.Visibility=Visibility.Collapsed;
                notice.Text="";
                try { await action(cancellation.Token); }
                catch(OperationCanceledException) { }
                catch(ApiException error) { notice.Text=error.Message; }
                catch(CodexOAuthException error) { notice.Text=error.Message; }
                catch(Exception) { notice.Text=AuthorizationAccounts.Text("refreshFailed"); }
                finally
                {
                    operation=null;
                    cards.IsEnabled=true;
                    working.Visibility=cancel.Visibility=Visibility.Collapsed;
                    notice.Visibility=String.IsNullOrWhiteSpace(notice.Text)?Visibility.Collapsed:Visibility.Visible;
                    if(IsLoaded)Render();
                }
            }
        }
        static string Date(DateTimeOffset value) { return value.ToLocalTime().ToString("g",CultureInfo.CurrentCulture); }
        static void Open(Uri uri) { Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true}); }
        static Button Button(string key,Func<Task> action)
        {
            return Button(()=>AuthorizationAccounts.Text(key),action);
        }
        static Button Button(Func<string> label,Func<Task> action)
        {
            var button=LocalizedUi.Button(label);
            button.Margin=new Thickness(0,5,6,0);
            button.MinHeight=30;
            button.Padding=new Thickness(8,4,8,4);
            button.Click+=async delegate{try{await action();}catch(System.ComponentModel.Win32Exception){}};
            return button;
        }
    }
}
