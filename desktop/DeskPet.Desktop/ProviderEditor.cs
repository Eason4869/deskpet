using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Dafeiyu;

namespace DeskPet.Desktop;

internal sealed class ProviderEditor : StackPanel, IDisposable
{
    private static readonly string[] ApiProtocols = { "auto", "openai", "anthropic", "mimo", "gemini-live" };
    private readonly DesktopController owner;
    private readonly string kind;
    private readonly ServiceProviderSettings view;
    private ServiceProviderSettings providerBaseline;
    private readonly ComboBox providers = new() { MinWidth = 180, MaxWidth = 280, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private readonly TextBox name = Ui.Input(), address = Ui.Input(), key = Ui.Input(), model = Ui.Input(), alias = Ui.Input(), proxy = Ui.Input();
    private readonly ComboBox protocol = new();
    private readonly StackPanel apiFields = new() { Spacing = 12 };
    private readonly StackPanel subscriptionFields = new() { Spacing = 8, IsVisible = false };
    private readonly ComboBox subscriptionAccount = new() { Name = "ModelSubscriptionAccount" };
    private readonly ComboBox codexProxyMode = new() { Name = "ModelCodexProxyMode" };
    private readonly TextBlock deviceCode = SettingsVisual.Text("", 13);
    private readonly TextBlock xaiBilling = SettingsVisual.Text(() => TextResources.Get("authorizationCenter.xaiApiBilling"), 12, true);
    private readonly Action<Uri>? open;
    private readonly AuthorizationAccounts authorization;
    private Button? cancelSignIn, reopenDevice, disconnectAccount;
    private readonly ComboBox models = new() { MinWidth = 180, MaxWidth = 280, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private readonly CheckBox useProxy = new(), stream = new();
    private readonly Control proxyToggle, proxyMode, proxyAddress;
    private readonly StackPanel found = Ui.Column();
    private readonly TextBlock notice = Ui.Text("");
    private CancellationTokenSource? fetch;
    private CancellationTokenSource? signIn;
    private TextProviderSettings? selected;
    private ComboBox? descriptionModel;private ModelReference? descriptionDraft,descriptionBaseline;private bool descriptionLoading;
    private bool loading;
    private bool editingBinding;
    private bool disposed;
    private int revision;
    public ProviderEditor(DesktopController controller, string service, Action? showAuthorization = null, Action<Uri>? open = null)
    {
        owner = controller; kind = service; this.open = open; Spacing = 12;
        authorization = owner.Authorization;
        view = owner.Settings.ProviderSnapshot(kind);providerBaseline=view.Copy();
        name.Name = "ModelProviderName";
        key.PasswordChar = '●';
        var choices = ServicePresets.For(kind).Concat(kind == "text" ? ServicePresets.Subscriptions() : Array.Empty<ServicePreset>()).ToArray();
        var presets = LocalizedUi.With(new ComboBox { Name = "ModelProviderPreset", ItemsSource = choices, PlaceholderText = TextResources.Get("providerEditor.providerEditor.placeholderText") },"PlaceholderText",()=>(TextResources.Get("providerEditor.providerEditor.placeholderText")));
        presets.SelectionChanged += (_, _) =>
        {
            if (presets.SelectedItem is not ServicePreset preset || selected == null) return;
            key.RevealPassword=false;
            CancelFetch();
            Capture();
            var previous = selected.Connection.Protocol;
            if (previous != preset.Protocol && (IsSubscription(previous) || IsSubscription(preset.Protocol)))
            {
                AuthorizationAccounts.Bind(selected, null!);
                selected.Models.Clear();
                selected.ModelDisplayNames.Clear();
            }
            if (!ServicePresets.SameOrigin(address.Text ?? "", preset.Url)) key.Text = "";
            selected.Name = preset.Name; selected.BrandId = preset.BrandId;
            selected.Connection.BaseUrl = preset.Url; selected.Connection.Model = preset.Model; selected.Connection.Protocol = preset.Protocol;
            selected.Connection.ApiKey = key.Text ?? "";
            selected.Normalize();
            LoadFields();
        };
        providers.SelectionChanged += (_, _) =>
        {
            if (loading) return; Capture(); CancelFetch(); selected = providers.SelectedItem as TextProviderSettings; LoadFields();
        };
        models.SelectionChanged += (_, _) =>
        {
            if (loading || selected == null || models.SelectedItem is not string id) return;
            model.Text = id; alias.Text = selected.ModelDisplayNames.GetValueOrDefault(id, "");
        };
        if(kind=="text")CreateDescriptionPicker();
        Children.Add(SettingsVisual.Wrap(providers, LocalizedUi.Button(()=>(TextResources.Get("providerEditor.providerEditor.text")), AddProvider), LocalizedUi.Button(()=>(TextResources.Get("common.delete")), RemoveProvider)));
        Children.Add(LocalizedUi.Text(()=>(TextResources.Get("providerEditor.providerEditor.text.alternativeA"))));
        Children.Add(presets); Children.Add(LocalizedUi.Field(()=>(TextResources.Get("providerEditor.providerEditor.field")), name));
        apiFields.Children.Add(LocalizedUi.Field(()=>(TextResources.Get("providerEditor.providerEditor.field.alternativeA")), address));
        apiFields.Children.Add(LocalizedUi.Field(()=>(TextResources.Get("providerEditor.providerEditor.field.alternativeB")), new SecretField(key)));
        Children.Add(apiFields);
        Children.Add(LocalizedUi.Field(()=>(TextResources.Get("providerEditor.providerEditor.field.alternativeC")), protocol));
        if (kind == "text")
        {
            Children.Add(subscriptionFields);
            SetupSubscriptionFields(showAuthorization);
            authorization.Changed += AuthorizationChanged;
            authorization.DeviceCodeChanged += DeviceCodeChanged;
            owner.SavedTextProvidersChanged += SynchronizeBindings;
            owner.SubscriptionAccountRemoved += SynchronizeRemoval;
        }
        proxyToggle = SettingsVisual.CheckRow(()=>TextResources.Get("providerEditor.useProxy.content"),useProxy);
        Children.Add(proxyToggle);
        proxyMode = LocalizedUi.Field(() => CodexOAuth.Text("proxyLabel"), codexProxyMode);
        foreach (var mode in new[] { "system", "manual", "direct" })
            codexProxyMode.Items.Add(LocalizedUi.With(new ComboBoxItem { Tag = mode }, "Content", () => CodexOAuth.Text(mode)));
        codexProxyMode.SelectionChanged += (_, _) => UpdateProxyVisibility();
        Children.Add(proxyMode);
        Children.Add(SettingsVisual.CheckRow(()=>TextResources.Get("providerEditor.useProxy.content.alternativeA"),stream));
        proxyAddress = LocalizedUi.Field(()=>(TextResources.Get("providerEditor.providerEditor.field.alternativeD")), proxy);
        Children.Add(proxyAddress);
        Children.Add(LocalizedUi.Field(()=>(TextResources.Get("providerEditor.providerEditor.field.alternativeE")), models)); Children.Add(LocalizedUi.Field(()=>(TextResources.Get("providerEditor.providerEditor.field.alternativeF")), model)); Children.Add(LocalizedUi.Field(()=>(TextResources.Get("providerEditor.providerEditor.field.alternativeG")), alias));
        Children.Add(SettingsVisual.Wrap(LocalizedUi.Button(()=>(TextResources.Get("providerEditor.providerEditor.text.alternativeB")), AddModel), LocalizedUi.Button(()=>(TextResources.Get("providerEditor.providerEditor.text.alternativeC")), RemoveModel)));
        Children.Add(SettingsVisual.Wrap(LocalizedUi.AsyncButton(()=>(TextResources.Get("providerEditor.providerEditor.asyncButton")), FetchAsync, owner.Error), LocalizedUi.Button(()=>(TextResources.Get("providerEditor.providerEditor.text.alternativeD")), CancelFetch)));
        Children.Add(new ScrollViewer { Content = found, MaxHeight = 220 }); Children.Add(notice);
        var save=LocalizedUi.Button(()=>(TextResources.Get("providerEditor.providerEditor.text.alternativeE")), Save);save.Name=kind=="text"?"SaveTextProvider":"Save"+kind+"Provider";Children.Add(save);
        ReloadProviders(view.ActiveProviderId);RefreshDescriptionPicker();
    }

    private static bool IsSubscription(string? value) => AuthorizationAccounts.Protocols.Contains(value);

    private void SetupSubscriptionFields(Action? showAuthorization)
    {
        subscriptionFields.Children.Add(LocalizedUi.Field(() => TextResources.Get("authorizationCenter.chooseAccount"), subscriptionAccount));
        subscriptionAccount.SelectionChanged += (_, _) =>
        {
            if (loading || selected == null || !IsSubscription(selected.Connection.Protocol) || subscriptionAccount.SelectedItem is not ComboBoxItem choice) return;
            try { SetAccount(selected, choice.Tag as AuthorizationAccount); }
            catch (Exception error) { owner.Error(error); }
        };
        var actions = new List<Control>();
        if (open != null)
        {
            var login = SettingsVisual.Button(() => TextResources.Get("authorizationCenter.addAccount"), () => owner.Run(LoginAsync));
            cancelSignIn = SettingsVisual.Button(() => TextResources.Get("authorizationCenter.cancelSignIn"), () => signIn?.Cancel());
            cancelSignIn.Name = "ModelSubscriptionCancel";
            cancelSignIn.IsVisible = false;
            actions.Add(login);
            actions.Add(cancelSignIn);
            reopenDevice = SettingsVisual.Button(() => TextResources.Get("codexOAuth.reopen"), () =>
            {
                var prompt = authorization.DevicePrompt;
                if (prompt?.Protocol == selected?.Connection.Protocol && prompt?.VerificationUri is { } uri) open(uri);
            });
            reopenDevice.Name = "ModelSubscriptionReopenBrowser";
            reopenDevice.IsVisible = false;
        }
        if (showAuthorization != null) actions.Add(SettingsVisual.Button(() => TextResources.Get("authorizationCenter.manageAccounts"), showAuthorization));
        disconnectAccount = SettingsVisual.Button(() => TextResources.Get("authorizationCenter.disconnect"), () => owner.Run(DisconnectAsync), true);
        disconnectAccount.Name = "ModelSubscriptionDisconnect";
        actions.Add(disconnectAccount);
        subscriptionFields.Children.Add(SettingsVisual.Wrap(actions.ToArray()));
        subscriptionFields.Children.Add(reopenDevice == null ? deviceCode : SettingsVisual.Wrap(deviceCode,reopenDevice));
        xaiBilling.Name = "ModelXaiApiBilling";
        xaiBilling.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        xaiBilling.IsVisible = false;
        subscriptionFields.Children.Add(xaiBilling);
        UpdateDeviceCode();
    }

    private async Task LoginAsync()
    {
        Capture();
        if (open == null || cancelSignIn == null || selected == null || !IsSubscription(selected.Connection.Protocol) || signIn != null) return;
        var provider = selected;
        var snapshot = provider.Copy();
        using var source = new CancellationTokenSource();
        signIn = source;
        cancelSignIn.IsVisible = true;
        try
        {
            LocalizedUi.Set(notice,"Text",() => TextResources.Get("authorizationCenter.signInProgress"));
            var account = await authorization.LoginAsync(snapshot, true, open, source.Token,
                code => AuthorizationCenterView.CopyDeviceCodeAsync(this, code));
            if (disposed) return;
            if (account.SignedIn && account.PlanAllowed && view.Providers.Contains(provider) && provider.Connection.Protocol == snapshot.Connection.Protocol &&
                string.IsNullOrEmpty(provider.Connection.OAuthRegistrationId))
                SetAccount(provider, account);
            owner.BindUnassignedSubscription(snapshot.Connection.Protocol, account, true);
        }
        finally
        {
            signIn = null;
            cancelSignIn.IsVisible = false;
            notice.Text = "";
            RefreshAccounts();
        }
    }

    private void AuthorizationChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (signIn == null) AdoptAvailableAccount();
        RefreshAccounts();
    });
    private async Task DisconnectAsync()
    {
        if (selected == null || subscriptionAccount.SelectedItem is not ComboBoxItem { Tag: AuthorizationAccount account }) return;
        var provider = selected.Copy();
        if (!await AuthorizationCenterView.ConfirmDisconnectAsync(this, account.Label)) return;
        await owner.DisconnectSubscriptionAsync(provider, account, CancellationToken.None);
    }
    private void DeviceCodeChanged() => Dispatcher.UIThread.Post(UpdateDeviceCode);

