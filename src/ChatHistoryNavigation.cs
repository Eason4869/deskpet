using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
namespace Dafeiyu
{
    public sealed partial class ChatWindow
    {
        readonly Grid historyOverlay=new Grid{VerticalAlignment=VerticalAlignment.Bottom,MaxWidth=920,Margin=new Thickness(0,0,18,12)};
        readonly Button jumpToLatest=UiIcons.Button("arrow-down",()=>(TextResources.Get("chatHistoryNavigation.jumpToLatest.uiIcons")));
        void InitializeHistoryNavigation()
        {
            jumpToLatest.Name="JumpToLatestMessage";jumpToLatest.Width=jumpToLatest.Height=jumpToLatest.MinHeight=34;jumpToLatest.Padding=new Thickness(7);jumpToLatest.Margin=new Thickness(0);jumpToLatest.HorizontalAlignment=HorizontalAlignment.Center;LocalizedUi.Set(jumpToLatest,"ToolTip",()=>(TextResources.Get("chatHistoryNavigation.initializeHistoryNavigation.jumpToLatestToolTip")));jumpToLatest.Visibility=Visibility.Collapsed;
            jumpToLatest.Background=ThemeManager.Surface;jumpToLatest.BorderBrush=Ui.Brush("#E2E4E8");jumpToLatest.BorderThickness=new Thickness(1);jumpToLatest.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=12,ShadowDepth=2,Opacity=.10,Color=Colors.Black};
            jumpToLatest.Template=(ControlTemplate)ThemeManager.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Border x:Name='ring' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='17' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='ring' Property='Background' Value='#F2F4F7'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
            jumpToLatest.Click+=delegate{scroll.ScrollToEnd();};historyOverlay.Children.Add(jumpToLatest);Grid.SetRow(historyOverlay,2);Panel.SetZIndex(historyOverlay,5);messageArea.Children.Add(historyOverlay);
            scroll.ScrollChanged+=delegate{RefreshHistoryNavigation();};scroll.SizeChanged+=delegate{RefreshHistoryNavigation();};
            ChatUi.FollowGrowingHistory(scroll,()=>QueueHistoryFollow());
            InitializeHistoryJumpIndicator();
        }
        FrameworkElement historyJumpArrow;
        StackPanel historyJumpDots;

        void InitializeHistoryJumpIndicator()
        {
            historyJumpArrow=(FrameworkElement)jumpToLatest.Content;
            historyJumpArrow.RenderTransform=new TranslateTransform(0,-.5);
            historyJumpDots=new StackPanel
            {
                Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center, Visibility=Visibility.Collapsed
            };
            for(int i=0;i<3;i++)
                historyJumpDots.Children.Add(new Ellipse
                {
                    Width=3, Height=3, Margin=new Thickness(1,0,1,0),
                    Fill=Ui.Ink, RenderTransform=new TranslateTransform()
                });

            var glyph=new Grid{Width=18,Height=18,IsHitTestVisible=false};
            jumpToLatest.Content=glyph;
            glyph.Children.Add(historyJumpArrow);
            glyph.Children.Add(historyJumpDots);
            jumpToLatest.MouseEnter+=delegate{RefreshHistoryJumpIndicator();};
            jumpToLatest.MouseLeave+=delegate{RefreshHistoryJumpIndicator();};
            jumpToLatest.IsEnabledChanged+=delegate{RefreshHistoryJumpIndicator();};
            jumpToLatest.IsVisibleChanged+=delegate{RefreshHistoryJumpIndicator();};
            StateChanged+=delegate{RefreshHistoryJumpIndicator();};
            jumpToLatest.Loaded+=delegate
            {
                SystemParameters.StaticPropertyChanged+=HistoryJumpMotionSettingChanged;
                RefreshHistoryJumpIndicator();
            };
            jumpToLatest.Unloaded+=delegate
            {
                SystemParameters.StaticPropertyChanged-=HistoryJumpMotionSettingChanged;
                SetHistoryJumpDotMotion(false);
            };
        }

        void HistoryJumpMotionSettingChanged(object sender,PropertyChangedEventArgs args)
        {
            if(!String.IsNullOrEmpty(args.PropertyName)&&args.PropertyName!="ClientAreaAnimation")return;
            if(Dispatcher.CheckAccess())RefreshHistoryJumpIndicator();
            else Dispatcher.BeginInvoke(new Action(RefreshHistoryJumpIndicator));
        }

        void RefreshHistoryJumpIndicator()
        {
            bool showDots=session.Stage==ConversationStage.Thinking&&jumpToLatest.IsEnabled&&!jumpToLatest.IsMouseOver;
            historyJumpArrow.Visibility=showDots?Visibility.Collapsed:Visibility.Visible;
            historyJumpDots.Visibility=showDots?Visibility.Visible:Visibility.Collapsed;
            SetHistoryJumpDotMotion(showDots&&jumpToLatest.IsLoaded&&jumpToLatest.IsVisible&&
                WindowState!=WindowState.Minimized&&SystemParameters.ClientAreaAnimation);
        }

        void SetHistoryJumpDotMotion(bool animate)
        {
            for(int i=0;i<historyJumpDots.Children.Count;i++)
            {
                var offset=(TranslateTransform)((Ellipse)historyJumpDots.Children[i]).RenderTransform;
                if(animate==offset.HasAnimatedProperties)continue;
                if(!animate)
                {
                    offset.BeginAnimation(TranslateTransform.YProperty,null);
                    continue;
                }

                var bounce=new DoubleAnimationUsingKeyFrames
                {
                    BeginTime=TimeSpan.FromMilliseconds(120*i), Duration=TimeSpan.FromMilliseconds(1100),
                    RepeatBehavior=RepeatBehavior.Forever
                };
                bounce.KeyFrames.Add(new DiscreteDoubleKeyFrame(0,KeyTime.FromTimeSpan(TimeSpan.Zero)));
                bounce.KeyFrames.Add(new SplineDoubleKeyFrame(-2.5,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220)),
                    new KeySpline(.4,0,.6,1)));
                bounce.KeyFrames.Add(new SplineDoubleKeyFrame(0,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(440)),
                    new KeySpline(.4,0,.6,1)));
                offset.BeginAnimation(TranslateTransform.YProperty,bounce);
            }
        }

        // A queued automatic follow must not override a newer reader scroll or session.
        void QueueHistoryFollow(bool sent=false)
        {
            var expectedSession=session;
            ChatUi.QueueHistoryFollow(scroll,()=>!closed&&ReferenceEquals(expectedSession,session),sent);
        }
        void RefreshHistoryNavigation(){jumpToLatest.Visibility=scroll.ScrollableHeight-scroll.VerticalOffset>120?Visibility.Visible:Visibility.Collapsed;}
    }
}
