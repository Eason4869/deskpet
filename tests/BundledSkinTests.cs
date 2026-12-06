using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dafeiyu.Tests
{
    public static class BundledSkinTests
    {
        static int passed;
        static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS "+message);passed++;}
        static byte[] Hash(string path){using(var stream=File.OpenRead(path))using(var sha=SHA256.Create())return sha.ComputeHash(stream);}
        [STAThread] public static int Main(string[] args)
        {
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"bundled-skin-tests-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try {
                string data=Path.Combine(root,"data");
                var catalog=new SkinCatalog(data);var skin=catalog.Find("xiaobei");
                var guga=catalog.Find("gugugaga");
                AssertGaze(guga,true,"bundled Guga");
                AssertInstalledGaze();
                AssertGaze(skin,false,"bundled Xiaobei");
                AssertOutfitGaze(args);
                Check(BundledSkinCache.IsCacheGeneration(guga.Source)&&!BundledSkinCache.IsCacheGeneration(guga.Source+"-extra"),
                    "cleanup recognizes exact generated bundle directories only");
                Check(!BundledSkinCache.CanRetireGeneration(data,guga.Source,CancellationToken.None),
                    "the legacy fallback and embedded assets are protected from cache cleanup");
                string package=Path.Combine(root,"guga.zip");
                System.IO.Compression.ZipFile.CreateFromDirectory(guga.Source,package);
                var installed=catalog.Import(package);
                Check(installed.Id!=guga.Id && installed.BuiltinCharacterId==null && installed.PickerKey=="custom-pack:gugugaga" && catalog.FindOfficial("gugugaga")==guga,"custom ZIP keeps separate persona and cannot replace official provenance");
                AssertGaze(installed,false,"custom pack with the same Guga manifest ID");
                Check(installed.Source!=guga.Source && installed.Source.Contains("companion-packs"),"ZIP is installed outside immutable bundled cache");
                Check(AdditionalInteractions.Has(installed,"stumble") && AdditionalInteractions.HasOriginal(installed,"jumping"),"installed pack retains both extra and alternate motions");
                Check(SkinCatalog.GetAvatar(installed).PixelWidth>100,"installed ZIP supplies its own avatar");
                var packSettings=new PetSettings();PersonaProfiles.Activate(packSettings,installed);
                var speechService=new ConnectionSettings{BaseUrl="https://api.openai.com/v1",Model="tts-1",Protocol="openai"};
                Check(PersonaProfiles.VoiceFor(packSettings,installed.Id,"speech",speechService)=="shimmer","pack data selects its own supported speech recommendation");
                Check(new SkinCatalog(data).Find(installed.Id).Source==installed.Source && new SkinCatalog(data).FindOfficial("gugugaga").Id==guga.Id,"custom package and official identity survive reload independently");
                LegacyMigration(root,guga,package);
                RejectArchive(catalog,root,"../escape.txt",false,false);
                RejectArchive(catalog,root,"payload.exe",false,false);
                RejectArchive(catalog,root,"a.txt",true,false);
                RejectArchive(catalog,root,"link.txt",false,true);
                Check(new SkinCatalog(data).Find(installed.Id).Source==installed.Source,"rejected archives leave custom package untouched");
                var removedData=Path.Combine(root,"remove-data");var removal=new SkinCatalog(removedData);var removed=removal.Import(package);
                var removalSettings=new PetSettings();PersonaProfiles.Save(removalSettings,removed,"保留自定义人格");removalSettings.VoiceName="custom-private-voice";PersonaProfiles.SaveVoices(removalSettings);
                removal.Remove(removed);Check(removal.Skins.Count==5 && new SkinCatalog(removedData).FindPicker(removed.PickerKey)==null && new SkinCatalog(removedData).FindOfficial("gugugaga")!=null && Directory.Exists(removed.Source),"removing custom companion preserves its data and discoverable official entry");
                var reimported=removal.Import(package);PersonaProfiles.Activate(removalSettings,reimported);
                Check(reimported.Id==removed.Id && removal.Skins.Count==6 && new SkinCatalog(removedData).Skins.Count==6,"custom reimport restores its stable identity alongside official partner");
                Check(removalSettings.SystemPrompt=="保留自定义人格" && removalSettings.VoiceName=="custom-private-voice","custom same-ID update retains persona and voice preferences");
                removal.Remove(reimported);removal.RestoreRemoved();Check(removal.Skins.Count==6 && !removal.HasRemoved,"restore returns separate official and custom companions");
                while(removal.Skins.Count>1)removal.Remove(removal.Skins.Last());
                bool lastBlocked=false;try{removal.Remove(removal.Skins[0]);}catch(InvalidOperationException){lastBlocked=true;}Check(lastBlocked && removal.Skins.Count==1,"last companion cannot be removed");
                Check(guga.Id=="gugugaga" && guga.Illustrated && guga.Name=="咕嘎","fresh install offers fifth companion Guga");
                Check(guga.Source!=skin.Source && guga.Source.Contains("gugugaga-"),"Guga cache is isolated from Xiaobei");
                Check(guga.SystemPrompt.Contains("咕嘎") && guga.SystemPrompt.Contains("不确定") && guga.SpecialAction=="咕嘎摇摇","Guga persona and signature survive manifest loading");
                Check(SkinCatalog.GetAvatar(guga).PixelWidth>100,"Guga dedicated avatar decodes");
                var gugaSettings=new PetSettings();PersonaProfiles.Activate(gugaSettings,guga);
                PersonaProfiles.Save(gugaSettings,guga,"咕嘎自定义人格");PersonaProfiles.Activate(gugaSettings,skin);PersonaProfiles.Activate(gugaSettings,guga);
                Check(gugaSettings.SystemPrompt=="咕嘎自定义人格","Guga persona override survives companion switching");
                PersonaProfiles.Reset(gugaSettings,guga);Check(gugaSettings.SystemPrompt==TextResources.Get("personaProfiles.conversationDefaults.gugugaga") && !gugaSettings.PersonaOverrides.ContainsKey(guga.Id),"Guga persona reset restores its current localized default and removes the override");
                string gugaPreview=Path.Combine(guga.Source,guga.Manifest.Preview);byte[] gugaHash=Hash(gugaPreview);
                File.WriteAllText(gugaPreview,"damaged Guga cache");var gugaRepair=new SkinCatalog(data).Find("gugugaga");
                Check(gugaRepair.Source!=guga.Source && Hash(Path.Combine(gugaRepair.Source,gugaRepair.Manifest.Preview)).SequenceEqual(gugaHash),"Guga cache repairs from its own embedded bytes");
                Check(BundledSkinCache.IsCacheGeneration(gugaRepair.Source)&&!BundledSkinCache.CanRetireGeneration(data,gugaRepair.Source,CancellationToken.None),
                    "a repaired fallback remains protected from cache cleanup");
                Check(new SkinCatalog(data).Find("xiaobei").Source==skin.Source,"Guga repair leaves Xiaobei cache unchanged");
                Check(skin.Id=="xiaobei" && skin.Illustrated && skin.Name=="小贝","fresh install offers bundled Xiaobei without import");
                Check(catalog.Skins.Count(s=>s.Id=="xiaobei")==1 && catalog.Skins.Count(s=>s.Embedded)==3,"preset is unique and preserves original three partners");
                Check(skin.SystemPrompt.Contains("男性") && skin.SystemPrompt.Length>120 && skin.SpecialAction!="专属动作","bundled preset retains complete male persona and named action");
                var settings=new PetSettings();PersonaProfiles.Activate(settings,skin);
                Check(settings.SkinId=="xiaobei" && settings.SystemPrompt==TextResources.Get("personaProfiles.conversationDefaults.xiaobei"),"selecting preset activates the current localized Xiaobei persona");
                PersonaProfiles.Save(settings,skin,"用户保留的小贝人格");PersonaProfiles.Activate(settings,catalog.Find("e-bao"));PersonaProfiles.Activate(settings,skin);
                Check(settings.SystemPrompt=="用户保留的小贝人格","bundled persona respects the user's per-companion override");
                PersonaProfiles.Reset(settings,skin);Check(settings.SystemPrompt==TextResources.Get("personaProfiles.conversationDefaults.xiaobei") && !settings.PersonaOverrides.ContainsKey(skin.Id),"reset restores the current localized bundled persona and removes the override");
                Check(skin.Source.StartsWith(Path.GetFullPath(Path.Combine(data,"bundled-skins"))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"preset assets use separate bundled cache");
                Check(!Directory.Exists(Path.Combine(data,"skins")),"fresh bundled loading does not create user imported skins directory");
                Check(skin.Manifest.Animations.Count==17 && skin.Manifest.Animations.Values.All(a=>a.Frames==8 && a.Fps>=1 && a.Fps<=8),"bundled Xiaobei has eight real poses per action at low frame rate");
                var motion=new SmoothMotion(skin);
                for(int action=0;action<IllustratedPack.Actions.Length;action++) {
                    string name=IllustratedPack.Actions[action];
                    double expected=name=="idle" ? 2 : name=="running-right" || name=="running-left" ? 1.76 : name=="jumping" || name=="landing" || name=="poked" ? 1 : name=="sleeping" ? 3.2 : name=="special" ? 2 : 1.6;
                    var clip=motion.Get(action<9?action:action+2);
                    Check(clip.Count==8 && Math.Abs(clip.Duration-expected)<1e-8,"bundled runtime honors selected eight-frame duration: "+name);
                }
                Check(skin.Load().HasGaze && SkinCatalog.GetPreview(skin).PixelWidth==480,"bundled gaze and preview decode");
                string json=Path.Combine(skin.Source,"pet.json");DateTime written=File.GetLastWriteTimeUtc(json);
                var again=new SkinCatalog(data).Find("xiaobei");
                Check(again.Source==skin.Source && File.GetLastWriteTimeUtc(json)==written,"reopening reuses verified immutable cache");
                string customSource=Path.Combine(root,"same-name-custom");Directory.CreateDirectory(customSource);
                foreach(string relative in IllustratedPack.Files(skin.Manifest)){string target=Path.Combine(customSource,relative);Directory.CreateDirectory(Path.GetDirectoryName(target));File.Copy(Path.Combine(skin.Source,relative),target);}
                SkinManifest customManifest;using(var input=File.OpenRead(json))customManifest=SkinCatalog.ReadManifest(input);customManifest.SystemPrompt+="\n这是用户自定义的同名伙伴。";
                string customJson=Path.Combine(customSource,"pet.json");using(var output=File.Create(customJson))SkinCatalog.Serializer().WriteObject(output,customManifest);
                var imported=catalog.Import(customJson);string importJson=Path.Combine(imported.Source,"pet.json");byte[] original=Hash(importJson);
                Check(imported.Id.StartsWith("skin-") && imported.Id!="xiaobei","user import with same name has independent identity");
                var reopened=new SkinCatalog(data);
                Check(reopened.Find(imported.Id).Id==imported.Id && reopened.Find("xiaobei").Id=="xiaobei","preset and same-named user import both survive reload");
                Check(Hash(importJson).SequenceEqual(original),"loading preset never rewrites user imported manifest");
                string cachedPreview=Path.Combine(skin.Source,skin.Manifest.Preview);byte[] preview=Hash(cachedPreview);
                File.WriteAllText(cachedPreview,"damaged local cache");
                var repaired=new SkinCatalog(data).Find("xiaobei");
                Check(repaired.Id=="xiaobei" && repaired.Source!=skin.Source && Hash(Path.Combine(repaired.Source,repaired.Manifest.Preview)).SequenceEqual(preview),"damaged cache is replaced from trusted embedded bytes in a new folder");
                Check(Hash(importJson).SequenceEqual(original) && reopened.Find(imported.Id).Load().HasGaze,"cache recovery leaves imported appearance usable");
                Check(new SkinCatalog(data).Find("xiaobei").Source==repaired.Source,"recovered cache is reused without accumulating copies");
                File.WriteAllText(Path.Combine(repaired.Source,"pet.json"),"{\"version\":2,\"name\":\"tampered\"}");
                Check(new SkinCatalog(data).Find("xiaobei").Name=="小贝","modified cached persona cannot override embedded preset");
                Check(!Directory.GetDirectories(Path.Combine(data,"bundled-skins"),".staging-*").Any(),"successful extraction leaves no staging folders");
                Check(new SkinCatalog(data).Find("not-installed").Id=="e-bao","unknown selection preserves existing default fallback");
                Console.WriteLine("PASS "+passed+" bundled skin checks");return 0;
            } catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally {Directory.Delete(root,true);}
        }
        static byte[] Pixels(BitmapSource image)
        {
            var converted=new FormatConvertedBitmap(image,PixelFormats.Pbgra32,null,0);
            var pixels=new byte[480*520*4];converted.CopyPixels(pixels,480*4,0);return pixels;
        }
        static void AssertGazeFrames(BitmapSource sheet,Func<int,BitmapSource> frame,Func<int,int,int,byte> alpha,bool corrected,string label)
        {
            int upperLeft=PetMath.LookDirection(-100,-100);
            Check(upperLeft==14 && PetMath.LookDirection(100,-100)==2,"cursor diagonals still select distinct clockwise sectors");
            for(int direction=0;direction<16;direction++) {
                // The existing cell 13 looks up and left. In the affected sheets cell 14 looks up and right.
                int source=corrected&&direction==upperLeft?13:direction;
                var expected=new CroppedBitmap(sheet,new Int32Rect(source%4*480,source/4*520,480,520));
                var pixels=Pixels(expected);
                if(!Pixels(frame(direction)).SequenceEqual(pixels))throw new Exception(label+" shows incorrect gaze pixels for direction "+direction);
                if(direction==upperLeft)for(int y=0;y<520;y++)for(int x=0;x<480;x++)
                    if(alpha(direction,x,y)!=pixels[(y*480+x)*4+3])throw new Exception(label+" uses an inconsistent upper-left hit mask");
            }
            Check(true,label+" shows the expected artwork for all 16 cursor directions");
        }
        static void AssertGaze(SkinDefinition skin,bool corrected,string label)
        {
            var sheet=skin.ReadImage(skin.Manifest.Gaze.File,1920,2080);var atlas=skin.Load();
            AssertGazeFrames(sheet,direction=>atlas.GetFrame(9+direction/8,direction%8),
                (direction,x,y)=>atlas.AlphaAt(9+direction/8,direction%8,x,y),corrected,label);
        }
        static void AssertCorrectedUpperLeft(BitmapSource sheet,string label)
        {
            var upperLeft=new CroppedBitmap(sheet,new Int32Rect(2*480,3*520,480,520));
            var adjacent=new CroppedBitmap(sheet,new Int32Rect(480,3*520,480,520));
            var upperRight=new CroppedBitmap(sheet,new Int32Rect(2*480,0,480,520));
            Check(Pixels(upperLeft).SequenceEqual(Pixels(adjacent))&&!Pixels(upperLeft).SequenceEqual(Pixels(upperRight)),
                label+" contains the left-facing artwork in its upper-left cell");
        }
        static void AssertInstalledGaze()
        {
            string root=Path.Combine(Environment.CurrentDirectory,"assets","complete-defaults","gugugaga");
            const string gaze="gaze.png";
            var path=Path.Combine(root,gaze);
            var files=new Dictionary<string,OfficialCompanionFile>{{gaze,new OfficialCompanionFile(new FileInfo(path).Length,OfficialCompanionSnapshot.Digest(File.ReadAllBytes(path)))}};
            var asset=new OfficialCompanionAsset("gugugaga","Guga","1.0.13","0.11.0-dev.3","v1.0.13","DeskPet-Companion-gugugaga-1.0.13.zip",1,new string('a',64),new OfficialCompanionOutfit[0]);
            using(var snapshot=new OfficialCompanionSnapshot(new OfficialCompanionInstallation(asset,root),files,"guga-gaze-test",root,null)) {
                SkinManifest manifest;
                using(var input=File.OpenRead(snapshot.Installation.PetManifestPath))manifest=SkinCatalog.ReadManifest(input);
                var skin=new SkinDefinition("gugugaga",root,manifest){BuiltinCharacterId="gugugaga",Snapshot=snapshot};
                AssertCorrectedUpperLeft(skin.ReadImage(gaze,1920,2080),"Complete Guga default outfit");
                AssertGaze(skin,false,"receipt-backed official Guga");
            }
        }
        static void AssertOutfitGaze(string[] legacyHalloweenAtlases)
        {
            string root=Path.Combine(Environment.CurrentDirectory,"assets","holidays");
            var catalog=new HolidayCatalog(path=>File.OpenRead(Path.Combine(root,path)),"guga-gaze-test",false);
            var visuals=new HolidayVisualAssets(null);
            try {
                foreach(string holiday in new[]{"halloween","christmas"}) {
                    var source=catalog.Outfits.Single(outfit=>outfit.CharacterId=="gugugaga"&&outfit.HolidayId==holiday).Gaze;
                    var sheet=IllustratedPack.ReadImage(source.OpenResource(),1920,2080);
                    if(holiday=="halloween")AssertCorrectedUpperLeft(sheet,"Complete Guga Halloween outfit");
                    AssertOutfitGazeFrames(visuals.Get(source),sheet,false,holiday);
                }
            } finally {visuals.Clear();}
            foreach(string legacyHalloween in legacyHalloweenAtlases) {
                var source=catalog.Outfits.Single(outfit=>outfit.CharacterId=="gugugaga"&&outfit.HolidayId=="halloween").Gaze;
                var sheet=IllustratedPack.ReadImage(legacyHalloween,1920,2080);
                var legacyVisuals=new HolidayVisualAssets(clip=>File.OpenRead(legacyHalloween));
                try {AssertOutfitGazeFrames(legacyVisuals.Get(source),sheet,true,Path.GetFileNameWithoutExtension(legacyHalloween));}
                finally {legacyVisuals.Clear();}
            }
        }
        static void AssertOutfitGazeFrames(MotionClip clip,BitmapSource sheet,bool corrected,string outfit)
        {
            Func<int,int> sample=direction=>HolidayVisualAssets.ResolveGazeSample(clip,direction,"gugugaga");
            AssertGazeFrames(sheet,direction=>clip.Frame(sample(direction)),
                (direction,x,y)=>clip.AlphaAt(sample(direction),x,y),corrected,"Guga "+outfit+" outfit");
            Check(HolidayVisualAssets.ResolveGazeSample(clip,14,null)==14,"custom "+outfit+" gaze keeps its original upper-left cell");
        }
        static void LegacyMigration(string root,SkinDefinition original,string package)
        {
            string source=Path.Combine(root,"legacy-source"),data=Path.Combine(root,"migration-data");Directory.CreateDirectory(source);
            foreach(string relative in IllustratedPack.Files(original.Manifest)) {
                string target=Path.Combine(source,relative.Replace('/',Path.DirectorySeparatorChar));Directory.CreateDirectory(Path.GetDirectoryName(target));File.Copy(Path.Combine(original.Source,relative.Replace('/',Path.DirectorySeparatorChar)),target);
            }
            SkinManifest manifest;using(var stream=File.OpenRead(Path.Combine(original.Source,"pet.json")))manifest=SkinCatalog.ReadManifest(stream);
            manifest.PackageId=null;manifest.Avatar=null;manifest.PackVersion=null;manifest.ExtraAnimations=null;manifest.AlternateAnimations=null;manifest.VoicePresets=null;manifest.SpecialAction2=null;
            using(var stream=File.Create(Path.Combine(source,"pet.json")))SkinCatalog.Serializer().WriteObject(stream,manifest);
            // Model an actual old installation before official aliases existed.
            string legacyId="skin-"+Guid.NewGuid().ToString("N"),legacyFolder=Path.Combine(data,"skins",legacyId);Directory.CreateDirectory(legacyFolder);
            foreach(string relative in IllustratedPack.Files(manifest).Concat(new[]{"pet.json"})){string target=Path.Combine(legacyFolder,relative);Directory.CreateDirectory(Path.GetDirectoryName(target));File.Copy(Path.Combine(source,relative),target);}
            var catalog=new SkinCatalog(data);var legacy=catalog.Find(legacyId);
            Check(legacy.Id==legacyId && legacy.BuiltinCharacterId=="gugugaga" && catalog.Skins.Count(s=>s.PickerKey=="official:gugugaga")==1,"canonical prior legacy import retains personal identity and verified official provenance");
            AssertGaze(legacy,true,"legacy Guga");
            var settings=new PetSettings();PersonaProfiles.Activate(settings,legacy);PersonaProfiles.Save(settings,legacy,"保留旧版咕嘎人格");settings.VoiceName="private-legacy-voice";PersonaProfiles.SaveVoices(settings);
            var updated=catalog.Import(package);PersonaProfiles.Activate(settings,updated);PersonaProfiles.Activate(settings,legacy);
            Check(updated.Id!=legacy.Id && updated.BuiltinCharacterId==null && settings.SystemPrompt=="保留旧版咕嘎人格" && settings.VoiceName=="private-legacy-voice","manual custom ZIP cannot take over canonical legacy identity or its persona and voice");
            Check(new SkinCatalog(data).Find(legacy.Id).Id==legacy.Id && new SkinCatalog(data).FindPicker(updated.PickerKey).Id==updated.Id,"legacy alias and separate custom package both survive restart");
            var repeated=catalog.Import(Path.Combine(source,"pet.json"));
            Check(repeated.Id==legacy.Id && repeated.BuiltinCharacterId=="gugugaga","repeated exact-art legacy import resolves retained trusted companion");
            SkinManifest slow;using(var input=File.OpenRead(Path.Combine(original.Source,"pet.json")))slow=SkinCatalog.ReadManifest(input);
            slow.Animations["jumping"].Fps=4;slow.AlternateAnimations["jumping"].Fps=4;
            using(var file=File.Create(Path.Combine(source,"pet.json")))SkinCatalog.Serializer().WriteObject(file,slow);
            var slower=catalog.Import(Path.Combine(source,"pet.json"));var clock=slower.CreateAnimation();clock.Play("jumping",.7);clock.Advance(1.1);
            Check(clock.State=="jumping","package alternate jump honors declared two-second duration");
            using(var file=File.Create(Path.Combine(source,"pet.json")))SkinCatalog.Serializer().WriteObject(file,manifest);
            var bitmap=IllustratedPack.ReadImage(Path.Combine(source,"preview.png"),480,520);var edited=new System.Windows.Media.Imaging.WriteableBitmap(bitmap);
            edited.WritePixels(new System.Windows.Int32Rect(0,0,1,1),new byte[]{0,0,255,255},4,0);
            var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(edited));using(var file=File.Create(Path.Combine(source,"preview.png")))encoder.Save(file);
            var custom=new SkinCatalog(Path.Combine(root,"custom-data")).Import(Path.Combine(source,"pet.json"));
            Check(custom.Manifest.PackageId==null,"modified custom artwork is not overwritten based on its name");
        }
        static void RejectArchive(SkinCatalog catalog,string root,string entryName,bool duplicate,bool link)
        {
            string archive=Path.Combine(root,Guid.NewGuid().ToString("N")+".zip");
            using(var output=File.Create(archive))using(var zip=new System.IO.Compression.ZipArchive(output,System.IO.Compression.ZipArchiveMode.Create)) {
                var entry=zip.CreateEntry(entryName);if(link)entry.ExternalAttributes=unchecked((int)0xA1FF0000);
                using(var writer=new StreamWriter(entry.Open()))writer.Write("invalid");
                if(duplicate)using(var writer=new StreamWriter(zip.CreateEntry(entryName.ToUpperInvariant()).Open()))writer.Write("duplicate");
            }
            try{catalog.Import(archive);}catch(Exception error){if(!(error is IOException || error is InvalidDataException))throw;Check(true,"ZIP rejects unsafe entry: "+entryName+(duplicate?" duplicate":"")+(link?" symlink":""));return;}
            throw new Exception("ZIP accepted unsafe entry: "+entryName);
        }
    }
}