    private void UpdateDeviceCode()
    {
        if (disposed) return;
        var prompt = authorization.DevicePrompt;
        deviceCode.IsVisible = prompt != null && selected?.Connection.Protocol == prompt.Protocol;
        if (reopenDevice != null) reopenDevice.IsVisible = deviceCode.IsVisible && prompt?.VerificationUri != null;
        LocalizedUi.Set(deviceCode, "Text", () => deviceCode.IsVisible ? prompt?.Label() ?? "" : "");
    }

    private void RefreshAccounts()
    {
        if (disposed || selected == null) return;
        bool wasLoading = loading;
        loading = true;
        try
        {
            bool subscription = IsSubscription(selected.Connection.Protocol);
            apiFields.IsVisible = !subscription;
            subscriptionFields.IsVisible = subscription;
            xaiBilling.IsVisible = selected.Connection.Protocol == XaiDeviceOAuth.Protocol;
            subscriptionAccount.Items.Clear();
            if (!subscription) return;
            var none = LocalizedUi.With(new ComboBoxItem(), "Content", () => TextResources.Get("authorizationCenter.chooseAccount"));
            subscriptionAccount.Items.Add(none);
            ComboBoxItem? current = null;
            var accounts = authorization.Accounts(selected);
            foreach (var account in accounts)
            {
                bool enabled = account.SignedIn && account.PlanAllowed;
                string label = AuthorizationCenterView.AccountLabel(account, accounts);
                var row = LocalizedUi.With(new ComboBoxItem { Tag = account, IsEnabled = enabled }, "Content", () => enabled
                    ? label : label + " · " + AuthorizationCenterView.AccountStatus(account));
                subscriptionAccount.Items.Add(row);
                if (AuthorizationCenterView.IsBound(selected, account)) current = row;
            }
            if (current == null && !string.IsNullOrEmpty(selected.Connection.OAuthRegistrationId))
            {
                current = LocalizedUi.With(new ComboBoxItem { IsEnabled = false }, "Content", () => TextResources.Get("authorizationCenter.signedOut"));
                subscriptionAccount.Items.Add(current);
            }
            subscriptionAccount.SelectedItem = current ?? none;
            if (disconnectAccount != null) disconnectAccount.IsEnabled = current?.Tag is AuthorizationAccount;
            UpdateDeviceCode();
        }
        finally { loading = wasLoading; }
    }

