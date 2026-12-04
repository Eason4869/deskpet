using System;
using System.Collections.Generic;
using System.Linq;
namespace Dafeiyu
{
    internal sealed class OnboardingLesson
    {
        public string Id, Title, Text, Target, Action, Branch;
        public int Chapter;
    }
    internal static class OnboardingLessons
    {
        internal static string[] Chapters {get{return new[]{ TextResources.Get("onboardingLessons.chapters.chapters"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeA"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeB"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeC"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeD"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeE"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeF"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeG"), TextResources.Get("onboarding.conversationModel.chapter"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeI"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeJ"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeK"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeL"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeM"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeN"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeO"), TextResources.Get("onboardingLessons.chapters.chapters.alternativeP") };}}
        // The first ID in each group remains stable. Removed field-by-field pages
        // resume at that retained page; saved test evidence is never synthesized.
        static readonly string[][] CompactGroups = {
            new[]{"network.intro", "network.route"},
            new[]{"persona.edit", "persona.read"},
            new[]{"behavior.follow", "behavior.wander"},
            new[]{"behavior.top", "behavior.startup"},
            new[]{"text.url", "text.protocol", "text.key", "text.proxy"},
            new[]{"text.fetch", "text.add", "text.manual"},
            new[]{"text.capacity", "text.capabilities", "text.select"},
            new[]{"text.test", "text.help"},
            new[]{"asr.intro", "asr.provider"},
            new[]{"asr.url", "asr.key", "asr.proxy"},
            new[]{"asr.save", "asr.operate"},
            new[]{"speech.intro", "speech.output", "speech.volume"},
            new[]{"speech.url", "speech.protocol", "speech.key", "speech.proxy"},
            new[]{"speech.test", "speech.stop", "speech.help"},
            new[]{"live.intro", "live.provider"},
            new[]{"live.url", "live.key", "live.proxy"},
            new[]{"live.test", "live.mode"},
            new[]{"greeting.enable", "greeting.ai"},
            new[]{"quiet.mode", "quiet.fullscreen"},
            new[]{"shortcut.quick", "shortcut.others"},
            new[]{"section.create", "section.organize"},
            new[]{"project.create", "project.toggle", "project.actions"},
            new[]{"chat.work", "chat.modes"},
            new[]{"chat.dictation", "chat.microphone"},
            new[]{"chat.pin", "chat.export"},
            new[]{"work.instructions", "work.skills"},
            new[]{"work.process", "editor.prediction", "editor.markdown", "editor.context"},
            new[]{"editor.send", "editor.followup"},
            new[]{"work.recovery", "work.workers"},
            new[]{"mcp.transport", "mcp.credentials"}
        };
        internal static string ResolveLessonId(string id)
        {
            if(id=="work.goal")return "work.context";
            foreach(var group in CompactGroups)if(Array.IndexOf(group,id)>=0)return group[0];
            return id;
        }
        static OnboardingLesson[] Compact(List<OnboardingLesson> items)
        {
            foreach(var group in CompactGroups)
            {
                var kept=items.Single(item=>item.Id==group[0]);
                ApplyCompactText(kept);
                items.RemoveAll(item=>item.Id!=group[0]&&Array.IndexOf(group,item.Id)>=0);
            }
            return items.ToArray();
        }
        static void ApplyCompactText(OnboardingLesson lesson)
        {
            switch(lesson.Id)
            {
                case "network.intro": lesson.Title=TextResources.Get("onboarding.compact.network.intro.title");lesson.Text=TextResources.Get("onboarding.compact.network.intro");break;
                case "persona.edit": lesson.Title=TextResources.Get("onboarding.compact.persona.edit.title");lesson.Text=TextResources.Get("onboarding.compact.persona.edit");break;
                case "behavior.follow": lesson.Title=TextResources.Get("onboarding.compact.behavior.follow.title");lesson.Text=TextResources.Get("onboarding.compact.behavior.follow");break;
                case "behavior.top": lesson.Title=TextResources.Get("onboarding.compact.behavior.top.title");lesson.Text=TextResources.Get("onboarding.compact.behavior.top");break;
                case "text.url": lesson.Title=TextResources.Get("onboarding.compact.text.url.title");lesson.Text=TextResources.Get("modelSettings.apiProviders")+"\n\n"+TextResources.Get("onboarding.compact.text.url");break;
                case "text.fetch": lesson.Title=TextResources.Get("onboarding.compact.text.fetch.title");lesson.Text=TextResources.Get("modelSettings.guideFetchModels");break;
                case "text.capacity": lesson.Title=TextResources.Get("onboarding.compact.text.capacity.title");lesson.Text=TextResources.Get("onboarding.compact.text.capacity");break;
                case "text.test": lesson.Title=TextResources.Get("onboarding.compact.text.test.title");lesson.Text=TextResources.Get("onboarding.compact.text.test");break;
                case "asr.intro": lesson.Title=TextResources.Get("onboarding.compact.asr.intro.title");lesson.Text=TextResources.Get("onboarding.compact.asr.intro");break;
                case "asr.url": lesson.Title=TextResources.Get("onboarding.compact.asr.url.title");lesson.Text=TextResources.Get("onboarding.compact.asr.url");break;
                case "asr.save": lesson.Title=TextResources.Get("onboarding.compact.asr.save.title");lesson.Text=TextResources.Get("onboarding.compact.asr.save");break;
                case "speech.intro": lesson.Title=TextResources.Get("onboarding.compact.speech.intro.title");lesson.Text=TextResources.Get("modelSettings.guideSpeechIntro");break;
                case "speech.url": lesson.Title=TextResources.Get("onboarding.compact.speech.url.title");lesson.Text=TextResources.Get("onboarding.compact.speech.url");break;
                case "speech.test": lesson.Title=TextResources.Get("onboarding.compact.speech.test.title");lesson.Text=TextResources.Get("onboarding.compact.speech.test");break;
                case "live.intro": lesson.Title=TextResources.Get("onboarding.compact.live.intro.title");lesson.Text=TextResources.Get("onboarding.compact.live.intro");break;
                case "live.url": lesson.Title=TextResources.Get("onboarding.compact.live.url.title");lesson.Text=TextResources.Get("onboarding.compact.live.url");break;
                case "live.test": lesson.Title=TextResources.Get("onboarding.compact.live.test.title");lesson.Text=TextResources.Get("onboarding.compact.live.test");break;
                case "greeting.enable": lesson.Title=TextResources.Get("onboarding.compact.greeting.enable.title");lesson.Text=TextResources.Get("onboarding.compact.greeting.enable");break;
                case "quiet.mode": lesson.Title=TextResources.Get("onboarding.compact.quiet.mode.title");lesson.Text=TextResources.Get("onboarding.compact.quiet.mode");break;
                case "shortcut.quick": lesson.Title=TextResources.Get("onboarding.compact.shortcut.quick.title");lesson.Text=TextResources.Get("onboarding.compact.shortcut.quick");break;
                case "section.create": lesson.Title=TextResources.Get("onboarding.compact.section.create.title");lesson.Text=TextResources.Get("onboarding.compact.section.create");break;
                case "project.create": lesson.Title=TextResources.Get("onboarding.compact.project.create.title");lesson.Text=TextResources.Get("onboarding.compact.project.create");break;
                case "chat.work": lesson.Title=TextResources.Get("onboarding.compact.chat.work.title");lesson.Text=TextResources.Get("onboarding.compact.chat.work");break;
                case "chat.dictation": lesson.Title=TextResources.Get("onboarding.compact.chat.dictation.title");lesson.Text=TextResources.Get("onboarding.compact.chat.dictation");break;
                case "chat.pin": lesson.Title=TextResources.Get("onboarding.compact.chat.pin.title");lesson.Text=TextResources.Get("onboarding.compact.chat.pin");break;
                case "work.instructions": lesson.Title=TextResources.Get("onboarding.compact.work.instructions.title");lesson.Text=TextResources.Get("onboarding.compact.work.instructions");break;
                case "work.process": lesson.Title=TextResources.Get("onboarding.compact.work.process.title");lesson.Text=TextResources.Get("onboarding.compact.work.process");break;
                case "editor.send": lesson.Title=TextResources.Get("onboarding.compact.editor.send.title");lesson.Text=TextResources.Get("onboarding.compact.editor.send");break;
                case "work.recovery": lesson.Title=TextResources.Get("onboarding.compact.work.recovery.title");lesson.Text=TextResources.Get("onboarding.compact.work.recovery");break;
                case "mcp.transport": lesson.Title=TextResources.Get("onboarding.compact.mcp.transport.title");lesson.Text=TextResources.Get("onboarding.compact.mcp.transport");break;
                default: throw new InvalidOperationException("Unknown compact onboarding lesson: "+lesson.Id);
            }
        }
        static string cachedLanguage;static OnboardingLesson[] cachedLessons;
        internal static OnboardingLesson[] All {get{if(cachedLessons==null||cachedLanguage!=TextResources.CurrentLanguage){cachedLessons=Build();cachedLanguage=TextResources.CurrentLanguage;}return cachedLessons;}}
        static OnboardingLesson[] Build()
        {
            var items = new List<OnboardingLesson>();
            Action<int, string, string, string, string, string, string> add = (chapter, id, title, text, target, action, branch) => items.Add(new OnboardingLesson { Chapter = chapter, Id = id, Title = title, Text = text, Target = target, Action = action, Branch = branch });
            add(0, "language", TextResources.Get("onboarding.language.title"), TextResources.Get("onboarding.language.liveDetail"), "", "language", "");
            add(0, "welcome", TextResources.Get("onboardingLessons.build.add"), TextResources.Get("onboarding.timeEstimate") + "\n\n" + TextResources.Get("onboardingLessons.build.add.alternativeA"), "", "intro", "");
            add(0, "network.intro", TextResources.Get("onboardingLessons.build.add.alternativeIP"), TextResources.Get("onboardingLessons.build.add.alternativeIQ"), "UpdateNetwork", "read", "");
            add(0, "network.route", TextResources.Get("onboardingLessons.build.add.alternativeIR"), TextResources.Get("onboardingLessons.build.add.alternativeIS"), "UpdateNetwork", "read", "");
            add(0, "network.test", TextResources.Get("onboardingLessons.build.add.alternativeIT"), TextResources.Get("onboardingLessons.build.add.alternativeIU"), "TestUpdateMirror", "read", "");
            add(0, "network.save", TextResources.Get("onboardingLessons.build.add.alternativeIV"), TextResources.Get("onboardingLessons.build.add.alternativeIW"), "UpdateNetwork", "network", "");
            add(0, "update.channel", TextResources.Get("onboarding.channel.title"), TextResources.Get("onboarding.channel.detail"), "UpdateChannel", "read", "");
            add(0, "pet.select", TextResources.Get("onboardingLessons.build.add.alternativeB"), TextResources.Get("onboarding.companionOfflineDefaults"), "SkinPicker", "read", "");
            add(0,"pet.packages",TextResources.Get("onboarding.prepare.packs"),TextResources.Get("onboarding.prepare.packsDetail"),"SkinPicker","prepare-packs","");
            add(0, "pet.reopen", TextResources.Get("onboardingLessons.build.add.alternativeD"), TextResources.Get("onboardingLessons.build.add.alternativeE"), "SkinPicker", "read", "");
            add(1, "persona.read", TextResources.Get("onboardingLessons.build.add.alternativeF"), TextResources.Get("onboardingLessons.build.add.alternativeG"), "PersonaPrompt", "read", "");
            add(1, "persona.edit", TextResources.Get("onboardingLessons.build.add.alternativeH"), TextResources.Get("onboardingLessons.build.add.alternativeI"), "PersonaPrompt", "nonempty", "");
            add(1, "persona.save", TextResources.Get("onboardingLessons.build.add.alternativeJ"), TextResources.Get("onboardingLessons.build.add.alternativeK"), "SavePersona", "persona", "");
            add(2, "behavior.size", TextResources.Get("onboardingLessons.build.add.alternativeL"), TextResources.Get("onboardingLessons.build.add.alternativeM"), "SizeSlider", "read", "");
            add(2, "behavior.follow", TextResources.Get("onboardingLessons.build.add.alternativeN"), TextResources.Get("onboardingLessons.build.add.alternativeO"), "FollowCursor", "read", "");
            add(2, "behavior.wander", TextResources.Get("onboardingLessons.build.add.alternativeP"), TextResources.Get("onboardingLessons.build.add.alternativeQ"), "Wander", "read", "");
            add(2, "behavior.stumble", TextResources.Get("onboardingLessons.build.add.alternativeR"), TextResources.Get("onboardingLessons.build.add.alternativeS"), "StumbleEnabled", "read", "");
            add(2, "behavior.sleep", TextResources.Get("onboardingLessons.build.add.alternativeT"), TextResources.Get("onboardingLessons.build.add.alternativeU"), "AutoSleepEnabled", "read", "");
            add(2, "behavior.top", TextResources.Get("onboardingLessons.build.add.alternativeV"), TextResources.Get("onboardingLessons.build.add.alternativeW"), "Topmost", "read", "");
            add(2, "behavior.startup", TextResources.Get("onboardingLessons.build.add.alternativeX"), TextResources.Get("onboardingLessons.build.add.alternativeY"), "AutoStart", "read", "");
            add(3, "gesture.drag", TextResources.Get("onboardingLessons.build.add.alternativeZ"), TextResources.Get("onboardingLessons.build.add.alternativeAA"), "GuidePet", "gesture", "");
            add(4, "gesture.menu", TextResources.Get("onboardingLessons.build.add.alternativeAB"), TextResources.Get("onboardingLessons.build.add.alternativeAC"), "GuidePet", "gesture", "");
            add(5, "gesture.wheel", TextResources.Get("onboardingLessons.build.add.alternativeAD"), TextResources.Get("onboardingLessons.build.add.alternativeAE"), "GuidePet", "gesture", "");
            add(6, "gesture.click", TextResources.Get("onboardingLessons.build.add.alternativeAF"), TextResources.Get("onboardingLessons.build.add.alternativeAG"), "GuidePet", "gesture", "");
            add(7, "gesture.quick", TextResources.Get("onboardingLessons.build.add.alternativeAH"), TextResources.Get("onboardingLessons.build.add.alternativeAI"), "GuidePet", "gesture", "");
            add(8, "text.provider", TextResources.Get("onboardingLessons.build.add.alternativeAJ"), TextResources.Get("onboarding.modelProvider.detail"), "AddTextProvider", "read", "");
            add(8, "authorization.subscriptions", TextResources.Get("authorizationCenter.title"), TextResources.Get("onboarding.authorization.detail"), "AuthorizationCenterRefreshAll", "read", "");
            add(8, "authorization.deepseek-web", TextResources.Get("deepSeekWeb.name"), TextResources.Get("onboarding.deepSeekWeb.detail"), "DeepSeekWebUsePersona", "read", "");
            add(8, "text.url", TextResources.Get("onboardingLessons.build.add.alternativeAL"), TextResources.Get("onboardingLessons.build.add.alternativeAM"), "EditTextProvider", "read", "");
            add(8, "text.protocol", TextResources.Get("onboardingLessons.build.add.alternativeAN"), TextResources.Get("onboardingLessons.build.add.alternativeAO"), "EditTextProvider", "read", "");
            add(8, "text.key", TextResources.Get("onboardingLessons.build.add.alternativeAP"), TextResources.Get("onboardingLessons.build.add.alternativeAQ"), "EditTextProvider", "read", "");
            add(8, "text.proxy", TextResources.Get("onboardingLessons.build.add.alternativeAR"), TextResources.Get("onboardingLessons.build.add.alternativeAS"), "EditTextProvider", "read", "");
            add(8, "text.fetch", TextResources.Get("onboardingLessons.build.add.alternativeAT"), TextResources.Get("onboardingLessons.build.add.alternativeAU"), "FetchTextModels", "read", "");
            add(8, "text.add", TextResources.Get("onboardingLessons.build.add.alternativeAV"), TextResources.Get("onboardingLessons.build.add.alternativeAW"), "DiscoveredTextModels", "read", "");
            add(8, "text.manual", TextResources.Get("onboardingLessons.build.add.alternativeAX"), TextResources.Get("onboardingLessons.build.add.alternativeAY"), "CustomTextModel", "read", "");
            add(8, "text.capacity", TextResources.Get("onboardingLessons.build.add.alternativeAZ"), TextResources.Get("onboardingLessons.build.add.alternativeBA"), "TextProviderModels", "read", "");
            add(8, "text.capabilities", TextResources.Get("onboardingLessons.build.add.alternativeBB"), TextResources.Get("onboardingLessons.build.add.alternativeBC"), "TextProviderModels", "read", "");
            add(8, "text.select", TextResources.Get("onboardingLessons.build.add.alternativeBD"), TextResources.Get("onboardingLessons.build.add.alternativeBE"), "TextProviderModels", "read", "");
            add(8, "text.stream", TextResources.Get("onboardingLessons.build.add.alternativeBF"), TextResources.Get("modelSettings.apiProviders")+"\n\n"+TextResources.Get("onboardingLessons.build.add.alternativeBG"), "EditTextProvider", "read", "");
            add(8, "text.save", TextResources.Get("onboardingLessons.build.add.alternativeBH"), TextResources.Get("onboardingLessons.build.add.alternativeBI"), "TextProviderModels", "ai0", "");
            add(8, "text.test", TextResources.Get("onboardingLessons.build.add.alternativeBJ"), TextResources.Get("onboardingLessons.build.add.alternativeBK"), "TextProviderModels", "text-test", "");
            add(8, "text.help", TextResources.Get("onboardingLessons.build.add.alternativeBL"), TextResources.Get("onboardingLessons.build.add.alternativeBM"), "TextProviderModels", "read", "");
            add(9, "asr.intro", TextResources.Get("onboardingLessons.build.add.alternativeBN"), TextResources.Get("onboarding.speechRecognition.help"), "AddAsrProvider", "read", "");
            add(9, "asr.provider", TextResources.Get("onboardingLessons.build.add.alternativeBP"), TextResources.Get("onboardingLessons.build.add.alternativeBQ"), "AddAsrProvider", "read", "");
            add(9, "asr.url", TextResources.Get("onboardingLessons.build.add.alternativeBR"), TextResources.Get("onboardingLessons.build.add.alternativeBS"), "EditAsrProvider", "read", "");
            add(9, "asr.model", TextResources.Get("onboardingLessons.build.add.alternativeBT"), TextResources.Get("onboardingLessons.build.add.alternativeBU"), "AsrProviderModels", "read", "");
            add(9, "asr.key", TextResources.Get("onboardingLessons.build.add.alternativeBV"), TextResources.Get("onboardingLessons.build.add.alternativeBW"), "EditAsrProvider", "read", "");
            add(9, "asr.proxy", TextResources.Get("onboardingLessons.build.add.alternativeBX"), TextResources.Get("onboardingLessons.build.add.alternativeBY"), "EditAsrProvider", "read", "");
            add(9, "asr.save", TextResources.Get("onboardingLessons.build.add.alternativeBZ"), TextResources.Get("onboardingLessons.build.add.alternativeCA"), "AsrProviderModels", "ai1", "");
            add(9, "asr.operate", TextResources.Get("onboardingLessons.build.add.alternativeCB"), TextResources.Get("onboardingLessons.build.add.alternativeCC"), "AsrProviderModels", "read", "");
            add(10, "speech.intro", TextResources.Get("onboardingLessons.build.add.alternativeCD"), TextResources.Get("onboardingLessons.build.add.alternativeCE"), "SpeechProviderList", "read", "");
            add(10, "speech.output", TextResources.Get("onboardingLessons.build.add.alternativeCF"), TextResources.Get("onboardingLessons.build.add.alternativeCG"), "SpeechProviderList", "read", "");
            add(10, "speech.volume", TextResources.Get("onboardingLessons.build.add.alternativeCH"), TextResources.Get("onboardingLessons.build.add.alternativeCI"), "VoiceVolume", "read", "");
            add(10, "speech.engine", TextResources.Get("onboardingLessons.build.add.alternativeCJ"), TextResources.Get("modelSettings.guideSpeechEngine"), "SpeechProviderList", "read", "");
            add(10, "speech.windows", TextResources.Get("onboardingLessons.build.add.alternativeCL"), TextResources.Get("modelSettings.guideSystemSpeech"), "SpeechProviderList", "read", "system");
            add(10, "speech.provider", TextResources.Get("onboardingLessons.build.add.alternativeCN"), TextResources.Get("onboardingLessons.build.add.alternativeCO"), "AddSpeechProvider", "read", "cloud");
            add(10, "speech.url", TextResources.Get("onboardingLessons.build.add.alternativeCP"), TextResources.Get("onboardingLessons.build.add.alternativeCQ"), "EditSpeechProvider", "read", "cloud");
            add(10, "speech.protocol", TextResources.Get("onboardingLessons.build.add.alternativeCR"), TextResources.Get("onboardingLessons.build.add.alternativeCS"), "EditSpeechProvider", "read", "cloud");
            add(10, "speech.model", TextResources.Get("onboardingLessons.build.add.alternativeCT"), TextResources.Get("onboardingLessons.build.add.alternativeCU"), "SpeechProviderModels", "read", "cloud");
            add(10, "speech.key", TextResources.Get("onboardingLessons.build.add.alternativeCV"), TextResources.Get("onboardingLessons.build.add.alternativeCW"), "EditSpeechProvider", "read", "cloud");
            add(10, "speech.voice", TextResources.Get("onboardingLessons.build.add.alternativeCX"), TextResources.Get("onboardingLessons.build.add.alternativeCY"), "SpeechProviderModels", "read", "cloud");
            add(10, "speech.proxy", TextResources.Get("onboardingLessons.build.add.alternativeCZ"), TextResources.Get("onboardingLessons.build.add.alternativeDA"), "EditSpeechProvider", "read", "cloud");
            add(10, "speech.save", TextResources.Get("onboardingLessons.build.add.alternativeDB"), TextResources.Get("onboardingLessons.build.add.alternativeDC"), "SpeechProviderList", "ai2", "");
            add(10, "speech.test", TextResources.Get("onboardingLessons.build.add.alternativeDD"), TextResources.Get("onboardingLessons.build.add.alternativeDE"), "EditConfiguredModel", "speech-test", "");
            add(10, "speech.stop", TextResources.Get("onboardingLessons.build.add.alternativeDF"), TextResources.Get("onboardingLessons.build.add.alternativeDG"), "StopPreviewSpeech", "read", "");
            add(10, "speech.help", TextResources.Get("onboardingLessons.build.add.alternativeDH"), TextResources.Get("onboardingLessons.build.add.alternativeDI"), "VoiceVolume", "read", "");
            add(11, "live.intro", TextResources.Get("onboardingLessons.build.add.alternativeDJ"), TextResources.Get("onboardingLessons.build.add.alternativeDK"), "AddLiveProvider", "read", "");
            add(11, "live.provider", TextResources.Get("onboardingLessons.build.add.alternativeDL"), TextResources.Get("onboardingLessons.build.add.alternativeDM"), "AddLiveProvider", "read", "");
            add(11, "live.url", TextResources.Get("onboardingLessons.build.add.alternativeDN"), TextResources.Get("onboardingLessons.build.add.alternativeDO"), "EditLiveProvider", "read", "");
            add(11, "live.model", TextResources.Get("onboardingLessons.build.add.alternativeDP"), TextResources.Get("onboardingLessons.build.add.alternativeDQ"), "LiveProviderModels", "read", "");
            add(11, "live.key", TextResources.Get("onboardingLessons.build.add.alternativeDR"), TextResources.Get("onboardingLessons.build.add.alternativeDS"), "EditLiveProvider", "read", "");
            add(11, "live.voice", TextResources.Get("onboardingLessons.build.add.alternativeDT"), TextResources.Get("onboardingLessons.build.add.alternativeDU"), "LiveProviderModels", "read", "");
            add(11, "live.proxy", TextResources.Get("onboardingLessons.build.add.alternativeDV"), TextResources.Get("onboardingLessons.build.add.alternativeDW"), "EditLiveProvider", "read", "");
            add(11, "live.save", TextResources.Get("onboardingLessons.build.add.alternativeDX"), TextResources.Get("onboardingLessons.build.add.alternativeDY"), "LiveProviderModels", "ai3", "");
            add(11, "live.test", TextResources.Get("onboardingLessons.build.add.alternativeDZ"), TextResources.Get("onboardingLessons.build.add.alternativeEA"), "EditConfiguredModel", "live-test", "");
            add(11, "live.mode", TextResources.Get("onboardingLessons.build.add.alternativeEB"), TextResources.Get("onboardingLessons.build.add.alternativeEC"), "VoiceMode", "read", "");
            add(12, "greeting.enable", TextResources.Get("onboardingLessons.build.add.alternativeED"), TextResources.Get("onboardingLessons.build.add.alternativeEE"), "GreetingEnabled", "read", "");
            add(12, "greeting.ai", TextResources.Get("onboardingLessons.build.add.alternativeEF"), TextResources.Get("onboarding.greeting.aiHelp"), "AiGreetingEnabled", "read", "");
            add(12, "greeting.interval", TextResources.Get("onboardingLessons.build.add.alternativeEH"), TextResources.Get("onboarding.greeting.intervalHelp"), "GreetingIntervalMinutes", "greeting", "");
            add(12, "greeting.preview", TextResources.Get("onboardingLessons.build.add.alternativeEJ"), TextResources.Get("onboardingLessons.build.add.alternativeEK"), "PreviewGreeting", "read", "");
            add(13, "quiet.mode", TextResources.Get("onboardingLessons.build.add.alternativeEL"), TextResources.Get("onboardingLessons.build.add.alternativeEM"), "QuietMode", "read", "");
            add(13, "quiet.fullscreen", TextResources.Get("onboardingLessons.build.add.alternativeEN"), TextResources.Get("onboardingLessons.build.add.alternativeEO"), "HideOnFullscreen", "read", "");
            add(13, "quiet.recover", TextResources.Get("onboardingLessons.build.add.alternativeEP"), TextResources.Get("onboardingLessons.build.add.alternativeEQ"), "ClickThrough", "read", "");
            add(13, "shortcut.quick", TextResources.Get("onboardingLessons.build.add.alternativeER"), TextResources.Get("onboardingLessons.build.add.alternativeES"), "Hotkeyquick", "hotkey", "");
            add(13, "shortcut.others", TextResources.Get("onboardingLessons.build.add.alternativeET"), TextResources.Get("onboardingLessons.build.add.alternativeEU"), "Hotkeyhide", "read", "");
            add(13, "history.local", TextResources.Get("onboardingLessons.build.add.alternativeEV"), TextResources.Get("onboardingLessons.build.add.alternativeEW"), "SaveChatHistory", "read", "");
            add(14, "chat.open", TextResources.Get("onboardingLessons.build.add.alternativeEX"), TextResources.Get("onboardingLessons.build.add.alternativeEY"), "ChatAvatar", "read", "");
            add(14, "chat.resize", TextResources.Get("onboardingLessons.build.add.alternativeEZ"), TextResources.Get("onboardingLessons.build.add.alternativeFA"), "AgentWorkspaceSidebar", "wide", "");
            add(14, "chat.sidebar", TextResources.Get("onboardingLessons.build.add.alternativeFB"), TextResources.Get("onboardingLessons.build.add.alternativeFC"), "WorkspaceConversation", "read", "");
            add(14, "section.create", TextResources.Get("onboardingLessons.build.add.alternativeFD"), TextResources.Get("onboardingLessons.build.add.alternativeFE"), "SectionMore_projects", "section", "");
            add(14, "section.organize", TextResources.Get("onboardingLessons.build.add.alternativeFF"), TextResources.Get("onboardingLessons.build.add.alternativeFG"), "ToggleSection_projects", "read", "");
            add(14, "project.create", TextResources.Get("onboardingLessons.build.add.alternativeFH"), TextResources.Get("onboardingLessons.build.add.alternativeFI"), "NewProject", "project", "");
            add(14, "project.toggle", TextResources.Get("onboardingLessons.build.add.alternativeFJ"), TextResources.Get("onboardingLessons.build.add.alternativeFK"), "ProjectLabelsScroll", "read", "");
            add(14, "project.actions", TextResources.Get("onboardingLessons.build.add.alternativeFL"), TextResources.Get("onboardingLessons.build.add.alternativeFM"), "ProjectLabelsScroll", "read", "");
            add(14, "chat.new", TextResources.Get("onboardingLessons.build.add.alternativeFN"), TextResources.Get("onboardingLessons.build.add.alternativeFO"), "WorkspaceConversation", "new-chat", "");
            add(14, "chat.modes", TextResources.Get("onboardingLessons.build.add.alternativeFP"), TextResources.Get("onboardingLessons.build.add.alternativeFQ"), "WorkEntry", "read", "");
            add(14, "chat.work", TextResources.Get("onboardingLessons.build.add.alternativeFR"), TextResources.Get("onboardingLessons.build.add.alternativeFS"), "WorkEntry", "work-mode", "");
            add(14, "project.choose", TextResources.Get("onboardingLessons.build.add.alternativeFT"), TextResources.Get("onboardingLessons.build.add.alternativeFU"), "ConversationProjectPicker", "choose-project", "");
            add(14, "chat.private", TextResources.Get("onboardingLessons.build.add.alternativeFV"), TextResources.Get("onboardingLessons.build.add.alternativeFW"), "WorkEntry", "chat-mode", "");
            add(14, "chat.attach", TextResources.Get("onboardingLessons.build.add.alternativeFX"), TextResources.Get("onboardingLessons.build.add.alternativeFY"), "AddAttachment", "read", "");
            add(14, "chat.microphone", TextResources.Get("onboardingLessons.build.add.alternativeFZ"), TextResources.Get("onboardingLessons.build.add.alternativeGA"), "VoiceRecord", "read", "");
            add(14, "chat.dictation", TextResources.Get("onboardingLessons.build.add.alternativeGB"), TextResources.Get("onboardingLessons.build.add.alternativeGC"), "VoiceRecord", "dictation-test", "");
            add(14, "chat.send", TextResources.Get("onboardingLessons.build.add.alternativeGD"), TextResources.Get("onboarding.chat.send.detail"), "MessageInput", "read", "");
            add(14, "chat.pin", TextResources.Get("onboardingLessons.build.add.alternativeGF"), TextResources.Get("onboardingLessons.build.add.alternativeGG"), "ProjectLabelsScroll", "read", "");
            add(14, "chat.export", TextResources.Get("onboardingLessons.build.add.alternativeGH"), TextResources.Get("onboardingLessons.build.add.alternativeGI"), "AppMenuFile", "read", "");
            add(15, "work.scope", TextResources.Get("onboardingLessons.build.add.alternativeGJ"), TextResources.Get("onboardingLessons.build.add.alternativeGK"), "WorkSettingsScope", "read", "");
            add(15, "work.directory", TextResources.Get("onboardingLessons.build.add.alternativeGL"), TextResources.Get("onboardingLessons.build.add.alternativeGM"), "AgentWorkspace", "nonempty", "");
            add(15, "work.access", TextResources.Get("onboardingLessons.build.add.alternativeGN"), TextResources.Get("onboardingLessons.build.add.alternativeGO"), "AgentApprovalMode", "read", "");
            add(15, "work.plan", TextResources.Get("onboardingLessons.build.add.alternativeGP"), TextResources.Get("onboardingLessons.build.add.alternativeGQ"), "AgentPlanMode", "read", "");
            add(15, "work.terminal", TextResources.Get("onboardingLessons.build.add.alternativeGR"), TextResources.Get("onboardingLessons.build.add.alternativeGS"), "AgentTerminalPolicy", "read", "");
            add(15, "work.approval", TextResources.Get("onboardingLessons.build.add.alternativeGT"), TextResources.Get("onboardingLessons.build.add.alternativeGU"), "AgentTerminalPolicy", "approval-demo", "");
            add(15, "work.instructions", TextResources.Get("onboardingLessons.build.add.alternativeGV"), TextResources.Get("extensions.projectSkillsHelp"), "AgentTrustProjectInstructions", "read", "");
            add(15, "work.skills", TextResources.Get("onboardingLessons.build.add.alternativeGX"), TextResources.Get("onboardingLessons.build.add.alternativeGY"), "AgentSkillsDirectory", "read", "");
            add(15, "work.backup", TextResources.Get("onboardingLessons.build.add.alternativeGZ"), TextResources.Get("onboardingLessons.build.add.alternativeHA"), "AgentBackupFiles", "read", "");
            add(15, "work.context", TextResources.Get("onboardingLessons.build.add.alternativeHD"), TextResources.Get("onboardingLessons.build.add.alternativeHE"), "WorkContextSummary", "read", "");
            add(15, "work.fallback", TextResources.Get("onboardingLessons.build.add.alternativeHF"), TextResources.Get("onboardingLessons.build.add.alternativeHG"), "AgentContextTokenLimit", "nonempty", "unknown-context");
            add(15, "work.process", TextResources.Get("onboardingLessons.build.add.alternativeHH"), TextResources.Get("onboardingLessons.build.add.alternativeHI"), "AgentDetailedProcess", "read", "");
            add(15, "editor.prediction", TextResources.Get("onboardingLessons.build.add.alternativeHJ"), TextResources.Get("onboardingLessons.build.add.alternativeHK"), "ShowPredictedMessages", "read", "");
            add(15, "editor.markdown", TextResources.Get("onboardingLessons.build.add.alternativeHL"), TextResources.Get("onboardingLessons.build.add.alternativeHM"), "PlainTextEditor", "read", "");
            add(15, "editor.context", TextResources.Get("onboardingLessons.build.add.alternativeHN"), TextResources.Get("onboardingLessons.build.add.alternativeHO"), "ShowContextUsage", "read", "");
            add(15, "editor.send", TextResources.Get("onboardingLessons.build.add.alternativeHP"), TextResources.Get("onboardingLessons.build.add.alternativeHQ"), "SendShortcut", "read", "");
            add(15, "editor.followup", TextResources.Get("onboardingLessons.build.add.alternativeHR"), TextResources.Get("onboardingLessons.build.add.alternativeHS"), "FollowUpBehavior", "read", "");
            add(15, "work.boundary", TextResources.Get("onboardingLessons.build.add.alternativeHT"), TextResources.Get("onboardingLessons.build.add.alternativeHU"), "WorkSettingsPanel", "read", "");
            add(15, "work.workers", TextResources.Get("onboardingLessons.build.add.alternativeHV"), TextResources.Get("onboardingLessons.build.add.alternativeHW"), "WorkSettingsPanel", "read", "");
            add(15, "work.recovery", TextResources.Get("onboardingLessons.build.add.alternativeHX"), TextResources.Get("onboardingLessons.build.add.alternativeHY"), "WorkSettingsPanel", "read", "");
            add(15, "work.facts", TextResources.Get("onboardingLessons.build.add.alternativeHZ"), TextResources.Get("onboardingLessons.build.add.alternativeIA"), "WorkSettingsPanel", "read", "");
            add(15, "work.save", TextResources.Get("onboardingLessons.build.add.alternativeIB"), TextResources.Get("onboardingLessons.build.add.alternativeIC"), "SaveWorkSettings", "work-save", "");
            add(15, "work.prompt", TextResources.Get("onboardingLessons.build.add.alternativeID"), TextResources.Get("onboardingLessons.build.add.alternativeIE"), "AgentSystemPrompt", "read", "");
            add(15, "work.prompt-save", TextResources.Get("onboardingLessons.build.add.alternativeIF"), TextResources.Get("onboardingLessons.build.add.alternativeIG"), "AgentSystemPrompt", "prompt-save", "");
            add(15, "search.overview", TextResources.Get("onboarding.search.title"), TextResources.Get("onboarding.search.detail"), "WebSearchEnabled", "read", "");
            add(15, "mcp.intro", TextResources.Get("onboardingLessons.build.add.alternativeIH"), TextResources.Get("extensions.mcpOverview"), "AddMcpServer", "read", "");
            add(15, "mcp.transport", TextResources.Get("onboardingLessons.build.add.alternativeIJ"), TextResources.Get("onboardingLessons.build.add.alternativeIK"), "McpServerTransport", "read", "");
            add(15, "mcp.credentials", TextResources.Get("onboardingLessons.build.add.alternativeIL"), TextResources.Get("onboarding.externalTools.credentialsHelp"), "McpServerKey", "read", "");
            add(15, "mcp.connect", TextResources.Get("onboardingLessons.build.add.alternativeIN"), TextResources.Get("onboardingLessons.build.add.alternativeIO"), "ConnectMcpServer", "read", "");
            add(16, "finish.summary", TextResources.Get("onboardingLessons.build.add.alternativeIX"), TextResources.Get("onboardingLessons.build.add.alternativeIY"), "UpdateNetwork", "summary", "");
            add(16, "finish.congratulations", TextResources.Get("onboardingLessons.build.add.alternativeIZ"), TextResources.Get("onboardingLessons.build.add.alternativeJA"), "", "complete", "");
            return Compact(items);
        }
    }
}
