using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Dafeiyu
{
    internal sealed class WorkTaskMarker
    {
        internal string Id, Anchor, Title, Detail, Status, ActionLabel;
        internal bool Attention, Complete;
        internal Action Jump, Open;

        internal static IList<WorkTaskMarker> FromHistory(IList<ChatMessage> history)
        {
            var prompts = history.Where(message => message.Role == "user")
                .GroupBy(message => message.TurnId).ToDictionary(turn => turn.Key, turn => turn.First());
            var markers = new List<WorkTaskMarker>();
            foreach (var task in history.Where(message => message.Role == "assistant" &&
                (!String.IsNullOrEmpty(message.AgentTaskId) || message.WorkMode && message.Status != "pending"))
                .GroupBy(message => String.IsNullOrEmpty(message.AgentTaskId) ? "turn:" + message.TurnId : message.AgentTaskId))
            {
                var last = task.Last();
                var latestReply = task.LastOrDefault(reply => !String.IsNullOrWhiteSpace(reply.Content));
                var prompt = task.Select(reply =>
                {
                    ChatMessage user;
                    return prompts.TryGetValue(reply.TurnId, out user) ? user : null;
                }).FirstOrDefault(user => user != null);
                var anchor = prompt ?? task.FirstOrDefault(reply => !String.IsNullOrWhiteSpace(reply.Content) ||
                    !String.IsNullOrWhiteSpace(reply.Reasoning) || reply.ChangeSummary != null ||
                    (reply.ToolEvents != null && reply.ToolEvents.Count > 0) ||
                    (reply.GeneratedImages != null && reply.GeneratedImages.Count > 0));
                if (anchor == null) continue;
                var snapshot = last.ChangeSummary;
                string state = snapshot == null ? last.Status : snapshot.Status;
                markers.Add(new WorkTaskMarker
                {
                    Id = task.Key,
                    Anchor = anchor.Id,
                    Title = Excerpt(anchor.Content, 112),
                    Detail = latestReply == null ? "" : latestReply.Content,
                    Status = AgentTaskProgressText.Status(new AgentTaskState { Status = state ?? "" }),
                    Complete = state == "complete",
                    Attention = state == "needs_reconciliation" || state == "error" || state == "interrupted",
                    ActionLabel = snapshot != null && snapshot.HasDelivery ? TextResources.Get("workTaskStatus.delivery") : TextResources.Get("workTaskStatus.details")
                });
            }
            return markers;
        }

        internal static string Excerpt(string text, int limit)
        {
            if (String.IsNullOrWhiteSpace(text)) return "";
            string snippet = text.Length > 2100 ? text.Substring(0, 2100) : text;
            snippet = Regex.Replace(snippet, @"\s+", " ").Trim();
            if (snippet.Length <= limit) return snippet;
            return snippet.Substring(0, Char.IsHighSurrogate(snippet[limit - 1]) ? limit - 1 : limit).TrimEnd() + "…";
        }
    }

    internal sealed class WorkTaskStatus : Border
    {
        sealed class Mark
        {
            internal WorkTaskMarker Entry;
            internal Button Button;
            internal Border Line;
            internal ScaleTransform Sound;
            internal bool KeyboardFocus;
        }

        readonly StackPanel ticks = new StackPanel();
        readonly ScrollViewer track;
        readonly Dictionary<string, Mark> marks = new Dictionary<string, Mark>();
        readonly Popup popup;
        readonly Border card;
        readonly TextBlock title, detail, status;
        readonly Button action;
        readonly DispatcherTimer enter = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        readonly DispatcherTimer leave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(145) };
        readonly DispatcherTimer dismiss = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(105) };
        readonly DispatcherTimer sound = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(32) };
        readonly TranslateTransform reveal = new TranslateTransform();
        readonly Brush hoverBrush = ThemeManager.Brush("#EDF3FF", "#262F43");
        readonly Brush attentionBrush = ThemeManager.Brush("#A36531", "#EAB377");
        readonly Brush completeBrush = ThemeManager.Brush("#398568", "#7CCCB0");
        readonly ControlTemplate markerTemplate = (ControlTemplate)ThemeManager.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='5'><ContentPresenter HorizontalAlignment='Stretch' VerticalAlignment='Stretch'/></Border></ControlTemplate>");
        SystemOutputLevel meter;
        Window host;
        string hovered, previewId, pendingId, selectedId;
        string previewDetailText;
        Action pendingAction;
        const double MaxSoundExtension = 1.99;
        const double NeighborPhase = 2.39996323;
        double level, soundPhase;

        internal WorkTaskStatus()
        {
            Name = "WorkTaskStatus";
            Width = 36;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Center;
            Margin = new Thickness(-9, 0, 0, 0);
            Visibility = Visibility.Collapsed;
            track = new ScrollViewer
            {
                Content = ticks, MaxHeight = 312, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
            };
            track.PreviewMouseWheel += delegate { ClosePreview(); };
            Child = track;

            title = Ui.Text("", 13, AgentUi.Ink);
            title.FontWeight = FontWeights.SemiBold;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.TextWrapping = TextWrapping.NoWrap;
            status = Ui.Text("", 11, AgentUi.Muted);
            status.Margin = new Thickness(0, 4, 0, 0);
            detail = Ui.Text("", 12, AgentUi.Muted);
            detail.Margin = new Thickness(0, 7, 0, 0);
            detail.MaxHeight = 60;
            detail.LineHeight = 18;
            detail.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            action = Ui.Button("");
            action.Name = "WorkTaskAction";
            action.HorizontalAlignment = HorizontalAlignment.Left;
            action.MinHeight = 27;
            action.Margin = new Thickness(0, 9, 0, 0);
            action.Click += delegate { Mark mark; if (previewId != null && marks.TryGetValue(previewId, out mark) && mark.Entry.Open != null) mark.Entry.Open(); ClosePreview(); };
            var body = new StackPanel();
            body.Children.Add(title); body.Children.Add(status); body.Children.Add(detail); body.Children.Add(action);
            card = new Border
            {
                Name = "WorkTaskPreview", Width = 302, Padding = new Thickness(13, 10, 13, 10),
                Background = ThemeManager.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11), Child = body, Margin = new Thickness(12),
                RenderTransform = reveal, Effect = new System.Windows.Media.Effects.DropShadowEffect
                { Color = Colors.Black, BlurRadius = 16, ShadowDepth = 3, Opacity = .13 }
            };
            // The shadow gutter belongs to the popup's native window as well. Keep that
            // window outside the marker and its hover surface stationary while the card animates.
            var previewSurface = new Border { Background = Brushes.Transparent, Child = card };
            popup = new Popup { Child = previewSurface, Placement = PlacementMode.Right, AllowsTransparency = true, StaysOpen = true };
            previewSurface.MouseEnter += delegate { KeepPreviewOpen(); };
            previewSurface.MouseLeave += delegate { ScheduleClose(); };
            card.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { RestoreMarkerFocus(); ClosePreview(); e.Handled = true; }
            };
            enter.Tick += delegate { enter.Stop(); ShowPreview(hovered); };
            leave.Tick += delegate { leave.Stop(); if (!previewSurface.IsMouseOver && !IsMouseOver && !card.IsKeyboardFocusWithin) FadePreview(); };
            dismiss.Tick += delegate
            {
                if (previewSurface.IsMouseOver || IsMouseOver || card.IsKeyboardFocusWithin) KeepPreviewOpen();
                else ClosePreview();
            };
            sound.Tick += delegate
            {
                if (!CanAnimate()) { StopSound(); return; }
                if (IsMouseOver || popup.IsOpen) ClearSound();
                else ApplySound(meter == null ? 0 : meter.Peak);
            };
            Loaded += delegate
            {
                host = Window.GetWindow(this);
                if (host != null) { host.StateChanged += HostStateChanged; host.Deactivated += HostDeactivated; }
                SystemParameters.StaticPropertyChanged += MotionChanged;
                UpdateSound();
            };
            Unloaded += delegate
            {
                if (host != null) { host.StateChanged -= HostStateChanged; host.Deactivated -= HostDeactivated; host = null; }
                SystemParameters.StaticPropertyChanged -= MotionChanged;
                ClosePreview();
                StopSound();
            };
            IsVisibleChanged += delegate { if (!IsVisible) ClosePreview(); UpdateSound(); };
            MouseLeave += delegate { ScheduleClose(); };
        }

        internal int VisibleTaskCount { get { return marks.Count; } }
        internal Button PreviewAction { get { return action; } }
        internal string PreviewTitle { get { return title.Text; } }
        internal string PreviewBody { get { return detail.Text; } }
        internal string SelectedTaskId { get { return selectedId; } }

        internal void Fit(double viewport)
        {
            double height = Math.Max(20, Math.Min(312, viewport - 24));
            if (height == track.MaxHeight) return;
            track.MaxHeight = height;
            ClosePreview();
        }

        internal void Present(bool work, IList<WorkTaskMarker> entries, string currentId, Action currentAction)
        {
            if (!work || entries.Count == 0) Reset();
            if (!work) return;
            pendingId = currentId;
            pendingAction = currentAction;
            if (entries.Count == 0) return;
            var ids = new HashSet<string>(entries.Select(entry => entry.Id));
            foreach (var removed in marks.Keys.Where(id => !ids.Contains(id)).ToArray())
            {
                ticks.Children.Remove(marks[removed].Button);
                marks.Remove(removed);
            }
            for (int index = 0; index < entries.Count; index++)
            {
                var entry = entries[index];
                Mark mark;
                if (!marks.TryGetValue(entry.Id, out mark))
                {
                    mark = MakeMark(entry);
                    marks.Add(entry.Id, mark);
                    ticks.Children.Insert(index, mark.Button);
                }
                else if (ticks.Children[index] != mark.Button)
                {
                    ticks.Children.Remove(mark.Button);
                    ticks.Children.Insert(index, mark.Button);
                }
                mark.Entry = entry;
                string name = String.IsNullOrEmpty(entry.Title) ? entry.Status : entry.Title + " · " + entry.Status;
                AutomationProperties.SetName(mark.Button, name);
                Paint(mark, false);
            }
            if (previewId != null)
            {
                Mark mark;
                if (marks.TryGetValue(previewId, out mark)) FillPreview(mark.Entry);
                else ClosePreview();
            }
            Visibility = Visibility.Visible;
        }

        Mark MakeMark(WorkTaskMarker entry)
        {
            var mark = new Mark { Entry = entry, Sound = new ScaleTransform(1, 1) };
            var line = new Border { Height = 2.5, Width = 8, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 0), RenderTransform = mark.Sound };
            mark.Line = line;
            var button = new Button { Name = "WorkTaskMarker", Tag = entry.Id, Content = line, Width = 35, Height = 12,
                Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
            button.Template = markerTemplate;
            mark.Button = button;
            button.MouseEnter += delegate
            {
                hovered = mark.Entry.Id;
                KeepPreviewOpen();
                enter.Stop();
                if (previewId != hovered) enter.Start();
                ClearSound();
                Paint(mark, true);
            };
            button.MouseLeave += delegate { if (hovered == mark.Entry.Id) { hovered = null; enter.Stop(); } Paint(mark, true); ScheduleClose(); };
            button.GotKeyboardFocus += delegate
            {
                mark.KeyboardFocus = Mouse.LeftButton != MouseButtonState.Pressed;
                if (mark.KeyboardFocus) ShowPreview(mark.Entry.Id);
                Paint(mark, true);
            };
            button.LostKeyboardFocus += delegate { mark.KeyboardFocus = false; ScheduleClose(); Paint(mark, true); };
            button.Click += delegate { ClosePreview(); SelectTask(mark.Entry.Id); if (mark.Entry.Jump != null) mark.Entry.Jump(); };
            button.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                switch (e.Key)
                {
                    case Key.Escape: ClosePreview(); break;
                    case Key.Right: ShowPreview(mark.Entry.Id); action.Focus(); break;
                    case Key.Up: case Key.Down:
                        int index = ticks.Children.IndexOf(button) + (e.Key == Key.Up ? -1 : 1);
                        if (index >= 0 && index < ticks.Children.Count) ((Button)ticks.Children[index]).Focus();
                        break;
                    default: return;
                }
                e.Handled = true;
            };
            return mark;
        }

        void Paint(Mark mark, bool animate)
        {
            bool selected = mark.Entry.Id == selectedId;
            bool current = mark.Entry.Id == pendingId;
            bool focus = mark.Button.IsMouseOver || mark.Entry.Id == previewId;
            mark.Button.Background = focus || mark.KeyboardFocus ? hoverBrush : Brushes.Transparent;
            mark.Line.Background = mark.Entry.Attention ? attentionBrush :
                selected || focus || current ? Ui.Blue : mark.Entry.Complete ? completeBrush : AgentUi.Muted;
            mark.Line.Opacity = selected || focus || current || mark.Entry.Attention ? 1 : mark.Entry.Complete ? .63 : .44;
            double next = focus ? 22 : 7;
            double previous = (double)mark.Line.GetAnimationBaseValue(WidthProperty);
            if (Math.Abs(previous - next) < .01) return;
            double painted = mark.Line.Width;
            mark.Line.Width = next;
            if (animate && CanAnimate())
                mark.Line.BeginAnimation(WidthProperty, new DoubleAnimation(painted, next, TimeSpan.FromMilliseconds(155))
                    { FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            else mark.Line.BeginAnimation(WidthProperty, null);
        }

        internal void SelectTask(string id)
        {
            if (id == selectedId) return;
            string previous = selectedId;
            selectedId = id;
            Mark mark;
            if (previous != null && marks.TryGetValue(previous, out mark)) Paint(mark, true);
            if (id == null || !marks.TryGetValue(id, out mark)) return;
            Paint(mark, true);
            if (!mark.Button.IsLoaded || track.ViewportHeight <= 0 || track.ScrollableHeight <= 0 || IsMouseOver) return;
            double y = mark.Button.TranslatePoint(new Point(), track).Y;
            if (y < 0) track.ScrollToVerticalOffset(track.VerticalOffset + y);
            else if (y + mark.Button.ActualHeight > track.ViewportHeight)
                track.ScrollToVerticalOffset(track.VerticalOffset + y + mark.Button.ActualHeight - track.ViewportHeight);
        }

        internal void ShowPreview(string id)
        {
            Mark mark;
            if (id == null || !IsVisible || !marks.TryGetValue(id, out mark)) return;
            KeepPreviewOpen();
            ClearSound();
            bool opening = !popup.IsOpen;
            string previous = previewId;
            previewId = id;
            popup.PlacementTarget = mark.Button;
            FillPreview(mark.Entry);
            Mark prior;
            if (previous != null && previous != id && marks.TryGetValue(previous, out prior)) Paint(prior, true);
            Paint(mark, true);
            popup.IsOpen = true;
            if (opening && CanAnimate())
            {
                card.BeginAnimation(OpacityProperty, new DoubleAnimation(.15, 1, TimeSpan.FromMilliseconds(155)) { FillBehavior = FillBehavior.Stop });
                reveal.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-5, 0, TimeSpan.FromMilliseconds(175))
                    { FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
        }

        void FillPreview(WorkTaskMarker entry)
        {
            title.Text = String.IsNullOrEmpty(entry.Title) ? entry.Status : entry.Title;
            status.Text = String.IsNullOrEmpty(entry.Title) ? "" : entry.Status;
            status.Visibility = status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (previewDetailText != entry.Detail)
            {
                previewDetailText = entry.Detail;
                string raw = entry.Detail ?? "";
                if (raw.Length > 2100) raw = raw.Substring(0, 2100);
                detail.Text = WorkTaskMarker.Excerpt(MarkdownContent.PlainText(raw), 300);
            }
            detail.Visibility = detail.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            action.Content = entry.ActionLabel;
            action.Visibility = entry.Open == null ? Visibility.Collapsed : Visibility.Visible;
        }

        void RestoreMarkerFocus()
        {
            Mark mark;
            if (previewId != null && marks.TryGetValue(previewId, out mark)) mark.Button.Focus();
        }

        void ScheduleClose()
        {
            leave.Stop();
            if (popup.IsOpen) leave.Start();
        }

        void KeepPreviewOpen()
        {
            leave.Stop();
            if (!dismiss.IsEnabled) return;
            dismiss.Stop();
            card.BeginAnimation(OpacityProperty, null);
            reveal.BeginAnimation(TranslateTransform.XProperty, null);
        }

        internal void ClosePreview()
        {
            enter.Stop(); leave.Stop(); dismiss.Stop();
            string previous = previewId;
            hovered = previewId = null;
            popup.IsOpen = false;
            popup.PlacementTarget = null;
            card.BeginAnimation(OpacityProperty, null);
            reveal.BeginAnimation(TranslateTransform.XProperty, null);
            Mark mark;
            if (previous != null && marks.TryGetValue(previous, out mark)) Paint(mark, true);
        }

        void FadePreview()
        {
            if (!popup.IsOpen || !CanAnimate()) { ClosePreview(); return; }
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(card.Opacity, 0, dismiss.Interval));
            reveal.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(reveal.X, -4, dismiss.Interval));
            dismiss.Start();
        }

        internal void Reset()
        {
            ClosePreview();
            selectedId = pendingId = null;
            pendingAction = null;
            StopSound();
            marks.Clear(); ticks.Children.Clear(); track.ScrollToTop();
            Visibility = Visibility.Collapsed;
        }

        internal void OpenPending() { if (pendingId != null && pendingAction != null) pendingAction(); }

        bool CanAnimate() { return IsLoaded && IsVisible && SystemParameters.ClientAreaAnimation && host != null && host.WindowState != WindowState.Minimized; }
        void HostStateChanged(object sender, EventArgs args) { if (!CanAnimate()) ClosePreview(); UpdateSound(); }
        void HostDeactivated(object sender, EventArgs args) { ClosePreview(); }
        void MotionChanged(object sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == "ClientAreaAnimation")
            {
                UpdateSound();
                if (!SystemParameters.ClientAreaAnimation)
                {
                    foreach (var mark in marks.Values) mark.Line.BeginAnimation(WidthProperty, null);
                    card.BeginAnimation(OpacityProperty, null);
                    reveal.BeginAnimation(TranslateTransform.XProperty, null);
                }
            }
        }
        void UpdateSound()
        {
            if (!CanAnimate()) { StopSound(); return; }
            if (meter == null) meter = new SystemOutputLevel();
            sound.Start();
        }
        void StopSound()
        {
            sound.Stop();
            if (meter != null) { meter.Dispose(); meter = null; }
            ClearSound();
        }

        void ClearSound()
        {
            if (level == 0) return;
            level = 0;
            foreach (var mark in marks.Values) mark.Sound.ScaleX = 1;
        }
        internal void ApplySound(double peak)
        {
            double depth = peak < .012 ? 0 : Math.Sqrt(Math.Min(1, peak));
            level += (depth - level) * (depth > level ? .50 : .15);
            if (level < .006) level = 0;
            if (depth > 0) soundPhase = (soundPhase + .24 + .18 * depth) % (2 * Math.PI);
            double extension = MaxSoundExtension * Math.Pow(level, .72);
            int index = 0;
            foreach (var mark in marks.Values)
            {
                double wave = .5 + .5 * Math.Sin(soundPhase + index++ * NeighborPhase);
                mark.Sound.ScaleX = 1 + extension * (.04 + .96 * Math.Pow(wave, 2.2));
            }
        }
    }
}
