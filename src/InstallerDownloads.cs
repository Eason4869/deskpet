using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    internal static class InstallerDownloads
    {
        const int Preparing = -1;
        const int InstallingRuntime = -2;
        const int Failed = -3;
        const int Skipped = -4;
        const int Complete = 100;

        internal static int Run(string[] args)
        {
            if (args.Length != 4 || !Directory.Exists(args[1]) ||
                (args[2] != "0" && args[2] != "1") || (args[3] != "0" && args[3] != "1"))
                return 1;

            try
            {
                return InstallSelected(args[1], args[2] == "1", args[3] == "1");
            }
            catch (Exception error)
            {
                Trace.TraceWarning("Setup add-ons stopped: {0}", error.GetType().Name);
                return 1;
            }
        }

        static int InstallSelected(string statusDirectory, bool companions, bool copilot)
        {
            using (var cancel = new CancellationTokenSource())
            {
                string skip = Path.Combine(statusDirectory, "skip");
                if (File.Exists(skip)) cancel.Cancel();
                var monitor = new Timer(_ => { if (File.Exists(skip)) cancel.Cancel(); },
                    null, TimeSpan.Zero, TimeSpan.FromMilliseconds(250));
                try
                {
                    var store = new SettingsStore(Path.Combine(Program.PreviewDataDirectory, "settings.json"));
                    var settings = store.Load();
                    var companionTask = companions
                        ? InstallAsync(statusDirectory, "companions", ReportCompanions(store, settings), cancel.Token)
                        : Task.FromResult(true);
                    var copilotTask = copilot
                        ? InstallAsync(statusDirectory, "copilot", ReportCopilot(settings), cancel.Token)
                        : Task.FromResult(true);
                    var installed = Task.WhenAll(companionTask, copilotTask).GetAwaiter().GetResult();
                    return installed[0] && installed[1] ? 0 : 1;
                }
                finally
                {
                    // Join this timer from the entry thread, never from a cancellation callback.
                    using (var stopped = new ManualResetEvent(false))
                    {
                        if (monitor.Dispose(stopped)) stopped.WaitOne();
                    }
                }
            }
        }

        static Func<Action<int>, CancellationToken, Task> ReportCompanions(SettingsStore store, PetSettings settings)
        {
            return async (report, token) =>
            {
                var routing = new OfficialDownloadRouting(settings.UpdateUseMirror, settings.UpdateMirrorAddress,
                    settings.UpdateUseProxy, settings.UpdateProxyAddress);
                var validator = new WpfOfficialNativeValidator();
                var channel = ReleaseVersion.Parse(ReleaseInfo.DisplayVersion).IsPreview ? UpdateChannel.Preview : UpdateChannel.Stable;
                using (var transport = new GitHubUpdates())
                using (var downloads = new OfficialCompanionDownloads(store.DirectoryPath, ReleaseInfo.DisplayVersion,
                    channel, transport, validator.ValidateAsync, OfficialCompanionReadMode.Snapshots))
                {
                    var progress = new OfficialProgress<OfficialCompanionProgress>(value =>
                    {
                        if (value.TotalBytes > 0) report(Math.Min(99, (int)value.Percent));
                    });
                    await downloads.EnsureAllAsync(routing, progress, token).ConfigureAwait(false);
                    await downloads.ShutdownAsync().ConfigureAwait(false);
                }
            };
        }

        static Func<Action<int>, CancellationToken, Task> ReportCopilot(PetSettings settings)
        {
            return async (report, token) =>
            {
                report(InstallingRuntime);
                var connection = new ConnectionSettings { UseProxy = settings.UpdateUseProxy, ProxyAddress = settings.UpdateProxyAddress };
                if (!await AuthorizationCopilot.PrepareRuntimeAsync(connection, token).ConfigureAwait(false))
                    throw new IOException("The GitHub Copilot runtime is unavailable.");
            };
        }

        static async Task<bool> InstallAsync(string directory, string component,
            Func<Action<int>, CancellationToken, Task> install, CancellationToken token)
        {
            string path = Path.Combine(directory, component);
            object gate = new object();
            int? displayed = null;
            Action<int> report = progress =>
            {
                lock (gate)
                {
                    if (displayed == progress) return;
                    try
                    {
                        File.WriteAllText(path, progress.ToString(CultureInfo.InvariantCulture));
                        displayed = progress;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            };

            report(Preparing);
            try
            {
                token.ThrowIfCancellationRequested();
                await install(report, token).ConfigureAwait(false);
                report(Complete);
                return true;
            }
            catch (OperationCanceledException)
            {
                report(token.IsCancellationRequested ? Skipped : Failed);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("Setup add-on {0} stopped: {1}", component, error.GetType().Name);
                report(Failed);
            }
            return false;
        }
    }
}
