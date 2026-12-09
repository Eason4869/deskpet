using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Dafeiyu
{
    public sealed class GreetingBubbleWindow : Window
    {
        readonly PetWindow pet;
        readonly TextBlock name,message;
        readonly Button talk,secondaryNotice;
        readonly Grid root=new Grid();
        readonly Path outline;
        double tailCenter=double.NaN;
        string eventId;
        Action openNotice,openSecondaryNotice;
        readonly DispatcherTimer lifetime;
        public GreetingBubbleWindow(PetWindow companion) : this(companion,false){}
        internal GreetingBubbleWindow(PetWindow companion,bool isNotice)
        {
            pet=companion;LocalizedUi.Set(this,"Title",()=>(TextResources.Get("greetingBubbleWindow.greetingBubbleWindow.title")));Icon=Ui.ApplicationIcon();Width=320;Height=isNotice?206:166;
            AllowsTransparency=true;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
            ShowInTaskbar=false;ShowActivated=false;Topmost=pet.Settings.Topmost;Background=Brushes.Transparent;
            FontFamily=new FontFamily("Microsoft YaHei UI");Foreground=Ui.Ink;
            UseLayoutRounding=true;root.RowDefinitions.Add(new RowDefinition());root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(BubblePlacement.BubbleTailHeight)});
            var body=new Grid{Margin=new Thickness(17,12,17,10)};body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});body.RowDefinitions.Add(new RowDefinition());body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var header=new DockPanel();var close=Ui.Button("×");close.Name="DismissGreeting";close.MinHeight=24;close.Padding=new Thickness(7,0,7,0);close.Margin=new Thickness(0);LocalizedUi.Set(close,"ToolTip",()=>(TextResources.Get("greetingBubbleWindow.greetingBubbleWindow.closeToolTip")));close.Click+=delegate {Hide();};DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
            CloseButtonFeedback.Apply(close);
            name=Ui.Text("",12,Ui.Blue);name.FontWeight=FontWeights.SemiBold;header.Children.Add(name);body.Children.Add(header);
            if(isNotice){name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;}
            message=Ui.Text("",13);message.Name="GreetingMessage";
            if(isNotice)message.TextTrimming=TextTrimming.CharacterEllipsis;message.VerticalAlignment=VerticalAlignment.Center;message.Margin=new Thickness(0,3,0,3);Grid.SetRow(message,1);body.Children.Add(message);
            talk=LocalizedUi.Button(()=>eventId==null?TextResources.Get("greetingBubbleWindow.greetingBubbleWindow.text"):TextResources.Get("desktopObservation.reply"));talk.Name="GreetingQuickChat";talk.MinHeight=25;talk.FontSize=11;talk.Padding=new Thickness(10,2,10,2);talk.Margin=new Thickness(0);talk.HorizontalAlignment=HorizontalAlignment.Left;talk.Click+=delegate
            {
                if(!IsVisible)return;
                Action open=openNotice;
                Hide();
                if(isNotice){if(open!=null)open();return;}
                if(eventId==null)pet.ShowQuickChat();else pet.OpenProactiveReply(eventId);
            };
            if(isNotice)
            {
                var actions=new WrapPanel();
                actions.Children.Add(talk);
                secondaryNotice=Ui.Button("");
                secondaryNotice.Name="BackgroundChatNoticeSecondaryAction";
                secondaryNotice.MinHeight=25;secondaryNotice.FontSize=11;secondaryNotice.Padding=new Thickness(10,2,10,2);secondaryNotice.Margin=new Thickness(8,0,0,0);
                secondaryNotice.Visibility=Visibility.Collapsed;
                secondaryNotice.Click+=delegate
                {
                    if(!IsVisible)return;
                    var open=openSecondaryNotice;
                    Hide();
                    if(open!=null)open();
                };
                actions.Children.Add(secondaryNotice);
                Grid.SetRow(actions,2);body.Children.Add(actions);
            }
            else{Grid.SetRow(talk,2);body.Children.Add(talk);}
            outline=new Path{Name="GreetingOutline",Fill=ThemeManager.Surface,Stroke=ThemeManager.CardBorder,StrokeThickness=1};
            var chrome=new Canvas();chrome.Children.Add(outline);Grid.SetRowSpan(chrome,2);root.Children.Add(chrome);
            root.SizeChanged+=delegate{DrawOutline();};
            root.Children.Add(new Border{Child=body,Padding=new Thickness(1)});Content=root;
            lifetime=new DispatcherTimer{Interval=TimeSpan.FromSeconds(12)};lifetime.Tick+=delegate {if(!isNotice&&pet.ProactiveGreetingSpeechActive){lifetime.Interval=TimeSpan.FromMilliseconds(250);return;}Hide();};
            SourceInitialized+=delegate {DesktopInterop.MakeToolWindow(new WindowInteropHelper(this).Handle);};
            IsVisibleChanged+=delegate {if(!IsVisible){lifetime.Stop();openNotice=openSecondaryNotice=null;if(!isNotice)pet.StopProactiveGreetingSpeech();}};
            Closed+=delegate {lifetime.Stop();openNotice=openSecondaryNotice=null;if(!isNotice)pet.StopProactiveGreetingSpeech();};
        }
        public void ShowGreeting(string text,string shownEventId=null)
        {
            eventId=shownEventId;talk.Content=eventId==null?TextResources.Get("greetingBubbleWindow.greetingBubbleWindow.text"):TextResources.Get("desktopObservation.reply");LocalizedUi.Set(name,"Text",()=>(TextResources.Format("greetingBubbleWindow.showGreeting.petSkinName",pet.Skin.DisplayName)));message.Text=text;
            ShowBubble();
        }
        internal void ShowNotice(Func<string> title,Func<string> summary,Func<string> actionLabel,Action open,
            Func<string> secondaryActionLabel,Action secondaryAction)
        {
            openNotice=open;
            openSecondaryNotice=secondaryAction;
            LocalizedUi.Set(this,"Title",title);
            LocalizedUi.Set(name,"Text",title);
            LocalizedUi.Set(message,"Text",summary);
            LocalizedUi.Set(talk,"Content",actionLabel);
            bool hasSecondaryAction=secondaryActionLabel!=null&&secondaryAction!=null;
            secondaryNotice.Visibility=hasSecondaryAction?Visibility.Visible:Visibility.Collapsed;
            if(hasSecondaryAction)LocalizedUi.Set(secondaryNotice,"Content",secondaryActionLabel);
            ShowBubble();
        }
        void ShowBubble()
        {
            Topmost=pet.Settings.Topmost;
            if(!IsVisible)Show();FollowPet();lifetime.Stop();lifetime.Interval=TimeSpan.FromSeconds(12);lifetime.Start();
        }
        public void FollowPet()
        {
            var center=BubblePlacement.FollowPet(this,pet);
            if(!center.HasValue||(!double.IsNaN(tailCenter)&&Math.Abs(tailCenter-center.Value)<.01))return;
            tailCenter=center.Value;DrawOutline();
        }
        void DrawOutline()
        {
            var geometry=BubblePlacement.Outline(root.ActualWidth,root.ActualHeight,tailCenter,18);
            if(geometry!=null)outline.Data=geometry;
        }
    }

    public static class BubblePlacement
    {
        internal const double BubbleTailHeight=14;
        internal static Geometry Outline(double width,double height,double tailCenter,double radius)
        {
            const double inset=.5, tailHalfWidth=12;
            if(width<2*(radius+tailHalfWidth+2)||height<BubbleTailHeight+2*radius+1)return null;
            double right=width-inset,bottom=height-BubbleTailHeight-inset;
            double clearance=inset+radius+tailHalfWidth+2;
            double center=Math.Max(clearance,Math.Min(width-clearance,double.IsNaN(tailCenter)?width/2:tailCenter));
            var geometry=new StreamGeometry();
            using(var path=geometry.Open())
            {
                var corner=new Size(radius,radius);
                path.BeginFigure(new Point(inset+radius,inset),true,true);
                path.LineTo(new Point(right-radius,inset),true,false);
                path.ArcTo(new Point(right,inset+radius),corner,0,false,SweepDirection.Clockwise,true,false);
                path.LineTo(new Point(right,bottom-radius),true,false);
                path.ArcTo(new Point(right-radius,bottom),corner,0,false,SweepDirection.Clockwise,true,false);
                path.LineTo(new Point(center+tailHalfWidth+2,bottom),true,false);
                path.QuadraticBezierTo(new Point(center+tailHalfWidth,bottom),new Point(center+tailHalfWidth-1,bottom+1),true,false);
                path.LineTo(new Point(center+1.5,height-2),true,false);
                path.QuadraticBezierTo(new Point(center,height+.25),new Point(center-1.5,height-2),true,false);
                path.LineTo(new Point(center-tailHalfWidth+1,bottom+1),true,false);
                path.QuadraticBezierTo(new Point(center-tailHalfWidth,bottom),new Point(center-tailHalfWidth-2,bottom),true,false);
                path.LineTo(new Point(inset+radius,bottom),true,false);
                path.ArcTo(new Point(inset,bottom-radius),corner,0,false,SweepDirection.Clockwise,true,false);
                path.LineTo(new Point(inset,inset+radius),true,false);
                path.ArcTo(new Point(inset+radius,inset),corner,0,false,SweepDirection.Clockwise,true,false);
            }
            geometry.Freeze();
            return geometry;
        }
        public static void Follow(Window window,PetWindow pet,Polygon tail)
        {
            UpdateTail(tail,FollowPet(window,pet));
        }
        internal static double? FollowPet(Window window,PetWindow pet)
        {
            if(!window.IsVisible)return null;
            var other=new WindowInteropHelper(pet).Handle;
            if(other==IntPtr.Zero)return null;
            Rect petBounds=DesktopInterop.Bounds(other);
            return Follow(window,other,new Point(petBounds.Left+petBounds.Width*.5,petBounds.Top+petBounds.Height*.12),pet.Settings.Topmost);
        }
        internal static void Follow(Window window,FrameworkElement target,Polygon tail)
        {
            var source=PresentationSource.FromVisual(target) as HwndSource;
            if(source==null)return;
            UpdateTail(tail,Follow(window,source.Handle,target.PointToScreen(new Point(target.ActualWidth/2,0)),false));
        }
        static double? Follow(Window window,IntPtr target,Point anchor,bool topmost)
        {
            var own=new WindowInteropHelper(window).Handle;
            if(own==IntPtr.Zero)return null;
            Rect b=DesktopInterop.Bounds(own),area=DesktopInterop.WorkArea(target);
            Point position=PetMath.ClampPosition(anchor.X-b.Width*.5,anchor.Y-b.Height-7,b.Width,b.Height,area);
            if(Math.Abs(b.Left-position.X)>=.5 || Math.Abs(b.Top-position.Y)>=.5)DesktopInterop.Move(own,position);
            if(window.Topmost!=topmost)window.Topmost=topmost;
            var source=HwndSource.FromHwnd(own);double scale=source.CompositionTarget.TransformToDevice.M11;
            return Math.Max(20,Math.Min(window.Width-20,(anchor.X-position.X)/scale));
        }
        static void UpdateTail(Polygon tail,double? center)
        {
            if(!center.HasValue)return;
            double x=center.Value;
            // Follow runs for every pet frame. Stable placement must not rebuild
            // the tail geometry or issue another native window move.
            if(tail.Points.Count!=3 || Math.Abs(tail.Points[1].X-x)>=.01)
                tail.Points=new PointCollection(new[]{new Point(x-12,0),new Point(x,13),new Point(x+12,0)});
        }
    }
}
