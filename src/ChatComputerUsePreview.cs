using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dafeiyu
{
    internal sealed partial class ChatMessageView
    {
        readonly ContentControl computerUsePreviewHost=new ContentControl{Name="ComputerUsePreviewHost",HorizontalContentAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(0,4,0,8)};

        void InitializeComputerUsePreview(StackPanel panel)
        {
            if(user)return;
            panel.Children.Add(computerUsePreviewHost);
            Action changed=delegate{RefreshComputerUsePreview();};
            ComputerUsePreview.Changed+=changed;
            Unloaded+=delegate{ComputerUsePreview.Changed-=changed;};
            RefreshComputerUsePreview();
        }

        void RefreshComputerUsePreview()
        {
            if(user||computerUsePreviewHost==null)return;
            var snapshot=ComputerUsePreview.Current;
            if(snapshot==null){computerUsePreviewHost.Content=null;return;}
            try
            {
                int width,height;bool limited;
                var bitmap=ChatImagePreview.DecodeImage(snapshot.Bytes,960,out width,out height,out limited);
                var image=new Image{Source=bitmap,Stretch=Stretch.Uniform,MaxHeight=320,Margin=new Thickness(10,8,10,8)};
                var title=LocalizedUi.Text(()=>TextResources.Get("computerUse.title"),12,Ui.Muted);title.Margin=new Thickness(12,8,12,0);
                var status=Ui.Text(width+" × "+height+(limited?TextResources.Get("chatImagePreview.setImage.statusWidthHeight"):""),10,Ui.Muted);status.Margin=new Thickness(12,0,12,8);
                var body=new StackPanel();body.Children.Add(title);body.Children.Add(image);body.Children.Add(status);
                var card=new Border{Name="ComputerUsePreview",Child=body,Background=ThemeManager.Surface,BorderBrush=Ui.Brush("#B9D7FF"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12)};
                computerUsePreviewHost.Content=card;
            }
            catch{computerUsePreviewHost.Content=null;}
        }
    }
}
