using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dafeiyu.Tests
{
    public static class ComputerUseSettingsUiTests
    {
        static System.Collections.Generic.IEnumerable<T> All<T>(DependencyObject root)where T:DependencyObject{if(root is T)yield return(T)root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in All<T>(VisualTreeHelper.GetChild(root,i)))yield return child;}
        static void Check(bool value,string reason){if(!value)throw new Exception(reason);Console.WriteLine("PASS "+reason);}
        [STAThread] public static int Main()
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};PetWindow pet=null;Window host=null;
            try
            {
                var cfg=new PetSettings{AutoUpdate=false,GreetingEnabled=false,ReadReplies=false,AgentEnabled=false};
                cfg.ComputerUse.ApplicationGrants[@"C:\Apps\fixture.exe"]=true;
                cfg.ComputerUse.ApplicationGrants[@"C:\Apps\blocked.exe"]=false;
                foreach(string key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";
                pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"computer-use-ui-"+Guid.NewGuid().ToString("N"),"settings.json")),null);
                var panel=new ComputerUseSettingsPanel(pet);var footer=panel.DetachSaveFooter();var surface=new DockPanel{Margin=new Thickness(12)};DockPanel.SetDock(footer,Dock.Bottom);surface.Children.Add(footer);surface.Children.Add(Ui.Scroll(panel));
                host=new Window{Content=surface,Width=760,Height=760};host.Show();host.UpdateLayout();
                var enabled=All<CheckBox>(panel).Single(c=>c.Name=="ComputerUseEnabled");
                var background=All<CheckBox>(panel).Single(c=>c.Name=="ComputerUseBackgroundInput");
                var preview=All<CheckBox>(panel).Single(c=>c.Name=="ComputerUseShowLaunchPreview");
                var foreground=All<CheckBox>(panel).Single(c=>c.Name=="ComputerUseAllowForeground");
                Check(enabled.IsChecked==true&&background.IsChecked==true&&preview.IsChecked==true&&foreground.IsChecked==false,"computer control switches render from persisted settings");
                Check(!panel.HasUnsavedChanges,"computer control panel starts clean");
                enabled.IsChecked=false;background.IsChecked=false;foreground.IsChecked=true;preview.IsChecked=false;
                Check(panel.HasUnsavedChanges,"computer control draft changes are detected");
                var grants=All<ComboBox>(panel).Where(c=>c.Name=="ComputerUseGrant").ToArray();
                Check(grants.Length>=2,"saved application permissions are listed");
                grants[0].SelectedIndex=1;grants[1].SelectedIndex=2;
                var draft=panel.Read();
                Check(!draft.Enabled&&!draft.BackgroundInput&&!draft.ShowLaunchPreview&&draft.AllowForeground,"computer control draft preserves switches");
                Check(draft.ApplicationGrants.Values.Count(v=>v)==1&&draft.ApplicationGrants.Values.Count(v=>!v)==1,"application allow and deny decisions are preserved");
                Check(All<Button>(panel).Any(b=>b.Name=="SaveComputerUse")||All<Button>(footer).Any(b=>b.Name=="SaveComputerUse"),"computer control settings have an explicit save action");
                All<Button>(footer).Single(b=>b.Name=="SaveComputerUse").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var timer=System.Diagnostics.Stopwatch.StartNew();
                while(panel.HasUnsavedChanges&&timer.ElapsedMilliseconds<10000){System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{}));System.Threading.Thread.Sleep(10);}
                Check(!pet.Settings.ComputerUse.Enabled&&!pet.Settings.ComputerUse.BackgroundInput&&pet.Settings.ComputerUse.AllowForeground&&!panel.HasUnsavedChanges,"saving publishes the computer-control draft");
                enabled.IsChecked=true;Check(panel.HasUnsavedChanges,"post-save changes create a new draft");
                All<Button>(footer).Single(b=>b.Name=="RestoreComputerUse").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!panel.HasUnsavedChanges&&enabled.IsChecked==false,"restore returns to the saved computer-control settings");
                return 0;
            }catch(Exception error){Console.Error.WriteLine("FAIL ComputerUseSettingsUiTests: "+error);return 1;}
            finally{if(host!=null)host.Close();if(pet!=null)pet.Close();app.Shutdown();}
        }
    }
}
