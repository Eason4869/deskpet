using System;
using System.Collections.Generic;
using System.IO;
namespace Dafeiyu.Tests
{
    public static class HolidayRuntimeTests
    {
        static int passed;
        static void Check(bool value,string name){if(!value)throw new Exception(name);passed++;}
        internal static HolidayCatalog Catalog()
        {
            var clip=new OutfitClipDefinition("egg.png",8,8,4,false,1,1,0,0,"easter-egg","default");
            return new HolidayCatalog(new[]{new OutfitDefinition("e-bao","halloween-v1","halloween","万圣节","1",true,true,new[]{clip},null,clip,null,"讨糖"),new OutfitDefinition("marfu","halloween-v1","halloween","万圣节","1",true,true,new[]{clip},null,clip,null,"讨糖")});
        }
        internal static HolidayContext Context(DateTime time,double monotonic)
        {return new HolidayContext{PersonaId="persona",CharacterId="e-bao",LocalTime=time,MonotonicSeconds=monotonic,CanPlayEasterEgg=true,CanAnimateTransition=true,ResourceVersion="v1"};}
        public static int Main()
        {
            try {
                var state=new HolidayState();int saves=0;
                var c=new HolidayController(new HolidayCalendar(),Catalog(),state,s=>saves++);
                var x=Context(new DateTime(2026,10,30,23,59,59),0);c.Refresh(x);long revision=c.Revision;
                c.Refresh(x);Check(c.Revision==revision,"unchanged refresh keeps revision");
                x.LocalTime=x.LocalTime.AddSeconds(1);c.Refresh(x);
                Check(c.EffectiveOutfit!=null && !c.WardrobeVisible && c.OwnedOutfits.Count==0,"midnight temporary outfit does not unlock");
                revision=c.Revision;x.MonotonicSeconds=1;c.Refresh(x);Check(c.Revision==revision,"monotonic refresh keeps revision");
                Check(c.TransitionRequested,"entering event requests transition");c.AcknowledgeTransition();c.Refresh(x);Check(!c.TransitionRequested,"transition once per instance");
                var resumed=new HolidayController(new HolidayCalendar(),Catalog(),state,s=>{});resumed.Refresh(x);Check(!resumed.TransitionRequested && resumed.EffectiveOutfit!=null,"restart catches appearance without replaying transition");
                state.Unlock("e-bao","halloween-v1");c.SelectOwnedOutfit(null);Check(c.EffectiveOutfit==null,"manual original overrides current event");
                resumed=new HolidayController(new HolidayCalendar(),Catalog(),state,s=>{});resumed.Refresh(x);Check(resumed.EffectiveOutfit==null,"manual override survives restart");
                c.SetEnabled(false);x.LocalTime=new DateTime(2027,10,31);c.Refresh(x);Check(c.EffectiveOutfit==null && !c.Enabled,"disabled remains disabled next event");
                c.SetEnabled(true);Check(c.EffectiveOutfit!=null,"enabled next event uses temporary appearance");
                var greeting=c.CreateGreetingContext(0.9);Check(greeting!=null && greeting.UseHolidayPool,"first holiday greeting prioritized");
                c.MarkGreetingShown(greeting);Check(!c.CreateGreetingContext(0.9).UseHolidayPool,"later greeting pool probability");
                x.LocalTime=new DateTime(2027,11,1);c.Refresh(x);Check(!c.IsGreetingCurrent(greeting) && c.EffectiveOutfit==null,"midnight rejects stale greeting and restores preference");
                x.LocalTime=new DateTime(2027,10,31);x.CanAnimateTransition=false;c.Refresh(x);Check(!c.TransitionRequested,"rollback and busy do not replay transition");
                var t=new HolidayTransition();t.Start("halloween-v1");t.Advance(.249);Check(!t.CommitPending,"transition covers before commit");t.Advance(.101);Check(t.TakeCommit() && !t.TakeCommit(),"transition commit once");t.Advance(1);Check(!t.Active && !t.TakeCommit(),"transition ends");
                CheckCompanionMist();
                t.Start(null);t.FinishImmediately();Check(t.TakeCommit() && !t.Active && t.Clouds.Count==0,"interrupted transition commits latest target and removes clouds");
                CheckVisibilityMist();
                var egg=Catalog().Outfits[0].EasterEgg;
                var multiCatalog=new HolidayCatalog(new[]{new OutfitDefinition("e-bao","national","national-day","国庆","1",true,true,new[]{egg},null,egg,null,"动作"),new OutfitDefinition("e-bao","autumn","mid-autumn","中秋","1",true,true,new[]{egg},null,egg,null,"动作")});
                var multi=new HolidayController(new HolidayCalendar(),multiCatalog,new HolidayState(),s=>{});
                var civil=Context(new DateTime(2020,10,1),0);multi.Refresh(civil);Check(multi.EffectiveOutfit.OutfitId=="autumn","overlap prefers ready higher priority");multi.AcknowledgeTransition();
                civil.LocalTime=civil.LocalTime.AddDays(1);multi.Refresh(civil);Check(multi.EffectiveOutfit.OutfitId=="national","overlap returns to longer event");multi.AcknowledgeTransition();
                civil.LocalTime=civil.LocalTime.AddDays(1);multi.Refresh(civil);Check(!multi.TransitionRequested,"multi-day event does not transform every midnight");
                civil.CanAnimateTransition=false;civil.CanPlayEasterEgg=false;civil.LocalTime=new DateTime(2020,10,8);multi.Refresh(civil);Check(multi.EffectiveOutfit==null && !multi.WardrobeVisible,"busy resume after event does not unlock");
                var noArt=new HolidayController(new HolidayCalendar(),new HolidayCatalog(new[]{new OutfitDefinition("e-bao","halloween-v1","halloween","missing","1",false,false,new[]{egg},null,egg,null,"动作")}),state,s=>{});noArt.Refresh(Context(new DateTime(2026,10,31),0));
                Check(noArt.EffectiveOutfit==null && noArt.OwnedOutfits.Count==1 && !noArt.OwnedOutfits[0].Ready,"missing artwork preserves unavailable ownership");
                var trusted=Context(new DateTime(2026,10,31),0);trusted.CharacterId=null;c.Refresh(trusted);Check(c.EffectiveOutfit==null && c.OwnedOutfits.Count==0 && !c.Enabled,"untrusted custom character cannot wear builtin outfit");
                ManualSelectionPublishesAnimation();
                StartupTransitionWaitsForIdle();
                RuntimeUnavailablePreservesOwnership();
                RuntimeUnavailableDoesNotChooseAnotherOutfit();
                Check(saves>0,"state changes saved");Console.WriteLine("Holiday runtime tests: "+passed+" passed");return 0;
            }catch(Exception e){Console.WriteLine("FAIL holiday runtime: "+e);return 1;}
        }
        static void CheckCompanionMist()
        {
            var mist=new CompanionSwitchMist();
            var token=System.Threading.CancellationToken.None;
            using(var first=new System.Threading.CancellationTokenSource())
            {
                var displaced=mist.CoverAsync(1,"first",first.Token);mist.Advance(.2);
                Check(mist.Active && mist.Clouds.Count>0 && !displaced.IsCompleted,"role switch keeps the outgoing role while the holiday clouds gather");
                first.Cancel();var replacement=mist.CoverAsync(2,"second",token);
                mist.Finish(1);Check(mist.Active && !replacement.IsCompleted,"stale selection cannot clear a newer role's mist");
                try{displaced.GetAwaiter().GetResult();throw new Exception("superseded role committed");}catch(OperationCanceledException){passed++;}
                mist.Advance(.34);Check(!replacement.IsCompleted,"new role waits for the wardrobe effect's cover point");
                mist.Advance(.03);replacement.GetAwaiter().GetResult();
                Check(mist.Active && mist.Clouds.Count>0,"mist stays visible over the new role after the switch");
                mist.Advance(1);Check(!mist.Active && mist.Clouds.Count==0,"the same cloud effect disperses after role change");
                var hidden=mist.CoverAsync(3,"hidden",token);mist.Finish();hidden.GetAwaiter().GetResult();
                Check(!mist.Active,"hiding the pet releases the cover wait immediately");
            }
        }
        static void CheckVisibilityMist()
        {
            var mist=new CompanionVisibilityMist();
            mist.Reset(false);mist.Retarget(true);
            Check(mist.Active && mist.SpriteOpacity==0 && mist.Clouds.Count==0,"startup has no one-frame flash before the mist");
            mist.Advance(.12);
            Check(mist.SpriteOpacity==0 && mist.Clouds.Count>0,"mist gathers before the companion appears");
            mist.Advance(.23);
            var outfitMist=new HolidayTransition();
            outfitMist.Start("outfit");outfitMist.Advance(.12+.23);
            var peak=mist.Clouds;var reference=outfitMist.Clouds;
            Check(peak.Count==reference.Count && peak.Count>0 && peak[0].X==reference[0].X &&
                peak[0].RadiusX==reference[0].RadiusX && peak[0].Opacity==reference[0].Opacity &&
                mist.SpriteOpacity>0 && mist.SpriteOpacity<1,"reveal uses the approved outfit mist with a partially visible sprite");
            mist.Advance(.27);
            var dispersing=mist.Clouds;
            Check(dispersing[0].X<peak[0].X && dispersing[0].Opacity<peak[0].Opacity,"the reveal mist drifts outward as it fades");

            mist.Retarget(false);
            Check(mist.SpriteOpacity==1 && mist.Clouds[0].X==dispersing[0].X &&
                mist.Clouds[0].Opacity==dispersing[0].Opacity,"a late reversal keeps the last painted sprite and fog frame");
            mist.Advance(.53);
            double fading=mist.SpriteOpacity;
            Check(fading>0 && fading<1 && mist.Clouds.Count>0,"hide fades the sprite under the mist");
            mist.Retarget(false);
            Check(mist.SpriteOpacity==fading,"a repeated hide keeps its current frame");
            mist.Retarget(true);mist.Advance(0);
            Check(mist.SpriteOpacity==fading,"show during a fade resumes from the painted opacity");
            mist.Advance(1);
            Check(!mist.Active && mist.SpriteOpacity==1 && mist.Clouds.Count==0,"a cancelled hide cannot remove the newly shown companion");

            mist.Retarget(false);mist.Advance(.62);
            Check(mist.Active && mist.SpriteOpacity==0 && mist.Clouds.Count>0,"hide leaves the dispersing fog after the sprite is gone");
            mist.Advance(.2);
            Check(!mist.Active && mist.SpriteOpacity==0 && mist.Clouds.Count==0,"hide completes with both sprite and fog gone");
            mist.Retarget(true);mist.Advance(.35);mist.Reset(false);mist.Advance(1);
            Check(!mist.Active && mist.SpriteOpacity==0 && mist.Clouds.Count==0,"immediate system hide cancels the active reveal");
        }

