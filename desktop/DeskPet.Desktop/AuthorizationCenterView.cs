using Avalonia.Controls;
using Avalonia.Threading;
using Dafeiyu;
using System.Globalization;

namespace DeskPet.Desktop;

internal sealed class AuthorizationCenterView : StackPanel, IDisposable
{
    private readonly DesktopController owner;
    private readonly Action<Uri> open;
    private readonly AuthorizationAccounts authorization = AuthorizationAccounts.Default;
    private readonly StackPanel cards = new() { Name = "AuthorizationCenterProviders", Spacing = 14 };
    private readonly Button cancel;
    private readonly TextBlock progress;
    private readonly TextBlock deviceCode = SettingsVisual.Text("", 13);
    private CancellationTokenSource? operation;
    private bool started;
    private bool disposed;

    private sealed record ProviderGroup(TextProviderSettings Provider, TextProviderSettings[] Bindings, AuthorizationAccount[] Accounts);

    internal AuthorizationCenterView(DesktopController owner, Action<Uri> open)
    {
        this.owner = owner;
        this.open = open;
        Name = "AuthorizationCenter";
        Spacing = 14;
        progress = SettingsVisual.Text(() => TextResources.Get("authorizationCenter.working"), 12, true);
        progress.IsVisible = false;
        cancel = SettingsVisual.Button(() => TextResources.Get("common.cancel"), () => operation?.Cancel());
        cancel.IsVisible = false;
        Children.Add(SettingsVisual.Header("authorization", () => TextResources.Get("authorizationCenter.title"), 22));
        Children.Add(SettingsVisual.Text(() => TextResources.Get("authorizationCenter.description"), 13, true));
        var refreshAll = SettingsVisual.Button(() => TextResources.Get("authorizationCenter.refreshAll"), () => Begin(token => RefreshAllAsync(token, true)));
        refreshAll.Name = "AuthorizationRefreshAll";
        Children.Add(SettingsVisual.Wrap(refreshAll, cancel, progress));
        Children.Add(deviceCode);
        Children.Add(cards);
        authorization.Changed += RefreshView;
        authorization.DeviceCodeChanged += DeviceCodeChanged;
        AttachedToVisualTree += (_, _) =>
        {
            Rebuild();
            if (started) return;
            started = true;
            if (Groups().Any(group => group.Accounts.Any(account => account.SignedIn && authorization.Usage(group.Provider, account.Id)?.RefreshedAt == null)))
                Begin(token => RefreshAllAsync(token, false));
        };
        Rebuild();
        UpdateDeviceCode();
    }

    private ProviderGroup[] Groups() => AuthorizationAccounts.Protocols.Select(protocol =>
    {
        var bindings = owner.Settings.TextProviders.Where(provider => provider.Connection.Protocol == protocol).ToArray();
        var primary = bindings.FirstOrDefault(provider => provider.Id == owner.Settings.ActiveTextProviderId)
            ?? bindings.FirstOrDefault() ?? AuthorizationAccounts.DefaultProvider(protocol);
        return new ProviderGroup(primary.Copy(), bindings, authorization.Accounts(primary));
    }).ToArray();

    private static TextProviderSettings AccountProvider(ProviderGroup group, AuthorizationAccount account)
    {
        var candidate = group.Provider.Copy();
        AuthorizationAccounts.Bind(candidate, account);
        return candidate;
    }

    private async Task RefreshAllAsync(CancellationToken token, bool manualRefresh)
    {
        var tasks = Groups().SelectMany(group => group.Accounts.Where(account => account.SignedIn)
            .Select(account => authorization.RefreshAsync(AccountProvider(group, account), account.Id, token, manualRefresh)));
        await Task.WhenAll(tasks);
    }

    private void RefreshView() => Dispatcher.UIThread.Post(Rebuild);
    private void DeviceCodeChanged() => Dispatcher.UIThread.Post(UpdateDeviceCode);

