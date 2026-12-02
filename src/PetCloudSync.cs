using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Dafeiyu
{
    public sealed partial class PetWindow
    {
        CloudSyncService cloudSync;
        DispatcherTimer cloudSyncTimer;
        internal CloudSyncService CloudSync
        {
            get {
                return cloudSync??(cloudSync=new CloudSyncService(Store,Settings,
                    ()=>!closing&&!IsUpdating&&!GuideActive&&!CompanionBusinessBusy&&!DataMaintenance.IsMaintenanceActive&&(preferences==null||!preferences.HasUnsavedEdits),
                    key=> {var skin=Catalog.FindPicker(key);return skin!=null&&!skin.IsPlaceholder;},
                    PublishCloudSettingsAsync,prepare:settings=>PersonaProfiles.RefreshPortablePersona(settings,Skin.SystemPrompt,Skin.BuiltinCharacterId)));
            }
        }

        void StartCloudSync()
        {
            if(cloudSyncTimer!=null)return;
            cloudSyncTimer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(3)};
            cloudSyncTimer.Tick+=delegate{CloudSync.Tick();};
            cloudSyncTimer.Start();
            CloudSync.Tick();
        }

        void StopCloudSync()
        {
            if(cloudSyncTimer!=null)cloudSyncTimer.Stop();
            if(cloudSync!=null)cloudSync.Dispose();
        }

        Task PublishCloudSettingsAsync(Dictionary<string,string> fields,CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if(fields.ContainsKey("UiLanguage"))TextResources.ApplyLanguage(TextResources.PrepareLanguage(Settings.UiLanguage));
            if(fields.ContainsKey("ThemeMode"))ThemeManager.Apply(Settings.ThemeMode);
            string companion;
            if(fields.TryGetValue("SelectedCompanionKey",out companion)&&companion!=null){
                var skin=Catalog.FindPicker(companion);
                if(skin!=null&&!skin.IsPlaceholder)ActivateSkin(skin);
            }
            if(fields.ContainsKey("ChatArtworkOpacity"))RefreshChatArtworkOpacity();
            if(chat!=null)chat.RefreshAppearance();
            if(preferences!=null)preferences.RefreshState();
            return Task.FromResult(0);
        }
    }
}
