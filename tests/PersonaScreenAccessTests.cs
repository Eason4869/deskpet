using System;
using System.IO;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace Dafeiyu.Tests
{
    public static class PersonaScreenAccessTests
    {
        static int checks;
        static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
        public static int Main()
        {
            string original=TextResources.CurrentLanguage;
            try{
                var legacy=new JavaScriptSerializer().Deserialize<Dictionary<string,Dictionary<string,string>>>(File.ReadAllText("tests/fixtures/persona-screen-access-legacy.json"));
                var english=TextResources.PrepareLanguage("en_US");var traditional=TextResources.PrepareLanguage("zh_TW");TextResources.ApplyLanguage(english);
                const string previousWorkKey="personaProfiles.defaultsUpdated.agent";
                const string workKey="personaProfiles.workInstructions";
                Check(PetSettings.DefaultAgentSystemPrompt!=english.Get(previousWorkKey),"new Work settings must use a different prompt from the dev.2 default");
                var workPrompts=new HashSet<string>(StringComparer.Ordinal);
                foreach(var language in UiLanguages.Choices){
                    if(language.Code==UiLanguages.FollowSystem)continue;
                    var locale=TextResources.PrepareLanguage(language.Code);
                    string previous=locale.Get(previousWorkKey);
                    string current=locale.Get(workKey);
                    Check(current.Length>1000&&current.Length<=16000&&workPrompts.Add(current),language.Code+" supplies its own full Work instructions within the settings limit");
                    Check(PersonaProfiles.LocalizeDefaultPrompt(previous,traditional)==traditional.Get(workKey),language.Code+" dev.2 Work default upgrades to the request language");
                    Check(PersonaProfiles.LocalizeDefaultPrompt(locale.Get("personaProfiles.defaults.agent"),traditional)==traditional.Get(workKey),language.Code+" original Work default still upgrades");
                    Check(PersonaProfiles.LocalizeDefaultPrompt(current,english)==english.Get(workKey),language.Code+" new Work default can follow a language switch");
                    string custom=previous+"\nCustom note";
                    Check(PersonaProfiles.LocalizeDefaultPrompt(custom,english)==custom,language.Code+" customized Work prompt is preserved verbatim");
                }
                foreach(var locale in legacy){
                    var catalog=TextResources.CatalogFor(locale.Key);string access=catalog.Get("personaProfiles.screenAccess");
                    foreach(string companion in new[]{"ebao","dafeiyu","marfu","xiaobei","gugugaga","generic"}){
                        string key="personaProfiles.conversationDefaults."+companion;
                        string previous=catalog.Get("personaProfiles.defaultsUpdated."+companion);
                        string current=catalog.Get(key);
                        Check(current!=previous&&current.Contains(access),locale.Key+" "+companion+" removes the reply-language directive and keeps the access instructions");
                        Check(PersonaProfiles.LocalizeDefaultPrompt(previous,traditional)==traditional.Get(key),locale.Key+" "+companion+" dev.2 conversation default follows the request language");
                        Check(PersonaProfiles.LocalizeDefaultPrompt(current,english)==english.Get(key),locale.Key+" "+companion+" new conversation default follows the request language");
                        string edited=current+"\nPersonal preference";
                        Check(PersonaProfiles.LocalizeDefaultPrompt(edited,traditional)==edited,locale.Key+" "+companion+" edited conversation prompt stays literal");
                    }
                    foreach(var entry in locale.Value){
                        bool agent=entry.Key=="agent";
                        string key=agent?workKey:"personaProfiles.conversationDefaults."+entry.Key;string current=catalog.Get(key);
                        if(!agent)Check(current.Contains(access),locale.Key+" "+entry.Key+" explains authorized screen and file access");
                        Check(PersonaProfiles.LocalizeDefaultPrompt(entry.Value)==english.Get(key),locale.Key+" "+entry.Key+" old default upgrades to active language");
                        Check(PersonaProfiles.LocalizeDefaultPrompt(entry.Value,traditional)==traditional.Get(key),locale.Key+" "+entry.Key+" old default respects request language");
                        Check(PersonaProfiles.LocalizeDefaultPrompt(current,traditional)==traditional.Get(key),locale.Key+" "+entry.Key+" current default respects request language");
                        string custom=entry.Value+"\nUser-defined personality note";
                        Check(PersonaProfiles.LocalizeDefaultPrompt(custom)==custom,locale.Key+" "+entry.Key+" user edits are preserved");
                    }
                    string named=locale.Value["generic"].Replace("{pet_name}","星海 Ada");
                    Check(PersonaProfiles.LocalizeDefaultPrompt(named,traditional)==traditional.Get("personaProfiles.conversationDefaults.generic").Replace("{pet_name}","星海 Ada"),locale.Key+" named legacy template preserves name");
                    var settings=new PetSettings{SkinId="e-bao",SystemPrompt=locale.Value["ebao"],PersonaProfileVersion=0};PersonaProfiles.Activate(settings,"e-bao",english.Get("personaProfiles.conversationDefaults.ebao"),null,"e-bao");
                    Check(settings.SystemPrompt==english.Get("personaProfiles.conversationDefaults.ebao") && !settings.PersonaOverrides.ContainsKey("e-bao"),locale.Key+" old default is not mistaken for user override");
                    settings.PersonaOverrides["e-bao"]=locale.Value["ebao"];PersonaProfiles.Activate(settings,"e-bao",english.Get("personaProfiles.conversationDefaults.ebao"),null,"e-bao");
                    Check(settings.SystemPrompt==english.Get("personaProfiles.conversationDefaults.ebao"),locale.Key+" stored old default override upgrades when activated");
                }
                Console.WriteLine("PersonaScreenAccessTests: "+checks+" passed");return 0;
            }catch(Exception error){Console.WriteLine("FAIL "+error);return 1;}
            finally{TextResources.ApplyLanguage(TextResources.PrepareLanguage(original));}
        }
    }
}