    private void AdoptAvailableAccount()
    {
        var provider = selected;
        if (disposed || provider == null || !IsSubscription(provider.Connection.Protocol) ||
            !AuthorizationAccounts.NeedsAccount(provider, provider.Connection.Protocol)) return;
        try
        {
            string protocol = provider.Connection.Protocol;
            var accounts = authorization.Accounts(provider);
            if (owner.Settings.TextProviders.Any(candidate => candidate.Id == provider.Id && candidate.Connection.Protocol == protocol))
                owner.BindAvailableSubscription(protocol, accounts);
            else
                AuthorizationAccounts.TryBindUnassigned(provider, protocol, AuthorizationAccounts.OnlyEligibleAccount(accounts));
        }
        catch (Exception error) { owner.Error(error); }
    }

    private void SetAccount(TextProviderSettings provider, AuthorizationAccount? account)
    {
        if (account == null ? string.IsNullOrEmpty(provider.Connection.OAuthRegistrationId) : AuthorizationCenterView.IsBound(provider, account)) return;
        var previous = provider.Connection.Copy();
        editingBinding = true;
        try
        {
            if (account == null) AuthorizationAccounts.ClearBinding(provider);
            else AuthorizationAccounts.Bind(provider, account);
            owner.BindSubscription(provider.Id, provider.Connection.Protocol, account);
            var baseline = providerBaseline.Providers.Find(candidate => candidate.Id == provider.Id && candidate.Connection.Protocol == provider.Connection.Protocol);
            if (baseline != null) CopyAuthorizationFields(baseline.Connection, provider.Connection);
            CancelFetch();
        }
        catch
        {
            CopyAuthorizationFields(provider.Connection, previous);
            throw;
        }
        finally { editingBinding = false; RefreshAccounts(); }
    }

