using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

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

    internal static class ChatQuestionAnswerBubble
    {
        internal static FrameworkElement Create(ChatMessage message)
        {
            var question=Ui.Text(message.QuestionPrompt,13,AgentUi.Muted);
            question.Name="SubmittedQuestion";
            question.LineHeight=20;
            var answer=Ui.Text(message.Content,14,AgentUi.Ink);
            answer.Name="SubmittedAnswer";
            answer.LineHeight=21;
            answer.Margin=new Thickness(0,3,0,0);
            var content=new StackPanel{Name="SubmittedQuestionAnswer"};
            content.Children.Add(question);
            content.Children.Add(answer);

            string questionPreview=ChatMessage.QuestionAnswerPreview(message.QuestionPrompt);
            string answerPreview=ChatMessage.QuestionAnswerPreview(message.Content);
            if(questionPreview==null && answerPreview==null)return content;

            var mask=new LinearGradientBrush
            {
                StartPoint=new Point(0,0),EndPoint=new Point(1,0),
                GradientStops=new GradientStopCollection{new GradientStop(Colors.Black,0.65),
                    new GradientStop(Color.FromArgb(115,0,0,0),1)}
            };
            var toggle=new ToggleButton
            {
                Name="ExpandSubmittedQuestionAnswer",Content=content,Cursor=Cursors.Hand,
                HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Template=new ControlTemplate(typeof(ToggleButton)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))}
            };
            Action refresh=delegate
            {
                bool expanded=toggle.IsChecked==true;
                Show(question,message.QuestionPrompt,questionPreview,expanded,mask);
                Show(answer,message.Content,answerPreview,expanded,mask);
                LocalizedUi.Automation(toggle,()=>expanded?TextResources.Get("chat.questionAnswerCollapse"):TextResources.Get("chat.questionAnswerExpand"));
            };
            toggle.Checked+=delegate{refresh();};
            toggle.Unchecked+=delegate{refresh();};
            refresh();
            return toggle;
        }

        static void Show(TextBlock text,string full,string preview,bool expanded,Brush mask)
        {
            bool truncated=!expanded && preview!=null;
            text.Text=truncated?preview+"......":full;
            text.OpacityMask=truncated?mask:null;
        }
    }
}
