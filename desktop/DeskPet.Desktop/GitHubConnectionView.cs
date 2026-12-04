using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Dafeiyu;

namespace DeskPet.Desktop;

internal sealed class GitHubConnectionView : StackPanel, IDisposable
{
    private readonly DesktopController owner;
    private readonly Action<Uri> open;
    private readonly ComboBox repositories = new() { Name = "GitHubAppRepositories", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock account = SettingsVisual.Text("", 13);
    private readonly TextBlock device = SettingsVisual.Text("", 13, true);
    private readonly TextBlock notice = SettingsVisual.Text("", 13, true);
    private readonly Button connect, disconnect, refresh, save, cancel;
    private readonly Border repositoryCard;
    private CancellationTokenSource? operation;
    private bool started, disposed;

    internal GitHubConnectionView(DesktopController owner, Action<Uri> open)
    {
        this.owner = owner;
        this.open = open;
        Name = "GitHubConnection";
        Spacing = 12;
        connect = SettingsVisual.Button(ConnectionLabel, () => Begin(ConnectAsync));
        connect.Name = "ConnectOfficialGitHubApp";
        disconnect = SettingsVisual.Button(() => TextResources.Get("gitHubApp.disconnect"), () => Begin(DisconnectAsync), true);
        refresh = SettingsVisual.Button(() => TextResources.Get("authorizationCenter.refresh"), () => Begin(RefreshAsync));
        refresh.Name = "RefreshOfficialGitHubRepositories";
        save = SettingsVisual.Button(() => TextResources.Get("gitHubApp.saveRepository"), () => Begin(SaveRepositoryAsync));
        cancel = SettingsVisual.Button(() => TextResources.Get("common.cancel"), () => operation?.Cancel());
        var install = SettingsVisual.Button(() => TextResources.Get("gitHubApp.officialInstall"),
            () => open(new Uri(GitHubOfficialApp.InstallationUrl)));
        install.Name = "InstallOfficialGitHubApp";
        var manage = SettingsVisual.Button(() => TextResources.Get("gitHubApp.officialManage"),
            () => open(new Uri("https://github.com/settings/installations")));
        manage.Name = "ManageOfficialGitHubAccess";
        LocalizedUi.Automation(repositories, () => TextResources.Get("gitHubApp.officialRepositories"));
        repositories.SelectionChanged += (_, _) => UpdateControls();
        Children.Add(SettingsVisual.Card(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                SettingsVisual.Text(() => TextResources.Get("gitHubApp.officialMethod"), 18),
                SettingsVisual.Text(() => TextResources.Get("gitHubApp.officialHint"), 13, true),
                account, SettingsVisual.Wrap(connect, disconnect, install, manage, cancel), device, notice
            }
        }));
        repositoryCard = SettingsVisual.Card(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                SettingsVisual.Text(() => TextResources.Get("gitHubApp.officialRepositories"), 15),
                repositories, SettingsVisual.Wrap(refresh, save)
            }
        });
        Children.Add(repositoryCard);
        var proxy = new CheckBox { IsChecked = owner.Settings.GitHub.UseProxy };
        LocalizedUi.With(proxy, "Content", () => TextResources.Get("gitHubApp.management.pushProxy"));
        var address = Ui.Input(ProxyConfiguration.DisplayAddress(owner.Settings.GitHub.ProxyAddress));
        address.IsEnabled = proxy.IsChecked == true;
        LocalizedUi.Automation(address, () => TextResources.Get("gitHubApp.management.pushProxyAddress"));
        proxy.IsCheckedChanged += (_, _) => address.IsEnabled = proxy.IsChecked == true;
        var saveProxy = SettingsVisual.Button(() => TextResources.Get("common.save"), () => Begin(_ =>
        {
            var current = owner.Settings.GitHub.Copy();
            current.UseProxy = proxy.IsChecked == true;
            if (current.UseProxy) current.ProxyAddress = ProxyConfiguration.Endpoint(address.Text ?? "").AbsoluteUri;
            owner.SaveGitHubConnection(current, owner.Settings.GitHubLocalAccount, owner.Settings.GitHubRepository);
            return Task.CompletedTask;
        }));
        var network = new Expander
        {
            Content = new StackPanel
            {
                Spacing = 8, Children =
                {
                    proxy, SettingsVisual.Text(() => TextResources.Get("gitHubApp.management.pushProxyAddress"), 13),
                    address, saveProxy
                }
            }
        };
        LocalizedUi.With(network, "Header", () => TextResources.Get("gitHubApp.repositoryAndProxy"));
        Children.Add(network);
        SetFeedback(device, () => "");
        SetFeedback(notice, () => "");
        AttachedToVisualTree += (_, _) =>
        {
            UpdateControls();
            if (started) return;
            started = true;
            if (Connected) Begin(RefreshAsync);
        };
        UpdateControls();
    }

    private bool Connected => GitHubClient.UsesOfficialApp(owner.Settings) &&
        GitHubOfficialApp.Default.HasAccount(owner.Settings.GitHub.OAuthRegistrationId);
    private string ConnectionLabel() => Connected
        ? TextResources.Get("gitHubApp.officialReauthorize")
        : TextResources.Get("gitHubApp.connect");

    private void UpdateControls()
    {
        var connected = Connected;
        LocalizedUi.With(connect, "Content", ConnectionLabel);
        LocalizedUi.Set(account, "Text", () => connected
            ? TextResources.Format("gitHubApp.connectedAs", owner.Settings.GitHubLocalAccount)
            : TextResources.Get("gitHubApp.disconnected"));
        bool idle = operation == null;
        connect.IsEnabled = idle;
        disconnect.IsVisible = connected;
        disconnect.IsEnabled = idle;
        repositoryCard.IsVisible = connected;
        refresh.IsEnabled = connected && idle;
        repositories.IsEnabled = connected && idle;
        save.IsEnabled = connected && idle && repositories.SelectedItem is string;
        cancel.IsVisible = !idle;
    }

    private async Task ConnectAsync(CancellationToken token)
    {
        var previous = owner.Settings.GitHub;
        var previousId = GitHubClient.UsesOfficialApp(owner.Settings) ? previous.OAuthRegistrationId : null;
        var service = GitHubOfficialApp.Default;
        var confirmed = await service.LoginAsync(GitHubClient.ConfiguredProxyAddress(previous), async code =>
        {
            await Dispatcher.UIThread.InvokeAsync(() => SetFeedback(device, () => TextResources.Format("authorizationCenter.deviceCode", code)));
            await AuthorizationCenterView.CopyDeviceCodeAsync(this, code);
        }, open, token);
        var connection = PublicConnection(previous, GitHubClient.OfficialAppProtocol);
        connection.OAuthRegistrationId = confirmed.Id;
        bool switched = previousId != null && previousId != confirmed.Id;
        try
        {
            token.ThrowIfCancellationRequested();
            owner.SaveGitHubConnection(connection, confirmed.Login, switched ? "" : owner.Settings.GitHubRepository);
        }
        catch
        {
            if (previousId != confirmed.Id) await service.DisconnectAsync(confirmed.Id, CancellationToken.None);
            throw;
        }
        if (switched) await service.DisconnectAsync(previousId!, CancellationToken.None);
        repositories.ItemsSource = Array.Empty<string>();
        SetFeedback(device, () => "");
        await RefreshAsync(token);
    }

    private async Task DisconnectAsync(CancellationToken token)
    {
        var previous = owner.Settings.GitHub;
        await GitHubOfficialApp.Default.DisconnectAsync(previous.OAuthRegistrationId, token);
        owner.SaveGitHubConnection(PublicConnection(previous, GitHubClient.OfficialAppProtocol), null, "");
        repositories.ItemsSource = Array.Empty<string>();
    }

    private async Task RefreshAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        using var client = GitHubClient.ForConnection(null, owner.Settings);
        var choices = await client.ListInstalledRepositoriesAsync(timeout.Token);
        repositories.ItemsSource = choices;
        repositories.SelectedItem = choices.FirstOrDefault(repo => repo.Equals(owner.Settings.GitHubRepository, StringComparison.OrdinalIgnoreCase))
            ?? (choices.Length == 1 ? choices[0] : null);
        if (choices.Length == 0)
            SetFeedback(notice, () => TextResources.Get("gitHubApp.officialNoRepositories"));
    }

    private async Task SaveRepositoryAsync(CancellationToken token)
    {
        if (repositories.SelectedItem is not string selected) return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        using var client = GitHubClient.ForConnection(selected, owner.Settings);
        await client.ConfirmRepositoryAsync(selected, timeout.Token);
        owner.SaveGitHubConnection(owner.Settings.GitHub, owner.Settings.GitHubLocalAccount, selected);
    }

    private static ConnectionSettings PublicConnection(ConnectionSettings previous, string protocol) => new()
    {
        BaseUrl = GitHubClient.PublicApi, Protocol = protocol,
        UseProxy = previous?.UseProxy == true, ProxyAddress = previous?.ProxyAddress
    };

    private void Begin(Func<CancellationToken, Task> action)
    {
        if (disposed || operation != null) return;
        owner.Run(async () =>
        {
            using var source = new CancellationTokenSource();
            operation = source;
            SetFeedback(notice, () => "");
            UpdateControls();
            try { await action(source.Token); }
            catch (OperationCanceledException)
            {
                if (!disposed && !source.IsCancellationRequested)
                    SetFeedback(notice, () => TextResources.Get("gitHubApp.timeout"));
            }
            catch (ApiException error) { if (!disposed) SetFeedback(notice, () => error.Message); }
            catch (GitHubOfficialAppException error) { if (!disposed) SetFeedback(notice, () => error.Message); }
            catch (HttpRequestException)
            {
                if (!disposed) SetFeedback(notice, () => TextResources.Get("gitHubApp.officialFailed"));
            }
            catch (InvalidOperationException error) { if (!disposed) SetFeedback(notice, () => error.Message); }
            finally
            {
                operation = null;
                if (!disposed)
                {
                    SetFeedback(device, () => "");
                    UpdateControls();
                }
            }
        });
    }

    private static void SetFeedback(TextBlock control, Func<string> message)
    {
        control.IsVisible = LocalizedUi.Set(control, "Text", message).Length != 0;
    }

    public void Dispose()
    {
        disposed = true;
        operation?.Cancel();
    }
}
