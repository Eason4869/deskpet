using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Dafeiyu
{
    internal sealed class ComputerUsePreviewLayer : Canvas
    {
        readonly Window host;
        readonly Border card;
        readonly Image image;
        readonly TextBlock status;
        Point dragOffset;
        double dragStartLeft,dragStartTop;
        bool dragging;

        ComputerUsePreviewLayer(Window owner)
        {
            host=owner;Name="ComputerUsePreviewLayer";Background=null;HorizontalAlignment=HorizontalAlignment.Stretch;VerticalAlignment=VerticalAlignment.Stretch;
            card=new Border{Name="ComputerUsePreview",Width=360,Height=210,CornerRadius=new CornerRadius(12),Background=ThemeManager.Surface,BorderBrush=Ui.Brush("#B9D7FF"),BorderThickness=new Thickness(1),Effect=new DropShadowEffect{BlurRadius=18,ShadowDepth=2,Opacity=.14,Color=Colors.Black},IsHitTestVisible=true};
            var body=new Grid();body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});body.RowDefinitions.Add(new RowDefinition());body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var header=new Grid{Margin=new Thickness(10,7,7,4)};header.ColumnDefinitions.Add(new ColumnDefinition());header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var title=LocalizedUi.Text(()=>TextResources.Get("computerUse.title"),11,Ui.Muted);title.VerticalAlignment=VerticalAlignment.Center;header.Children.Add(title);
            var close=Ui.Button("×",false);close.Name="CloseComputerUsePreview";close.Width=24;close.Height=24;close.Padding=new Thickness(0);close.Click+=delegate{ComputerUsePreview.Clear();};Grid.SetColumn(close,1);header.Children.Add(close);
            Grid.SetRow(header,0);body.Children.Add(header);
            image=new Image{Stretch=Stretch.Uniform,Margin=new Thickness(8,0,8,0),IsHitTestVisible=false};Grid.SetRow(image,1);body.Children.Add(image);
            status=Ui.Text("",9,Ui.Muted);status.Margin=new Thickness(10,2,10,7);Grid.SetRow(status,2);body.Children.Add(status);
            card.Child=body;
            card.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){dragging=true;dragOffset=e.GetPosition(this);dragStartLeft=GetLeft(card);dragStartTop=GetTop(card);card.CaptureMouse();e.Handled=true;};
            card.MouseMove+=delegate(object sender,MouseEventArgs e){if(!dragging)return;var point=e.GetPosition(this);MoveTo(new Vector(dragStartLeft+point.X-dragOffset.X,dragStartTop+point.Y-dragOffset.Y));};
            card.MouseLeftButtonUp+=delegate{dragging=false;card.ReleaseMouseCapture();};
            Children.Add(card);SetLeft(card,18);SetTop(card,56);
            SizeChanged+=delegate{ClampCard();};
            ComputerUsePreview.Changed+=Refresh;
            host.Closed+=delegate{ComputerUsePreview.Changed-=Refresh;};
            Refresh();
        }

        internal static ComputerUsePreviewLayer Attach(Panel owner,Window host)
        {
            var layer=new ComputerUsePreviewLayer(host);
            owner.Children.Add(layer);
            return layer;
        }

        void MoveTo(Vector point){SetLeft(card,point.X);SetTop(card,point.Y);ClampCard();}
        void ClampCard()
        {
            double maxX=Math.Max(0,ActualWidth-card.Width),maxY=Math.Max(0,ActualHeight-card.Height);
            SetLeft(card,Math.Max(0,Math.Min(maxX,GetLeft(card))));
            SetTop(card,Math.Max(0,Math.Min(maxY,GetTop(card))));
        }

        void Refresh()
        {
            if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(Refresh));return;}
            var snapshot=ComputerUsePreview.Current;
            if(snapshot==null){card.Visibility=Visibility.Collapsed;return;}
            try
            {
                int width,height;bool limited;
                image.Source=ChatImagePreview.DecodeImage(snapshot.Bytes,720,out width,out height,out limited);
                status.Text=width+" × "+height+(limited?TextResources.Get("chatImagePreview.setImage.statusWidthHeight"):"");
                card.Visibility=Visibility.Visible;ClampCard();
            }
            catch{card.Visibility=Visibility.Collapsed;}
        }
    }
}