    private void UpdateDeviceCode()
    {
        if (disposed) return;
        string code = authorization.DeviceCode;
        deviceCode.IsVisible = !string.IsNullOrEmpty(code);
        LocalizedUi.Set(deviceCode, "Text", () => deviceCode.IsVisible ? TextResources.Format("authorizationCenter.deviceCode", code) : "");
    }

    private void Rebuild()
    {
        if (disposed) return;
        cards.Children.Clear();
        foreach (var group in Groups())
        {
            string protocol = group.Provider.Connection.Protocol;
            var title = SettingsVisual.Text(AuthorizationAccounts.Name(protocol), 16);
            title.FontWeight = Avalonia.Media.FontWeight.SemiBold;
            var body = new StackPanel { Spacing = 10, Children = { title } };
            var providerActions = new List<Control> {
                OperationButton("addAccount", async token =>
                {
                    var account = await authorization.LoginAsync(group.Provider, true, open, token);
                    var current = owner.Settings.TextProviders.Find(provider => provider.Id == group.Provider.Id && provider.Connection.Protocol == protocol);
                    if (account.SignedIn && account.PlanAllowed && current != null && string.IsNullOrEmpty(current.Connection.OAuthRegistrationId))
                        owner.BindSubscription(current.Id, protocol, account);
                }),
                SettingsVisual.Button(() => TextResources.Get("authorizationCenter.openOfficial"), () => open(AuthorizationAccounts.Help(protocol))),
            };
            if (Uri.TryCreate(SubscriptionCli.InstallUrl(protocol), UriKind.Absolute, out var installer))
                providerActions.Add(SettingsVisual.Button(() => TextResources.Get("authorizationCenter.runtimeHelp"), () => open(installer)));
            body.Children.Add(SettingsVisual.Wrap(providerActions.ToArray()));
            if (group.Accounts.Length == 0)
                body.Children.Add(SettingsVisual.Text(() => TextResources.Get("authorizationCenter.noAccounts"), 12, true));
            foreach (var account in group.Accounts) body.Children.Add(AccountRow(group, account));
            cards.Children.Add(SettingsVisual.Card(body));
        }
    }

    private Control AccountRow(ProviderGroup group, AuthorizationAccount account)
    {
        var provider = AccountProvider(group, account);
        var names = group.Bindings.Where(binding => IsBound(binding, account)).Select(ProviderIdentity.DisplayName).ToArray();
        var usage = authorization.Usage(provider, account.Id);
        var plan = string.IsNullOrWhiteSpace(usage?.Plan) ? account.Plan : usage.Plan;
        var row = new StackPanel { Spacing = 6, Children = {
            SettingsVisual.Text(AccountLabel(account, group.Accounts), 14),
            SettingsVisual.Text(() => string.Join(" · ", new[] { plan, AccountStatus(account) }.Where(value => !string.IsNullOrWhiteSpace(value))), 12, true),
            SettingsVisual.Text(() => names.Length == 0 ? TextResources.Get("authorizationCenter.notBound") : TextResources.Format("authorizationCenter.bindings", string.Join(", ", names)), 12, true),
        } };
        AppendUsage(row, usage);
        var actions = SettingsVisual.Wrap(OperationButton("reauthorize", async token =>
        {
            await authorization.LoginAsync(provider, false, open, token);
        }));
        if (account.SignedIn)
        {
            actions.Children.Add(OperationButton("refresh", async token => { await authorization.RefreshAsync(provider, account.Id, token, true); }));
            actions.Children.Add(OperationButton("disconnect", token => authorization.DisconnectAsync(provider, account.Id, token), true));
            if (provider.Connection.Protocol == "codex-oauth")
                actions.Children.Add(OperationButton("connectCodexUsage", async token => { await authorization.ConnectCodexUsageAsync(provider, account.Id, open, token); }));
            if (account.PlanAllowed && group.Bindings.Any(binding => binding.Id == group.Provider.Id) && !IsBound(group.Provider, account))
            {
                var select = SettingsVisual.Button(() => TextResources.Get("authorizationCenter.activeAccount"),
                    () => owner.BindSubscription(group.Provider.Id, provider.Connection.Protocol, account));
                ToolTip.SetTip(select, ProviderIdentity.DisplayName(group.Provider));
                actions.Children.Add(select);
            }
        }
        row.Children.Add(actions);
        return row;
    }