        static void ManualSelectionPublishesAnimation()
        {
            var catalog=Catalog();var state=new HolidayState();
            state.Unlock("e-bao","halloween-v1");
            var input=Context(new DateTime(2026,11,2,10,0,0),0);
            input.CanAnimateTransition=false;input.CanAnimateManualTransition=true;
            int saves=0,notifications=0;bool requestAtFirstNotification=false,savedAtFirstNotification=false;
            var controller=new HolidayController(new HolidayCalendar(),catalog,state,s=>saves++);
            controller.Refresh(input);
            controller.Changed+=(sender,args)=>{
                if(++notifications!=1)return;
                requestAtFirstNotification=controller.TransitionRequested && controller.ManualTransitionRequested;
                savedAtFirstNotification=saves==1;
                controller.Refresh(input);
                controller.AcknowledgeTransition();
            };
            Check(controller.SelectOwnedOutfit("halloween-v1"),"owned wardrobe selection succeeds");
            Check(requestAtFirstNotification && savedAtFirstNotification,"manual selection saves and requests animation before the view sees the new outfit");
            Check(notifications==1 && saves==1 && !controller.TransitionRequested && controller.EffectiveOutfit.OutfitId=="halloween-v1","manual selection publishes once and preserves the view acknowledgment");
            notifications=0;saves=0;
            controller.SelectOwnedOutfit("halloween-v1");
            Check(!requestAtFirstNotification && controller.EffectiveOutfit.OutfitId=="halloween-v1","reselecting the same outfit does not replay the animation");
            notifications=0;saves=0;
            controller.SelectOwnedOutfit(null);
            Check(requestAtFirstNotification && savedAtFirstNotification && controller.EffectiveOutfit==null,"returning to original uses the same animation and autosave");
            input.CanAnimateManualTransition=false;controller.Refresh(input);notifications=0;saves=0;
            controller.SelectOwnedOutfit("halloween-v1");
            Check(!requestAtFirstNotification && savedAtFirstNotification && controller.EffectiveOutfit!=null,"manual choice applies and saves even when animation is unsafe");
        }
        static void StartupTransitionWaitsForIdle()
        {
            var holiday=Catalog().Find("e-bao","halloween-v1");
            var preferred=new OutfitDefinition("e-bao","preferred","christmas","preferred","1",true,true,holiday.Clips,null,holiday.EasterEgg,null,"action");
            var catalog=new HolidayCatalog(new[]{holiday,preferred});
            var state=new HolidayState();
            state.Unlock("e-bao",preferred.OutfitId);state.ForCharacter("e-bao").PreferredOutfitId=preferred.OutfitId;
            var input=Context(new DateTime(2026,10,31,10,0,0),5);
            input.CanAnimateTransition=false;input.CanWaitForStartupTransition=true;
            int saves=0;
            var controller=new HolidayController(new HolidayCalendar(),catalog,state,s=>saves++,delayStartupTransition:true);
            controller.Refresh(input);
            Check(controller.EffectiveOutfit==preferred && !controller.TransitionRequested && saves==0,"cold startup shows preferred appearance and leaves event unconsumed");
            input.MonotonicSeconds=34.99;input.CanAnimateTransition=true;controller.Refresh(input);
            Check(controller.EffectiveOutfit==preferred && !controller.TransitionRequested && saves==0,"idle before thirty seconds cannot switch early");
            input.MonotonicSeconds=35;input.CanAnimateTransition=false;controller.Refresh(input);
            Check(controller.EffectiveOutfit==preferred && !controller.TransitionRequested && saves==0,"busy at thirty seconds waits without consuming the transition");
            input.MonotonicSeconds=42;input.CanAnimateTransition=true;controller.Refresh(input);
            Check(controller.EffectiveOutfit==holiday && controller.TransitionRequested && !controller.ManualTransitionRequested && saves==1,"first idle frame during grace requests the automatic transition");
            controller.AcknowledgeTransition();controller.Refresh(input);
            Check(!controller.TransitionRequested && saves==1,"acknowledged startup animation does not replay");
            var restarted=new HolidayController(new HolidayCalendar(),catalog,state,s=>{},delayStartupTransition:true);
            input.MonotonicSeconds=0;restarted.Refresh(input);
            Check(restarted.EffectiveOutfit==holiday && !restarted.TransitionRequested,"restart after transition shows holiday outfit immediately");

            var busy=new HolidayController(new HolidayCalendar(),catalog,new HolidayState(),s=>{},delayStartupTransition:true);
            input.CanAnimateTransition=false;busy.Refresh(input);
            input.MonotonicSeconds=44.99;busy.Refresh(input);
            Check(busy.EffectiveOutfit==null && !busy.TransitionRequested,"busy startup holds the original until the grace deadline");
            input.MonotonicSeconds=45;busy.Refresh(input);
            input.CanAnimateTransition=true;busy.Refresh(input);
            Check(busy.EffectiveOutfit==holiday && !busy.TransitionRequested,"busy after forty-five seconds switches silently without replay");

            var hidden=new HolidayController(new HolidayCalendar(),catalog,new HolidayState(),s=>{},delayStartupTransition:true);
            input.MonotonicSeconds=0;input.CanAnimateTransition=false;input.CanWaitForStartupTransition=false;hidden.Refresh(input);
            input.MonotonicSeconds=30;hidden.Refresh(input);
            Check(hidden.EffectiveOutfit==holiday && !hidden.TransitionRequested,"hidden or quiet startup switches silently at thirty seconds");

            var manual=new HolidayController(new HolidayCalendar(),catalog,new HolidayState(),s=>{},delayStartupTransition:true);
            input.MonotonicSeconds=0;input.CanAnimateTransition=true;manual.Refresh(input);
            manual.SelectOwnedOutfit(null);
            input.MonotonicSeconds=30;manual.Refresh(input);
            Check(manual.EffectiveOutfit==null && !manual.TransitionRequested,"manual choice wins during the startup delay");

            var midnight=new HolidayController(new HolidayCalendar(),catalog,new HolidayState(),s=>{},delayStartupTransition:true);
            input.LocalTime=new DateTime(2026,10,30,23,59,55);input.MonotonicSeconds=0;midnight.Refresh(input);
            input.LocalTime=input.LocalTime.AddSeconds(5);input.MonotonicSeconds=5;midnight.Refresh(input);
            Check(midnight.EffectiveOutfit==holiday && midnight.TransitionRequested,"live midnight keeps the immediate event transition");

            var expired=new HolidayController(new HolidayCalendar(),catalog,new HolidayState(),s=>{},delayStartupTransition:true);
            input.LocalTime=new DateTime(2026,10,31,23,59,55);input.MonotonicSeconds=0;expired.Refresh(input);
            input.LocalTime=input.LocalTime.AddSeconds(5);input.MonotonicSeconds=5;expired.Refresh(input);
            Check(expired.EffectiveOutfit==null && !expired.TransitionRequested,"an expired holiday discards the startup transition");
        }
        static void RuntimeUnavailablePreservesOwnership()
        {
            var catalog=Catalog();var owned=new HolidayState();owned.Unlock("e-bao","halloween-v1");owned.ForCharacter("e-bao").PreferredOutfitId="halloween-v1";
            int writes=0,changes=0;var controller=new HolidayController(new HolidayCalendar(),catalog,owned,s=>writes++);
            var input=Context(new DateTime(2026,10,31),0);controller.Refresh(input);controller.Changed+=(sender,args)=>changes++;
            var outfit=controller.EffectiveOutfit;var greeting=controller.CreateGreetingContext(0);var pending=controller.TryBeginHover(0);
            Check(pending!=null && controller.MarkHoverFirstFrame(pending),"runtime failure test starts rendered playback");
            long revision=controller.Revision;int saved=writes;
            Check(!controller.ReportUnavailable(Catalog().Find("e-bao","halloween-v1")) && !controller.ReportUnavailable(null),"foreign same-version and null definitions cannot mark unavailable");
            Check(controller.EffectiveOutfit==outfit && outfit.Ready && changes==0 && controller.Revision==revision,"foreign report has no observable side effects");
            Check(controller.ReportUnavailable(outfit),"current catalog definition can report native decode rejection");
            Check(!outfit.Ready && controller.EffectiveOutfit==null && !controller.TransitionRequested,"runtime unavailable immediately falls back to original without transition");
            Check(controller.Revision==revision+1 && changes==1,"active runtime rejection updates revision and observers once");
            Check(pending.Cancelled && !controller.MarkHoverFirstFrame(pending) && !controller.CompleteHover(pending),"runtime rejection cancels outstanding playback ticket");
            Check(!controller.IsGreetingCurrent(greeting),"runtime rejection invalidates old outfit greeting");
            var actual=controller.CreateGreetingContext(0);Check(actual!=null && actual.HolidayId=="halloween" && actual.OutfitId==null && actual.OutfitName==null && !actual.IsOwned,"new greeting describes original appearance on actual holiday");
            Check(controller.WardrobeVisible && controller.OwnedOutfits.Count==1 && !controller.OwnedOutfits[0].Ready && owned.ForCharacter("e-bao").UnlockedOutfits.Contains(outfit.OutfitId),"unavailable picker retains disabled owned entry and discovery");
            Check(controller.PreferredOutfitId==outfit.OutfitId && writes==saved,"runtime unavailable does not persist or erase preference");
            Check(!controller.SelectOwnedOutfit(outfit.OutfitId),"unavailable owned outfit cannot be selected");
            revision=controller.Revision;int notifications=changes;
            Check(!controller.ReportUnavailable(outfit),"repeated native rejection is idempotent");
            for(int i=1;i<=3;i++){input.MonotonicSeconds=i;controller.Refresh(input);controller.LeaveHover();Check(controller.TryBeginHover(0)==null,"refresh does not retry failed outfit");}
            Check(controller.EffectiveOutfit==null && controller.Revision==revision && changes==notifications,"unavailable refresh has no event or revision retry loop");
            Check(catalog.Find("marfu","halloween-v1").Ready,"one rejection does not disable another character");
            var recovered=new HolidayController(new HolidayCalendar(),Catalog(),owned,s=>{});recovered.Refresh(input);Check(recovered.EffectiveOutfit!=null && recovered.EffectiveOutfit.Ready,"fresh catalog can recover native availability without losing ownership");
        }
        static void RuntimeUnavailableDoesNotChooseAnotherOutfit()
        {
            var primary=Catalog().Find("e-bao","halloween-v1");var alternate=new OutfitDefinition("e-bao","alternate-owned","halloween","another outfit","2",true,true,primary.Clips,null,primary.EasterEgg,null,"action");
            var catalog=new HolidayCatalog(new[]{primary,alternate});var state=new HolidayState();state.Unlock("e-bao",alternate.OutfitId);state.ForCharacter("e-bao").PreferredOutfitId=alternate.OutfitId;
            var c=new HolidayController(new HolidayCalendar(),catalog,state,s=>{});var input=Context(new DateTime(2026,10,31),0);c.Refresh(input);
            Check(c.EffectiveOutfit==primary,"active outfit temporarily overrides different owned preference");
            var foreignVersion=new OutfitDefinition(primary.CharacterId,primary.OutfitId,primary.HolidayId,primary.Name,"old",true,true,primary.Clips,null,primary.EasterEgg,null,"action");
            Check(!c.ReportUnavailable(foreignVersion) && primary.Ready,"stale definition version cannot invalidate current catalog instance");
            Check(c.ReportUnavailable(primary) && c.EffectiveOutfit==null,"failed active outfit immediately uses original even with valid alternate preference");
            c.Refresh(input);Check(c.EffectiveOutfit==null,"ordinary refresh cannot replace rejection fallback with automatic alternative");
            Check(c.SelectOwnedOutfit(alternate.OutfitId) && c.EffectiveOutfit==alternate,"explicit selection can leave original fallback for valid owned outfit");
            var pending=c.TryBeginHover(0);long revision=c.Revision;
            Check(!c.ReportUnavailable(primary) && c.EffectiveOutfit==alternate && c.Revision==revision && c.MarkHoverFirstFrame(pending),"duplicate earlier rejection does not interrupt different valid outfit");
        }
    }
}
