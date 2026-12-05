using Avalonia;
using Avalonia.Controls;
using Dafeiyu;

namespace DeskPet.Desktop;

internal sealed class AboutWindow : Window
{
    public AboutWindow(DesktopController owner)
    {
        LocalizedUi.Set(this, "Title", () => TextResources.Get("aboutWindow.aboutWindow.title"));
        Width = 570;
        Height = 490;

        var cache=LocalizedUi.Button(()=>(TextResources.Get("cache.title")),()=>{_ = new CacheMaintenanceWindow(owner.DataDirectory).ShowDialog(this);});cache.Name="ClearCache";

        var version = LocalizedUi.Text(
            () => TextResources.Format("aboutWindow.aboutWindow.template", ReleaseInfo.DisplayVersion), 24);
        version.Margin = new Thickness(0, 0, 32, 0);
        var content = new Border
        {
            Padding = new Thickness(24),
            Child = Ui.Column(version, Ui.Row(cache,
                LocalizedUi.Button(() => TextResources.Get("common.close"), Close)))
        };
        DialogUi.Apply(this, content);
    }
}
