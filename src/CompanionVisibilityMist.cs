using System;
using System.Collections.Generic;

namespace Dafeiyu
{
    internal sealed class CompanionVisibilityMist
    {
        const double FadeStart=.16, FadeEnd=.55, DenseMist=.24, DispersalStart=.42;
        double elapsed, fadeStart, initialOpacity;
        bool targetVisible=true, gathering;
        internal bool Active {get;private set;}
        internal double SpriteOpacity {get;private set;}
        internal CompanionVisibilityMist(){Reset(true);}
        internal IList<HolidayCloud> Clouds {get{return HolidayTransition.CloudsAt(Active?elapsed:0);}}

        internal void Reset(bool visible)
        {
            Active=false;
            gathering=false;
            targetVisible=visible;
            SpriteOpacity=visible?1:0;
        }

        internal void Retarget(bool visible)
        {
            if(targetVisible==visible)return;
            targetVisible=visible;
            initialOpacity=SpriteOpacity;
            if(!Active)elapsed=0;
            // During a late reversal, gather the remaining mist before fading
            // the sprite again. Keep the currently painted frame intact.
            gathering=initialOpacity!=(visible?1:0) && (gathering || elapsed>DispersalStart);
            fadeStart=gathering?DenseMist:Math.Min(FadeEnd,Math.Max(FadeStart,elapsed));
            Active=true;
        }

        internal void Advance(double delta)
        {
            if(!Active || delta<=0 || Double.IsNaN(delta) || Double.IsInfinity(delta))return;
            if(gathering)
            {
                double gatherTime=elapsed-DenseMist;
                if(delta<gatherTime){elapsed-=delta;return;}
                elapsed=DenseMist;
                delta-=gatherTime;
                gathering=false;
            }
            elapsed+=delta;
            if(elapsed>=HolidayTransition.Duration){Reset(targetVisible);return;}
            double target=targetVisible?1:0;
            double progress=fadeStart<FadeEnd?HolidayTransition.Ease((elapsed-fadeStart)/(FadeEnd-fadeStart)):1;
            SpriteOpacity=initialOpacity+(target-initialOpacity)*progress;
        }
    }
}
