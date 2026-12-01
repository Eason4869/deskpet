using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Dafeiyu.Tests
{
    // Explicit opt-in real model acceptance. Never invoked by ordinary CI.
    public static class PluginLiveTests
    {
        static int count;static string evidence;static Application app;
        static IEnumerable<T> All<T>(DependencyObject root)where T:DependencyObject{if(root is T)yield return(T)root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in All<T>(VisualTreeHelper.GetChild(root,i)))yield return child;}
        static T Find<T>(DependencyObject root,string name)where T:FrameworkElement{return All<T>(root).Single(c=>c.Name==name);}
        static void Check(bool ok,string label){if(!ok)throw new Exception(label);count++;Console.WriteLine("PASS "+label);}
        static void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        static void Save(FrameworkElement visual,string name){visual.UpdateLayout();var bitmap=new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth),(int)Math.Ceiling(visual.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create(Path.Combine(evidence,name)))encoder.Save(file);}
        static async Task Wait(Func<bool> ready,int seconds){var timer=System.Diagnostics.Stopwatch.StartNew();while(!ready()&&timer.Elapsed.TotalSeconds<seconds)await Task.Delay(100);if(!ready())throw new Exception("Timed out waiting for live plugin draft.");}
        [STAThread]public static int Main(string[] args)
        {
            if((args.Length!=2&&args.Length!=3&&args.Length!=4)||args[0]!="--live"||(args.Length==3&&args[2]!="--install-only")||(args.Length==4&&args[2]!="--revise-only")){Console.WriteLine("Usage: PluginLiveTests --live <installed-settings.json> [--install-only | --revise-only <plugin.zip>]");return 2;}
            int result=1;app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};app.Startup+=async delegate{try{await Run(args[1],args.Length==3,args.Length==4?args[3]:null);result=0;}catch(Exception e){Console.Error.WriteLine(e.GetType().Name+": "+e.Message);}finally{app.Shutdown();}};app.Run();return result;
        }
        static async Task Revise(PetWindow pet,Window host,PluginsPage page,PluginListPanel panel,string source)
        {
            using(var original=new PluginPackageReader().Prepare(source,System.Threading.CancellationToken.None))
                pet.Plugins.Install(original);
            var selected=pet.Plugins.List().Single(item=>item.Id!="deskpet-composer-companion");
            pet.Plugins.SetEnabled(selected.Id,false);
            selected=pet.Plugins.List().Single(item=>item.Id==selected.Id);
            panel.Draft(selected);
            await Task.Delay(100);
            Check(All<TextBlock>(page).Any(text=>text.Text==PluginListPanel.T("aiInput")),"revision shows what text goes to the model");
            Find<TextBox>(page,"PluginDraftRequest").Text="保留插件 ID、素材和位置。只将显示名称改为『夜间探头小伙伴』，并提高版本。";
            Click(Find<Button>(page,"GeneratePlugin"));
            await Wait(()=>All<Button>(page).Any(b=>b.Name=="ConfirmPluginInstall")||
                           All<Button>(page).Any(b=>b.Name=="GeneratePlugin"&&b.IsEnabled),180);
            if(!All<Button>(page).Any(b=>b.Name=="ConfirmPluginInstall")){
                var error=All<TextBlock>(page).Select(t=>t.Text).FirstOrDefault(t=>t.StartsWith(PluginListPanel.T("error")));
                throw new Exception(error??"Live revision did not reach preview.");
            }
            Save(page,"revision-preview.png");
            Check(pet.Plugins.List().Single(item=>item.Id==selected.Id).Digest==selected.Digest,"real-model revision preview does not replace the installed version");
            Click(Find<Button>(page,"ConfirmPluginInstall"));
            var updated=pet.Plugins.List().Single(item=>item.Id==selected.Id);
            Check(updated.Name=="夜间探头小伙伴"&&new Version(updated.Version)>new Version(selected.Version)&&!updated.Enabled,
                "confirmed revision retains identity and disabled state with a higher version");
            string zip=Path.Combine(evidence,"revised-plugin.zip");pet.Plugins.Export(updated.Id,zip);
            var fresh=new PluginLibrary(Path.Combine(evidence,"fresh","plugins"));
            using(var exported=new PluginPackageReader().Prepare(zip,System.Threading.CancellationToken.None))fresh.Install(exported);
            Check(fresh.GetComposerCompanion().Digest==updated.Digest,"revised package exports and imports in a fresh library");
            Save(page,"revision-installed.png");
        }
        static async Task Run(string settingsPath,bool installOnly,string reviseSource)
        {
            evidence=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"plugin-live-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"));Directory.CreateDirectory(evidence);
            var settings=new SettingsStore(settingsPath).Load().Copy();settings.AutoUpdate=false;settings.GreetingEnabled=false;settings.ReadReplies=false;settings.AgentEnabled=true;settings.OnboardingState="completed";settings.AgentWorkspace=Path.Combine(evidence,"project");Directory.CreateDirectory(settings.AgentWorkspace);foreach(var key in settings.Hotkeys.Keys.ToArray())settings.Hotkeys[key]="";
            ApiClient.ValidateConnection(settings.Text,ApiClient.ChatPath(settings.Text));Console.WriteLine("Live configured model: "+settings.Text.Model);
            var pet=new PetWindow(null,settings,new SettingsStore(Path.Combine(evidence,"data","settings.json")),null);var page=new PluginsPage(pet);var host=new Window{Content=page,Width=1000,Height=800};host.Show();page.SelectPlugins();await Task.Delay(150);
            Check(pet.Plugins.List().Count==1&&!pet.Plugins.List()[0].Enabled,"fresh bundled example is disabled");var panel=All<PluginListPanel>(page).Single();
            if(reviseSource!=null){
                await Revise(pet,host,page,panel,reviseSource);
                page.Dispose();host.Close();
                Console.WriteLine("Plugin live revision tests: "+count+" passed; evidence: "+evidence);
                return;
            }
            for(int pass=installOnly?1:0;pass<2;pass++){
                panel.Draft(null);await Task.Delay(60);Find<TextBox>(page,"PluginDraftRequest").Text="请创建一个叫『我的探头小伙伴』的插件，用咕咕嘎嘎，在工作输入框右上方从后面探出半身。只需输入框装饰，不需要工具。";
                Click(Find<Button>(page,"GeneratePlugin"));await Wait(()=>All<Button>(page).Any(b=>b.Name=="ConfirmPluginInstall")||All<Button>(page).Any(b=>b.Name=="GeneratePlugin"&&b.IsEnabled),180);
                if(!All<Button>(page).Any(b=>b.Name=="ConfirmPluginInstall")){var error=All<TextBlock>(page).Select(t=>t.Text).FirstOrDefault(t=>t.StartsWith(PluginListPanel.T("error")));throw new Exception(error??"Live draft did not reach preview.");}
                Check(pet.Plugins.List().Count==1&&pet.Plugins.GetComposerCompanion()==null,"real-model preview leaves active library unchanged");Save(page,"preview-"+pass+".png");
                if(pass==0){All<SkillAddOverlay>(page).Single(o=>o.IsOpen).Close();Check(pet.Plugins.List().Count==1,"cancelling real-model draft does not install");}
                else Click(Find<Button>(page,"ConfirmPluginInstall"));
            }
            await Task.Delay(100);var created=pet.Plugins.GetComposerCompanion();Check(created!=null&&created.Id!="deskpet-composer-companion"&&pet.Plugins.List().Count==2,"confirmed real-model plugin installed with independent identity");Save(page,"installed.png");
            var chat=new ChatWindow(pet);chat.Show();await Task.Delay(250);var image=Find<Image>(chat,"ComposerPluginCompanion");Check(image.IsVisible&&image.Source!=null&&!image.IsHitTestVisible&&!image.Focusable,"actual composer renders installed companion without intercepting input");Save((FrameworkElement)chat.Content,"composer-light.png");
            chat.Width=520;chat.Height=560;ThemeManager.Apply("dark");await Task.Delay(150);Check(image.IsVisible,"companion remains visible at minimum dark window");Save((FrameworkElement)chat.Content,"composer-dark-narrow.png");
            pet.Plugins.SetEnabled(created.Id,false);await Task.Delay(150);Check(!image.IsVisible,"disable withdraws actual composer decoration");Save((FrameworkElement)chat.Content,"composer-disabled.png");Check(new PluginLibrary(Path.Combine(evidence,"data","plugins")).List().All(p=>!p.Enabled),"reopened plugin library retains disabled state");
            pet.Plugins.Export(created.Id,Path.Combine(evidence,"generated-plugin.zip"));File.WriteAllText(Path.Combine(evidence,"acceptance.txt"),"Model: "+settings.Text.Model+"\nChecks: "+count+"\nCreated plugin: "+created.Id+"\nSource settings loaded read-only; state isolated.\n");chat.Close();page.Dispose();host.Close();Console.WriteLine("Plugin live tests: "+count+" passed; evidence: "+evidence);
        }
    }
}
