using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dafeiyu
{
    internal sealed partial class AgentChangeSummaryCard
    {
        readonly ContentControl artifactHost=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        internal Action<AgentDeliveryRecord> OpenRecord,SaveFact;
        internal void AttachFiles(FrameworkElement files){artifactHost.Content=files;}

        void AddDeliveryHeading()
        {
            var snapshot=task;
            var heading=LocalizedUi.Text(()=>TextResources.Get("delivery.title")+" · "+
                ((snapshot.Status=="error"||snapshot.Status=="failed")?TextResources.Get("delivery.failed"):AgentTaskProgressText.Status(snapshot)),15);
            heading.Name="DeliveryTitle";heading.FontWeight=FontWeights.SemiBold;
            heading.Margin=new Thickness(0,0,0,7);body.Children.Add(heading);
        }
        void AddDeliveryEvidence()
        {
            body.Children.Add(LocalizedUi.Text(()=>TextResources.Get("delivery.validation"),13));
            if(!task.DeliveryRecords.Any(r=>r.IsValidation))
                body.Children.Add(LocalizedUi.Text(()=>TextResources.Get("delivery.noValidation"),12,Ui.Muted));
            var commands=new StackPanel();
            foreach(var record in task.DeliveryRecords)
            {
                var row=new StackPanel();
                var label=LocalizedUi.Text(()=>record.Result()+" · "+(record.Label??record.Id),12);
                label.TextWrapping=TextWrapping.Wrap;label.TextTrimming=TextTrimming.CharacterEllipsis;label.MaxHeight=39;
                if(OpenRecord!=null)
                {
                    var open=AgentUi.Nav("","OpenDeliveryRecord");open.Content=label;
                    open.Click+=delegate{OpenRecord(record.Copy());};row.Children.Add(open);
                }
                else row.Children.Add(label);
                if(SaveFact!=null&&record.Passed&&record.FinishedUtc.HasValue)
                {
                    var save=AgentUi.Nav(()=>TextResources.Get("delivery.saveFact"),"SaveDeliveryFact");
                    save.HorizontalAlignment=HorizontalAlignment.Left;
                    save.Click+=delegate{SaveFact(record.Copy());};row.Children.Add(save);
                }
                if(record.IsValidation)body.Children.Add(row);else commands.Children.Add(row);
            }
            if(commands.Children.Count>0)
            {
                var details=new Expander{Name="DeliveryCommandHistory",Content=commands,Margin=new Thickness(0,5,0,0)};
                LocalizedUi.Set(details,"Header",()=>TextResources.Get("agent.jobs.ui.command")+" ("+commands.Children.Count+")");
                ChatUi.ProcessExpander(details);body.Children.Add(details);
            }
            if(task.Plan.Count>0)
            {
                body.Children.Add(LocalizedUi.Text(()=>TextResources.Get("delivery.pending"),13));
                foreach(var step in task.Plan)body.Children.Add(Ui.Text(step.Text,12,Ui.Muted));
            }
        }
        internal void FadeIn()
        {
            if(SystemParameters.ClientAreaAnimation)
                BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(160)){FillBehavior=FillBehavior.Stop});
        }
        internal void Reveal(double viewportHeight)
        {
            double height=Math.Min(Math.Max(1,ActualHeight),Math.Max(1,viewportHeight-16));
            BringIntoView(new Rect(0,0,Math.Max(1,ActualWidth),height));
            if(!SystemParameters.ClientAreaAnimation)return;
            var line=AgentUi.Line as SolidColorBrush;if(line==null)return;
            var highlight=new SolidColorBrush(line.Color);BorderBrush=highlight;
            highlight.BeginAnimation(SolidColorBrush.ColorProperty,new ColorAnimation(Colors.DodgerBlue,line.Color,TimeSpan.FromMilliseconds(420)){FillBehavior=FillBehavior.Stop});
        }
    }
}
