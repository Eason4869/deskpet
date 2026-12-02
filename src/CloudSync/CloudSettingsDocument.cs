using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace Dafeiyu
{
    [DataContract]
    internal sealed class CloudSettingsDocument
    {
        internal const int MaximumBytes = 512 * 1024;
        internal const int MaximumFields = 768;
        [DataMember(Name="schemaVersion", IsRequired=true)] public int Version = 1;
        [DataMember(Name="workspaceId", IsRequired=true)] public string Workspace;
        [DataMember(Name="fields", IsRequired=true)] public Dictionary<string,string> Fields;
        [DataMember(Name="device", EmitDefaultValue=false)] public string Device;

        internal static CloudSettingsDocument Read(byte[] data)
        {
            if(data==null||data.Length>MaximumBytes)throw new CloudSyncException("format");
            var document=CloudSyncJson.Read<CloudSettingsDocument>(data);
            Guid id;
            if(document.Version!=1 || !Guid.TryParseExact(document.Workspace,"N",out id) || document.Fields==null ||
                document.Fields.Count>MaximumFields || document.Fields.Any(pair=>!CloudSettingsProjection.Valid(pair.Key,pair.Value)))
                throw new CloudSyncException("format");
            return document;
        }
    }

    internal static class CloudSyncJson
    {
        const int LocalMaximumBytes=8*1024*1024;
        static DataContractJsonSerializer Serializer(Type type)
        {
            return new DataContractJsonSerializer(type,new DataContractJsonSerializerSettings{UseSimpleDictionaryFormat=true,MaxItemsInObjectGraph=32768});
        }

        internal static T Read<T>(byte[] bytes)
        {
            if(bytes==null || bytes.Length>LocalMaximumBytes)throw new CloudSyncException("format");
            try {
                using(var stream=new MemoryStream(bytes,false)) {
                    var value=(T)Serializer(typeof(T)).ReadObject(stream);
                    if(Object.ReferenceEquals(value,null))throw new CloudSyncException("format");
                    return value;
                }
            } catch(SerializationException){throw new CloudSyncException("format");}
            catch(System.Xml.XmlException){throw new CloudSyncException("format");}
            catch(ArgumentException){throw new CloudSyncException("format");}
        }

        internal static byte[] Write<T>(T value)
        {
            using(var stream=new MemoryStream()){
                Serializer(typeof(T)).WriteObject(stream,value);
                if(stream.Length>LocalMaximumBytes)throw new CloudSyncException("format");
                return stream.ToArray();
            }
        }

        internal static void Save<T>(string file,T value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temporary=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                byte[] bytes=Write(value);
                using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    stream.Write(bytes,0,bytes.Length);
                    stream.Flush(true);
                }
                AtomicFile.Commit(temporary,file);
            } finally { if(File.Exists(temporary))File.Delete(temporary); }
        }

        internal static T Load<T>(string path) where T:new()
        {
            if(!File.Exists(path))return new T();
            if(new FileInfo(path).Length>LocalMaximumBytes)throw new CloudSyncException("format");
            return Read<T>(File.ReadAllBytes(path));
        }

        internal static string Hash(string value)
        {
            using(var sha=SHA256.Create())return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(value)));
        }
        internal static string Hex(byte[] bytes) { return BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant(); }
    }

    internal static class CloudSettingsProjection
    {
        static readonly Dictionary<string,PropertyInfo> Properties = new[]{
            "ThemeMode","UiLanguage","ThemeTransitionEffect","CompanionTransitionEffect",
            "NotificationSoundsEnabled","ChatArtworkOpacity","SendOnEnter","PlainTextEditor",
            "ShowPredictedMessages","ShowContextUsage","FollowUpBehavior"
        }.ToDictionary(name=>name,name=>typeof(PetSettings).GetProperty(name),StringComparer.Ordinal);

        internal static Dictionary<string,string> Capture(PetSettings settings)
        {
            var fields=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var property in Properties) {
                var value=Convert.ToString(property.Value.GetValue(settings,null),CultureInfo.InvariantCulture);
                fields[property.Key]=property.Value.PropertyType==typeof(bool)?value.ToLowerInvariant():value;
            }
            if(IsOfficial(settings.SelectedCompanionKey))fields["SelectedCompanionKey"]=settings.SelectedCompanionKey;
            foreach(var item in settings.PersonaOverrides??new Dictionary<string,string>()){
                string key="persona/"+item.Key;
                if(Valid(key,item.Value))fields[key]=item.Value;
            }
            foreach(var item in settings.VoiceProfiles??new Dictionary<string,PersonaVoiceProfile>()){
                if(item.Value==null)continue;
                CaptureVoices(fields,item.Key,"speech",item.Value.Speech);
                CaptureVoices(fields,item.Key,"live",item.Value.Live);
            }
            var provider=settings.TextProviders==null?null:settings.TextProviders.Find(p=>p.Id==settings.ActiveTextProviderId);
            string service=Fingerprint(provider);
            if(service!=null && !String.IsNullOrEmpty(provider.Connection.Model) && provider.Connection.Model.Length<=256)
                fields["TextModel"]=service+":"+provider.Connection.Model;
            return fields;
        }

        static void CaptureVoices(Dictionary<string,string> fields,string companion,string type,Dictionary<string,string> voices)
        {
            if(voices==null)return;
            foreach(var voice in voices) {
                string key="voice/"+companion+"/"+type+"/"+EncodeSegment(voice.Key);
                if(Valid(key,voice.Value))fields[key]=voice.Value;
            }
        }

        static string EncodeSegment(string value) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).Replace('/','_'); }
        static string DecodeSegment(string value) { return Encoding.UTF8.GetString(Convert.FromBase64String(value.Replace('_','/'))); }
        static bool IsOfficial(string key)
        {return !String.IsNullOrEmpty(key)&&key.StartsWith("official:",StringComparison.Ordinal)&&OfficialCompanionIdentity.NormalizePickerKey(key)==key;}
        static bool CompanionId(string value)
        {return !String.IsNullOrEmpty(value)&&value.Length<=80&&value.All(c=>c>='a'&&c<='z'||c>='0'&&c<='9'||c=='-'||c=='_');}
        static string Fingerprint(TextProviderSettings provider)
        {
            var connection=provider==null?null:provider.Connection;
            Uri address;
            if(connection==null || connection.Protocol=="codex-oauth" || !Uri.TryCreate(connection.BaseUrl,UriKind.Absolute,out address))return null;
            return CloudSyncJson.Hash((connection.Protocol=="auto"?"openai":connection.Protocol)+"|"+address.AbsoluteUri.TrimEnd('/'));
        }

        internal static bool Valid(string key,string value)
        {
            if(String.IsNullOrEmpty(key)||key.Length>300)return false;
            PropertyInfo property;
            if(Properties.TryGetValue(key,out property)){
                if(value==null)return false;
                if(property.PropertyType==typeof(bool))return value=="true"||value=="false";
                if(property.PropertyType==typeof(int)){int n;return Int32.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out n)&&n<=100;}
                if(key=="ThemeMode")return ThemeColors.Normalize(value)==value;
                if(key=="UiLanguage")return UiLanguages.Normalize(value)==value;
                if(key=="ThemeTransitionEffect")return ThemeTransitionMotion.Normalize(value)==value;
                if(key=="CompanionTransitionEffect")return CompanionTransitionMotion.Normalize(value)==value;
                if(key=="FollowUpBehavior")return value=="queue"||value=="steer";
                return value.Length<=512;
            }
            if(key=="SelectedCompanionKey")return value==null||IsOfficial(value);
            if(key=="TextModel")return value==null||value.Length>65&&value.Length<=321&&value[64]==':'&&value.Take(64).All(c=>c>='0'&&c<='9'||c>='a'&&c<='f');
            var parts=key.Split('/');
            if(parts.Length==2&&parts[0]=="persona")return CompanionId(parts[1])&&(value==null||value.Length<=8000);
            if(parts.Length!=4||parts[0]!="voice"||!CompanionId(parts[1])||parts[2]!="speech"&&parts[2]!="live"||value!=null&&value.Length>512)return false;
            try {
                string voice=DecodeSegment(parts[3]);
                return !String.IsNullOrWhiteSpace(voice)&&voice.Length<=128&&EncodeSegment(voice)==parts[3];
            } catch(FormatException){return false;}
        }

        internal static bool Apply(PetSettings settings,string key,string value,Func<string,bool> companionAvailable)
        {
            if(!Valid(key,value))return false;
            PropertyInfo property;
            if(Properties.TryGetValue(key,out property)){
                property.SetValue(settings,Convert.ChangeType(value,property.PropertyType,CultureInfo.InvariantCulture),null);
                return true;
            }
            if(key=="SelectedCompanionKey"){
                if(value==null)return false;
                if(!companionAvailable(value))return false;
                settings.SelectedCompanionKey=value;
                return true;
            }
            if(key=="TextModel"){
                if(value==null)return false;
                var candidates=(settings.TextProviders??new List<TextProviderSettings>()).Where(p=>Fingerprint(p)==value.Substring(0,64)).ToArray();
                string model=value.Substring(65);
                var selected=candidates.FirstOrDefault(p=>p.Id==settings.ActiveTextProviderId)??(candidates.Length==1?candidates[0]:null);
                return selected!=null&&selected.Models!=null&&selected.Models.Contains(model)&&settings.SelectTextModel(selected.Id,model);
            }
            var parts=key.Split('/');
            if(parts[0]=="persona"){
                if(value==null)settings.PersonaOverrides.Remove(parts[1]);else settings.PersonaOverrides[parts[1]]=value;
                return true;
            }
            PersonaVoiceProfile profile;
            if(!settings.VoiceProfiles.TryGetValue(parts[1],out profile)){
                if(value==null)return true;
                profile=new PersonaVoiceProfile();
                settings.VoiceProfiles.Add(parts[1],profile);
            }
            var entries=parts[2]=="speech"?profile.Speech:profile.Live;
            string name=DecodeSegment(parts[3]);
            if(value==null)entries.Remove(name);else entries[name]=value;
            return true;
        }

        internal static string Get(Dictionary<string,string> fields,string key)
        {string value;return fields.TryGetValue(key,out value)?value:null;}

        internal static bool TouchesPersona(Dictionary<string,string> fields,string companion)
        {
            return fields.Keys.Any(key=>key=="TextModel"||key=="persona/"+companion||key.StartsWith("voice/"+companion+"/",StringComparison.Ordinal));
        }
    }

    [DataContract]
    internal sealed class CloudSyncConflict
    {
        [DataMember] public string Key;
        [DataMember] public string Local;
        [DataMember] public string Remote;
    }

    internal sealed class CloudMergeResult
    {
        internal readonly Dictionary<string,string> Remote;
        internal readonly Dictionary<string,string> LocalChanges=new Dictionary<string,string>(StringComparer.Ordinal);
        internal readonly Dictionary<string,string> Baseline;
        internal readonly List<CloudSyncConflict> Conflicts=new List<CloudSyncConflict>();

        internal CloudMergeResult(Dictionary<string,string> remote,Dictionary<string,string> baseline)
        { Remote=new Dictionary<string,string>(remote,StringComparer.Ordinal);Baseline=new Dictionary<string,string>(baseline,StringComparer.Ordinal); }
    }

    internal static class CloudSettingsMerge
    {
        internal static CloudMergeResult Merge(Dictionary<string,string> baseline,Dictionary<string,string> local,Dictionary<string,string> remote)
        {
            var result=new CloudMergeResult(remote,baseline);
            foreach(string key in baseline.Keys.Concat(local.Keys).Concat(remote.Keys).Distinct(StringComparer.Ordinal)){
                string before=CloudSettingsProjection.Get(baseline,key);
                string here=CloudSettingsProjection.Get(local,key);
                string there;
                if(!remote.TryGetValue(key,out there))there=before;
                if(here!=there&&before!=here&&before!=there){
                    result.Conflicts.Add(new CloudSyncConflict{Key=key,Local=here,Remote=there});
                    continue;
                }
                string selected=here==before?there:here;
                if(selected!=here)result.LocalChanges[key]=selected;
                if(selected!=null||remote.ContainsKey(key)||before!=null)result.Remote[key]=selected;
                if(selected==null)result.Baseline.Remove(key);else result.Baseline[key]=selected;
            }
            return result;
        }
    }

    internal sealed class CloudSyncException : IOException
    {
        internal readonly string Code;
        internal readonly TimeSpan? RetryAfter;
        internal CloudSyncException(string code,TimeSpan? retryAfter=null):base(code){Code=code;RetryAfter=retryAfter;}
    }
}
