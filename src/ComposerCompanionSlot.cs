using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dafeiyu
{
    internal sealed class ComposerCompanionSlot
    {
        readonly RowDefinition space;
        readonly Image image;
        string currentPath;
        internal ComposerCompanionSlot(Grid parent,UIElement foreground)
        {
            space=new RowDefinition{Height=new GridLength(0)};parent.RowDefinitions.Add(space);parent.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Grid.SetRow(foreground,1);
            image=new Image{Name="ComposerPluginCompanion",Width=58,Height=66,Margin=new Thickness(0,0,18,0),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,IsHitTestVisible=false,Focusable=false,Visibility=Visibility.Collapsed};
            RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);Grid.SetRowSpan(image,2);Panel.SetZIndex(image,-1);parent.Children.Add(image);
        }
        internal void Show(string path)
        {
            if(currentPath!=path){image.Source=null;currentPath=path;if(path!=null){var bitmap=new BitmapImage();using(var input=File.OpenRead(path)){bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=input;bitmap.EndInit();bitmap.Freeze();}image.Source=bitmap;}}
            image.Visibility=path==null?Visibility.Collapsed:Visibility.Visible;space.Height=new GridLength(path==null?0:39);
        }
        internal static FrameworkElement Preview(string path)
        {
            var grid=new Grid{Margin=new Thickness(16)};var copy=new StackPanel();copy.Children.Add(Ui.Text(TextResources.Get("plugins.preview.placeholder"),13,Ui.Muted));copy.Children.Add(new TextBlock{Text="＋",FontSize=20,Margin=new Thickness(0,20,0,0),Foreground=Ui.Muted});
            var foreground=new Border{Background=ThemeManager.Surface,BorderBrush=Ui.Line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(18),Padding=new Thickness(16),Child=copy};grid.Children.Add(foreground);new ComposerCompanionSlot(grid,foreground).Show(path);return new Border{Background=ThemeManager.SelectedSurface,CornerRadius=new CornerRadius(14),Child=grid,Margin=new Thickness(0,14,0,14)};
        }
    }
}
