using System;
using System.Runtime.Serialization;

namespace Dafeiyu
{
    [DataContract]
    public sealed class ImageGenerationProvider
    {
        [DataMember] public string Id {get;set;}
        [DataMember] public string GroupId {get;set;}
        [DataMember] public string ModelDisplayName {get;set;}
        [DataMember] public string Name {get;set;}
        [DataMember] public ConnectionSettings Connection {get;set;}
        [DataMember] public int TimeoutSeconds {get;set;}
        [DataMember] public string Size {get;set;}
        [DataMember] public string Quality {get;set;}
        [DataMember] public bool AutoReferenceSupport {get;set;}
        [DataMember] public bool AutoReferenceLimit {get;set;}
        public static int DetectedLimit(string protocol,string model){
            if(protocol=="openai" && (model=="gpt-image-2.5-sunburst" || model=="gpt-image-2.5-sunburst-2026-09-08" || model=="gpt-image-2.5-flare" || model=="gpt-image-2"))return 16;
            if(protocol=="gemini" && model=="gemini-3.1-flash-image")return 14;
            return 0;
        }
        public static bool DetectedSupport(string protocol,string model){
            if(DetectedLimit(protocol,model)>0)return true;
            foreach(var preset in ImageServicePresets.All)if(preset.Protocol==protocol && preset.Model==model && preset.SupportsEdits)return true;
            return false;
        }
        [DataMember] public int ReferenceLimit {get;set;}
        [DataMember] public bool SupportsEdits {get;set;}
        [DataMember] public string Protocol {get;set;}
        public ImageGenerationProvider(){Defaults();}
        [OnDeserializing] void BeforeDeserialize(StreamingContext context){Defaults();}
        void Defaults(){Id=Guid.NewGuid().ToString("N");Name=TextResources.Get("imageGenerationProvider.defaults.name");Connection=new ConnectionSettings();TimeoutSeconds=300;ReferenceLimit=1;Size="";Quality="";Protocol="openai";}
        public void Normalize()
        {
            if(String.IsNullOrWhiteSpace(Id) || Id.Length>80)Id=Guid.NewGuid().ToString("N");
            Name=String.IsNullOrWhiteSpace(Name)?TextResources.Get("imageGenerationProvider.normalize.nameStringIsNullOrWhiteSpace"):Name.Trim();if(Name.Length>128)Name=Name.Substring(0,128);
            if(String.IsNullOrWhiteSpace(GroupId))GroupId=Id;
            Connection=Connection??new ConnectionSettings();Connection.Normalize();
            TimeoutSeconds=TimeoutSeconds<=0?300:Math.Min(3600,TimeoutSeconds);
            ReferenceLimit=Math.Max(0,Math.Min(16,ReferenceLimit));
            Size=(Size??"").Trim();Quality=(Quality??"").Trim();
            Protocol=String.IsNullOrWhiteSpace(Protocol)?"openai":Protocol.Trim().ToLowerInvariant();
            if(AutoReferenceSupport)SupportsEdits=DetectedSupport(Protocol,Connection.Model);
            if(AutoReferenceLimit)ReferenceLimit=Math.Max(1,DetectedLimit(Protocol,Connection.Model));
            if(Size.Length>64)Size="";if(Quality.Length>64)Quality="";
        }
        public ImageGenerationProvider Copy(){return new ImageGenerationProvider{Id=Id,GroupId=GroupId,ModelDisplayName=ModelDisplayName,Name=Name,Connection=(Connection??new ConnectionSettings()).Copy(),TimeoutSeconds=TimeoutSeconds,Size=Size,Quality=Quality,AutoReferenceSupport=AutoReferenceSupport,AutoReferenceLimit=AutoReferenceLimit,ReferenceLimit=ReferenceLimit,SupportsEdits=SupportsEdits,Protocol=Protocol};}
        public override string ToString(){return Name;}
    }
}
