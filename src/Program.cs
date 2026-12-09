using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

[assembly: AssemblyTitle(Dafeiyu.ReleaseInfo.ProductName)]
[assembly: AssemblyProduct(Dafeiyu.ReleaseInfo.ProductName)]
[assembly: AssemblyDescription("桌面伙伴：E包、大肥鱼、马尔芙；角色互动、图形化 Live 通话、聊天历史与免打扰")]
[assembly: AssemblyCompany(Dafeiyu.ReleaseInfo.Author)]
[assembly: AssemblyCopyright("Copyright © 2026 彧晟Eason")]
[assembly: AssemblyVersion(Dafeiyu.ReleaseInfo.AssemblyVersion)]
[assembly: AssemblyFileVersion(Dafeiyu.ReleaseInfo.AssemblyVersion)]

namespace Dafeiyu
{
    public static class Program
    {
        internal static bool IsIndependentPreview
        {
            get
            {
#if INDEPENDENT_PREVIEW
                return true;
#else
                return false;
#endif
            }
        }
        internal static string PreviewDataDirectory { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"data"); } }

        internal static string PreviewInstanceKey(string packageDirectory)
        {
            var directory=new DirectoryInfo(packageDirectory);
            if(directory.Parent==null)throw new ArgumentException("Preview package directory must not be a drive root.");
            AgentInstructions.RejectLinks(directory.FullName);
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(directory.FullName.TrimEnd('\\','/').ToUpperInvariant()))).Replace("-","");
        }

        [STAThread] public static void Main(string[] startupArgs)
        {
            if (startupArgs.Length > 0 && startupArgs[0] == "--install-addons")
            {
                Environment.ExitCode = InstallerDownloads.Run(startupArgs);
                return;
            }

            string suffix = WindowsIdentity.GetCurrent().User.Value;
            string instancePrefix="Local\\Dafeiyu.DeskPet.";
            string installationName=ReleaseInfo.InstallationMutex;
            if(IsIndependentPreview)
            {
                try
                {
                    string package=AppDomain.CurrentDomain.BaseDirectory;
                    if(File.Exists(Path.Combine(package,UpdateInstall.ExecutableName))||UpdateInstall.IsInstalledDirectory(package))throw new IOException();
                    AgentInstructions.RejectLinks(PreviewDataDirectory);
                    suffix+="."+PreviewInstanceKey(package);
                    instancePrefix+="IndependentPreview.";
                    installationName=instancePrefix+"Installation."+suffix;
                }
                catch(Exception error)
                {
                    if(!(error is IOException || error is UnauthorizedAccessException || error is ArgumentException || error is System.Security.SecurityException))throw;
                    MessageBox.Show(TextResources.StartupMessage("program.main.messageBoxShow.alternativeA"), TextResources.StartupMessage("app.displayName"), MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }
            string wakeName=instancePrefix+"Wake."+suffix;
            bool normalExit=false;
            bool first;
            using (var mutex = new Mutex(true, instancePrefix+suffix, out first))
            {
                if (!first)
                {
                    try { using (EventWaitHandle wake = EventWaitHandle.OpenExisting(wakeName)) wake.Set(); }
                    catch (WaitHandleCannotBeOpenedException) { }
                    return;
                }
                using (var installation = new Mutex(false, installationName))
                using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, wakeName))
                {
                    try
                    {
                        PersonalMailDependencies.Ensure();
                        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        app.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs args)
                        {
                            RuntimeDiagnostics.Record(args.Exception);
                            MessageBox.Show(TextResources.StartupMessage("program.main.messageBoxShow"), TextResources.StartupMessage("app.displayName"), MessageBoxButton.OK, MessageBoxImage.Information);
                            args.Handled = true; app.Shutdown(1);
                        };
                        var store = new SettingsStore(Path.Combine(PreviewDataDirectory,"settings.json"));
                        bool hasPreviousInstall=File.Exists(Path.Combine(store.DirectoryPath,"settings.json"));
                        var settings = store.Load();
                        if(IsIndependentPreview)
                        {
                            settings.AutoUpdate=false;
                            if(!hasPreviousInstall)
                                foreach(var name in new System.Collections.Generic.List<string>(settings.Hotkeys.Keys))settings.Hotkeys[name]="";
                        }
                        TextResources.ConfigureStartupLanguage(settings.UiLanguage);
                        var releaseNotes=IsIndependentPreview?null:PrepareReleaseNotes(store.DirectoryPath,hasPreviousInstall);
                        var onboarding = OnboardingUpgrade.Prepare(settings, ReleaseInfo.DisplayVersion);
                        if(onboarding.Changed)store.Save(settings);
                        var pet = new PetWindow(null, settings, store, wake);pet.EnableNotificationAudio();pet.PrepareStartupVisibilityMist();
                        bool resume=Array.IndexOf(startupArgs,ApplicationRestart.ResumeArgument)>=0;
                        pet.Loaded+=delegate {
                            if(releaseNotes==null&&!IsIndependentPreview)pet.Updates.StartAutomaticChecks();
                            if(releaseNotes!=null||onboarding.ShowGuide||resume)
                                pet.Dispatcher.BeginInvoke(new Action(delegate {
                                    if(releaseNotes!=null){ShowReleaseNotes(releaseNotes);pet.Updates.StartAutomaticChecks();}
                                    if(onboarding.ShowGuide||resume)pet.ShowOnboarding();
                                }));
                        };
                        pet.Closed += async delegate {await ShutdownAfterCloseAsync(app,pet);};
                        using(WpfModalAttention.Install())normalExit=app.Run(pet)==0;
                    }
                    catch (Exception error)
                    {
                        RuntimeDiagnostics.Record(error);
                        MessageBox.Show(TextResources.StartupMessage("program.main.messageBoxShow.alternativeA"), TextResources.StartupMessage("app.displayName"), MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                    finally { mutex.ReleaseMutex(); }
                }
            }
            if(normalExit&&ApplicationRestart.Requested)ApplicationRestart.Launch();
        }

        static ReleaseNotes PrepareReleaseNotes(string dataDirectory,bool hasPreviousInstall)
        {
            if(!hasPreviousInstall)
            {
                try
                {
                    var path=Path.Combine(dataDirectory,"update-result.json");
                    var result=File.Exists(path)?UpdateInstall.Read<UpdateResult>(path):null;
                    ReleaseVersion target;
                    hasPreviousInstall=result!=null&&result.Success&&ReleaseVersion.TryParse(result.Version,out target)&&
                        target.CompareTo(ReleaseVersion.Parse(ReleaseInfo.DisplayVersion))==0;
                }
                catch(Exception error)
                {
                    if(!IsReleaseNotesStorageError(error)&&!(error is InvalidOperationException)&&!(error is System.Runtime.Serialization.SerializationException))throw;
                    RuntimeDiagnostics.Record(error);
                }
            }
            try { return ReleaseNotes.ForStartup(dataDirectory,ReleaseInfo.DisplayVersion,hasPreviousInstall); }
            catch(Exception error) {if(!IsReleaseNotesStorageError(error))throw;RuntimeDiagnostics.Record(error);return null;}
        }

        static void ShowReleaseNotes(ReleaseNotes notes)
        {
            var window=new ReleaseNotesWindow(notes);
            window.ContentRendered+=delegate {
                try { notes.MarkSeen(); }
                catch(Exception error) {if(!IsReleaseNotesStorageError(error))throw;RuntimeDiagnostics.Record(error);}
            };
            window.ShowDialog();
        }

        static bool IsReleaseNotesStorageError(Exception error) {return error is IOException||error is UnauthorizedAccessException;}

        internal static async Task ShutdownAfterCloseAsync(Application app,PetWindow pet)
        {try{await pet.UninstallCompletion;app.Shutdown();}catch(Exception error){RuntimeDiagnostics.Record(error);app.Shutdown(1);}}
    }
}
