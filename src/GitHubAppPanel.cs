using System;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Dafeiyu
{
    internal sealed class GitHubAppPanel : UserControl, IDisposable
    {
        const int OfficialMethod = 3;
        readonly PetWindow pet;
        readonly TextBox repository = Ui.Field();
        readonly TextBox pushProxyAddress = Ui.Field();
        readonly PasswordBox token = new PasswordBox { MinHeight = 38, Padding = new Thickness(10, 7, 10, 7),
            Background = ThemeManager.FieldSurface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), MaxLength = 512 };
        readonly TextBlock connection = Ui.Text("", 12, Ui.Muted), dialogConnection = Ui.Text("", 12, Ui.Muted);
        readonly TextBlock status = Ui.Text("", 12, Ui.Muted);
        readonly TextBlock officialDeviceCode = Ui.Text("", 13, Ui.Ink);
        readonly StackPanel feedback = new StackPanel(), officialProgress = new StackPanel();
        readonly StackPanel details = new StackPanel { Name = "GitHubAppSettings" };
        readonly ComboBox connectionMethod = new ComboBox { Name="GitHubConnectionMethod", MinHeight=38, Margin=new Thickness(0,0,0,10) };
        readonly ContentControl methodDetails = new ContentControl { HorizontalContentAlignment=HorizontalAlignment.Stretch };
        readonly StackPanel managerMethod = new StackPanel(), cliMethod = new StackPanel(), patMethod = new StackPanel();
        readonly StackPanel officialMethod = new StackPanel(), officialRepositoryOptions = new StackPanel(), manualRepository = new StackPanel();
        readonly ComboBox officialRepository = new ComboBox { Name = "OfficialGitHubAppRepositories", MinHeight = 38 };
        readonly Button manage, connect, disconnect;
        readonly Button connectManager, loginManager, installManager, connectCli, loginCli, installCli;
        readonly Button connectOfficial, cancelOfficial, saveOfficialRepository, openWeb;
        readonly TextBlock managerAvailability = Ui.Text("",12,Ui.Muted), cliAvailability = Ui.Text("",12,Ui.Muted);
        readonly CheckBox usePushProxy;
        AppManagementWindow management;
        CancellationTokenSource pending;
        string login, officialRepositoryAccount;
        bool disposed, officialLoginCancelled;

        internal GitHubAppPanel(PetWindow pet)
        {
            this.pet = pet;
            Name = "GitHubAppPanel";
            LocalizedUi.Automation(this, () => TextResources.Get("gitHubApp.connection"));
            connection.Name = "GitHubAppConnectionStatus";
            Content = AppManagementWindow.CreateCard("GitHub", AppCardHeader.GitHub(), connection, out manage);
            manage.Click += delegate { OpenManagement(); };

            var connectionSection = AppManagementWindow.AddSection(details, () => TextResources.Get("apps.management.connection"));
            dialogConnection.Name = "GitHubAppManagementStatus";
            connectionSection.Children.Add(dialogConnection);
            openWeb = AppManagementWindow.WebLink(() => TextResources.Get("gitHubApp.management.login"),
                "OpenGitHubWeb", "https://github.com/login");
            disconnect = LocalizedUi.Button(() => TextResources.Get("gitHubApp.disconnect"));
            disconnect.Name = "DisconnectGitHubApp";
            disconnect.Click += async delegate { await DisconnectAsync(); };
            AppManagementWindow.AddActions(connectionSection, openWeb, disconnect);

            var auth = AppManagementWindow.AddSection(details, () => TextResources.Get("apps.management.connectionMethod"));
            LocalizedUi.Automation(connectionMethod, () => TextResources.Get("apps.management.connectionMethod"));
            connectionMethod.Items.Add(LocalizedUi.With(new ComboBoxItem(),"Content",() => TextResources.Get("gitHubApp.methodCredentialManager")));
            connectionMethod.Items.Add(new ComboBoxItem{Content="GitHub CLI"});
            connectionMethod.Items.Add(LocalizedUi.With(new ComboBoxItem(),"Content",() => TextResources.Get("gitHubApp.token")));
            connectionMethod.Items.Add(LocalizedUi.With(new ComboBoxItem(), "Content", () => TextResources.Get("gitHubApp.officialMethod")));
            auth.Children.Add(connectionMethod);
            auth.Children.Add(new Border { Child=methodDetails, Background=ThemeManager.FieldSurface, BorderBrush=ThemeManager.CardBorder,
                BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(9), Padding=new Thickness(12) });

            AddHint(officialMethod, () => TextResources.Get("gitHubApp.officialHint"), 0);
            connectOfficial = LocalizedUi.Button(() => TextResources.Get("gitHubApp.connect"), true);
            connectOfficial.Name = "ConnectOfficialGitHubApp";
            connectOfficial.Click += async delegate { await ConnectOfficialAsync(); };
            var installOfficial = AppManagementWindow.WebLink(() => TextResources.Get("gitHubApp.officialInstall"),
                "InstallOfficialGitHubApp", GitHubOfficialApp.InstallationUrl);
            var manageOfficialAccess = AppManagementWindow.WebLink(() => TextResources.Get("gitHubApp.officialManage"),
                "ManageOfficialGitHubAppAccess", "https://github.com/settings/installations");
            AppManagementWindow.AddActions(officialMethod, connectOfficial, installOfficial, manageOfficialAccess);

            AddField(officialRepositoryOptions, () => TextResources.Get("gitHubApp.officialRepositories"), officialRepository);
            var refreshOfficialRepositories = LocalizedUi.Button(() => TextResources.Get("authorizationCenter.refresh"));
            refreshOfficialRepositories.Name = "RefreshOfficialGitHubAppRepositories";
            refreshOfficialRepositories.Click += async delegate { await RefreshOfficialRepositoriesAsync(); };
            saveOfficialRepository = LocalizedUi.Button(() => TextResources.Get("gitHubApp.saveRepository"));
            saveOfficialRepository.Name = "SaveOfficialGitHubAppRepository";
            saveOfficialRepository.Click += async delegate { await SaveRepositoryAsync(officialRepository.SelectedItem as string); };
            officialRepository.SelectionChanged += delegate { saveOfficialRepository.IsEnabled = officialRepository.SelectedItem != null; };
            AppManagementWindow.AddActions(officialRepositoryOptions, refreshOfficialRepositories, saveOfficialRepository);
            officialMethod.Children.Add(officialRepositoryOptions);

            AddHint(managerMethod, () => TextResources.Get("gitHubApp.gcmHint"),0);
            managerAvailability.Margin=new Thickness(0,8,0,0);
            managerMethod.Children.Add(managerAvailability);
            connectManager=LocalizedUi.Button(() => TextResources.Get("gitHubApp.gcmConnect"),true);
            connectManager.Name="ConnectGitHubCredentialManager";
            connectManager.Click+=async delegate{await ConnectCredentialManagerAsync();};
            loginManager=LocalizedUi.Button(() => TextResources.Get("gitHubApp.gcmLogin"));
            loginManager.Name="AuthorizeGitHubCredentialManager";
            loginManager.Click+=delegate{OpenCredentialManagerLogin();};
            installManager=LocalizedUi.Button(() => TextResources.Get("gitHubApp.installCredentialManager"),true);
            installManager.Name="InstallGitHubCredentialManager";
            installManager.Click+=async delegate{await InstallDependencyAsync(true);};
            AppManagementWindow.AddActions(managerMethod,loginManager,connectManager,installManager);

            AddHint(cliMethod, () => TextResources.Get("gitHubApp.management.cliHint"), 0);
            cliAvailability.Margin=new Thickness(0,8,0,0);
            cliMethod.Children.Add(cliAvailability);
            connectCli = LocalizedUi.Button(() => TextResources.Get("gitHubApp.cliConnect"),true);
            connectCli.Name = "ConnectGitHubCli";
            connectCli.Click += async delegate { await ConnectCliAsync(); };
            loginCli = LocalizedUi.Button(() => TextResources.Get("gitHubApp.cliLogin"));
            loginCli.Name = "AuthorizeGitHubCli";
            loginCli.Click += delegate { OpenCliLogin(); };
            installCli=LocalizedUi.Button(() => TextResources.Get("gitHubApp.installGitHubCli"),true);
            installCli.Name="InstallGitHubCli";
            installCli.Click+=async delegate{await InstallDependencyAsync(false);};
            AppManagementWindow.AddActions(cliMethod,loginCli,connectCli,installCli);

            token.Name = "GitHubAppToken";
            AddField(patMethod, () => TextResources.Get("gitHubApp.token"), new SecretField(token));
            AddHint(patMethod, () => TextResources.Get("gitHubApp.hint"), 5);
            AddHint(patMethod, () => TextResources.Get("gitHubApp.tokenHint"), 4);
            var createToken = AppManagementWindow.WebLink(() => TextResources.Get("gitHubApp.tokenPage"),
                "OpenGitHubTokenSettings", "https://github.com/settings/personal-access-tokens/new");
            connect = LocalizedUi.Button(() => TextResources.Get("gitHubApp.connect"),true);
            connect.Name = "ConnectGitHubApp";
            connect.Click += async delegate { await ConnectAsync(); };
            AppManagementWindow.AddActions(patMethod, createToken, connect);

            var advancedBody=new StackPanel{Margin=new Thickness(0,10,0,0)};
            var advanced=new Expander{Name="GitHubConnectionAdvanced",Content=advancedBody,
                Header=LocalizedUi.InlineText(() => TextResources.Get("gitHubApp.repositoryAndProxy"),13,Ui.Muted)};
            ChatUi.ProcessExpander(advanced);details.Children.Add(advanced);
            advancedBody.Children.Add(manualRepository);
            var repositorySection = AppManagementWindow.AddSection(manualRepository, () => TextResources.Get("gitHubApp.repository"));
            repository.Name = "GitHubAppDefaultRepository";
            repository.MaxLength = 300;
            repository.Text = pet.Settings.GitHubRepository ?? "";
            LocalizedUi.Automation(repository, () => TextResources.Get("gitHubApp.repository"));
            repositorySection.Children.Add(repository);
            var saveRepository = LocalizedUi.Button(() => TextResources.Get("gitHubApp.saveRepository"));
            saveRepository.Name = "SaveGitHubAppRepository";
            saveRepository.Click += async delegate { await SaveRepositoryAsync(repository.Text); };
            AppManagementWindow.AddActions(repositorySection, saveRepository);

            var pushNetwork = AppManagementWindow.AddSection(advancedBody, () => TextResources.Get("gitHubApp.management.pushNetwork"));
            pushProxyAddress.Name = "GitHubPushProxyAddress";
            pushProxyAddress.MaxLength = 300;
            usePushProxy = SettingsSurface.Toggle(() => TextResources.Get("gitHubApp.management.pushProxy"),
                pet.Settings.GitHub != null && pet.Settings.GitHub.UseProxy, enabled => pushProxyAddress.IsEnabled = enabled);
            usePushProxy.Name = "UseGitHubPushProxy";
            pushNetwork.Children.Add(usePushProxy);
            AddField(pushNetwork, () => TextResources.Get("gitHubApp.management.pushProxyAddress"), pushProxyAddress);
            var saveNetwork = LocalizedUi.Button(() => TextResources.Get("common.save"));
            saveNetwork.Name = "SaveGitHubPushNetwork";
            saveNetwork.Click += async delegate { await SavePushNetworkAsync(); };
            AppManagementWindow.AddActions(pushNetwork, saveNetwork);

            status.Name = "GitHubAppStatus";
            status.Visibility = Visibility.Collapsed;
            officialDeviceCode.Name = "OfficialGitHubAppDeviceCode";
            officialDeviceCode.Visibility = Visibility.Collapsed;
            officialProgress.Children.Add(officialDeviceCode);
            cancelOfficial = LocalizedUi.Button(() => TextResources.Get("common.cancel"));
            cancelOfficial.Name = "CancelOfficialGitHubAppAuthorization";
            cancelOfficial.Click += delegate
            {
                if (pending == null) return;
                officialLoginCancelled = true;
                cancelOfficial.IsEnabled = false;
                pending.Cancel();
            };
            AppManagementWindow.AddActions(officialProgress, cancelOfficial);
            officialProgress.Visibility = Visibility.Collapsed;
            feedback.Children.Add(officialProgress);
            feedback.Children.Add(status);
            UpdateFeedbackVisibility();

            token.PasswordChanged += delegate { Refresh(); };
            connectionMethod.SelectionChanged+=delegate
            {
                var selected = connectionMethod.SelectedIndex;
                methodDetails.Content = selected == OfficialMethod ? officialMethod : selected == 2 ? patMethod : selected == 1 ? cliMethod : managerMethod;
                openWeb.Visibility = selected == OfficialMethod ? Visibility.Collapsed : Visibility.Visible;
                if(connectionMethod.SelectedIndex!=2)token.Clear();
                if (pending == null) ShowStatus(null);
                Refresh();
            };
            connectionMethod.SelectedIndex=PreferredMethod();
            Refresh();
            pet.ModelSettingsChanged += RefreshConnection;
        }

        void RefreshConnection(object sender,EventArgs args)
        {
            if(!disposed && pending==null)Refresh();
        }

        int PreferredMethod()
        {
            if (GitHubClient.UsesOfficialApp(pet.Settings)) return OfficialMethod;
            if(GitHubClient.UsesCredentialManager(pet.Settings))return 0;
            if(GitHubClient.UsesCli(pet.Settings))return 1;
            return GitHubAppConnection.ReadToken(pet.Settings).Length != 0 ? 2 : OfficialMethod;
        }

        void OpenManagement()
        {
            if (disposed || management != null) return;
            connectionMethod.SelectedIndex=PreferredMethod();
            Refresh();
            repository.Text = pet.Settings.GitHubRepository ?? "";
            SelectSavedOfficialRepository();
            var current = pet.Settings.GitHub;
            usePushProxy.IsChecked = current != null && current.UseProxy;
            pushProxyAddress.IsEnabled = usePushProxy.IsChecked == true;
            pushProxyAddress.Text = ProxyConfiguration.DisplayAddress(current == null ? null : current.ProxyAddress);
            var header = AppCardHeader.GitHub(() => TextResources.Get("gitHubApp.management.description"));
            management = new AppManagementWindow(Window.GetWindow(this), "GitHub", header, details, feedback, 640);
            try { management.ShowDialog(); }
            finally
            {
                management = null;
                if (pending != null) pending.Cancel();
                SetOfficialProgress(false);
                token.Clear();
                if (!disposed && IsVisible) manage.Focus();
            }
        }

        static void AddHint(Panel panel, Func<string> label, int top)
        {
            var hint = LocalizedUi.Text(label, 12, Ui.Muted);
            hint.Margin = new Thickness(0, top, 0, 0);
            panel.Children.Add(hint);
        }

        static void AddField(Panel panel, Func<string> label, FrameworkElement field)
        {
            var caption = LocalizedUi.Text(label, 12, Ui.PageInk);
            caption.Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 14, 0, 7);
            panel.Children.Add(caption);
            LocalizedUi.Automation(field, label);
            panel.Children.Add(field);
        }

        internal void Refresh()
        {
            if (disposed) return;
            bool official = GitHubClient.UsesOfficialApp(pet.Settings);
            bool connected = GitHubAppConnection.IsConnected(pet.Settings);
            string account = official || UsesLocalAccount(pet.Settings) ? pet.Settings.GitHubLocalAccount : login;
            Func<string> label = () => !connected ? TextResources.Get("gitHubApp.disconnected") :
                String.IsNullOrEmpty(account) ? TextResources.Get("gitHubApp.connected") : TextResources.Format("gitHubApp.connectedAs", account);
            LocalizedUi.Set(connection, "Text", label);
            LocalizedUi.Set(dialogConnection, "Text", label);
            disconnect.Visibility = connected || official ? Visibility.Visible : Visibility.Collapsed;
            LocalizedUi.Set(connectOfficial, "Content", () => official
                ? TextResources.Get("gitHubApp.officialReauthorize") : TextResources.Get("gitHubApp.connect"));
            officialRepositoryOptions.Visibility = official && connected ? Visibility.Visible : Visibility.Collapsed;
            manualRepository.Visibility = official ? Visibility.Collapsed : Visibility.Visible;
            string currentOfficialAccount = official && connected ? pet.Settings.GitHub.OAuthRegistrationId : null;
            if (officialRepositoryAccount != currentOfficialAccount)
            {
                officialRepositoryAccount = currentOfficialAccount;
                officialRepository.ItemsSource = null;
            }
            saveOfficialRepository.IsEnabled = officialRepository.SelectedItem != null;
            bool managerAvailable=GitHubCredentialManager.Find()!=null, cliAvailable=GitHubCliTransport.Find()!=null;
            connectManager.Visibility=loginManager.Visibility=managerAvailable?Visibility.Visible:Visibility.Collapsed;
            installManager.Visibility=managerAvailable?Visibility.Collapsed:Visibility.Visible;
            connectCli.Visibility=loginCli.Visibility=cliAvailable?Visibility.Visible:Visibility.Collapsed;
            installCli.Visibility=cliAvailable?Visibility.Collapsed:Visibility.Visible;
            LocalizedUi.Set(managerAvailability,"Text",() => managerAvailable?TextResources.Get("gitHubApp.gcmDetected"):TextResources.Get("gitHubApp.gcmUnavailable"));
            LocalizedUi.Set(cliAvailability,"Text",() => TextResources.Get("gitHubApp.cliUnavailable"));
            cliAvailability.Visibility=cliAvailable?Visibility.Collapsed:Visibility.Visible;
            using (var value = token.SecurePassword) connect.IsEnabled = value.Length > 0 ||
                (UsesLocalAccount(pet.Settings) && GitHubAppConnection.ReadToken(pet.Settings).Length > 0);
        }

        async Task ConnectOfficialAsync()
        {
            if (pending != null || disposed) return;
            bool signedIn = false;
            officialLoginCancelled = false;
            try
            {
                await RunAsync("connectOfficialGitHubApp", async cancel => {
                    SetOfficialProgress(true);
                    await GitHubAppConnection.OfficialLoginGate.WaitAsync(cancel);
                    try
                    {
                        signedIn=await GitHubAppConnection.SignInOfficialAsync(pet,
                            code=>ShowOfficialDeviceCodeAsync(code,cancel),MarkdownLinkMenu.OpenExternally,pet.PersistSettingsAsync,cancel);
                        if(signedIn)repository.Text=pet.Settings.GitHubRepository??"";
                        return signedIn;
                    }
                    finally { GitHubAppConnection.OfficialLoginGate.Release(); }
                }, TimeSpan.FromMinutes(15), errorMessage: OfficialErrorMessage,
                    cancelled: () => officialLoginCancelled ? "" : TextResources.Get("gitHubApp.timeout"));
            }
            finally { SetOfficialProgress(false); }
            if (signedIn && management != null && !disposed) await RefreshOfficialRepositoriesAsync();
        }

        async Task ShowOfficialDeviceCodeAsync(string code, CancellationToken cancel)
        {
            await Dispatcher.InvokeAsync(new Action(() => {
                cancel.ThrowIfCancellationRequested();
                LocalizedUi.Set(officialDeviceCode, "Text", () => TextResources.Format("authorizationCenter.deviceCode", code));
                officialDeviceCode.Visibility = Visibility.Visible;
            })).Task;
            cancel.ThrowIfCancellationRequested();
            try { await AuthorizationCenterPanel.CopyDeviceCodeAsync(Dispatcher, code); }
            catch (Exception error)
            {
                if (!(error is ExternalException || error is InvalidOperationException || error is System.Security.SecurityException ||
                    error is UnauthorizedAccessException)) throw;
            }
        }

        void SetOfficialProgress(bool visible)
        {
            officialProgress.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            cancelOfficial.IsEnabled = visible;
            LocalizedUi.Set(officialDeviceCode, "Text", () => "");
            officialDeviceCode.Visibility = Visibility.Collapsed;
            UpdateFeedbackVisibility();
        }

        async Task RefreshOfficialRepositoriesAsync()
        {
            if (!GitHubClient.UsesOfficialApp(pet.Settings) || !GitHubAppConnection.IsConnected(pet.Settings)) return;
            Func<string> message = () => "";
            await RunAsync("refreshOfficialGitHubAppRepositories", async cancel => {
                officialRepository.ItemsSource = null;
                var snapshot = pet.Settings.Copy();
                string[] available;
                using (var client = GitHubClient.ForConnection(null, snapshot))
                    available = await client.ListInstalledRepositoriesAsync(cancel);
                cancel.ThrowIfCancellationRequested();
                if (!GitHubAppConnection.SameConnection(snapshot, pet.Settings))
                    throw new ApiException(TextResources.Get("gitHubApp.officialReauthorize"));
                officialRepository.ItemsSource = available;
                SelectSavedOfficialRepository();
                if (available.Length == 0) message = () => TextResources.Get("gitHubApp.officialNoRepositories");
                else if (!String.IsNullOrWhiteSpace(pet.Settings.GitHubRepository) && officialRepository.SelectedItem == null)
                    message = () => TextResources.Get("gitHubApp.officialRepositoryUnavailable");
                return true;
            }, success: () => message(), errorMessage: OfficialErrorMessage);
        }

        void SelectSavedOfficialRepository()
        {
            var available = officialRepository.ItemsSource as string[];
            officialRepository.SelectedItem = available == null ? null : Array.Find(available,
                item => String.Equals(item, pet.Settings.GitHubRepository, StringComparison.OrdinalIgnoreCase));
        }

        async Task InstallDependencyAsync(bool manager)
        {
            if(pending!=null||disposed)return;
            if(!AgentDevelopmentCommands.CanInstallPackages)
            {
                MarkdownLinkMenu.OpenExternally(new Uri(manager?"https://git-scm.com/install/windows":"https://cli.github.com/"));
                ShowStatus(() => TextResources.Get("gitHubApp.openedInstallPage"));
                return;
            }
            await RunAsync("installGitHubDependency",async cancel => {
                ShowStatus(() => TextResources.Get("gitHubApp.installingDependency"));
                var command=AgentDevelopmentCommands.Install(Environment.SystemDirectory,manager?"Git.Git":"GitHub.cli");
                var result=await Task.Run(() => WindowsCommandRunner.Run(command,600,cancel,true),cancel);
                cancel.ThrowIfCancellationRequested();
                return result.ExitCode==0&&!result.TimedOut&&!result.Cancelled;
            },TimeSpan.FromMinutes(10),() => TextResources.Get("gitHubApp.installComplete"),() => TextResources.Get("gitHubApp.installFailed"));
        }

        async Task ConnectAsync()
        {
            string value = token.Password.Trim();
            if (value.Length == 0 && UsesLocalAccount(pet.Settings)) value = GitHubAppConnection.ReadToken(pet.Settings);
            if (!Regex.IsMatch(value, @"\Agithub_pat_[A-Za-z0-9_]{20,500}\z"))
            {
                ShowStatus(() => TextResources.Get("gitHubApp.invalidToken"));
                return;
            }
            string confirmedLogin = null;
            await RunAsync("connectGitHub", async cancel => {
                string previousId = GitHubAppConnection.OfficialAccountId(pet.Settings);
                using (var client = GitHubClient.ForApp(null, value, proxyAddress: GitHubClient.ConfiguredProxyAddress(pet.Settings.GitHub)))
                    confirmedLogin = await client.GetAuthenticatedLoginAsync(cancel);
                cancel.ThrowIfCancellationRequested();
                if (!await pet.PersistSettingsAsync(settings => {
                    var next = PublicConnection(settings.GitHub, "github");
                    next.ApiKey = value;
                    settings.GitHub = next;
                    settings.GitHubLocalAccount = null;
                })) return false;
                await GitHubOfficialApp.Default.DisconnectAsync(previousId, CancellationToken.None);
                login = confirmedLogin;
                token.Clear();
                return true;
            });
        }

        async Task ConnectCliAsync()
        {
            var cli = GitHubCliTransport.Find();
            if (cli == null) { ShowStatus(() => TextResources.Get("gitHubApp.cliUnavailable")); return; }
            await ConnectLocalAccountAsync(GitHubClient.CliProtocol,"connectGitHubCli",proxy => GitHubClient.ForCli(null,"",cli,proxy));
        }

        async Task ConnectCredentialManagerAsync()
        {
            var manager=GitHubCredentialManager.Find();
            if(manager==null){ShowStatus(() => TextResources.Get("gitHubApp.gcmUnavailable"));return;}
            await ConnectLocalAccountAsync(GitHubClient.CredentialManagerProtocol,"connectGitHubCredentialManager",
                proxy => GitHubClient.ForCredentialManager(null,"",manager,proxy));
        }

        static bool UsesLocalAccount(PetSettings settings)
        {return GitHubClient.UsesCli(settings)||GitHubClient.UsesCredentialManager(settings);}

        Task ConnectLocalAccountAsync(string protocol,string action,Func<string,GitHubClient> clientForProxy)
        {
            return RunAsync(action, async cancel => {
                string previousId = GitHubAppConnection.OfficialAccountId(pet.Settings);
                string account;
                using (var client = clientForProxy(GitHubClient.ConfiguredProxyAddress(pet.Settings.GitHub)))
                    account = await client.GetAuthenticatedLoginAsync(cancel);
                cancel.ThrowIfCancellationRequested();
                bool saved = await pet.PersistSettingsAsync(settings => {
                    var previous = settings.GitHub;
                    var connectionSettings = PublicConnection(previous, protocol);
                    if (previous != null && GitHubClient.IsPublicEndpoint(previous.BaseUrl))
                        connectionSettings.EncryptedKey = previous.EncryptedKey;
                    settings.GitHub = connectionSettings;
                    settings.GitHubLocalAccount = account;
                });
                if (saved) await GitHubOfficialApp.Default.DisconnectAsync(previousId, CancellationToken.None);
                return saved;
            });
        }

        void OpenCredentialManagerLogin()
        {
            if(pending!=null||disposed)return;
            var manager=GitHubCredentialManager.Find();
            if(manager==null){ShowStatus(() => TextResources.Get("gitHubApp.gcmUnavailable"));return;}
            try
            {
                manager.OpenLogin(GitHubClient.ConfiguredProxyAddress(pet.Settings.GitHub));
                ShowStatus(() => TextResources.Get("gitHubApp.gcmLoginPending"));
            }
            catch(Exception error)
            {
                if(!GitHubAppConnection.IsOperationError(error))throw;
                ShowStatus(() => TextResources.Get("gitHubApp.failed"));
            }
        }

        void OpenCliLogin()
        {
            if (pending != null || disposed) return;
            var cli = GitHubCliTransport.Find();
            if (cli == null) { ShowStatus(() => TextResources.Get("gitHubApp.cliUnavailable")); return; }
            try
            {
                cli.OpenLogin(GitHubClient.ConfiguredProxyAddress(pet.Settings.GitHub));
                ShowStatus(() => TextResources.Get("gitHubApp.cliLoginPending"));
            }
            catch (Exception error)
            {
                if (!GitHubAppConnection.IsOperationError(error)) throw;
                ShowStatus(() => TextResources.Get("gitHubApp.failed"));
            }
        }

        async Task DisconnectAsync()
        {
            await RunAsync("disconnectGitHub", async cancel => {
                bool official = GitHubClient.UsesOfficialApp(pet.Settings);
                if (official && !String.IsNullOrWhiteSpace(pet.Settings.GitHub.OAuthRegistrationId))
                    await GitHubOfficialApp.Default.DisconnectAsync(pet.Settings.GitHub.OAuthRegistrationId, cancel);
                if (!await pet.PersistSettingsAsync(settings => {
                    settings.GitHub = PublicConnection(settings.GitHub, "github");
                    settings.GitHubLocalAccount = null;
                    if (official) settings.GitHubRepository = "";
                })) return false;
                login = null;
                token.Clear();
                repository.Text = pet.Settings.GitHubRepository ?? "";
                return true;
            });
        }

        async Task SaveRepositoryAsync(string requested)
        {
            bool official = GitHubClient.UsesOfficialApp(pet.Settings);
            string normalized = official ? requested ?? "" : WorkSummaryRepository.Normalize(requested);
            if (normalized.Length == 0 && !String.IsNullOrWhiteSpace(requested))
            {
                ShowStatus(() => TextResources.Get("gitHubUpdates.repository.text"));
                return;
            }
            if (official &&
                (!GitHubAppConnection.IsConnected(pet.Settings) || !officialRepository.Items.Contains(normalized)))
            {
                ShowStatus(() => TextResources.Get("gitHubApp.officialRepositoryUnavailable"));
                return;
            }
            await RunAsync("saveGitHubRepository", async cancel => {
                if (official)
                {
                    var snapshot = pet.Settings.Copy();
                    using (var client = GitHubClient.ForConnection(normalized, snapshot))
                        await client.ConfirmRepositoryAsync(normalized, cancel);
                    cancel.ThrowIfCancellationRequested();
                    if (!GitHubAppConnection.SameConnection(snapshot, pet.Settings))
                        throw new ApiException(TextResources.Get("gitHubApp.officialReauthorize"));
                }
                if (!await pet.PersistSettingsAsync(settings => settings.GitHubRepository = normalized)) return false;
                repository.Text = normalized;
                return true;
            }, errorMessage: official ? (Func<Exception,string>)OfficialErrorMessage : null);
        }

        internal static ConnectionSettings PublicConnection(ConnectionSettings previous, string protocol)
        {
            return new ConnectionSettings
            {
                BaseUrl = GitHubClient.PublicApi, Protocol = protocol,
                UseProxy = previous != null && previous.UseProxy,
                ProxyAddress = ProxyConfiguration.Normalize(previous == null ? null : previous.ProxyAddress)
            };
        }

        async Task SavePushNetworkAsync()
        {
            bool enabled = usePushProxy.IsChecked == true;
            string address = null;
            if (enabled)
            {
                try { address = ProxyConfiguration.Endpoint(pushProxyAddress.Text).AbsoluteUri; }
                catch (InvalidOperationException error) { ShowStatus(() => error.Message); return; }
            }
            await RunAsync("saveGitHubPushNetwork", async cancel => {
                if (!await pet.PersistSettingsAsync(settings => {
                    if (settings.GitHub == null) settings.GitHub = PublicConnection(null, "github");
                    settings.GitHub.UseProxy = enabled;
                    if (address != null) settings.GitHub.ProxyAddress = address;
                })) return false;
                if (address != null) pushProxyAddress.Text = address;
                return true;
            });
        }

        static string OfficialErrorMessage(Exception error)
        {
            var officialError = error as GitHubOfficialAppException;
            if (officialError != null) return officialError.Message;
            var apiError = error as ApiException;
            return apiError == null ? TextResources.Get("gitHubApp.officialFailed") : apiError.Message;
        }

        async Task RunAsync(string action, Func<CancellationToken, Task<bool>> work, TimeSpan? timeLimit=null,
            Func<string> success=null,Func<string> failed=null,Func<Exception,string> errorMessage=null,Func<string> cancelled=null)
        {
            if (pending != null || disposed) return;
            using (var cancel = new CancellationTokenSource(timeLimit??TimeSpan.FromSeconds(20)))
            {
                pending = cancel;
                ShowStatus(null);
                try
                {
                    bool saved = await pet.RunSettingsEditAsync(details, () => work(cancel.Token), action);
                    if (!disposed) ShowStatus(saved ? success??(() => TextResources.Get("gitHubApp.saved")) : failed??(() => TextResources.Get("gitHubApp.saveFailed")));
                }
                catch (OperationCanceledException)
                {
                    if (!disposed && management != null) ShowStatus(cancelled ?? (() => TextResources.Get("gitHubApp.timeout")));
                }
                catch (Exception error)
                {
                    if (!GitHubAppConnection.IsOperationError(error)) throw;
                    var apiError=error as ApiException;
                    if (!disposed) ShowStatus(errorMessage != null ? (() => errorMessage(error)) : failed??(() => apiError!=null&&apiError.Code==GitHubCredentialManager.CredentialsError
                        ? TextResources.Get("gitHubApp.gcmCredentialsUnavailable") : TextResources.Get("gitHubApp.failed")));
                }
                finally { pending = null; if (!disposed) Refresh(); }
            }
        }

        void ShowStatus(Func<string> label)
        {
            LocalizedUi.Set(status, "Text", label ?? (() => ""));
            status.Visibility = String.IsNullOrEmpty(status.Text) ? Visibility.Collapsed : Visibility.Visible;
            UpdateFeedbackVisibility();
        }

        void UpdateFeedbackVisibility()
        {
            feedback.Visibility = status.Visibility == Visibility.Visible || officialProgress.Visibility == Visibility.Visible
                ? Visibility.Visible : Visibility.Collapsed;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            pet.ModelSettingsChanged -= RefreshConnection;
            if (pending != null) pending.Cancel();
            if (management != null) management.Close();
            else token.Clear();
        }
    }

    internal static class GitHubAppConnection
    {
        internal static readonly SemaphoreSlim OfficialLoginGate = new SemaphoreSlim(1);

        internal static async Task<bool> SignInOfficialAsync(PetWindow pet,Func<string,Task> showCode,Action<Uri> openBrowser,
            Func<Action<PetSettings>,Task<bool>> persist,CancellationToken cancel)
        {
            string previousId=OfficialAccountId(pet.Settings);
            var service=GitHubOfficialApp.Default;
            var account=await service.LoginAsync(GitHubClient.ConfiguredProxyAddress(pet.Settings.GitHub),showCode,openBrowser,cancel);
            bool saved=false;
            Exception failure=null;
            try
            {
                cancel.ThrowIfCancellationRequested();
                saved=await persist(settings => {
                    var next=GitHubAppPanel.PublicConnection(settings.GitHub,GitHubClient.OfficialAppProtocol);
                    next.OAuthRegistrationId=account.Id;
                    if(previousId!=null && previousId!=account.Id)settings.GitHubRepository="";
                    settings.GitHub=next;
                    settings.GitHubLocalAccount=account.Login;
                });
            }
            catch(Exception error) { failure=error; }
            if(previousId!=account.Id)await service.DisconnectAsync(saved?previousId:account.Id,CancellationToken.None);
            if(failure!=null)ExceptionDispatchInfo.Capture(failure).Throw();
            return saved;
        }

        internal static Task<GitHubClient> ConnectFromWorkAsync(PetWindow pet,AgentQuestionRequest request,CancellationToken cancel)
        {
            return pet.Dispatcher.InvokeAsync(() => ConnectOnDispatcherAsync(pet,request,cancel)).Task.Unwrap();
        }

        static async Task<GitHubClient> ConnectOnDispatcherAsync(PetWindow pet,AgentQuestionRequest request,CancellationToken cancel)
        {
            await OfficialLoginGate.WaitAsync(cancel);
            try
            {
                if(IsConnected(pet.Settings))return GitHubClient.ForConnection(pet.Settings.GitHubRepository,pet.Settings);
                var initial=pet.Settings.Copy();
                using(var lifetime=CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    Task prompt=null;
                    Exception failure=null;
                    GitHubClient client=null;
                    try
                    {
                        bool saved=await SignInOfficialAsync(pet,async code=> {
                            request.Question=TextResources.Get("gitHubApp.officialMethod");
                            request.GitHubDeviceCode=code;
                            request.AllowFreeInput=false;
                            prompt=ObserveWorkPromptAsync(pet.QuestionController.AskAsync(request,lifetime.Token),lifetime);
                            await AuthorizationCenterPanel.CopyDeviceCodeAsync(pet.Dispatcher,code);
                        },uri=>{},change=>pet.RunSettingsEditAsync(null,()=> {
                            if(!SameConnection(initial,pet.Settings))return Task.FromResult(false);
                            return pet.PersistSettingsAsync(change);
                        }),lifetime.Token);
                        if(!saved)throw new ApiException(TextResources.Get("gitHubApp.saveFailed"));
                        client=GitHubClient.ForConnection(pet.Settings.GitHubRepository,pet.Settings);
                    }
                    catch(OperationCanceledException error) { if(cancel.IsCancellationRequested)failure=error; }
                    catch(Exception error) { failure=error; }
                    finally { lifetime.Cancel(); }
                    if(prompt!=null)await prompt;
                    if(failure!=null)ExceptionDispatchInfo.Capture(failure).Throw();
                    return client;
                }
            }
            finally { OfficialLoginGate.Release(); }
        }

        static async Task ObserveWorkPromptAsync(Task<AgentQuestionAnswer> prompt,CancellationTokenSource lifetime)
        {
            try { if((await prompt).Skipped)lifetime.Cancel(); }
            catch(OperationCanceledException) { }
            catch(ObjectDisposedException) { }
        }

        internal static string OfficialAccountId(PetSettings settings)
        {
            return GitHubClient.UsesOfficialApp(settings) ? settings.GitHub.OAuthRegistrationId : null;
        }

        internal static string ReadToken(PetSettings settings)
        {
            var github = settings.GitHub;
            if (github == null || GitHubClient.UsesOfficialApp(settings) || !GitHubClient.IsPublicEndpoint(github.BaseUrl)) return "";
            return github.ApiKey;
        }

        internal static bool IsConnected(PetSettings settings)
        {
            if (GitHubClient.UsesOfficialApp(settings))
                return GitHubClient.IsPublicEndpoint(settings.GitHub.BaseUrl) && !String.IsNullOrWhiteSpace(settings.GitHubLocalAccount) &&
                    GitHubOfficialApp.Default.HasAccount(settings.GitHub.OAuthRegistrationId);
            if(GitHubClient.UsesCredentialManager(settings))
                return GitHubClient.IsPublicEndpoint(settings.GitHub.BaseUrl)&&!String.IsNullOrWhiteSpace(settings.GitHubLocalAccount)&&GitHubCredentialManager.Find()!=null;
            return GitHubClient.UsesCli(settings) ? GitHubCliTransport.Find() != null : ReadToken(settings).Length != 0;
        }

        internal static bool SameConnection(PetSettings previous, PetSettings current)
        {
            if (previous.GitHub == null || current.GitHub == null) return false;
            return previous.GitHub.Protocol == current.GitHub.Protocol && previous.GitHub.BaseUrl == current.GitHub.BaseUrl &&
                previous.GitHub.EncryptedKey == current.GitHub.EncryptedKey && previous.GitHubLocalAccount == current.GitHubLocalAccount &&
                previous.GitHub.OAuthRegistrationId == current.GitHub.OAuthRegistrationId;
        }

        internal static bool IsOperationError(Exception error)
        {
            return error is ApiException || error is HttpRequestException || error is IOException || error is UnauthorizedAccessException ||
                error is ArgumentException || error is InvalidOperationException || error is FormatException || error is Win32Exception ||
                error is CryptographicException || error is NotSupportedException || error is System.Security.SecurityException;
        }
    }
}
