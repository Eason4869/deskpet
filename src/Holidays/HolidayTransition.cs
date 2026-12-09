using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
namespace Dafeiyu
{
    public sealed class HolidayCloud
    {
        public double X {get;internal set;} public double Y {get;internal set;}
        public double RadiusX {get;internal set;} public double RadiusY {get;internal set;} public double Opacity {get;internal set;}
    }
    public sealed class HolidayTransition
    {
        struct Puff
        {
            internal readonly double X,Y,DriftX,DriftY,RadiusX,RadiusY,Delay,Opacity;
            internal Puff(double x,double y,double driftX,double driftY,double radiusX,double radiusY,double delay,double opacity)
            {X=x;Y=y;DriftX=driftX;DriftY=driftY;RadiusX=radiusX;RadiusY=radiusY;Delay=delay;Opacity=opacity;}
        }
        // Normalized to the pet surface, with room to fade before reaching its edges.
        static readonly Puff[] puffs={
            new Puff(.45,.51,-.20,-.07,.22,.18,0,.70),
            new Puff(.57,.52,.19,-.09,.22,.17,.02,.68),
            new Puff(.50,.56,.04,.09,.225,.21,.035,.56),
            new Puff(.51,.45,.02,-.22,.16,.17,.06,.56),
            new Puff(.49,.64,-.16,.13,.19,.15,.07,.62),
            new Puff(.56,.65,.19,.13,.195,.145,.11,.61),
            new Puff(.46,.737,-.08,.084,.17,.145,.13,.52),
            new Puff(.45,.59,-.25,.03,.14,.11,.15,.44),
            new Puff(.58,.59,.23,.02,.14,.11,.17,.46),
            new Puff(.432,.238,-.142,-.020,.184,.178,.035,.72),
            new Puff(.56,.27,.155,-.075,.19,.174,.065,.70),
            new Puff(.431,.912,-.15,.008,.169,.066,.075,.78),
            new Puff(.585,.919,.16,.006,.171,.066,.105,.76)
        };
        internal const double Duration=.8;
        double elapsed;bool committed;
        public bool IsManual {get;private set;}
        public string TargetOutfitId {get;private set;} public bool Active {get;private set;} public bool CommitPending {get;private set;}
        public double Progress {get{return Math.Min(1,elapsed/Duration);}}
        public double Opacity {get{return Active?OpacityAt(elapsed):0;}}
        public IList<HolidayCloud> Clouds {get{return CloudsAt(Active?elapsed:0);}}

        static double OpacityAt(double seconds)
        {return Ease(seconds/.22)*Ease((Duration-seconds)/.38);}

        internal static IList<HolidayCloud> CloudsAt(double seconds)
        {
            var clouds=new List<HolidayCloud>(puffs.Length);
            double opacity=OpacityAt(seconds),position=Math.Min(1,seconds/Duration);
            if(opacity>0)foreach(var puff in puffs) {
                if(position<=puff.Delay)continue;
                double age=(position-puff.Delay)/(1-puff.Delay);
                double drift=age*age,size=1-.26*(1-age)*(1-age);
                clouds.Add(new HolidayCloud {
                    X=puff.X+puff.DriftX*drift,Y=puff.Y+puff.DriftY*drift,
                    RadiusX=puff.RadiusX*size,RadiusY=puff.RadiusY*size,
                    Opacity=puff.Opacity*opacity*Ease(age/.22)
                });
            }
            return new ReadOnlyCollection<HolidayCloud>(clouds);
        }
        internal static double Ease(double value)
        {
            double t=Math.Max(0,Math.Min(1,value));
            return t*t*(3-2*t);
        }
        public void Start(string targetOutfitId,bool manual=false){IsManual=manual;TargetOutfitId=targetOutfitId;elapsed=0;committed=false;CommitPending=false;Active=true;}
        public void Advance(double deltaSeconds)
        {if(!Active || Double.IsNaN(deltaSeconds) || Double.IsInfinity(deltaSeconds) || deltaSeconds<=0)return;elapsed+=deltaSeconds;if(elapsed>=.35 && !committed){committed=true;CommitPending=true;}if(elapsed>=Duration){elapsed=Duration;Active=false;}}
        public bool TakeCommit(){if(!CommitPending)return false;CommitPending=false;return true;}
        public void FinishImmediately(){if(Active && !committed){committed=true;CommitPending=true;}elapsed=Duration;Active=false;}
    }
}
