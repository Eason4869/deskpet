using System.Net;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Dafeiyu;
using DeskPet.Desktop;
using DeskPet.Platform.Mac;

internal static class AuthorizationCenterChecks
{
    private const string Harness = DeepSeekHarnessAuth.Protocol;
    private const string Success = "{\"code\":0,\"data\":{\"biz_code\":0}}";

    internal static void Run(string directory, string scenario)
    {
        using var protector = new MacSecretProtector(() => new byte[32]);
        var runtime = new AuthorizationRuntime(directory, protector);
        var storage = Path.Combine(directory, "accounts");
        if (scenario == "--authorization-corrupt")
        {
            CheckCorruptCredentials(runtime, storage);
            CheckCopilotGrantStatus(runtime, Path.Combine(directory, "copilot-grants"));
        }
        else
        {
            CheckDisconnect(runtime, storage);
            CheckCanceledLogin(runtime, Path.Combine(directory, "canceled-login"));
        }
        Console.WriteLine($"PASS {scenario}");
    }

    private static void CheckCanceledLogin(AuthorizationRuntime runtime, string storage)
    {
        using var cancellation = new CancellationTokenSource();
        using var browser = new HttpClient(new HttpClientHandler { UseProxy = false });
        Task<HttpResponseMessage>? callback = null;
        Uri? redirect = null;
        var rejectedCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = new DeepSeekHarnessAuth(_ => new HttpClient(new HarnessServer(async (request, token) =>
        {
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/auth-api/v0/dsh/auth_init":
                    using (var init = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token)))
                    {
                        var query = "code=fixture-code&state=" + Uri.EscapeDataString(init.RootElement.GetProperty("state").GetString()!);
                        redirect = new UriBuilder(init.RootElement.GetProperty("redirect_uri").GetString()!) { Query = query }.Uri;
                    }
                    return Response(HttpStatusCode.OK, Envelope("{\"authorize_id\":\"fixture-authorize\",\"authorize_url\":\"https://platform.deepseek.com/dsh/authorize\",\"expires_in\":60}"));
                case "/auth-api/v0/dsh/auth_exchange":
                    return Response(HttpStatusCode.OK, Envelope("{\"token\":\"fixture-grant\",\"authorized_url\":\"https://platform.deepseek.com/dsh/authorized\"}"));
                case "/auth-api/v0/users/current":
                    cancellation.Cancel();
                    return Response(HttpStatusCode.OK, Envelope("{\"id\":\"fixture-user\"}"));
                case "/auth-api/v0/users/logout":
                    Check(request.Headers.GetValues(DeepSeekHarnessAuth.TokenHeader).Single() == "fixture-grant" && !token.IsCancellationRequested,
                        "canceled login attempts rollback with its temporary grant");
                    rejectedCleanup.SetResult();
                    return Response(HttpStatusCode.Forbidden, Success);
                default:
                    throw new Exception("Unexpected login route " + request.RequestUri.AbsolutePath);
            }
        })), () => "fixture-device");
        var accounts = new AuthorizationAccounts(storage, harness);
        runtime.InitializeProtection();
        var provider = AuthorizationAccounts.DefaultProvider(Harness);
        bool wasCanceled = false;
        try { Wait(accounts.LoginAsync(provider, true, _ => callback = browser.GetAsync(redirect!), cancellation.Token)); }
        catch (OperationCanceledException) { wasCanceled = true; }
        Check(wasCanceled && callback != null, "canceled login preserves its cancellation outcome");
        Wait(callback!);
        using var callbackResult = callback!.GetAwaiter().GetResult();
        Check(callbackResult.IsSuccessStatusCode, "login fixture completed the loopback callback");
        Wait(rejectedCleanup.Task);
        Check(accounts.Accounts(provider).Length == 0, "failed rollback does not keep a credential from the canceled login");
    }

    private static void CheckDisconnect(AuthorizationRuntime runtime, string storage)
    {
        foreach (string outcome in new[] { "rejected", "accepted", "timeout", "missing-grant" })
        {
            int requests = 0;
            string id = "fixture-" + outcome;
            var harness = new DeepSeekHarnessAuth(_ => new HttpClient(new HarnessServer(async (request, token) =>
            {
                requests++;
                Check(request.Method == HttpMethod.Post && request.RequestUri?.Host == "platform.deepseek.com" &&
                    request.RequestUri.AbsolutePath == "/auth-api/v0/users/logout" &&
                    request.Headers.GetValues(DeepSeekHarnessAuth.TokenHeader).Single() == "fixture-grant", "logout targets the Harness grant");
                Check(!File.Exists(RecordPath(storage, Harness, id)), "local record is removed before logout");
                if (outcome == "timeout") await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return Response(outcome == "rejected" ? HttpStatusCode.Forbidden : HttpStatusCode.OK, Success);
            })), () => "fixture-device");
            var accounts = new AuthorizationAccounts(storage, harness);
            runtime.InitializeProtection();
            Write(storage, Harness, id, outcome, outcome == "missing-grant" ? null : "fixture-grant");
            using var owner = Owner(runtime, accounts);
            try
            {
                var provider = AuthorizationAccounts.DefaultProvider(Harness);
                provider.Id = "provider-" + outcome;
                var account = accounts.Accounts(provider).Single(item => item.Id == id);
                Check(account.SignedIn == (outcome != "missing-grant"), $"{outcome} reflects the stored Harness grant status");
                AuthorizationAccounts.Bind(provider, account);
                owner.Settings.TextProviders.Add(provider);
                string? notice = null;
                try { Wait(owner.DisconnectSubscriptionAsync(provider, account, CancellationToken.None)); }
                catch (ApiException error) { notice = error.Message; }
                Check(outcome == "accepted" ? notice == null : notice == AuthorizationAccounts.LocalDisconnectNotice(Harness),
                    $"{outcome} produces the matching disconnect outcome");
                if (notice != null)
                    Check(!notice.Contains("ChatGPT") && !notice.Contains("xAI"), "Harness notice refers to its own authorization");
                var persisted = new SettingsStore(Path.Combine(runtime.DataDirectory, "settings.json")).Load();
                var binding = persisted.TextProviders.Single(item => item.Id == provider.Id).Connection;
                Check(binding.SubscriptionAccountDisconnected && string.IsNullOrEmpty(binding.OAuthRegistrationId) &&
                    string.IsNullOrEmpty(binding.AuthorizationProviderId) && !File.Exists(RecordPath(storage, Harness, id)),
                    $"{outcome} clears the persisted account binding and local credential");
                var repeated = accounts.DisconnectAsync(provider, id, CancellationToken.None);
                Wait(repeated);
                Check(!repeated.Result && requests == (outcome == "missing-grant" ? 0 : 1),
                    $"a repeated {outcome} disconnect has no new remote confirmation or request");
            }
            finally { Close(owner); }
        }
    }

    private static void CheckCorruptCredentials(AuthorizationRuntime runtime, string storage)
    {
        const string valid = "Valid Harness account";
        const string sibling = "Valid xAI account";
        const string verifiedId = "a7eee9c6c02c4005329940ff2eb83ca7177aba7dc2fd57a84bb438bd8ea896ff";
        var requests = new List<string>();
        var harness = new DeepSeekHarnessAuth(_ => new HttpClient(new HarnessServer((request, _) =>
        {
            string path = request.RequestUri!.AbsolutePath;
            lock (requests) requests.Add(path);
            string data = path.EndsWith("/current", StringComparison.Ordinal)
                ? "{\"id\":\"good\",\"email\":\"fixture@example.invalid\"}"
                : "{\"normal_wallets\":[],\"bonus_wallets\":[]}";
            return Task.FromResult(Response(HttpStatusCode.OK, Envelope(data)));
        })), () => "fixture-device");
        var accounts = new AuthorizationAccounts(storage, harness);
        runtime.InitializeProtection();
        Write(storage, Harness, verifiedId, valid, "fixture-grant");
        Write(storage, XaiDeviceOAuth.Protocol, "other", sibling, "fixture-grant");
        var cipherPath = RecordPath(storage, Harness, "bad-cipher");
        byte[] badCipher = new byte[40];
        File.WriteAllBytes(cipherPath, badCipher);
        var jsonPath = RecordPath(storage, Harness, "bad-json");
        byte[] badJson = SecretProtection.Protect("{bad-json"u8.ToArray());
        File.WriteAllBytes(jsonPath, badJson);
        var provider = AuthorizationAccounts.DefaultProvider(Harness);
        using var owner = Owner(runtime, accounts);
        var account = new AuthorizationAccount { Id = verifiedId, ProviderId = provider.Id, Label = valid, SignedIn = true };
        AuthorizationAccounts.Bind(provider, account);
        owner.Settings.TextProviders.Add(provider);
        using var center = new AuthorizationCenterView(owner, _ => throw new Exception("Unexpected browser"));
        var window = new Window { Content = center };
        try
        {
            window.Show();
            WaitUntil(() => center.GetLogicalDescendants().OfType<StackPanel>().Single(panel => panel.Name == "AuthorizationCenterProviders").IsEnabled);
            var cards = center.GetLogicalDescendants().OfType<StackPanel>().Single(panel => panel.Name == "AuthorizationCenterProviders");
            var harnessCard = cards.Children.Single(card => HasText(card, valid));
            var xaiCard = cards.Children.Single(card => HasText(card, sibling));
            string warning = TextResources.Get("codexOAuth.errorStorage");
            Check(cards.Children.Count == AuthorizationAccounts.Protocols.Length && !ReferenceEquals(harnessCard, xaiCard),
                "all groups display with same-provider and different-provider valid credentials");
            Check(HasText(harnessCard, warning) && !HasText(xaiCard, warning), "only the affected provider shows the storage warning");
            Check(harnessCard.GetLogicalDescendants().OfType<TextBlock>().Count(text => text.Text == AuthorizationAccounts.Text("signedIn")) == 1,
                "unreadable records do not appear signed in");
            var refresh = center.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == "AuthorizationRefreshAll");
            int before;
            lock (requests) before = requests.Count;
            refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(() => cards.IsEnabled);
            lock (requests)
                Check(requests.Skip(before).Contains("/api/v0/users/get_user_summary"), "refresh still reads usage for the valid Harness account");
            var providerCard = cards.Children.OfType<Control>().Single(card => HasText(card, valid));
            string disconnect = AuthorizationAccounts.Text("disconnect");
            bool IsDisconnect(Button button) => button.Content is TextBlock label && label.Text == disconnect;
            providerCard.GetLogicalDescendants().OfType<Button>().Single(IsDisconnect)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(() => window.OwnedWindows.Any());
            window.OwnedWindows.Single().GetLogicalDescendants().OfType<Button>().Single(IsDisconnect)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(() => cards.IsEnabled && !HasText(center, valid));
            var persisted = new SettingsStore(Path.Combine(runtime.DataDirectory, "settings.json")).Load();
            Check(persisted.TextProviders.Single(item => item.Id == provider.Id).Connection.SubscriptionAccountDisconnected,
                "account disconnect remains available and clears the model binding");
            Check(HasText(center, sibling) && HasText(center, warning) && File.ReadAllBytes(cipherPath).SequenceEqual(badCipher) &&
                File.ReadAllBytes(jsonPath).SequenceEqual(badJson), "disconnect removes the selected account and preserves corrupt records and other groups");
        }
        finally { window.Close(); Close(owner); }
    }

    private static void CheckCopilotGrantStatus(AuthorizationRuntime runtime, string storage)
    {
        const string protocol = "copilot-cli";
        var accounts = new AuthorizationAccounts(storage, DeepSeekHarnessAuth.Default);
        runtime.InitializeProtection();
        Write(storage, protocol, "no-grants", "Missing grants", null);
        Write(storage, protocol, "refreshable", "Refreshable expired grant", null, "fixture-refresh", 1);
        Write(storage, protocol, "expired", "Expired grant", "fixture-grant", expiresAt: 1);
        Write(storage, protocol, "current", "Current grant", "fixture-grant");
        var provider = AuthorizationAccounts.DefaultProvider(protocol);
        var entries = accounts.Accounts(provider).ToDictionary(account => account.Id);
        var missing = entries["no-grants"];
        Check(!missing.SignedIn && !entries["expired"].SignedIn, "Copilot accounts with no usable grant show signed out");
        Check(entries["refreshable"].SignedIn && entries["current"].SignedIn, "Copilot retains active and renewable accounts");
        using var owner = Owner(runtime, accounts);
        try
        {
            AuthorizationAccounts.Bind(provider, missing);
            owner.Settings.TextProviders.Add(provider);
            Wait(owner.DisconnectSubscriptionAsync(provider, missing, CancellationToken.None));
            var persisted = new SettingsStore(Path.Combine(runtime.DataDirectory, "settings.json")).Load();
            Check(!File.Exists(RecordPath(storage, protocol, missing.Id)) &&
                persisted.TextProviders.Single(item => item.Id == provider.Id).Connection.SubscriptionAccountDisconnected,
                "a Copilot account without grants remains eligible for explicit local disconnect");
        }
        finally { Close(owner); }
    }

    private static bool HasText(Control control, string value) =>
        control.GetLogicalDescendants().OfType<TextBlock>().Any(text => text.Text == value);

    private static DesktopController Owner(AuthorizationRuntime runtime, AuthorizationAccounts accounts) =>
        new(new ClassicDesktopStyleApplicationLifetime(), runtime, authorization: accounts);

    private static string RecordPath(string storage, string protocol, string id) =>
        Path.Combine(storage, protocol, CodexOAuthStore.Digest(id) + ".bin");

    private static void Write(string storage, string protocol, string id, string label, string? token,
        string? refreshToken = null, long expiresAt = long.MaxValue)
    {
        string path = RecordPath(storage, protocol, id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, SecretProtection.Protect(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Protocol = protocol, Id = id, Label = label, Identity = id, AccessToken = token, RefreshToken = refreshToken, ExpiresAt = expiresAt
        })));
    }

    private static HttpResponseMessage Response(HttpStatusCode status, string content) =>
        new(status) { Content = new StringContent(content, Encoding.UTF8, "application/json") };

    private static string Envelope(string data) => "{\"code\":0,\"data\":{\"biz_code\":0,\"biz_data\":" + data + "}}";

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        Console.WriteLine("PASS " + message);
    }

    private static void WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline) throw new TimeoutException("Authorization UI did not settle");
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(1);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static void Wait(Task task)
    {
        WaitUntil(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private static void Close(DesktopController owner)
    {
        owner.Pet.Close();
        owner.Dispose();
        Wait(owner.ImageServicesShutdown);
    }

    private sealed class HarnessServer(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => reply(request, cancellationToken);
    }

    private sealed class AuthorizationRuntime(string directory, ISecretProtector protector) : DesktopRuntime
    {
        public override string DataDirectory => directory;
        public override bool ShowTray => false;
        public override void InitializeProtection() => SecretProtection.Configure(protector);
        public override IReplySpeech CreateSpeech(ApiClient api) => new TestSpeech();
        public override IAudioRecorder CreateRecorder() => new TestRecorder();
        public override Task<bool> RequestMicrophoneAccessAsync() => Task.FromResult(false);
        public override IPcmMicrophone CreateMicrophone() => throw new InvalidOperationException();
        public override ILiveAudioOutput CreateLiveOutput() => throw new InvalidOperationException();
    }
}
