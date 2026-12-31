using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace Dafeiyu
{
    [DataContract]
    public sealed class ComputerUseSettings
    {
        [DataMember] public bool Enabled=true;
        [DataMember] public bool BackgroundInput=true;
        [DataMember] public bool ShowLaunchPreview=true;
        [DataMember] public bool AllowForeground=false;
        [DataMember] public Dictionary<string,bool> ApplicationGrants=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);

        [OnDeserializing] void BeforeDeserialize(StreamingContext context)
        {
            Enabled=true;BackgroundInput=true;ShowLaunchPreview=true;AllowForeground=false;
            ApplicationGrants=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        }

        public ComputerUseSettings Copy()
        {
            return new ComputerUseSettings{Enabled=Enabled,BackgroundInput=BackgroundInput,ShowLaunchPreview=ShowLaunchPreview,AllowForeground=AllowForeground,
                ApplicationGrants=new Dictionary<string,bool>(ApplicationGrants??new Dictionary<string,bool>(),StringComparer.OrdinalIgnoreCase)};
        }

        public void Normalize()
        {
            var clean=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
            if(ApplicationGrants!=null)foreach(var pair in ApplicationGrants)
            {
                var key=(pair.Key??"").Trim();
                if(key.Length==0||key.Length>2048||clean.Count>=64)continue;
                clean[key]=pair.Value;
            }
            ApplicationGrants=clean;
        }

        public bool TryGetGrant(string applicationId,out bool allowed)
        {
            allowed=false;
            return !String.IsNullOrWhiteSpace(applicationId)&&ApplicationGrants!=null&&ApplicationGrants.TryGetValue(applicationId.Trim(),out allowed);
        }

        public bool IsAllowed(string applicationId)
        {bool allowed;return TryGetGrant(applicationId,out allowed)&&allowed;}

        public bool IsDenied(string applicationId)
        {bool allowed;return TryGetGrant(applicationId,out allowed)&&!allowed;}

        public void SetGrant(string applicationId,bool allowed)
        {
            var key=(applicationId??"").Trim();
            if(key.Length==0||key.Length>2048)throw new ArgumentException("Invalid application permission.");
            if(ApplicationGrants==null)ApplicationGrants=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
            ApplicationGrants[key]=allowed;
            if(ApplicationGrants.Count>64)ApplicationGrants=ApplicationGrants.Take(64).ToDictionary(p=>p.Key,p=>p.Value,StringComparer.OrdinalIgnoreCase);
        }

        public void RemoveGrant(string applicationId)
        {
            if(ApplicationGrants!=null&&!String.IsNullOrWhiteSpace(applicationId))ApplicationGrants.Remove(applicationId.Trim());
        }
    }
}