    private void SynchronizeBindings()
    {
        if (disposed || editingBinding) return;
        foreach (var provider in view.Providers.Where(provider => IsSubscription(provider.Connection.Protocol)))
        {
            var saved = owner.Settings.TextProviders.Find(candidate => candidate.Id == provider.Id && candidate.Connection.Protocol == provider.Connection.Protocol);
            var baseline = providerBaseline.Providers.Find(candidate => candidate.Id == provider.Id && candidate.Connection.Protocol == provider.Connection.Protocol);
            if (saved == null || baseline == null || AuthorizationAccounts.SameBinding(baseline.Connection, saved.Connection)) continue;
            if (AuthorizationAccounts.SameBinding(provider.Connection, baseline.Connection))
            {
                if (ReferenceEquals(provider, selected)) CancelFetch();
                CopyAuthorizationFields(provider.Connection, saved.Connection);
            }
            CopyAuthorizationFields(baseline.Connection, saved.Connection);
        }
        RefreshAccounts();
    }

    private void SynchronizeRemoval(string protocol, AuthorizationAccount account)
    {
        if (disposed) return;
        foreach (var provider in view.Providers)
            if (AuthorizationAccounts.RemoveBinding(provider, protocol, account) && ReferenceEquals(provider, selected)) CancelFetch();
        RefreshAccounts();
    }

