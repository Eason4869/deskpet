using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Dafeiyu
{
    internal sealed partial class ChatMessageView
    {
        readonly StackPanel pendingQuestionLinks=new StackPanel
        {
            Name="InlinePendingQuestions",Margin=new Thickness(0,5,0,0),Visibility=Visibility.Collapsed
        };
        AgentQuestionRequest[] linkedQuestions=new AgentQuestionRequest[0];

        internal bool HasVisiblePendingQuestion(AgentQuestionRequest request)
        {
            return pendingQuestionLinks.IsVisible&&linkedQuestions.Any(question=>
                question.SessionId==request.SessionId&&question.TaskId==request.TaskId&&question.CallId==request.CallId);
        }

        internal void SetPendingQuestions(IList<AgentQuestionRequest> questions,Action<AgentQuestionRequest> open)
        {
            if(user||linkedQuestions.SequenceEqual(questions))return;
            linkedQuestions=questions.ToArray();
            pendingQuestionLinks.Children.Clear();
            foreach(var request in linkedQuestions)
            {
                var chip=AgentUi.Nav("","ReopenInlineAgentQuestion");
                chip.Tag=request.CallId;
                chip.HorizontalAlignment=HorizontalAlignment.Left;
                chip.MinHeight=28;
                chip.Padding=new Thickness(8,3,9,3);
                chip.Background=ThemeManager.Brush("#F2F5F9","#253447");
                chip.BorderBrush=ThemeManager.CardBorder;
                var content=new DockPanel();
                var glyph=UiIcons.Image("chat",AgentUi.Muted);
                glyph.Width=glyph.Height=13;
                glyph.Margin=new Thickness(0,0,6,0);
                content.Children.Add(glyph);
                content.Children.Add(Ui.InlineText(request.Question,12,AgentUi.Ink));
                chip.Content=content;
                LocalizedUi.Set(chip,"ToolTip",()=>TextResources.Get("agentQuestion.reopen")+" · "+request.Question);
                LocalizedUi.Automation(chip,()=>TextResources.Get("agentQuestion.reopen")+" · "+request.Question);
                chip.Click+=delegate{open(request);};
                pendingQuestionLinks.Children.Add(chip);
            }
            pendingQuestionLinks.Visibility=linkedQuestions.Length==0?Visibility.Collapsed:Visibility.Visible;
        }
    }
}
