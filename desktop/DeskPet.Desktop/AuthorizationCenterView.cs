using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Dafeiyu;
using System.Globalization;
using System.Text.Json;

namespace DeskPet.Desktop;

internal sealed class AuthorizationCenterView : StackPanel, IDisposable
{
    private readonly DesktopController owner;
    private readonly Action<Uri> open;
    private readonly AuthorizationAccounts authorization;
    private readonly StackPanel cards = new() { Name = "AuthorizationCenterProviders", Spacing = 14 };
    private readonly Button cancel;
    private readonly Button reopenDevice;
    private readonly TextBlock progress;
    private readonly TextBlock deviceCode = SettingsVisual.Text("", 13);
    private CancellationTokenSource? operation;
    private bool started;
    private bool disposed;

    private sealed record ProviderGroup(TextProviderSettings Provider, TextProviderSettings[] Bindings, AuthorizationAccount[] Accounts, bool UnreadableCredentials);

    internal AuthorizationCenterView(DesktopController owner, Action<Uri> open)
    {
        this.owner = owner;
        authorization = owner.Authorization;
        this.open = open;
        Name = "AuthorizationCenter";
        Spacing = 14;
        progress = SettingsVisual.Text(() => TextResources.Get("authorizationCenter.working"), 12, true);
        progress.IsVisible = false;
        cancel = SettingsVisual.Button(() => TextResources.Get("common.cancel"), () => operation?.Cancel());
        cancel.IsVisible = false;
        reopenDevice = SettingsVisual.Button(() => TextResources.Get("codexOAuth.reopen"), () =>
        {
            if (authorization.DevicePrompt?.VerificationUri is { } uri) open(uri);
        });
        reopenDevice.IsVisible = false;
        var heading = new WrapPanel { Orientation = Orientation.Horizontal };
        heading.Children.Add(SettingsVisual.Header("authorization", () => TextResources.Get("authorizationCenter.title"), 22));
        var betaBadge = new Border
        {
            Name = "AuthorizationCenterBetaBadge", Child = SettingsVisual.Text("Beta", 11),
            Margin = new Thickness(10, 0, 0, 2), Padding = new Thickness(6, 1),
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            BorderBrush = DesktopTheme.CardBorder, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center
        };
        LocalizedUi.Tooltip(betaBadge, AuthorizationAccounts.BetaTooltip);
        heading.Children.Add(betaBadge);
        Children.Add(heading);
        Children.Add(SettingsVisual.Text(() => TextResources.Get("authorizationCenter.description"), 13, true));
        var refreshAll = SettingsVisual.Button(() => TextResources.Get("authorizationCenter.refreshAll"), () => Begin(token => RefreshAllAsync(token, true)));
        refreshAll.Name = "AuthorizationRefreshAll";
        Children.Add(SettingsVisual.Wrap(refreshAll, cancel, progress));
        Children.Add(new CopilotRuntimeProgressView());
        Children.Add(SettingsVisual.Wrap(deviceCode, reopenDevice));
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
        var accounts = authorization.Accounts(primary, out bool unreadable);
        return new ProviderGroup(primary.Copy(), bindings, accounts, unreadable);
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

    internal static async Task CopyDeviceCodeAsync(Control origin, string code)
    {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (TopLevel.GetTopLevel(origin)?.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(code);
        });
    }

    private void UpdateDeviceCode()
    {
        if (disposed) return;
        var prompt = authorization.DevicePrompt;
        deviceCode.IsVisible = prompt != null;
        reopenDevice.IsVisible = prompt?.VerificationUri != null;
        LocalizedUi.Set(deviceCode, "Text", () => prompt?.Label() ?? "");
    }

