using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Dafeiyu.Tests
{
    public static class VoicePresetTests
    {
        private static int passed, failed;
        [STAThread] public static int Main()
        {
            Run("voice recommendations never cross model or provider catalogs", delegate {
                foreach(string pet in new[]{"e-bao","dafeiyu","marfu","xiaobei","gugugaga"})foreach(var connection in new[]{
                    new ConnectionSettings{BaseUrl="https://api.xiaomimimo.com/v1",Model="mimo-v2.5-tts",Protocol="mimo"},
                    new ConnectionSettings{BaseUrl="https://api.openai.com/v1",Model="tts-1",Protocol="openai"},
                    new ConnectionSettings{BaseUrl="https://api.openai.com/v1",Model="gpt-4o-mini-tts",Protocol="openai"}}) {
                    string recommended=PersonaProfiles.RecommendedVoice(pet,"speech",connection);
                    Assert(Array.IndexOf(Ids(VoicePresets.For("speech",connection)).Split(','),recommended)>=0,"recommendation unavailable on selected provider/model");
                }
                Equal("",PersonaProfiles.RecommendedVoice("e-bao","speech",new ConnectionSettings{BaseUrl="https://api.openai.com/v1",Model="custom-tts"}));
            });
            Run("manual IDs are retained independently for each service model", delegate {
                var settings=new PetSettings();settings.Normalize();
                settings.Speech=new ConnectionSettings{BaseUrl="https://api.openai.com/v1",Model="gpt-4o-mini-tts",Protocol="openai"};
                settings.VoiceName="private-mini-voice";PersonaProfiles.SaveVoices(settings);
                settings.Speech.Model="tts-1";
                Equal("ash",PersonaProfiles.VoiceFor(settings,"e-bao","speech",settings.Speech));
                settings.VoiceName="private-legacy-voice";PersonaProfiles.SaveVoices(settings);
                settings.Speech.Model="gpt-4o-mini-tts";
                Equal("private-mini-voice",PersonaProfiles.VoiceFor(settings,"e-bao","speech",settings.Speech));
                settings.Speech.BaseUrl="https://another-service.example/v1";
                Equal("ash",PersonaProfiles.VoiceFor(settings,"e-bao","speech",settings.Speech));
            });
            Run("MiMo model on direct and Token Plan hosts exposes only actual built-in voice IDs", delegate {
                foreach(string url in new[] { "https://api.xiaomimimo.com/v1", "https://token-plan-cn.xiaomimimo.com/v1" })
                    Equal("mimo_default,冰糖,茉莉,苏打,白桦,Mia,Chloe,Milo,Dean", Ids(For("speech", url, "mimo-v2.5-tts", "mimo")));
            });
            Run("DeepSeek recognition and speech presets use their own audio tools", delegate {
                foreach (string kind in new[] { "asr", "speech" })
                {
                    var preset = ServicePresets.For(kind).Single(item => item.Id == "deepseek");
                    var settings = new ConnectionSettings { BaseUrl = preset.Url, Model = preset.Model, Protocol = preset.Protocol };
                    string endpoint = kind == "asr" ? ApiClient.AsrPath(settings) : ApiClient.SpeechPath(settings);
                    Equal("https://api.deepseek.com/v1/tools/" + (kind == "asr" ? "asr" : "tts"), ApiClient.Endpoint(settings, endpoint).AbsoluteUri);
                    Equal(kind == "asr" ? "" : "stella,tide", Ids(VoicePresets.For("speech", settings)));
                    if (kind == "speech") Equal("stella", PersonaProfiles.RecommendedVoice("e-bao", kind, settings));
                }
                Equal("", Ids(For("speech", "https://api.deepseek.com/v1", "deepseek-chat", "openai")));
            });
            Run("MiMo clone and design models cannot suggest unsupported preset IDs", delegate {
                foreach(string model in new[] { "mimo-v2.5-tts-voiceclone", "mimo-v2.5-tts-voicedesign", "mimo-v2.5-asr" })
                    Equal("", Ids(For("speech", "https://api.xiaomimimo.com/v1", model, "mimo")));
            });
            Run("OpenAI legacy TTS models use their documented smaller nine-voice set", delegate {
                foreach(string model in new[] { "tts-1", "tts-1-hd" })
                    Equal("alloy,ash,coral,echo,fable,onyx,nova,sage,shimmer", Ids(For("speech", "https://api.openai.com/v1", model, "openai")));
            });
            Run("OpenAI mini TTS adds voices unavailable on tts-1", delegate {
                Equal("alloy,ash,ballad,coral,echo,fable,nova,onyx,sage,shimmer,verse,marin,cedar", Ids(For("speech", "https://api.openai.com/v1", "gpt-4o-mini-tts", "auto")));
            });
            Run("Gemini native Live exposes documented thirty IDs with Kore supported default", delegate {
                IList<VoicePreset> values = For("live", "wss://generativelanguage.googleapis.com/ws/test", "gemini-3.8-live", "gemini-live");
                Equal(30, values.Count); Equal("Kore", values[0].Id);
                Assert(Ids(values).Contains("Puck") && Ids(values).Contains("Vindemiatrix"), "native voice list incomplete");
                Assert(values[0].Description.Contains("坚定"), "missing official style");
            });
            Run("official host and model conflicts cannot mix manufacturers", delegate {
                Equal("", Ids(For("speech", "https://api.openai.com/v1", "mimo-v2.5-tts", "auto")));
                Equal("", Ids(For("speech", "https://api.xiaomimimo.com/v1", "tts-1", "auto")));
                Equal("", Ids(For("speech", "https://generativelanguage.googleapis.com/v1", "tts-1", "openai")));
                Equal("", Ids(For("live", "wss://api.openai.com/live", "gemini-3.8-live", "gemini-live")));
            });
            Run("explicit incompatible protocols cannot silently select a different vendor", delegate {
                Equal("", Ids(For("speech", "https://proxy.example/v1", "tts-1", "mimo")));
                Equal("", Ids(For("speech", "https://api.openai.com/v1", "tts-1", "anthropic")));
                Equal("", Ids(For("live", "wss://generativelanguage.googleapis.com/ws", "gemini-3.8-live", "openai")));
            });
            Run("custom proxy can infer actual voice family from supported model and protocol", delegate {
                Equal(9, For("speech", "https://proxy.example/v1", "mimo-v2.5-tts", "auto").Count);
                Equal(9, For("speech", "http://127.0.0.1:8080/v1", "tts-1", "openai").Count);
                Equal(30, For("live", "wss://proxy.example/live", "models/gemini-3.8-live", "gemini-live").Count);
            });
            Run("unknown models and unsupported service kinds allow manual entry", delegate {
                Equal(0, For("speech", "https://api.openai.com/v1", "custom-tts", "openai").Count);
                Equal(0, For("live", "wss://generativelanguage.googleapis.com/ws", "gemini-unknown-live", "gemini-live").Count);
                Equal(0, For("asr", "https://api.openai.com/v1", "tts-1", "openai").Count);
                Equal(0, For("speech", "https://proxy.example/v1", "", "auto").Count);
            });
            Run("MiMo descriptions use documented gender and mark unauditioned style", delegate {
                IList<VoicePreset> values = For("speech", "https://api.xiaomimimo.com/v1", "mimo-v2.5-tts", "mimo");
                Assert(values[3].Description.Contains("男声") && values[3].Description.Contains("试听"), "unsupported MiMo style implied");
                Assert(values[3].ToString().Contains("苏打") && values[3].ToString().Contains("男声"), "label loses ID or description");
            });
            Run("changing one returned list cannot contaminate later vendor lists", delegate {
                IList<VoicePreset> first = For("speech", "https://api.openai.com/v1", "tts-1", "openai"); first.Clear();
                Equal(9, For("speech", "https://api.openai.com/v1", "tts-1", "openai").Count);
            });
            Run("real editable voice controls preserve each pet and provider on save and reopen",RealVoiceControls);
            Console.WriteLine("Voice preset tests: " + passed + " passed, " + failed + " failed"); return failed == 0 ? 0 : 1;
        }
        private static void RealVoiceControls()
        {
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};PetWindow pet=null;
            var previousContext=SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"voice-profile-ui-"+Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(folder);
                var cfg=new PetSettings {GreetingEnabled=false,Wander=false,AutoUpdate=false,HideOnFullscreen=false,SaveChatHistory=false,UseCloudVoice=true};
                foreach(string key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";
                var speechConnection=new ConnectionSettings{BaseUrl="https://api.openai.com/v1",Model="tts-1",Protocol="openai"};
                var liveConnection=new ConnectionSettings{BaseUrl="wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent",Model="gemini-3.8-live",Protocol="gemini-live"};
                var mimoConnection=new ConnectionSettings{BaseUrl="https://api.xiaomimimo.com/v1",Model="mimo-v2.5-tts",Protocol="mimo"};
                foreach(var kind in new[]{"speech","live"}){
                    var connection=kind=="live"?liveConnection:speechConnection;
                    var provider=new TextProviderSettings{Name=kind=="live"?"Gemini Live":"OpenAI",Connection=connection.Copy()};
                    provider.Models.Add(connection.Model);cfg.ApplyProviders(kind,new List<TextProviderSettings>{provider},provider.Id,connection.Copy());
                }
                pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(folder,"settings.json")),null);
                // This suite exercises saved voice drafts, not the official package updater.
                // Keep the embedded e-bao source stable while repeatedly switching roles.
                Assert(pet.Skin.BuiltinCharacterId=="e-bao" && pet.Skin.Embedded,"expected embedded e-bao voice fixture");
                pet.Skin.FixtureEmbedded=true;
                foreach(string field in new[]{"officialStartupStarted","officialFirstFrameRendered"})
                    typeof(PetWindow).GetField(field,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(pet,true);
                pet.Show();pet.ShowSettings();Pump();
                var settings=SettingsPageFor(pet);
                foreach(string id in new[]{"e-bao","dafeiyu","marfu","xiaobei","gugugaga"}){
                    SelectCompanion(settings,pet,id);
                    pet.Settings.VoiceName="voice-"+id+"-openai";pet.Settings.LiveVoice="voice-"+id+"-live";
                    PersonaProfiles.SaveVoices(pet.Settings);
                    PersonaProfiles.SaveVoiceChoice(pet.Settings,"speech",PersonaProfiles.VoiceContext("speech",mimoConnection),"voice-"+id+"-mimo");
                }
                ConfigureModelVoice(settings,"speech","","model-speech",true,"alloy");
                ConfigureModelVoice(settings,"live","","model-live",true,"Kore");
                foreach(string id in new[]{"e-bao","dafeiyu","marfu","xiaobei","gugugaga"}){
                    SelectCompanion(settings,pet,id);
                    Equal("model-speech",pet.Settings.ModelVoice("speech"));Equal("model-live",pet.Settings.ModelVoice("live"));
                    Equal("voice-"+id+"-mimo",PersonaProfiles.VoiceFor(pet.Settings,id,"speech",mimoConnection));
                }
                settings.HostWindow.Close();pet.ShowSettings();Pump();settings=SettingsPageFor(pet);
                ConfigureModelVoice(settings,"speech","model-speech","discard-this",false,"alloy");
                Equal("model-speech",pet.Store.Load().ModelVoice("speech"));
                ConfigureModelVoice(settings,"speech","model-speech","",true,"alloy");
                ConfigureModelVoice(settings,"live","model-live","",true,"Kore");
                foreach(string id in new[]{"e-bao","dafeiyu","marfu","xiaobei","gugugaga"}){
                    SelectCompanion(settings,pet,id);Equal("voice-"+id+"-openai",pet.Settings.ModelVoice("speech"));
                    Equal("voice-"+id+"-live",pet.Settings.ModelVoice("live"));
                }
                SameIdentityUpdate(pet,settings,folder);
                Console.WriteLine("Voice UI previews: "+folder);
            }
            finally{try{if(pet!=null)pet.Close();Pump();app.Shutdown();}finally{SynchronizationContext.SetSynchronizationContext(previousContext);}}
        }
        private static void ConfigureModelVoice(SettingsPage settings,string kind,string expected,string next,bool save,string preset)
        {
            settings.SelectAiSection(kind=="speech"?2:3);Pump();
            var button=All<Button>(settings).First(b=>b.Name=="EditConfiguredModel"&&b.IsVisible);
            Exception failure=null;bool opened=false;
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(60)};
            timer.Tick+=delegate{
                var dialog=Application.Current.Windows.Cast<Window>().FirstOrDefault(w=>w.IsVisible && All<ComboBox>(w).Any(c=>c.Name==(kind=="speech"?"SpeechModelVoice":"LiveModelVoice")));
                if(dialog==null)return;timer.Stop();opened=true;
                try{
                    var voice=All<ComboBox>(dialog).Single(c=>c.Name==(kind=="speech"?"SpeechModelVoice":"LiveModelVoice"));
                    Equal(expected,voice.Text);Assert(voice.Items.Cast<VoicePreset>().Any(v=>v.Id==preset),"model voice catalog lost "+preset);
                    voice.Text=next;Editable(voice).Text=next;
                    if(save)All<Button>(dialog).Single(b=>b.Name==(kind=="speech"?"AddSpeechModel":"AddLiveModel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else dialog.DialogResult=false;
                }catch(Exception e){failure=e;if(dialog.IsVisible)dialog.DialogResult=false;}
            };
            timer.Start();try{button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}finally{timer.Stop();}
            if(failure!=null)throw failure;Assert(opened,"model options did not open");Pump();
            if(save)Assert(settings.SaveAiConfiguration(),kind+" model voice save failed");Pump();
        }
        private static void SelectCompanion(SettingsPage settings,PetWindow pet,string id)
        {
            settings.SelectPage(0);Pump();
            var picker=(ComboBox)settings.FindControl("SkinPicker");
            picker.SelectedItem=pet.Catalog.Find(id);
            // Local preparation is asynchronous. Wait for the actual picker commit,
            // rather than assuming it completes within one fixed timer tick.
            var deadline=DateTime.UtcNow.AddSeconds(15);
            while(pet.Skin.Id!=id || !ReferenceEquals(picker.SelectedItem,pet.Skin)) {
                if(DateTime.UtcNow>deadline)throw new TimeoutException("Voice companion selection did not complete: "+id+"; "+pet.Notice);
                Pump();
            }
            Pump();Equal(id,pet.Skin.Id);
        }
        private static void SameIdentityUpdate(PetWindow pet,SettingsPage settings,string output)
        {
            pet.Settings.FollowCursor=false;pet.PlayAction("idle",0);
            var official=pet.Skin;int originalCount=pet.Catalog.Skins.Count;
            string source=Path.Combine(output,"updated-pack");Directory.CreateDirectory(source);
            foreach(string relative in IllustratedPack.Files(official.Manifest)) {
                string target=Path.Combine(source,relative.Replace('/',Path.DirectorySeparatorChar));Directory.CreateDirectory(Path.GetDirectoryName(target));File.Copy(Path.Combine(official.Source,relative.Replace('/',Path.DirectorySeparatorChar)),target);
            }
            SkinManifest manifest;using(var input=File.OpenRead(Path.Combine(official.Source,"pet.json")))manifest=SkinCatalog.ReadManifest(input);
            // A manually edited official package is a custom import. Exercise same-package
            // updates on a real custom identity without borrowing the official voice profile.
            manifest.PackageId="voice-update-fixture";manifest.Name="语音更新测试";
            using(var file=File.Create(Path.Combine(source,"pet.json")))SkinCatalog.Serializer().WriteObject(file,manifest);
            var previous=pet.Catalog.Import(Path.Combine(source,"pet.json"));
            Assert(!previous.IsOfficial && previous.Id!=official.Id,"manual package has an independent custom identity");
            Assert(pet.SelectSkin(previous),"custom package can be selected");Pump();
            pet.Settings.VoiceName="voice-custom-update-openai";pet.Settings.LiveVoice="voice-custom-update-live";PersonaProfiles.SaveVoices(pet.Settings);
            manifest.PackVersion="ui-test";manifest.Animations["idle"].Fps=6;
            manifest.VoicePresets.Description="声音建议刷新校验";
            using(var file=File.Create(Path.Combine(source,"pet.json")))SkinCatalog.Serializer().WriteObject(file,manifest);
            var updated=pet.Catalog.Import(Path.Combine(source,"pet.json"));
            Assert(updated.Id==previous.Id && !ReferenceEquals(updated,previous),"package update keeps identity with new source");
            Assert(pet.SelectSkin(updated),"same ID package can be selected immediately");Pump();
            Assert(ReferenceEquals(pet.Skin,updated) && updated.Name==previous.Name && pet.Title.Contains(previous.Name),"same ID update preserves companion name");
            pet.Settings.FollowCursor=false;pet.PlayAction("idle",0);
            var clip=(MotionClip)typeof(PetWindow).GetField("shownMotion",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(pet);
            Assert(Math.Abs(clip.Duration-8.0/6)<1e-8,"same ID update invalidates motion cache and uses new manifest timing");
            settings.SelectPage(0);Pump();Capture(settings,Path.Combine(output,"gugugaga-updated-partner.png"));
            Equal("voice-custom-update-openai",pet.Settings.ModelVoice("speech"));Equal("voice-custom-update-live",pet.Settings.ModelVoice("live"));
            Equal(manifest.VoicePresets.Description,pet.Settings.ActiveVoiceRecommendations.Description);
            Equal("voice-gugugaga-openai",PersonaProfiles.VoiceFor(pet.Settings,official.Id,"speech",pet.Settings.SpeechConnection()));
            Equal("voice-gugugaga-live",PersonaProfiles.VoiceFor(pet.Settings,official.Id,"live",pet.Settings.Live));
            settings.SelectPage(0);Pump();var picker=(ComboBox)settings.FindControl("SkinPicker");picker.IsDropDownOpen=true;Pump();
            var popup=(System.Windows.Controls.Primitives.Popup)picker.Template.FindName("PART_Popup",picker);
            var deleteButtons=All<Button>(popup.Child).Where(b=>b.Name=="DeleteCompanion" && b.IsVisible).ToArray();
            Assert(deleteButtons.Length==pet.Catalog.Skins.Count,"every open partner row has a delete button");
            foreach(var button in deleteButtons)Assert(button.TranslatePoint(new Point(0,0),popup.Child).X>((FrameworkElement)popup.Child).ActualWidth-70,"delete buttons align to right of dropdown");
            Capture((FrameworkElement)popup.Child,Path.Combine(output,"gugugaga-partner-dropdown.png"));picker.IsDropDownOpen=false;
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};bool confirmed=false;
            timer.Tick+=delegate {var dialog=Application.Current.Windows.OfType<DeleteConversationDialog>().FirstOrDefault(w=>w.Name=="RemoveCompanionDialog");if(dialog==null)return;confirmed=true;dialog.DialogResult=true;};
            timer.Start();try{settings.RemoveCompanion(updated);}finally{timer.Stop();}
            var removalDeadline=DateTime.UtcNow.AddSeconds(15);
            while(pet.Skin.Id==updated.Id || pet.Catalog.Skins.Count!=originalCount) {
                if(DateTime.UtcNow>removalDeadline)throw new TimeoutException("Voice companion removal did not complete; "+pet.Notice);
                Pump();
            }
            Pump();
            Assert(confirmed && pet.Skin.Id!=updated.Id && pet.Catalog.Skins.Count==originalCount,"removing current partner confirms and selects another companion");
            Assert(pet.Settings.VoiceProfiles.ContainsKey(updated.Id) && Directory.Exists(updated.Source),"removing partner preserves voice configuration and source files");
            ((Button)settings.FindControl("RestoreCompanions")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
            Assert(pet.Catalog.Skins.Count==originalCount+1,"restore button returns removed companion");
        }
        private static IEnumerable<T> All<T>(DependencyObject root) where T:DependencyObject {if(root is T)yield return (T)root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var value in All<T>(VisualTreeHelper.GetChild(root,i)))yield return value;}
        private static TextBox Editable(ComboBox box){var field=box.Template.FindName("PART_EditableTextBox",box) as TextBox;Assert(box.IsEditable && field!=null && field.Visibility==Visibility.Visible,"visible editable voice part missing");return field;}
        private static void Pump(){var frame=new DispatcherFrame();var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(120)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
        private static SettingsPage SettingsPageFor(PetWindow pet){return (SettingsPage)typeof(PetWindow).GetField("preferences",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(pet);}
        private static void Capture(FrameworkElement window,string path){window.UpdateLayout();var bitmap=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth),(int)Math.Ceiling(window.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap.Render(window);using(var stream=File.Create(path)){var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));png.Save(stream);}}
        private static IList<VoicePreset> For(string kind, string url, string model, string protocol)
        {
            return VoicePresets.For(kind, new ConnectionSettings {BaseUrl=url,Model=model,Protocol=protocol});
        }
        private static string Ids(IList<VoicePreset> values) { var ids = new List<string>(); foreach(VoicePreset item in values) ids.Add(item.Id); return String.Join(",", ids); }
        private static void Run(string name, Action test) { try { test(); passed++; Console.WriteLine("PASS " + name); } catch(Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e); } }
        private static void Equal<T>(T expected, T actual) { Assert(Object.Equals(expected, actual), "Expected " + expected + ", got " + actual); }
        private static void Assert(bool value, string reason) { if(!value) throw new Exception(reason); }
    }
}