    internal static bool IsBound(TextProviderSettings provider, AuthorizationAccount account)
    {
        if (provider.Connection.OAuthRegistrationId != account.Id) return false;
        string? owner = provider.Connection.AuthorizationProviderId;
        if (string.IsNullOrEmpty(owner)) owner = provider.Connection.AccountProviderId;
        return (string.IsNullOrEmpty(owner) ? provider.Id : owner) == account.ProviderId;
    }

    internal static string AccountStatus(AuthorizationAccount account)
    {
        if (!account.SignedIn) return TextResources.Get("authorizationCenter.signedOut");
        return account.PlanAllowed ? TextResources.Get("authorizationCenter.signedIn") : TextResources.Get("authorizationCenter.noEntitlement");
    }

    internal static string AccountLabel(AuthorizationAccount account, AuthorizationAccount[] accounts)
    {
        bool duplicate = accounts.Any(other => !ReferenceEquals(other, account) &&
            string.Equals(other.Label, account.Label, StringComparison.OrdinalIgnoreCase));
        return duplicate ? account.Label + " · " + account.Id[..Math.Min(8, account.Id.Length)] : account.Label;
    }

    private static void AppendUsage(StackPanel account, AuthorizationUsage? usage)
    {
        if (usage == null) return;
        foreach (var quota in usage.Rows)
        {
            var remaining = quota.RemainingPercent;
            var line = new StackPanel { Spacing = 3 };
            line.Children.Add(SettingsVisual.Text(() => remaining.HasValue
                ? quota.Label + " · " + (remaining.Value / 100).ToString("P0", CultureInfo.CurrentCulture)
                : quota.Label, 12));
            if (remaining.HasValue)
                line.Children.Add(new ProgressBar { Height = 5, Minimum = 0, Maximum = 100, Value = Math.Clamp(remaining.Value, 0, 100) });
            if (quota.ResetsAt is { } reset) line.Children.Add(SettingsVisual.Text(() => TextResources.Format("authorizationCenter.resetsAt", LocalTime(reset)), 11, true));
            account.Children.Add(line);
        }
        if (usage.ResetCards is { } cards) account.Children.Add(SettingsVisual.Text(() => TextResources.Format("authorizationCenter.resetCards", cards), 12));
        if (usage.ResetCardExpiry is { } expiry) account.Children.Add(SettingsVisual.Text(() => TextResources.Format("authorizationCenter.resetCardExpiry", LocalTime(expiry)), 12, true));
        if (usage.RefreshedAt is { } time) account.Children.Add(SettingsVisual.Text(() => TextResources.Format("authorizationCenter.refreshedAt", LocalTime(time)), 11, true));
        if (usage.Stale) account.Children.Add(SettingsVisual.Text(() => TextResources.Get("authorizationCenter.staleData"), 11, true));
        if (!string.IsNullOrWhiteSpace(usage.Status)) account.Children.Add(SettingsVisual.Text(() => usage.Status, 12, true));
    }

    private static string LocalTime(DateTimeOffset date) => date.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    private Button OperationButton(string label, Func<CancellationToken, Task> action, bool danger = false) =>
        SettingsVisual.Button(() => AuthorizationAccounts.Text(label), () => Begin(action), danger);

    private void Begin(Func<CancellationToken, Task> action)
    {
        if (disposed || operation != null) return;
        owner.Run(async () =>
        {
            using var cancellation = new CancellationTokenSource();
            operation = cancellation;
            cancel.IsVisible = progress.IsVisible = true;
            cards.IsEnabled = false;
            try { await action(cancellation.Token); }
            finally
            {
                operation = null;
                cancel.IsVisible = progress.IsVisible = false;
                cards.IsEnabled = true;
                Rebuild();
            }
        });
    }

    public void Dispose()
    {
        disposed = true;
        operation?.Cancel();
        authorization.Changed -= RefreshView;
        authorization.DeviceCodeChanged -= DeviceCodeChanged;
    }
}