    private void Rebuild()
    {
        if (disposed) return;
        cards.Children.Clear();
        foreach (var group in Groups())
        {
            string protocol = group.Provider.Connection.Protocol;
            var branding = AuthorizationAccounts.DefaultProvider(protocol);
            var title = SettingsVisual.Text(branding.Name, 16);
            title.FontWeight = FontWeight.SemiBold;
            title.VerticalAlignment = VerticalAlignment.Center;
            var heading = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 9,
                Children = { ProviderMark(branding.BrandId), title }
            };
            var body = new StackPanel { Spacing = 10, Children = { heading } };
            var providerActions = new List<Control> {
                OperationButton("addAccount", async token =>
                {
                    var account = await authorization.LoginAsync(group.Provider, true, open, token, code => CopyDeviceCodeAsync(this, code));
                    owner.BindUnassignedSubscription(protocol, account, true);
                }),
                SettingsVisual.Button(() => AuthorizationAccounts.OfficialLabel(protocol), () => open(AuthorizationAccounts.Help(protocol))),
            };
            if (Uri.TryCreate(SubscriptionCli.InstallUrl(protocol), UriKind.Absolute, out var installer))
                providerActions.Add(SettingsVisual.Button(() => TextResources.Get("authorizationCenter.runtimeHelp"), () => open(installer)));
            body.Children.Add(SettingsVisual.Wrap(providerActions.ToArray()));
            if (protocol == XaiDeviceOAuth.Protocol)
            {
                if (!XaiDeviceOAuth.IsConfigured) body.Children.Add(SettingsVisual.Text(() => TextResources.Get("authorizationCenter.xaiClientMissing"), 12, true));
                body.Children.Add(SettingsVisual.Text(() => TextResources.Get("authorizationCenter.xaiApiBilling"), 12, true));
            }
            if (group.UnreadableCredentials)
                body.Children.Add(SettingsVisual.Text(() => CodexOAuth.Text("Storage"), 12, true));
            else if (group.Accounts.Length == 0)
                body.Children.Add(SettingsVisual.Text(() => TextResources.Get("authorizationCenter.noAccounts"), 12, true));
            foreach (var account in group.Accounts) body.Children.Add(AccountRow(group, account));
            cards.Children.Add(SettingsVisual.Card(body));
        }
    }

    private static readonly Dictionary<string, IImage> ProviderMarks = new();

    private static Border ProviderMark(string brand)
    {
        if (!ProviderMarks.TryGetValue(brand, out var source))
        {
            using var assets = SpriteAssets.OpenAsset("provider-logos.json");
            using var artwork = JsonDocument.Parse(assets);
            var icon = artwork.RootElement.GetProperty("icons").GetProperty(brand == "codex" ? "openai" : brand);
            if (icon.TryGetProperty("bitmap", out var bitmap))
            {
                using var data = new MemoryStream(Convert.FromBase64String(bitmap.GetString()!));
                source = new Bitmap(data);
            }
            else
            {
                var drawing = new DrawingGroup
                {
                    Children = { new GeometryDrawing { Brush = Brushes.Transparent, Geometry = new RectangleGeometry(new Rect(0, 0, 24, 24)) } }
                };
                foreach (var path in icon.GetProperty("paths").EnumerateArray())
                {
                    string fillRule = path.GetProperty("evenOdd").GetBoolean() ? "F0 " : "F1 ";
                    drawing.Children.Add(new GeometryDrawing
                    {
                        Brush = new SolidColorBrush(Color.Parse(path.TryGetProperty("fill", out var fill) ? fill.GetString()! : "#203754")),
                        Geometry = StreamGeometry.Parse(fillRule + path.GetProperty("data").GetString())
                    });
                }
                source = new DrawingImage { Drawing = drawing };
            }
            ProviderMarks.Add(brand, source);
        }
        return new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(6), Width = 26, Height = 26,
            Child = new Image { Name = "ProviderLogo_" + brand, Source = source, Width = 21, Height = 21 }
        };
    }

    private Control AccountRow(ProviderGroup group, AuthorizationAccount account)
    {
        var provider = AccountProvider(group, account);
        var names = group.Bindings.Where(binding => IsBound(binding, account)).Select(ProviderIdentity.DisplayName).ToArray();
        var usage = authorization.Usage(provider, account.Id);
        var plan = string.IsNullOrWhiteSpace(usage.Plan) ? account.Plan : usage.Plan;
        var identity = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children = {
            SettingsVisual.Text(AccountLabel(account, group.Accounts), 14),
            SettingsVisual.Text(() => string.Join(" · ", new[] { plan, AccountStatus(account) }.Where(value => !string.IsNullOrWhiteSpace(value))), 12, true)
        } };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
        header.Children.Add(new AccountAvatar(provider.Connection.Protocol, account.AvatarUrl, account.Label));
        Grid.SetColumn(identity, 1);
        header.Children.Add(identity);
        var row = new StackPanel { Spacing = 6, Children = {
            header,
            SettingsVisual.Text(() => names.Length == 0 ? TextResources.Get("authorizationCenter.notBound") : TextResources.Format("authorizationCenter.bindings", string.Join(", ", names)), 12, true),
        } };
        if (!string.IsNullOrEmpty(usage.CodexUsageWorkspace))
            row.Children.Add(SettingsVisual.Text(() => TextResources.Format("authorizationCenter.codexUsageWorkspace", usage.CodexUsageWorkspace), 12, true));
        AppendUsage(row, usage);
        var actions = SettingsVisual.Wrap(OperationButton("reauthorize", async token =>
        {
            var authorized = await authorization.LoginAsync(provider, false, open, token, code => CopyDeviceCodeAsync(this, code));
            owner.BindUnassignedSubscription(provider.Connection.Protocol, authorized, true);
        }));
        if (account.SignedIn)
        {
            bool codex = CodexOAuth.IsCodex(provider.Connection);
            if (!codex || account.CanConnectCodexUsage)
                actions.Children.Add(OperationButton("refresh", async token => { await authorization.RefreshAsync(provider, account.Id, token, true); }));
            if (codex && account.CanConnectCodexUsage)
                actions.Children.Add(OperationButton("connectCodexUsage", async token => { await authorization.ConnectCodexUsageAsync(provider, account.Id, open, token); }));
            if (account.PlanAllowed && group.Bindings.Any(binding => binding.Id == group.Provider.Id) && !IsBound(group.Provider, account))
            {
                var select = SettingsVisual.Button(() => TextResources.Get("authorizationCenter.activeAccount"),
                    () => owner.BindSubscription(group.Provider.Id, provider.Connection.Protocol, account));
                ToolTip.SetTip(select, ProviderIdentity.DisplayName(group.Provider));
                actions.Children.Add(select);
            }
        }
        actions.Children.Add(OperationButton("disconnect", async token =>
        {
            if (await ConfirmDisconnectAsync(this, account.Label))
                await owner.DisconnectSubscriptionAsync(provider, account, token);
        }, true));
        row.Children.Add(actions);
        return row;
    }

    private sealed class AccountAvatar : Border
    {
        private readonly string protocol;
        private readonly string? url;
        private readonly Control fallback;
        private readonly IBrush placeholder = DesktopTheme.Brush("#E7EEF8", "#45546B");
        private CancellationTokenSource? loading;
        private Bitmap? image;

        internal AccountAvatar(string protocol, string? url, string? label)
        {
            this.protocol = protocol;
            this.url = url;
            Width = Height = 36;
            CornerRadius = new CornerRadius(18);
            VerticalAlignment = VerticalAlignment.Center;
            Background = placeholder;
            string initials = string.Concat((label ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Where(word => char.IsLetterOrDigit(word, 0)).Take(2).Select(word => StringInfo.GetNextTextElement(word))).ToUpperInvariant();
            fallback = initials.Length == 0 ? SettingsVisual.Icon("partner", 18) : new TextBlock
            {
                Text = initials, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = SettingsVisual.Ink
            };
            fallback.HorizontalAlignment = HorizontalAlignment.Center;
            fallback.VerticalAlignment = VerticalAlignment.Center;
            Child = fallback;
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            if (string.IsNullOrWhiteSpace(url)) return;
            loading = new CancellationTokenSource();
            _ = LoadAsync(url, loading);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            var priorLoad = loading;
            loading = null;
            priorLoad?.Cancel();
            Background = placeholder;
            fallback.IsVisible = true;
            image?.Dispose();
            image = null;
            base.OnDetachedFromVisualTree(e);
        }

        private async Task LoadAsync(string avatarUrl, CancellationTokenSource cancellation)
        {
            try
            {
                byte[]? bytes = await AuthorizationAvatar.LoadAsync(protocol, avatarUrl, cancellation.Token);
                if (bytes == null || !ReferenceEquals(loading, cancellation) || cancellation.IsCancellationRequested) return;
                using var stream = new MemoryStream(bytes, false);
                image = Bitmap.DecodeToWidth(stream, 72);
                Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
                fallback.IsVisible = false;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error) when (error is ArgumentException or IOException or InvalidOperationException or NotSupportedException) { }
            finally
            {
                if (ReferenceEquals(loading, cancellation)) loading = null;
                cancellation.Dispose();
            }
        }
    }

    internal static Task<bool> ConfirmDisconnectAsync(Control source, string label)
    {
        if (TopLevel.GetTopLevel(source) is not Window host) return Task.FromResult(false);
        var dialog = LocalizedUi.Window(() => TextResources.Get("authorizationCenter.disconnect"), Ui.Text(""), 460, 230);
        dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        dialog.Content = new Border { Padding = new Thickness(20), Child = Ui.Column(
            SettingsVisual.Text(() => TextResources.Format("authorizationCenter.disconnectConfirm", label), 14),
            SettingsVisual.Wrap(SettingsVisual.Button(() => TextResources.Get("common.cancel"), () => dialog.Close(false)),
                SettingsVisual.Button(() => TextResources.Get("authorizationCenter.disconnect"), () => dialog.Close(true), true))) };
        return dialog.ShowDialog<bool>(host);
    }

    internal static bool IsBound(TextProviderSettings provider, AuthorizationAccount account) => AuthorizationAccounts.IsBound(provider, account);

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
            var details = new StackPanel { Spacing = 3 };
            details.Children.Add(SettingsVisual.Text(() => remaining.HasValue
                ? quota.Label + " · " + (remaining.Value / 100).ToString("P0", CultureInfo.CurrentCulture)
                : quota.Label, 12));
            if (quota.ResetsAt is { } reset) details.Children.Add(SettingsVisual.Text(() => TextResources.Format("authorizationCenter.resetsAt", LocalTime(reset)), 11, true));
            if (!remaining.HasValue)
            {
                if (string.IsNullOrEmpty(quota.Amount)) account.Children.Add(details);
                else
                {
                    var wallet = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Children = { details } };
                    var value = SettingsVisual.Text(quota.Amount, 12);
                    value.FontWeight = FontWeight.SemiBold;
                    Grid.SetColumn(value, 1);
                    wallet.Children.Add(value);
                    account.Children.Add(wallet);
                }
                continue;
            }
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*"), ColumnSpacing = 12, Children = { details } };
            line.ColumnDefinitions[1].MaxWidth = 132;
            var bar = new ProgressBar
            {
                Height = 5, MinWidth = 0, MaxWidth = 132, Minimum = 0, Maximum = 100, Value = Math.Clamp(remaining.Value, 0, 100),
                Background = DesktopTheme.Brush("#DCE5F4", "#52637C"), Foreground = SettingsVisual.Accent,
                VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
            };
            LocalizedUi.Automation(bar, () => quota.Label);
            Grid.SetColumn(bar, 1);
            line.Children.Add(bar);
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
        if (disposed) return;
        disposed = true;
        operation?.Cancel();
        authorization.Changed -= RefreshView;
        authorization.DeviceCodeChanged -= DeviceCodeChanged;
        cards.Children.Clear();
    }
}
