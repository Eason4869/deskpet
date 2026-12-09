using Avalonia.Threading;
using Dafeiyu;

namespace DeskPet.Desktop;

internal sealed partial class DesktopController
{
    private CloudSyncService? cloudSync;
    private DispatcherTimer? cloudSyncTimer;
    internal CloudSyncService CloudSync => cloudSync ??= new CloudSyncService(store, Settings,
        () => !exiting && !GuideLocked && !HolidayBusinessBusy && !DataMaintenance.IsMaintenanceActive && settingsWindow?.HasUnsavedChanges!=true,
        key => Skins.Any(skin => skin.PickerKey == key && !skin.IsPlaceholder),
        PublishCloudSettingsAsync,prepare:settings=>PersonaProfiles.RefreshPortablePersona(settings,Skin.Prompt,Skin.OfficialCharacterId));

    private void StartCloudSync()
    {
        if(cloudSyncTimer!=null)return;
        cloudSyncTimer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(3) };
        cloudSyncTimer.Tick+=(_,_)=>CloudSync.Tick();
        cloudSyncTimer.Start();
        CloudSync.Tick();
    }

    private void StopCloudSync()
    {
        cloudSyncTimer?.Stop();
        cloudSync?.Dispose();
    }

    private async Task PublishCloudSettingsAsync(Dictionary<string,string> fields,CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if(fields.ContainsKey("UiLanguage"))TextResources.ApplyLanguage(TextResources.PrepareLanguage(Settings.UiLanguage));
        if(fields.ContainsKey("ThemeMode"))DesktopTheme.Apply(Settings.ThemeMode);
        if(fields.TryGetValue("SelectedCompanionKey",out var companion)&&Skins.FirstOrDefault(item=>item.PickerKey==companion&&!item.IsPlaceholder) is { } skin)
            await SelectSkinAsync(skin,CompanionSelectionOrigin.Settings,cancellation,animateDesktopSwitch:false);
        Notify();
    }
}
