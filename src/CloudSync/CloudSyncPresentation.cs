using System;
using System.Globalization;
using System.Linq;

namespace Dafeiyu
{
    internal static class CloudSyncPresentation
    {
        internal static string SetupHelp(string id){
            switch(id){
                case "nextcloud":return TextResources.Format("cloudSync.help.nextcloud","https://cloud.example.com/remote.php/dav/files/alex/");
                case "nutstore":return TextResources.Get("cloudSync.help.nutstore");
                case "s3":return TextResources.Format("cloudSync.help.s3","deskpet-sync", "us-east-1");
                case "r2":return TextResources.Format("cloudSync.help.r2","https://<account-id>.r2.cloudflarestorage.com", "deskpet-sync");
                default:return TextResources.Format("cloudSync.help.webdav","https://dav.example.com/files/");
            }
        }
        internal static readonly string[] Providers={"nextcloud","nutstore","webdav","s3","r2"};
        internal static string Provider(string provider)
        {
            switch(provider){
                case "nextcloud":return "Nextcloud";
                case "nutstore":return TextResources.Get("cloudSync.nutstore");
                case "s3":return "AWS S3";
                case "r2":return "Cloudflare R2";
                default:return "WebDAV";
            }
        }

        internal static string Status(string code)
        {
            switch(code){
                case "unconfigured":return TextResources.Get("cloudSync.disabled");
                case "waiting":return TextResources.Get("cloudSync.waiting");
                case "paused":return TextResources.Get("cloudSync.paused");
                case "syncing":return TextResources.Get("cloudSync.syncing");
                case "synced":return TextResources.Get("cloudSync.synced");
                case "conflict":return TextResources.Get("cloudSync.conflicts");
                case "pending":return TextResources.Get("cloudSync.pending");
                case "auth":return TextResources.Get("cloudSync.auth");
                case "etag":return TextResources.Get("cloudSync.etag");
                case "offline":return TextResources.Get("cloudSync.offline");
                case "locked":return TextResources.Get("cloudSync.locked");
                case "retry":return TextResources.Get("cloudSync.retry");
                case "changed":return TextResources.Get("cloudSync.changed");
                case "format":case "workspace":case "missing":return TextResources.Get("cloudSync.remoteProblem");
                case "configuration":return TextResources.Get("cloudSync.invalid");
                case "redirect":return TextResources.Get("cloudSync.redirect");
                default:return TextResources.Get("cloudSync.failed");
            }
        }

        internal static string Status(CloudSyncService service)
        {
            var profile=service.Active;
            string value=Status(service.Status);
            if(profile!=null)value=Provider(profile.Provider)+" · "+value;
            if(service.LastSuccess.HasValue)
                value+=Environment.NewLine+TextResources.Format("cloudSync.lastSuccess",service.LastSuccess.Value.ToString("g",CultureInfo.CurrentCulture));
            return value;
        }

        internal static string Preview(CloudSyncPreview preview)
        {return preview.Remote==null?TextResources.Get("cloudSync.create"):TextResources.Format("cloudSync.differences",preview.Differences);}

        internal static string PreviewDetails(CloudSyncPreview preview)
        {
            if(preview.Remote==null)return "";
            return String.Join(Environment.NewLine,preview.Local.Keys.Concat(preview.Remote.Fields.Keys).Distinct(StringComparer.Ordinal)
                .Where(key=>CloudSettingsProjection.Get(preview.Local,key)!=CloudSettingsProjection.Get(preview.Remote.Fields,key))
                .OrderBy(key=>key,StringComparer.Ordinal).Select(key=>Field(key)+" · "+
                    Value(key,CloudSettingsProjection.Get(preview.Local,key))+" → "+Value(key,CloudSettingsProjection.Get(preview.Remote.Fields,key))));
        }

        internal static string Value(string key,string value)
        {
            if(value==null)return TextResources.Get("cloudSync.unset");
            if(key=="TextModel"&&value.Length>65)value=value.Substring(65);
            return value.Length<=160?value:value.Substring(0,160)+"…";
        }

        internal static string Field(string key)
        {
            switch(key){
                case "ThemeMode":return TextResources.Get("cloudSync.theme");
                case "UiLanguage":return TextResources.Get("cloudSync.language");
                case "SelectedCompanionKey":return TextResources.Get("cloudSync.companion");
                case "TextModel":return TextResources.Get("cloudSync.model");
            }
            var parts=key.Split('/');
            if(parts[0]=="persona")return TextResources.Get("cloudSync.persona")+" · "+parts[1];
            if(parts[0]=="voice")return TextResources.Get("cloudSync.voice")+" · "+parts[1]+" · "+parts[2];
            return key;
        }
    }
}