    private static void CopyAuthorizationFields(ConnectionSettings destination, ConnectionSettings source)
    {
        destination.AccountProviderId = source.AccountProviderId;
        AuthorizationAccounts.CopyBinding(destination, source);
    }

    private string SelectedCodexProxyMode => (codexProxyMode.SelectedItem as ComboBoxItem)?.Tag as string ?? "system";

    private void UpdateProxyVisibility()
    {
        bool codex = selected != null && CodexOAuth.IsCodex(selected.Connection);
        proxyToggle.IsVisible = !codex;
        proxyMode.IsVisible = codex;
        proxyAddress.IsVisible = !codex || SelectedCodexProxyMode == "manual";
    }
    private static string SerializeProvider(ServiceProviderSettings value)
    {using var stream=new System.IO.MemoryStream();new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(ServiceProviderSettings)).WriteObject(stream,value);return Convert.ToBase64String(stream.ToArray());}
    private static bool SameReference(ModelReference? a,ModelReference? b)=>a==null?b==null:b!=null&&a.ProviderId==b.ProviderId&&a.ModelId==b.ModelId;
    private void CreateDescriptionPicker()
    {
        descriptionDraft=owner.Settings.ImageDescriptionModel?.Copy();descriptionBaseline=descriptionDraft?.Copy();
        var heading=LocalizedUi.Text(()=>TextResources.Get("imageDescription.settings.title"),16);var help=SettingsVisual.Text(()=>TextResources.Get("imageDescription.settings.help"),12,true);help.TextWrapping=Avalonia.Media.TextWrapping.Wrap;
        descriptionModel=new ComboBox{Name="ImageDescriptionModel",HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch};
        descriptionModel.SelectionChanged+=(_,_)=>{if(descriptionLoading)return;descriptionDraft=(descriptionModel.SelectedItem as ComboBoxItem)?.Tag is ModelReference value?value.Copy():null;};
        Children.Add(heading);Children.Add(help);Children.Add(descriptionModel);
    }
    private void RefreshDescriptionPicker()
    {
        if(descriptionModel==null)return;var cfg=owner.Settings.Copy();cfg.TextProviders=view.Providers.Select(p=>p.Copy()).ToList();var candidates=ImageModelResolver.Candidates(cfg);descriptionLoading=true;
        try{descriptionModel.Items.Clear();var none=LocalizedUi.With(new ComboBoxItem(),"Content",()=>TextResources.Get("imageDescription.none"));descriptionModel.Items.Add(none);ComboBoxItem? choice=descriptionDraft==null?none:null;
            foreach(var reference in candidates){var provider=view.Providers.FirstOrDefault(p=>p.Id==reference.ProviderId);if(provider==null)continue;var label=provider.Name+" · "+provider.DisplayName(reference.ModelId);var item=new ComboBoxItem{Tag=reference,Content=new TextBlock{Text=label,TextTrimming=Avalonia.Media.TextTrimming.CharacterEllipsis}};ToolTip.SetTip(item,label+"\n"+reference.ModelId);descriptionModel.Items.Add(item);if(SameReference(reference,descriptionDraft))choice=item;}
            if(choice==null){choice=LocalizedUi.With(new ComboBoxItem{Tag=descriptionDraft},"Content",()=>TextResources.Get("imageDescription.invalid"));ToolTip.SetTip(choice,descriptionDraft!.ProviderId+" / "+descriptionDraft.ModelId);descriptionModel.Items.Add(choice);}descriptionModel.SelectedItem=choice;
        }finally{descriptionLoading=false;}
    }
    private void ReloadProviders(string id)
    {
        loading = true; providers.ItemsSource = null; providers.ItemsSource = view.Providers; selected = view.Providers.FirstOrDefault(p => p.Id == id) ?? view.Providers[0]; providers.SelectedItem = selected; loading = false; LoadFields();
    }
    private void LoadFields()
    {
        key.RevealPassword=false;
        if (selected == null) return; loading = true;
        name.Text = selected.Name; address.Text = selected.Connection.BaseUrl; key.Text = selected.Connection.ApiKey;
        model.Text = selected.Connection.Model; alias.Text = selected.ModelDisplayNames.GetValueOrDefault(selected.Connection.Model, "");
        string route = selected.Connection.Protocol;
        var protocols = kind is "asr" or "speech" ? ApiProtocols.Append(ApiClient.DeepSeekAudioProtocol).ToArray() : ApiProtocols;
        protocol.ItemsSource = protocols.Contains(route) ? protocols : protocols.Append(route).ToArray();
        protocol.SelectedItem = route;
        protocol.IsEnabled = !IsSubscription(route);
        codexProxyMode.SelectedItem = codexProxyMode.Items.OfType<ComboBoxItem>().FirstOrDefault(item => Equals(item.Tag, selected.Connection.OAuthProxyMode))
            ?? codexProxyMode.Items[0];
        UpdateProxyVisibility();
        useProxy.IsChecked = selected.Connection.UseProxy; proxy.Text = selected.Connection.ProxyAddress; stream.IsChecked = selected.Connection.StreamReplies;
        models.ItemsSource = null; models.ItemsSource = selected.Models; models.SelectedItem = selected.Connection.Model; loading = false;
        AdoptAvailableAccount();
        RefreshAccounts();
    }
    private void Capture()
    {
        if (selected == null || loading) return;
        selected.Name = name.Text?.Trim() ?? TextResources.Get("providerEditor.capture.nameNameTrim"); selected.Connection.BaseUrl = address.Text?.Trim() ?? "";
        if ((key.Text ?? "") != selected.Connection.ApiKey) selected.Connection.ApiKey = key.Text ?? "";
        selected.Connection.Model = model.Text?.Trim() ?? "";
        selected.Connection.Protocol = protocol.SelectedItem as string ?? "auto"; selected.Connection.UseProxy = useProxy.IsChecked == true;
        if (CodexOAuth.IsCodex(selected.Connection))
        {
            string mode = SelectedCodexProxyMode;
            if (mode != "system" || !string.IsNullOrEmpty(selected.Connection.OAuthProxyMode)) selected.Connection.OAuthProxyMode = mode;
            selected.Connection.UseProxy = mode == "manual";
        }
        selected.Connection.ProxyAddress = proxy.Text?.Trim() ?? ""; selected.Connection.StreamReplies = stream.IsChecked == true;
        var id = selected.Connection.Model;
        if (id.Length > 0) { if (!selected.Models.Contains(id)) selected.Models.Add(id); if (!string.IsNullOrWhiteSpace(alias.Text)) selected.ModelDisplayNames[id] = alias.Text.Trim(); else selected.ModelDisplayNames.Remove(id); }
        selected.Normalize();
    }
    private void AddProvider()
    {
        try { Capture(); CancelFetch(); if (view.Providers.Count >= 32) throw new InvalidOperationException(TextResources.Get("providerEditor.addProvider.text")); var item = new TextProviderSettings(); view.Providers.Add(item); ReloadProviders(item.Id); } catch (Exception e) { owner.Error(e); }
    }
    private void RemoveProvider()
    {
        if (selected == null) return;
        if (view.Providers.Count == 1) { owner.Error(new InvalidOperationException(TextResources.Get("providerEditor.removeProvider.ownerError"))); return; }
        CancelFetch(); view.Providers.Remove(selected); ReloadProviders(view.Providers[0].Id);
    }
    private void AddModel()
    {
        try { Capture(); LoadFields(); RefreshDescriptionPicker(); LocalizedUi.Set(notice,"Text",()=>(TextResources.Get("providerEditor.addModel.notice"))); } catch (Exception e) { owner.Error(e); }
    }
    private void RemoveModel()
    {
        if (selected == null || models.SelectedItem is not string id) return;
        selected.Models.Remove(id); selected.ModelDisplayNames.Remove(id); selected.Connection.Model = selected.Models.FirstOrDefault() ?? ""; LoadFields(); RefreshDescriptionPicker();
    }
    private void CancelFetch() { revision++; fetch?.Cancel(); found.Children.Clear(); notice.Text = ""; }
    private async Task FetchAsync()
    {
        Capture(); CancelFetch(); if (selected == null) return;
        var providerId = selected.Id; var tokenRevision = revision; var snapshot = selected.Connection.Copy();
        var cancellation = new CancellationTokenSource(); fetch = cancellation;
        LocalizedUi.Set(notice,"Text",()=>(TextResources.Get("providerEditor.fetchAsync.notice")));
        try
        {
            var result = await owner.Api.ListModelsAsync(snapshot, cancellation.Token);
            if (cancellation.IsCancellationRequested || tokenRevision != revision || selected.Id != providerId) return;
            if(kind=="text")owner.RefreshObservationModels(snapshot);
            var checks = new List<CheckBox>();
            foreach (var id in result.Take(500)) { var check = new CheckBox { Content = id, Tag = id, IsChecked = selected.Models.Contains(id) }; checks.Add(check); found.Children.Add(check); }
            found.Children.Add(LocalizedUi.Button(()=>(TextResources.Get("providerEditor.fetchAsync.text")), () =>
            {
                if (tokenRevision != revision || selected?.Id != providerId) return;
                foreach (var check in checks.Where(c => c.IsChecked == true)) if (selected.Models.Count < TextProviderSettings.MaximumModels && !selected.Models.Contains((string)check.Tag!)) selected.Models.Add((string)check.Tag!);
                LoadFields(); LocalizedUi.Set(notice,"Text",()=>(TextResources.Get("providerEditor.fetchAsync.notice.alternativeA")));
            }));
            LocalizedUi.Set(notice,"Text",()=>(TextResources.Format("providerEditor.fetchAsync.notice.alternativeB",result.Count)));
        }
        catch (OperationCanceledException) { if (tokenRevision == revision) LocalizedUi.Set(notice,"Text",()=>(TextResources.Get("providerEditor.fetchAsync.notice.alternativeC"))); }
        finally { if (ReferenceEquals(fetch, cancellation)) fetch = null; cancellation.Dispose(); }
    }
    internal bool HasUnsavedChanges {get{Capture();return SerializeProvider(view)!=SerializeProvider(providerBaseline)||descriptionModel!=null&&!SameReference(descriptionDraft,descriptionBaseline);}}
    private void Save()
    {
        try
        {
            if (owner.Session.IsBusy || owner.Live.IsActive) throw new InvalidOperationException(TextResources.Get("providerEditor.save.text"));
            Capture(); if (selected == null) return;
            view.ActiveProviderId = selected.Id;
            var submitted=descriptionDraft?.Copy();bool imageChanged=descriptionModel!=null&&!SameReference(descriptionDraft,descriptionBaseline);
            bool providerChanged=SerializeProvider(view)!=SerializeProvider(providerBaseline);owner.SaveProviderDraft(kind,view,submitted,imageChanged,providerChanged);providerBaseline=view.Copy();if(imageChanged)descriptionBaseline=submitted; LocalizedUi.Set(notice,"Text",()=>(TextResources.Get("providerEditor.save.notice")));
        }
        catch (Exception e) { owner.Error(e); }
    }
    public void Dispose()
    {
        disposed = true;
        signIn?.Cancel();
        CancelFetch();
        if (kind != "text") return;
        authorization.Changed -= AuthorizationChanged;
        authorization.DeviceCodeChanged -= DeviceCodeChanged;
        owner.SavedTextProvidersChanged -= SynchronizeBindings;
        owner.SubscriptionAccountRemoved -= SynchronizeRemoval;
    }
}
