using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dafeiyu
{
    internal static class AppCardHeader
    {
        static BitmapSource LoadLogo(string resource)
        {
            using (var stream = typeof(AppCardHeader).Assembly.GetManifestResourceStream(resource))
            {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                return decoder.Frames.OrderByDescending(frame => frame.PixelWidth).First();
            }
        }

        internal static FrameworkElement GitHub(System.Func<string> description = null)
        {
            var image = UiIcons.Image("github", ThemeManager.Brush("#181818", "#FFFFFF"));
            image.Width = image.Height = 26;
            return Create("GitHub", () => "GitHub", description ?? (() => TextResources.Get("gitHubApp.description")), image);
        }

        internal static FrameworkElement Gmail(System.Func<string> description = null)
        {
            var image = new Image { Source = LoadLogo("Dafeiyu.GmailAppLogo"), Width = 22, Height = 22 };
            return Create("Gmail", () => "Gmail", description ?? (() => TextResources.Get("apps.gmail.descriptionWithSend")), image);
        }

        internal static FrameworkElement PersonalMail(string appId, System.Func<string> title, PersonalMailProvider provider)
        {
            // QQ Mail's 96 px favicon is linked at https://mail.qq.com/.
            // The NetEase image is the 48 px PNG served at https://mail.163.com/favicon.ico.
            string resource = provider == PersonalMailProvider.QQ ? "Dafeiyu.QQMailAppLogo" : "Dafeiyu.NetEaseMailAppLogo";
            var icon = new Image { Source = LoadLogo(resource), Width = 24, Height = 24, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            return Create(appId, title, () => TextResources.Get("apps.personalMail.description"), icon);
        }

        static FrameworkElement Create(string appId, System.Func<string> title, System.Func<string> description, FrameworkElement icon)
        {
            var row = new DockPanel();
            var frame = new Border { Name = appId + "AppLogo", Width = 36, Height = 36, CornerRadius = new CornerRadius(9),
                Background = ThemeManager.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
                Child = icon, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 10, 0),
                IsHitTestVisible = false };
            DockPanel.SetDock(frame, Dock.Left);
            row.Children.Add(frame);
            var labels = new StackPanel();
            var heading = LocalizedUi.Text(title, 15, Ui.PageInk);
            heading.FontWeight = FontWeights.SemiBold;
            labels.Children.Add(heading);
            labels.Children.Add(LocalizedUi.Text(description, 12, Ui.Muted));
            row.Children.Add(labels);
            return row;
        }
    }
}
