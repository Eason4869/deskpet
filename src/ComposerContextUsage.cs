using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
namespace Dafeiyu
{
    internal sealed partial class ConversationComposer
    {
        Button contextPreview;Path contextArc;ToolTip contextTip;
        FrameworkElement CreateContextControls()
        {
            var panel=new Grid{HorizontalAlignment=HorizontalAlignment.Right,MinWidth=0};panel.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});panel.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star),MinWidth=0});
            var ring=new Grid{Width=14,Height=14};ring.Children.Add(new Ellipse{Stroke=Ui.Brush("#DADDE0"),StrokeThickness=2});contextArc=new Path{Stroke=Ui.Brush("#747B83"),StrokeThickness=2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};ring.Children.Add(contextArc);
            contextPreview=Ui.Button("");contextPreview.Name="ContextUsagePreview";contextPreview.Content=ring;contextPreview.Width=28;contextPreview.Height=32;contextPreview.MinWidth=0;contextPreview.MinHeight=0;contextPreview.Padding=new Thickness(0);contextPreview.Margin=new Thickness(0);contextPreview.Background=Brushes.Transparent;contextPreview.BorderBrush=Brushes.Transparent;contextPreview.VerticalAlignment=VerticalAlignment.Center;
            contextTip=new ToolTip{Placement=System.Windows.Controls.Primitives.PlacementMode.Top,HorizontalContentAlignment=HorizontalAlignment.Center};contextPreview.RenderTransform=new TranslateTransform(0,4);contextPreview.ToolTip=contextTip;ToolTipService.SetInitialShowDelay(contextPreview,200);contextPreview.ToolTipOpening+=delegate{RefreshContextUsage();};contextPreview.Click+=delegate{RefreshContextUsage();contextTip.PlacementTarget=contextPreview;contextTip.IsOpen=!contextTip.IsOpen;};
            host.PreviewMouseDown+=ContextHostMouseDown;host.PreviewKeyDown+=ContextHostKeyDown;
            host.Deactivated+=ContextHostDeactivated;host.IsVisibleChanged+=ContextHostVisibilityChanged;
            Unloaded+=delegate{CloseContextPreview();};
            panel.Children.Add(contextPreview);Grid.SetColumn(modelPicker,1);panel.Children.Add(modelPicker);return panel;
        }
        void CloseContextPreview(){if(contextTip!=null)contextTip.IsOpen=false;}
        void ContextHostMouseDown(object sender,MouseButtonEventArgs args)
        {
            if(contextTip==null||!contextTip.IsOpen)return;
            for(DependencyObject source=args.OriginalSource as DependencyObject;source!=null;source=source is Visual?VisualTreeHelper.GetParent(source):LogicalTreeHelper.GetParent(source))
                if(source==contextPreview||source==contextTip)return;
            CloseContextPreview();
        }
        void ContextHostKeyDown(object sender,KeyEventArgs args){if(args.Key==Key.Escape&&contextTip!=null&&contextTip.IsOpen){CloseContextPreview();args.Handled=true;}}
        void ContextHostDeactivated(object sender,EventArgs args){CloseContextPreview();}
        void ContextHostVisibilityChanged(object sender,DependencyPropertyChangedEventArgs args){if(!host.IsVisible)CloseContextPreview();}
        void DetachContextPreview()
        {
            CloseContextPreview();host.PreviewMouseDown-=ContextHostMouseDown;host.PreviewKeyDown-=ContextHostKeyDown;
            host.Deactivated-=ContextHostDeactivated;host.IsVisibleChanged-=ContextHostVisibilityChanged;
        }
        void RefreshContextUsage()
        {
            if(contextPreview==null)return;
            contextPreview.Visibility=pet.Settings.ShowContextUsage?Visibility.Visible:Visibility.Collapsed;
            if(!pet.Settings.ShowContextUsage){contextTip.IsOpen=false;return;}
            var settings=WorkSettings;
            var model=settings.Text;
            var subscription=CodexSelection();
            var provider=subscription==null?null:settings.TextProviders.FirstOrDefault(item=>item.Id==subscription.ProviderId&&
                item.Connection.OAuthRegistrationId==subscription.RegistrationId);
            int capacity=subscription==null?model.ContextWindowTokens:provider==null?0:provider.ContextCapacity(subscription.Model);
            var usage=session.CurrentContextUsage;
            bool matches=usage!=null&&usage.Matches(settings,subscription);
            if(matches&&usage.Reported&&usage.Capacity>0)capacity=usage.Capacity;
            int publishedCapacity=capacity<=0?ContextUsageSnapshot.PublishedCapacity(subscription==null?model.Model:subscription.Model,model.BaseUrl,subscription!=null):0;
            if(publishedCapacity>0)capacity=publishedCapacity;
            int tokens=matches?usage.Tokens:AgentContextBudget.EstimateTokens(session.History.ForRequest(settings.SystemPrompt??"",input.Text??"")
                .Select(message=>(object)new{role=message.Role,content=ChatAttachment.Content(message,subscription==null&&model.Protocol=="anthropic")}));
            double ratio=capacity>0?Math.Min(1,(double)tokens/capacity):0;double angle=Math.Max(.01,Math.Min(.999,ratio))*2*Math.PI;var figure=new PathFigure{StartPoint=new Point(7,1)};figure.Segments.Add(new ArcSegment(new Point(7+6*Math.Sin(angle),7-6*Math.Cos(angle)),new Size(6,6),0,ratio>.5,SweepDirection.Clockwise,true));contextArc.Data=new PathGeometry(new[]{figure});contextArc.Visibility=capacity>0?Visibility.Visible:Visibility.Collapsed;
            int used=(int)Math.Round(100*ratio);
            string usedTokens=CompactTokens(tokens),totalTokens=CompactTokens(capacity);
            bool reported=matches&&usage.Reported,compacting=matches&&usage.Status=="compacting";
            var subtle=Ui.Brush("#B6B8BB");
            var heading=LocalizedUi.Text(()=>reported?TextResources.Get("contextUsage.tooltipTitle"):TextResources.Get("contextUsage.tooltipEstimateTitle"),13,subtle);
            heading.FontWeight=FontWeights.SemiBold;heading.TextAlignment=TextAlignment.Center;
            var percent=new TextBlock{TextAlignment=TextAlignment.Center,Foreground=subtle,FontSize=13,Margin=new Thickness(0,3,0,0),Visibility=capacity>0?Visibility.Visible:Visibility.Collapsed};
            LocalizedUi.Set(percent,"Text",()=>capacity>0?TextResources.Format("contextUsage.tooltipUsed",used)+(compacting?TextResources.Get("contextUsage.tooltipCompacting"):""):"");
            var tokensLine=new TextBlock{TextAlignment=TextAlignment.Center,Foreground=Brushes.White,FontSize=13,Margin=new Thickness(0,2,0,0)};
            LocalizedUi.Set(tokensLine,"Text",()=>capacity>0?TextResources.Format("contextUsage.tooltipTokens",usedTokens,totalTokens):TextResources.Format("contextUsage.tooltipTokensUnknown",usedTokens));
            var content=new StackPanel{Orientation=Orientation.Vertical};content.Children.Add(heading);content.Children.Add(percent);content.Children.Add(tokensLine);
            contextTip.Padding=new Thickness(14,10,14,10);contextTip.Content=content;
            LocalizedUi.Automation(contextPreview,()=>heading.Text+"\n"+tokensLine.Text);
        }
        static string CompactTokens(int value)
        {
            if(value>=1000000)return (value/1000000.0).ToString("0.#",CultureInfo.InvariantCulture)+"M";
            if(value>=1000)return (value/1000.0).ToString("0.#",CultureInfo.InvariantCulture)+"k";
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
