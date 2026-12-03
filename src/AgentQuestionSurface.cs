using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Dafeiyu
{
    internal sealed class AgentQuestionSurface : Border, IDisposable
    {
        readonly AgentQuestionController controller;
        readonly Func<AgentQuestionRequest, bool> accepts;
        readonly StackPanel cards = new StackPanel();
        readonly Dictionary<Tuple<string, string, string>, AgentQuestionCard> rendered = new Dictionary<Tuple<string, string, string>, AgentQuestionCard>();
        bool disposed;

        internal AgentQuestionSurface(AgentQuestionController controller, Func<AgentQuestionRequest, bool> accepts)
        {
            this.controller = controller;
            this.accepts = accepts;
            Name = "AgentQuestionSurface";
            var scroll = Ui.Scroll(cards);
            scroll.MaxHeight = 340;
            Child = scroll;
            Margin = new Thickness(0, 0, 0, 10);
            if (controller != null) controller.Changed += Refresh;
            Refresh();
        }

        static Tuple<string, string, string> Key(AgentQuestionRequest request)
        {
            return Tuple.Create(request.SessionId, request.TaskId, request.CallId);
        }

        internal static bool Matches(ConversationSession session, AgentQuestionRequest request)
        {
            if (session == null) return false;
            var kernel = session.KernelSession;
            var task = session.CurrentAgentTask;
            return kernel != null && task != null && request.SessionId == kernel.SessionId && request.TaskId == task.Id;
        }

        internal void Refresh()
        {
            if (disposed || Dispatcher.HasShutdownStarted) return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(Refresh));
                return;
            }
            var requests = controller == null ? new AgentQuestionRequest[0] : controller.Requests.ToArray();
            var available = new HashSet<Tuple<string, string, string>>(requests.Select(Key));
            var visible = requests.Where(accepts).ToArray();
            var shown = new HashSet<Tuple<string, string, string>>(visible.Select(Key));
            foreach (var key in rendered.Keys.ToArray())
            {
                if (!shown.Contains(key)) cards.Children.Remove(rendered[key]);
                if (!available.Contains(key)) rendered.Remove(key);
            }
            foreach (var request in visible)
            {
                var key = Key(request);
                AgentQuestionCard card;
                if (!rendered.TryGetValue(key, out card))
                {
                    card = new AgentQuestionCard(controller, request);
                    rendered.Add(key, card);
                }
                if (!cards.Children.Contains(card)) cards.Children.Add(card);
            }
            Visibility = cards.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        internal void FocusQuestion(AgentQuestionRequest request)
        {
            Refresh();
            AgentQuestionCard card;
            if (request != null && rendered.TryGetValue(Key(request), out card) && cards.Children.Contains(card))
                card.OpenAndFocus();
        }

        public void Dispose()
        {
            disposed = true;
            if (controller != null) controller.Changed -= Refresh;
            cards.Children.Clear();
            rendered.Clear();
        }
    }

    internal sealed class AgentQuestionCard : Border
    {
        readonly AgentQuestionController controller;
        readonly AgentQuestionRequest request;
        readonly StackPanel body = new StackPanel();
        readonly StackPanel options = new StackPanel();
        readonly Button expand, send;
        readonly TextBox input;
        readonly TextBlock placeholder;
        int? selected;

        internal AgentQuestionCard(AgentQuestionController controller, AgentQuestionRequest request)
        {
            this.controller = controller;
            this.request = request;
            Name = "AgentQuestionCard";
            Tag = request.CallId;
            CornerRadius = new CornerRadius(15);
            Padding = new Thickness(15, 11, 15, 12);
            BorderThickness = new Thickness(1);
            BorderBrush = ThemeManager.CardBorder;
            Background = ThemeManager.CardSurface;
            Margin = new Thickness(0, 0, 0, 7);

            var layout = new StackPanel();
            Child = layout;
            expand = LocalizedUi.Button(() => TextResources.Get("agentQuestion.reopen"));
            expand.Name = "ExpandAgentQuestion";
            expand.HorizontalAlignment = HorizontalAlignment.Left;
            expand.Visibility = Visibility.Collapsed;
            expand.Click += delegate { OpenAndFocus(); };
            layout.Children.Add(expand);

            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var collapse = Ui.Button("×");
            collapse.Name = "CollapseAgentQuestion";
            collapse.MinHeight = 22;
            collapse.Padding = new Thickness(6, 0, 6, 1);
            collapse.BorderBrush = collapse.Background = Brushes.Transparent;
            LocalizedUi.Set(collapse, "ToolTip", () => TextResources.Get("common.close"));
            LocalizedUi.Automation(collapse, () => TextResources.Get("common.close"));
            collapse.Click += delegate
            {
                body.Visibility = Visibility.Collapsed;
                expand.Visibility = Visibility.Visible;
                expand.Focus();
            };
            DockPanel.SetDock(collapse, Dock.Right);
            header.Children.Add(collapse);
            var heading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var glyph = new Border
            {
                Name = "AgentQuestionHeadingIcon", Width = 14, Height = 14, CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center,
                BorderBrush = Ui.Muted, Margin = new Thickness(0, 0, 7, 0),
                Child = new TextBlock { Text = "?", FontSize = 9, Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            heading.Children.Add(glyph);
            var headingText = LocalizedUi.InlineText(() => TextResources.Get("agentQuestion.title"), 12, Ui.Muted);
            headingText.Name = "AgentQuestionHeadingText";
            heading.Children.Add(headingText);
            header.Children.Add(heading);
            body.Children.Add(header);
            var question = Ui.Text(request.Question, 14, Ui.Ink);
            question.FontWeight = FontWeights.SemiBold;
            question.Margin = new Thickness(0, 0, 0, 8);
            body.Children.Add(question);

            for (int i = 0; i < request.Options.Length; i++)
                options.Children.Add(Option(i));
            body.Children.Add(options);

            var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var skip = LocalizedUi.Button(() => TextResources.Get("agentQuestion.skip"));
            skip.Name = "SkipAgentQuestion";
            skip.MinHeight = 30;
            skip.Padding = new Thickness(9, 4, 9, 4);
            skip.Margin = new Thickness(0, 0, 6, 0);
            skip.Click += delegate { Submit(new AgentQuestionAnswer { Skipped = true }); };
            actions.Children.Add(skip);
            send = LocalizedUi.Button(() => TextResources.Get("agentQuestionSurface.agentQuestionCard.text.alternativeA"), true);
            send.Name = "SubmitAgentQuestion";
            send.MinHeight = 30;
            send.Padding = new Thickness(11, 4, 11, 4);
            send.IsEnabled = false;
            send.Click += delegate { SubmitAnswer(); };
            actions.Children.Add(send);
            DockPanel.SetDock(actions, Dock.Right);
            footer.Children.Add(actions);
            if (request.AllowFreeInput)
            {
                input = Ui.Field("", true);
                input.Name = "AgentQuestionAnswer";
                input.MinHeight = 32;
                input.MaxLength = 8000;
                input.MaxHeight = 74;
                placeholder = LocalizedUi.Text(() => TextResources.Get("agentQuestion.freeInput"), 12, Ui.Muted);
                placeholder.Margin = new Thickness(11, 7, 6, 0);
                placeholder.IsHitTestVisible = false;
                LocalizedUi.Automation(input, () => TextResources.Get("agentQuestion.freeInput"));
                input.TextChanged += delegate
                {
                    if (!String.IsNullOrWhiteSpace(input.Text)) selected = null;
                    RefreshAnswer();
                };
                input.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || !send.IsEnabled) return;
                    SubmitAnswer();
                    e.Handled = true;
                };
                var response = new Grid { Margin = new Thickness(0, 0, 8, 0) };
                response.Children.Add(input);
                response.Children.Add(placeholder);
                footer.Children.Add(response);
            }
            body.Children.Add(footer);
            layout.Children.Add(body);
        }

        Button Option(int index)
        {
            var button = AgentUi.Nav("", "AgentQuestionOption" + index);
            button.Background = button.BorderBrush = Brushes.Transparent;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.MinHeight = 31;
            button.Padding = new Thickness(7, 5, 7, 5);
            button.Margin = new Thickness(0, 0, 0, 2);
            AutomationProperties.SetName(button, request.Options[index]);

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(25) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var number = new Border
            {
                Background = ThemeManager.Brush("#EDF0F4", "#303847"),
                CornerRadius = new CornerRadius(4), Width = 18, Height = 18,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Child = Ui.InlineText((index + 1).ToString(CultureInfo.CurrentUICulture), 10, Ui.Muted)
            };
            ((TextBlock)number.Child).HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)number.Child).VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(number);
            var detail = new StackPanel();
            var label = Ui.Text(request.Options[index], 13, Ui.Ink);
            if (request.RecommendedOptionIndex == index)
            {
                string recommendation = RecommendationLabel(request.Options[index]);
                LocalizedUi.Set(label, "Text", () => TextResources.Format("agentQuestion.recommended", recommendation));
                LocalizedUi.Automation(button, () => TextResources.Format("agentQuestion.recommended", recommendation));
                label.FontWeight = FontWeights.SemiBold;
            }
            detail.Children.Add(label);
            if (index < request.OptionDescriptions.Length && !String.IsNullOrWhiteSpace(request.OptionDescriptions[index]))
                detail.Children.Add(Ui.Text(request.OptionDescriptions[index], 11, Ui.Muted));
            Grid.SetColumn(detail, 1);
            row.Children.Add(detail);
            button.Content = row;
            button.Click += delegate
            {
                if (input != null) input.Clear();
                selected = index;
                RefreshAnswer();
            };
            return button;
        }

        static string RecommendationLabel(string option)
        {
            foreach (string suffix in new[] { "(Recommended)", "（推荐）" })
            {
                if (option.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return option.Substring(0, option.Length - suffix.Length).TrimEnd();
            }
            return option;
        }

        void RefreshAnswer()
        {
            for (int index = 0; index < options.Children.Count; index++)
            {
                var option = (Button)options.Children[index];
                bool isSelected = index == selected;
                option.Background = isSelected ? ThemeManager.Brush("#EAF2FF", "#233650") : Brushes.Transparent;
                option.BorderBrush = isSelected ? ThemeManager.Brush("#B8D0F5", "#4B6191") : Brushes.Transparent;
            }
            if (placeholder != null) placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            send.IsEnabled = selected.HasValue || input != null && !String.IsNullOrWhiteSpace(input.Text);
        }

        void SubmitAnswer()
        {
            Submit(new AgentQuestionAnswer { OptionIndex = selected, Text = selected.HasValue || input == null ? null : input.Text });
        }

        void Submit(AgentQuestionAnswer answer)
        {
            if (controller.Submit(request.SessionId, request.TaskId, request.CallId, answer)) IsEnabled = false;
        }

        internal void OpenAndFocus()
        {
            expand.Visibility = Visibility.Collapsed;
            body.Visibility = Visibility.Visible;
            BringIntoView();
            if (input != null && input.Text.Length > 0) input.Focus();
            else if (options.Children.Count > 0) ((Button)options.Children[0]).Focus();
            else if (input != null) input.Focus();
        }
    }
}
