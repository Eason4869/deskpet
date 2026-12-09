using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
namespace Dafeiyu.Tests
{
 public static class ProviderTests
 {
  static int passed;
  public static int Main()
  {
   string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"deskpet-providers-"+Guid.NewGuid().ToString("N"));
   try {
    Check(typeof(TextProviderSettings).GetProperty("ModelDisplayNames")!=null,"models support independent custom display names");var legacy=new PetSettings();legacy.Text=new ConnectionSettings{BaseUrl="https://first.example/v1",Model="first-a",ApiKey="first-secret",Protocol="anthropic",UseProxy=true,ProxyAddress="127.0.0.1:7891",StreamReplies=false};
    foreach(var example in new[]{new[]{"https://api.deepseek.com/v1","DeepSeek"},new[]{"https://api.xiaomimimo.com/v1","MiMo"},new[]{"https://api.minimax.io/v1","MiniMax"}})
    {var migrated=new PetSettings{Text=new ConnectionSettings{BaseUrl=example[0]}};migrated.EnsureTextProviders();Check(migrated.TextProviders[0].Name==example[1],"legacy provider defaults to its manufacturer: "+example[1]);}
    legacy.EnsureTextProviders();var first=legacy.TextProviders[0];
    Check(legacy.TextProviders.Count==1 && first.Connection.ApiKey=="first-secret" && first.Models.Contains("first-a"),"legacy connection migrates without losing secret or model");
    Check(first.Connection.Protocol=="anthropic" && first.Connection.UseProxy && !first.Connection.StreamReplies,"migration retains protocol proxy and streaming");
    string id=first.Id;legacy.EnsureTextProviders();Check(legacy.TextProviders.Count==1 && legacy.ActiveTextProviderId==id,"migration is idempotent");
    var second=new TextProviderSettings{Name="Second",BrandId="deepseek",Connection=new ConnectionSettings{BaseUrl="https://second.example/v1",ApiKey="second-secret",Model="second-a"},Models=new List<string>{"second-a","second-b"}};legacy.TextProviders.Add(second);
    first.ModelDisplayNames["first-a"]="日常聊天";second.ModelDisplayNames["second-b"]="深度思考";var snapshot=legacy.Copy();Check(legacy.SelectTextModel(second.Id,"second-b"),"select second provider model");
    Check(legacy.Text.ApiKey=="second-secret" && legacy.Text.Model=="second-b" && legacy.Text.BaseUrl==second.Connection.BaseUrl,"selection uses one provider's complete credentials");
    Check(first.Connection.ApiKey=="first-secret" && snapshot.Text.Model=="first-a" && snapshot.TextProviders[1].Connection.Model=="second-a","existing request and providers retain independent copies");
    Check(!legacy.SelectTextModel(first.Id,"second-b") && legacy.Text.ApiKey=="second-secret","reject model absent from provider without changing current request");
    Directory.CreateDirectory(folder);string path=Path.Combine(folder,"settings.json");var store=new SettingsStore(path);store.Save(legacy);string json=File.ReadAllText(path);
    Check(!json.Contains("first-secret") && !json.Contains("second-secret"),"all provider keys encrypted on disk");
    var loaded=store.Load();Check(loaded.TextProviders.Count==2 && loaded.ActiveTextProviderId==second.Id && loaded.Text.Model=="second-b","provider list and active model survive reload");
    Check(loaded.TextProviders[0].DisplayName("first-a")=="日常聊天" && loaded.TextProviders[1].DisplayName("second-b")=="深度思考" && loaded.TextProviders[1].DisplayName("second-a")=="second-a","Chinese display names persist with raw ID fallback");
    Check(loaded.TextProviders[1].BrandId=="deepseek" && snapshot.TextProviders[1].BrandId=="deepseek" && loaded.TextProviders[1].Name=="Second","chosen manufacturer survives custom gateways, copy and reload without renaming custom services");
    legacy.TextProviders[0].ModelDisplayNames["first-a"]="已修改";Check(snapshot.TextProviders[0].DisplayName("first-a")=="日常聊天","alias maps are deep copied");
    loaded.TextProviders[0].ModelDisplayNames["missing"]="陈旧别名";loaded.Normalize();Check(!loaded.TextProviders[0].ModelDisplayNames.ContainsKey("missing"),"normalization drops orphaned aliases");
    Check(loaded.TextProviders[0].Connection.ApiKey=="first-secret" && loaded.TextProviders[1].Connection.ApiKey=="second-secret","independent secrets survive reload");
    loaded.TextProviders[1].Models.Add(" third ");loaded.TextProviders[1].Models.Add("third");loaded.TextProviders.Add(null);loaded.Normalize();Check(loaded.TextProviders.Count==2 && loaded.TextProviders[1].Models.FindAll(m=>m=="third").Count==1,"normalization removes null and duplicate model entries");
    loaded.Text.Model="external-current";loaded.EnsureTextProviders();Check(loaded.Text.Model=="external-current","normalization never replaces active Text snapshot");
    CheckRemovedModels(store,path);
    CheckDefaultSystemSpeech(folder);
    var oldAudio=new PetSettings{PersonaProfileVersion=1,VoiceUsesTextService=true,SpeechUsesTextService=true,Text=new ConnectionSettings{BaseUrl="https://api.xiaomimimo.com/v1",ApiKey="old-shared-secret",UseProxy=true,ProxyAddress="127.0.0.1:17890"},Transcription=new ConnectionSettings{Model="mimo-v2.5-asr",Protocol="mimo"},Speech=new ConnectionSettings{Model="mimo-v2.5-tts",Protocol="mimo"},VoiceName="Mia"};
    using(var stream=File.Create(path))new DataContractJsonSerializer(typeof(PetSettings)).WriteObject(stream,oldAudio);
    var migratedAudio=store.Load();Check(!migratedAudio.VoiceUsesTextService && !migratedAudio.SpeechUsesTextService,"legacy reuse switches are cleared after loading");
    Check(migratedAudio.Transcription.ApiKey=="old-shared-secret" && migratedAudio.Speech.ApiKey=="old-shared-secret","legacy effective keys migrate into independent ASR and TTS settings");
    Check(migratedAudio.Speech.UseProxy && ProxyConfiguration.Endpoint(migratedAudio.Speech.ProxyAddress).Port==17890,"migration retains the effective voice proxy");Check(migratedAudio.VoiceName=="Mia","migration retains the selected voice");
    foreach(string kind in new[]{"asr","speech","live"})migratedAudio.ProviderView(kind);
    var audioCopy=migratedAudio.Copy();audioCopy.AudioProviders["asr"].Providers[0].Connection.Model="copy-only";Check(migratedAudio.AudioProviders["asr"].Providers[0].Connection.Model=="mimo-v2.5-asr","audio provider configurations are deep copied");
    migratedAudio.Text.ApiKey="replacement-key";migratedAudio.Text.BaseUrl="https://new.example/v1";store.Save(migratedAudio);var independent=store.Load();
    Check(independent.TranscriptionConnection().ApiKey=="old-shared-secret" && independent.SpeechConnection().ApiKey=="old-shared-secret" && independent.SpeechConnection().BaseUrl=="https://api.xiaomimimo.com/v1" && !File.ReadAllText(path).Contains("old-shared-secret") && !File.ReadAllText(path).Contains("SpeechUsesTextService"),"later text-service changes do not alter independent audio credentials and retired reuse switches are not saved");
    Console.WriteLine("ProviderTests: "+passed+" passed");return 0;
   }catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}
   finally {if(Directory.Exists(folder))Directory.Delete(folder,true);}
  }
  static void CheckDefaultSystemSpeech(string folder)
  {
   string path=Path.Combine(folder,"default-speech.json");
   var store=new SettingsStore(path);
   var fresh=store.Load();
   CheckSystemSpeech(fresh,"a fresh install selects the built-in Windows voice without a key");
   Check(fresh.ReadReplies,"a fresh install retains the default reply-reading preference");

   var old=new PetSettings{ReadReplies=false};
   var blank=new TextProviderSettings();
   old.AudioProviders["speech"]=new ServiceProviderSettings{Providers=new List<TextProviderSettings>{blank},ActiveProviderId=blank.Id};
   using(var stream=File.Create(path))new DataContractJsonSerializer(typeof(PetSettings)).WriteObject(stream,old);
   var upgraded=store.Load();
   CheckSystemSpeech(upgraded,"an old empty speech provider falls back to Windows voice");
   Check(!upgraded.ReadReplies,"migration preserves muted replies");
   store.Save(upgraded);
   var reloaded=store.Load();
   CheckSystemSpeech(reloaded,"the built-in Windows voice survives save and reload");
   Check(reloaded.AudioProviders["speech"].ActiveProviderId==upgraded.AudioProviders["speech"].ActiveProviderId,
     "normalizing and reloading the Windows default is idempotent");

   foreach(string kind in new[]{"mimo","openai"})
   {
    var connection=new ConnectionSettings{Protocol=kind,BaseUrl="http://127.0.0.1:1/v1",Model=kind+"-tts",ApiKey="fixture-key"};
    var provider=new TextProviderSettings{Connection=connection,Models=new List<string>{connection.Model}};
    provider.ModelVoices[connection.Model]="fixture-model-voice";
    var cloud=new PetSettings{Speech=connection.Copy(),UseCloudVoice=true,ReadReplies=false,VoiceName="fixture-voice"};
    cloud.AudioProviders["speech"]=new ServiceProviderSettings{Providers=new List<TextProviderSettings>{provider},ActiveProviderId=provider.Id};
    using(var stream=File.Create(path))new DataContractJsonSerializer(typeof(PetSettings)).WriteObject(stream,cloud);
    var loaded=store.Load();
    Check(loaded.UseCloudVoice && !loaded.ReadReplies && loaded.SpeechConnection().ApiKey=="fixture-key" &&
      loaded.SpeechConnection().Protocol==kind && loaded.AudioProviders["speech"].ActiveProviderId==provider.Id &&
      loaded.ModelVoice("speech")=="fixture-model-voice" && loaded.VoiceName=="fixture-voice",
      "an explicit "+kind+" service keeps its model, voices, key and reply preference");
   }

   var local=reloaded.AudioProviders["speech"].Providers.Find(p=>p.Id==reloaded.AudioProviders["speech"].ActiveProviderId);
   local.ModelVoices["system-default"]="fixture-installed-voice";
   store.Save(reloaded);
   Check(store.Load().ModelVoice("speech")=="fixture-installed-voice","an explicit Windows voice survives normalization");

   var removed=store.Load();
   removed.UseCloudVoice=true;
   removed.ApplyProviders("speech",new List<TextProviderSettings>(),"",new ConnectionSettings());
   store.Save(removed);
   var afterRemoval=store.Load();
   Check(afterRemoval.UseCloudVoice && afterRemoval.SpeechConnection().Model=="" &&
     !afterRemoval.AudioProviders["speech"].Providers.Exists(provider=>provider.Connection.Protocol=="system-speech"),
     "a deliberately removed speech provider stays removed after saving and reopening");
  }
  static void CheckSystemSpeech(PetSettings settings,string message)
  {
   ServiceProviderSettings group;
   var speech=settings.SpeechConnection();
   Check(!settings.UseCloudVoice && speech.Protocol=="system-speech" && speech.Model=="system-default" &&
     speech.BaseUrl=="" && speech.ApiKey=="" && settings.AudioProviders.TryGetValue("speech",out group) &&
     group.Providers.FindAll(p=>p.Connection.Protocol=="system-speech").Count==1 &&
     group.Providers.Exists(p=>p.Id==group.ActiveProviderId && p.Connection.Protocol=="system-speech" &&
       p.Models.Contains("system-default") && !p.ModelVoices.ContainsKey("system-default")),message);
  }
  static void CheckRemovedModels(SettingsStore store,string path)
  {
   var openai=new TextProviderSettings{Id="openai",Name="OpenAI",Connection=new ConnectionSettings{BaseUrl="https://api.openai.com/v1",Model="gpt-6.2-sol",ApiKey="removed-key"}};
   var mimo=new TextProviderSettings{Id="mimo",Name="MiMo",Connection=new ConnectionSettings{BaseUrl="https://api.xiaomimimo.com/v1",Model="mimo-v2.5-pro",ApiKey="remaining-key"}};
   var codex=new TextProviderSettings{Id="codex",Name="Codex",Connection=new ConnectionSettings{Protocol="codex-oauth",Model="gpt-6.2-sol",OAuthRegistrationId="subscription"}};
   var legacy=new PetSettings{Text=openai.Connection.Copy(),TextProviders=new List<TextProviderSettings>{mimo.Copy()}};
   legacy.Text.ImageSupport=CapabilitySupport.Unsupported;
   legacy.Normalize();
   Check(legacy.TextProviders.Count==2&&legacy.ActiveTextProviderId!=mimo.Id&&legacy.Text.Model==openai.Connection.Model&&legacy.Text.BaseUrl==openai.Connection.BaseUrl&&
       legacy.Text.ApiKey=="removed-key"&&legacy.Text.ImageSupport==CapabilitySupport.Unsupported,
       "a legacy text selection with only a fallback in the catalog keeps its original endpoint, model and capabilities");
   var settings=new PetSettings{ActiveTextProviderId=openai.Id,Text=openai.Connection.Copy(),TextProviders=new List<TextProviderSettings>{codex,mimo}};
   settings.EnsureTextProviders();
   Check(settings.ActiveTextProviderId==mimo.Id&&settings.Text.Model==mimo.Connection.Model&&settings.Text.BaseUrl==mimo.Connection.BaseUrl&&settings.Text.ApiKey=="remaining-key",
       "removing the active API provider selects a configured API model with its own endpoint and key");
   settings.Text=openai.Connection.Copy();
   using(var stream=File.Create(path))new DataContractJsonSerializer(typeof(PetSettings)).WriteObject(stream,settings);
   var repaired=store.Load();
   Check(repaired.ActiveTextProviderId==mimo.Id&&repaired.Text.Model=="mimo-v2.5-pro"&&repaired.Text.ApiKey=="remaining-key",
       "reload repairs a saved provider id paired with the removed provider's model");
   repaired.Text.Model="removed-model";
   repaired.Normalize();
   Check(repaired.Text.Model=="mimo-v2.5-pro","a deleted model falls back to another model from its own provider");
   repaired.TextProviders.RemoveAll(provider=>provider.Id!=codex.Id);
   repaired.EnsureTextProviders();
   Check(repaired.ActiveTextProviderId==codex.Id && repaired.Text.Protocol=="codex-oauth" && repaired.Text.Model==codex.Connection.Model &&
       repaired.Text.OAuthRegistrationId==codex.Connection.OAuthRegistrationId && repaired.Text.ApiKey=="" &&
       repaired.TextProviders.Find(provider=>provider.Id==codex.Id).Models.Contains(repaired.Text.Model),
       "removing the last API provider selects the subscription model with its own authorization and no stale API key");
  }
  static void Check(bool ok,string name){if(!ok)throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
 }
}
