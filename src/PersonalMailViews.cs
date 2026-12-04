using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Dafeiyu
{
    internal sealed class PersonalMailConnectionRow : Border, IDisposable
    {
        readonly PersonalMailService service;
        readonly string appId;
        readonly Func<string> displayName;
        readonly StackPanel details = new StackPanel();
        readonly StackPanel setup = new StackPanel();
        readonly TextBlock status = Ui.Text("", 12, Ui.Muted), dialogStatus = Ui.Text("", 12, Ui.Muted);
        readonly TextBlock feedback = Ui.Text("", 12, Ui.Muted);
        readonly TextBox email = Ui.Field();
        readonly PasswordBox authorizationCode = new PasswordBox
        {
            MinHeight = 38, Padding = new Thickness(10, 7, 10, 7), MaxLength = 128,
            Background = ThemeManager.FieldSurface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1)
        };
        readonly Button manage, connect, disconnect, viewInbox;
        readonly CheckBox allowSending;
        AppManagementWindow management;
        PersonalMailInboxWindow inbox;
        CancellationTokenSource pending;
        long displayedConnection;
        bool disposed, updatingSendPreference;

        internal PersonalMailConnectionRow(PersonalMailProvider provider, PersonalMailService service)
        {
            this.service = service;
            bool isQq = provider == PersonalMailProvider.QQ;
            appId = isQq ? "QQMail" : "NetEaseMail";
            displayName = () => isQq ? TextResources.Get("apps.personalMail.qqName") : TextResources.Get("apps.personalMail.netEaseName");
            Name = appId + "AppRow";
            status.Name = appId + "Status";
            Child = AppManagementWindow.CreateCard(appId, AppCardHeader.PersonalMail(appId, displayName, provider), status, out manage);
            LocalizedUi.Automation(manage, () => TextResources.Format("apps.management.title", displayName()));
            manage.Click += delegate { OpenManagement(provider); };

            var connection = AppManagementWindow.AddSection(details, () => TextResources.Get("apps.management.connection"));
            connection.Children.Add(dialogStatus);
            viewInbox = GmailConnectionRow.AppButton(() => TextResources.Get("apps.personalMail.inbox"), appId + "Inbox", () =>
            {
                if (management != null) management.DialogResult = true;
            }, true);
            disconnect = GmailConnectionRow.AppButton(() => TextResources.Get("apps.disconnect"), appId + "Disconnect", async () =>
            {
                await RunAsync(async token =>
                {
                    await service.DisconnectAsync(token);
                    if (inbox != null) inbox.Close();
                    return TextResources.Get("apps.personalMail.disconnected");
                });
            });
            var web = AppManagementWindow.WebLink(() => TextResources.Get("apps.personalMail.web"), appId + "Web",
                isQq ? "https://mail.qq.com/" : "https://email.163.com/");
            AppManagementWindow.AddActions(connection, viewInbox, web, disconnect);
            allowSending = Ui.Toggle(TextResources.Get("mailSend.allow"), false, async value => await ChangeSendPreferenceAsync(value), true);
            allowSending.Name = appId + "AllowSending";
            LocalizedUi.With(allowSending, "Content", () => TextResources.Get("mailSend.allow"));
            connection.Children.Add(allowSending);

            details.Children.Add(setup);
            var credentials = AppManagementWindow.AddSection(setup, () => TextResources.Get("apps.personalMail.setup"));
            var instructions = LocalizedUi.Text(() => isQq ? TextResources.Get("apps.personalMail.qqSetup") : TextResources.Get("apps.personalMail.netEaseSetup"), 12, Ui.Muted);
            instructions.Name = appId + "SetupInstructions";
            credentials.Children.Add(instructions);
            var help = AppManagementWindow.WebLink(() => TextResources.Get("apps.personalMail.help"), appId + "AuthorizationHelp",
                isQq ? "https://help.mail.qq.com/detail/106/985" : "https://help.mail.126.com/faqDetail.do?code=d7a5dc8471cd0c0e8b4b8f4f8e49998b374173cfe9171305fa1ce630d7f67ac286624f309a1a7089");
            AppManagementWindow.AddActions(credentials, help);

            email.Name = appId + "Email";
            email.MaxLength = 254;
            authorizationCode.Name = appId + "AuthorizationCode";
            LocalizedUi.Label(credentials, () => TextResources.Get("apps.personalMail.email"), email);
            LocalizedUi.Automation(email, () => TextResources.Get("apps.personalMail.email"));
            LocalizedUi.Label(credentials, () => TextResources.Get("apps.personalMail.authorizationCode"), new SecretField(authorizationCode));
            LocalizedUi.Automation(authorizationCode, () => TextResources.Get("apps.personalMail.authorizationCode"));
            connect = GmailConnectionRow.AppButton(() => TextResources.Get("apps.personalMail.connect"), appId + "Connect",
                async () => await ConnectAsync(), true);
            AppManagementWindow.AddActions(credentials, connect);
            email.TextChanged += delegate { UpdateConnect(); };
            authorizationCode.PasswordChanged += delegate { UpdateConnect(); };
            feedback.Visibility = Visibility.Collapsed;
            service.ConnectionChanged += OnConnectionChanged;
            Refresh();
        }

        void OnConnectionChanged()
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(Refresh));
        }

        void OpenManagement(PersonalMailProvider provider)
        {
            if (disposed || management != null) return;
            Refresh();
            feedback.Visibility = Visibility.Collapsed;
            var owner = Window.GetWindow(this);
            management = new AppManagementWindow(owner, appId, AppCardHeader.PersonalMail(appId, displayName, provider), details, feedback, 580);
            LocalizedUi.Set(management, "Title", () => TextResources.Format("apps.management.title", displayName()));
            bool openInbox;
            try { openInbox = management.ShowDialog() == true; }
            finally
            {
                management = null;
                authorizationCode.Clear();
                email.Clear();
                if (pending != null) pending.Cancel();
                if (!disposed && IsVisible) manage.Focus();
            }
            if (!openInbox || disposed) return;
            if (inbox != null) { inbox.Activate(); return; }
            inbox = new PersonalMailInboxWindow(owner, service, appId, displayName);
            inbox.Closed += delegate { inbox = null; };
            inbox.Show();
        }

        internal void Refresh()
        {
            if (disposed || pending != null) return;
            string address = null, error = null;
            bool canSend = false;
            displayedConnection = service.ConnectionVersion;
            try
            {
                address = service.ConnectedEmail;
                if (!String.IsNullOrEmpty(address)) canSend = service.SendEnabled;
            }
            catch (PersonalMailException failure) { error = failure.Message; }
            bool connected = !String.IsNullOrEmpty(address);
            status.Text = connected ? address : error ?? TextResources.Get("apps.disconnected");
            dialogStatus.Text = status.Text;
            setup.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
            disconnect.Visibility = viewInbox.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
            allowSending.Visibility = disconnect.Visibility;
            updatingSendPreference = true;
            allowSending.IsChecked = canSend;
            updatingSendPreference = false;
            allowSending.IsEnabled = connected;
            disconnect.IsEnabled = viewInbox.IsEnabled = email.IsEnabled = authorizationCode.IsEnabled = true;
            if (inbox != null) inbox.UpdateActions();
            UpdateConnect();
        }

        void UpdateConnect()
        {
            using (var secret = authorizationCode.SecurePassword)
                connect.IsEnabled = pending == null && !String.IsNullOrWhiteSpace(email.Text) && secret.Length > 0;
        }

        Task ConnectAsync()
        {
            if (!connect.IsEnabled || pending != null || disposed) return Task.FromResult(0);
            string address = email.Text.Trim(), code = authorizationCode.Password;
            authorizationCode.Clear();
            return RunAsync(async token =>
            {
                feedback.Text = TextResources.Get("apps.personalMail.connecting");
                feedback.Visibility = Visibility.Visible;
                await service.ConnectAsync(address, code, token);
                return TextResources.Get("apps.personalMail.connected");
            });
        }

        async Task ChangeSendPreferenceAsync(bool allow)
        {
            if (updatingSendPreference || disposed || pending != null) return;
            long version = displayedConnection;
            await RunAsync(async token =>
            {
                await service.SetSendEnabledAsync(allow, version, token);
                return null;
            });
        }

        async Task RunAsync(Func<CancellationToken, Task<string>> action)
        {
            if (pending != null || disposed) return;
            using (var cancel = new CancellationTokenSource())
            {
                pending = cancel;
                disconnect.IsEnabled = viewInbox.IsEnabled = connect.IsEnabled = email.IsEnabled = authorizationCode.IsEnabled = false;
                allowSending.IsEnabled = false;
                feedback.Visibility = Visibility.Collapsed;
                string outcome = null;
                try { outcome = await action(cancel.Token); }
                catch (OperationCanceledException) { }
                catch (PersonalMailException error) { outcome = error.Message; }
                catch (Exception) { outcome = TextResources.Get("apps.failed"); }
                finally
                {
                    pending = null;
                    if (!disposed)
                    {
                        Refresh();
                        feedback.Text = outcome;
                        feedback.Visibility = String.IsNullOrEmpty(outcome) ? Visibility.Collapsed : Visibility.Visible;
                    }
                }
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            service.ConnectionChanged -= OnConnectionChanged;
            authorizationCode.Clear();
            if (pending != null) pending.Cancel();
            if (management != null) management.Close();
            if (inbox != null) inbox.Close();
        }
    }

    internal sealed class PersonalMailInboxWindow : Window
    {
        readonly PersonalMailService service;
        readonly long mailboxVersion;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly ListBox messages = new ListBox { Name = "PersonalMailMessageList" };
        readonly TextBox body = Ui.Field("", true);
        readonly TextBlock status = Ui.Text("", 12, Ui.Muted);
        readonly Button refresh, compose;
        bool busy, closed;

        internal PersonalMailInboxWindow(Window owner, PersonalMailService service, string appId, Func<string> displayName)
        {
            this.service = service;
            mailboxVersion = service.MailboxVersion;
            Name = appId + "InboxWindow";
            if (owner != null && owner.IsVisible) Owner = owner;
            LocalizedUi.Window(this, () => TextResources.Format("apps.personalMail.inboxTitle", displayName()), 790, 570);
            MinWidth = 400;
            MinHeight = 300;

            var root = new DockPanel();
            var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            compose = GmailConnectionRow.AppButton(() => TextResources.Get("mailSend.compose"), "ComposePersonalMail", Compose, true);
            compose.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(compose, Dock.Right);
            toolbar.Children.Add(compose);
            refresh = GmailConnectionRow.AppButton(() => TextResources.Get("apps.personalMail.refreshInbox"), "RefreshPersonalMailInbox",
                async () => await LoadAsync());
            DockPanel.SetDock(refresh, Dock.Right);
            toolbar.Children.Add(refresh);
            status.VerticalAlignment = VerticalAlignment.Center;
            status.Margin = new Thickness(0, 0, 10, 0);
            toolbar.Children.Add(status);
            DockPanel.SetDock(toolbar, Dock.Top);
            root.Children.Add(toolbar);

            var split = new Grid();
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            messages.Margin = new Thickness(0, 0, 12, 0);
            ScrollViewer.SetHorizontalScrollBarVisibility(messages, ScrollBarVisibility.Disabled);
            LocalizedUi.Automation(messages, () => TextResources.Get("apps.personalMail.inbox"));
            split.Children.Add(messages);
            body.Name = "PersonalMailMessageBody";
            body.IsReadOnly = true;
            body.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Grid.SetColumn(body, 1);
            split.Children.Add(body);
            root.Children.Add(split);
            DialogUi.ApplyTitled(this, root, true);
            messages.SelectionChanged += async delegate
            {
                var row = messages.SelectedItem as ListBoxItem;
                if (row != null && !busy) await ReadAsync((PersonalMailMessage)row.Tag);
            };
            Loaded += async delegate { await LoadAsync(); };
            Activated += delegate { UpdateActions(); };
            service.ConnectionChanged += OnConnectionChanged;
            Closed += delegate
            {
                closed = true;
                service.ConnectionChanged -= OnConnectionChanged;
                lifetime.Cancel();
                lifetime.Dispose();
                messages.Items.Clear();
                body.Clear();
            };
            UpdateActions();
        }

        void OnConnectionChanged()
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (!closed && service.MailboxVersion != mailboxVersion) Close();
            }));
        }

        Task LoadAsync()
        {
            return ExecuteAsync(async token =>
            {
                body.Clear();
                messages.Items.Clear();
                var inbox = await service.ListInboxAsync(token);
                if (closed || service.MailboxVersion != mailboxVersion) return;
                foreach (var message in inbox)
                {
                    var label = new StackPanel { Margin = new Thickness(4, 5, 4, 8) };
                    label.Children.Add(Ui.Text(Subject(message), 13));
                    label.Children.Add(Ui.Text(message.From, 11, Ui.Muted));
                    messages.Items.Add(new ListBoxItem { Tag = message, Content = label, HorizontalContentAlignment = HorizontalAlignment.Stretch });
                }
                status.Text = messages.Items.Count == 0 ? TextResources.Get("apps.personalMail.emptyInbox") : TextResources.Get("apps.personalMail.chooseMessage");
            });
        }

        Task ReadAsync(PersonalMailMessage message)
        {
            return ExecuteAsync(async token =>
            {
                body.Clear();
                string content = await service.ReadMessageAsync(message, token);
                if (closed || service.MailboxVersion != mailboxVersion) return;
                string date = message.Date == default(DateTimeOffset) ? "" : "\n" + message.Date.ToLocalTime().ToString("g");
                body.Text = Subject(message) + "\n" + message.From + date + "\n\n" +
                    (String.IsNullOrEmpty(content) ? TextResources.Get("personalMail.error.noPlainText") : content);
                status.Text = "";
            });
        }

        async Task ExecuteAsync(Func<CancellationToken, Task> action)
        {
            if (closed || busy) return;
            if (service.MailboxVersion != mailboxVersion) { Close(); return; }
            busy = true;
            UpdateActions();
            status.Text = TextResources.Get("apps.personalMail.loadingInbox");
            try { await action(lifetime.Token); }
            catch (OperationCanceledException) { }
            catch (PersonalMailException error) { if (!closed) status.Text = error.Message; }
            catch (Exception) { if (!closed) status.Text = TextResources.Get("apps.failed"); }
            finally
            {
                busy = false;
                if (!closed) UpdateActions();
            }
        }

        string AuthorizedSender()
        {
            try { return service.MailboxVersion == mailboxVersion && service.SendEnabled ? service.ConnectedEmail : null; }
            catch (PersonalMailException) { return null; }
        }

        internal void UpdateActions()
        {
            if (closed) return;
            refresh.IsEnabled = messages.IsEnabled = !busy;
            compose.IsEnabled = !busy;
            compose.Visibility = String.IsNullOrEmpty(AuthorizedSender()) ? Visibility.Collapsed : Visibility.Visible;
        }

        void Compose()
        {
            if (closed || busy) return;
            long version = service.ConnectionVersion;
            var sender = AuthorizedSender();
            if (String.IsNullOrEmpty(sender) || service.ConnectionVersion != version) { UpdateActions(); return; }
            MailComposeWindow.ShowDialog(this, sender, (message, cancel) => service.SendAsync(message, version, cancel));
            if (!closed) UpdateActions();
        }

        static string Subject(PersonalMailMessage message)
        {
            return String.IsNullOrWhiteSpace(message.Subject) ? TextResources.Get("apps.personalMail.noSubject") : message.Subject;
        }
    }
}
