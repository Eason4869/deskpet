using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using AutomationProperties = System.Windows.Automation.AutomationProperties;

namespace Dafeiyu
{
    internal static class CloseButtonFeedback
    {
        static readonly Brush Hover = Ui.FixedBrush("#D92536");
        static readonly Brush Pressed = Ui.FixedBrush("#B91E2D");
        static readonly ControlTemplate Inline = MakeTemplate(9, false);
        static readonly ControlTemplate RedInline = MakeTemplate(9, true);
        static readonly ControlTemplate RedCaption = MakeTemplate(8, true);

        internal static void Apply(Button button, bool destructive = false, bool caption = false)
        {
            if (Equals(button.Content, "×"))
            {
                var icon = UiIcons.Image("close", button.Foreground);
                icon.Width = icon.Height = 14;
                if (double.IsNaN(button.Width))
                    button.MinWidth = System.Math.Max(button.MinWidth, 10 + button.Padding.Left + button.Padding.Right);
                button.Content = icon;
                if (string.IsNullOrEmpty(AutomationProperties.GetName(button)))
                    button.SetBinding(AutomationProperties.NameProperty, new Binding("ToolTip") { Source = button });
            }
            var glyph = IconPath(button.Content);
            if (glyph != null && destructive)
            {
                button.Foreground = glyph.Stroke;
                BindInk(glyph, Shape.StrokeProperty, glyph.Stroke);
            }
            button.Template = destructive ? (caption ? RedCaption : RedInline) : Inline;
        }

        static Path IconPath(object content)
        {
            var viewbox = content as Viewbox;
            var canvas = viewbox == null ? null : viewbox.Child as Canvas;
            return canvas != null && canvas.Children.Count == 1 ? canvas.Children[0] as Path : null;
        }

        static void BindInk(FrameworkElement element, DependencyProperty property, Brush fallback)
        {
            element.SetBinding(property, new Binding
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ContentPresenter), 1),
                Path = new PropertyPath("(0)", TextElement.ForegroundProperty),
                FallbackValue = fallback
            });
        }

        static ControlTemplate MakeTemplate(double radius, bool destructive)
        {
            var layout = new FrameworkElementFactory(typeof(Grid));
            var surface = new FrameworkElementFactory(typeof(Border), "CloseSurface");
            surface.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            surface.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            surface.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            surface.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            layout.AppendChild(surface);
            var highlight = new FrameworkElementFactory(typeof(Border), "CloseHighlight");
            highlight.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            highlight.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            layout.AppendChild(highlight);
            var content = new FrameworkElementFactory(typeof(ContentPresenter), "CloseGlyph");
            content.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ContentControl.ContentProperty));
            // Fixed-size glyphs are centered in the full surface. Padding can
            // over-constrain a compact close button and offset the icon.
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetValue(TextElement.ForegroundProperty, new TemplateBindingExtension(Button.ForegroundProperty));
            layout.AppendChild(content);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = layout };
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            if (destructive)
                focus.Setters.Add(new Setter(Border.BorderBrushProperty, Ui.FixedBrush("#829CFF"), "CloseSurface"));
            else
                focus.Setters.Add(new Setter(Border.BackgroundProperty, Ui.FixedBrush("#10000000"), "CloseHighlight"));
            template.Triggers.Add(focus);
            AddState(template, UIElement.IsMouseOverProperty, destructive ? Hover : Ui.FixedBrush("#10000000"), destructive);
            AddState(template, ButtonBase.IsPressedProperty, destructive ? Pressed : Ui.FixedBrush("#20000000"), destructive);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            template.Triggers.Add(disabled);
            return template;
        }

        static void AddState(ControlTemplate template, DependencyProperty property, Brush background, bool destructive)
        {
            var state = new MultiTrigger();
            state.Conditions.Add(new Condition(property, true));
            state.Conditions.Add(new Condition(UIElement.IsEnabledProperty, true));
            state.Setters.Add(new Setter(Border.BackgroundProperty, background, destructive ? "CloseSurface" : "CloseHighlight"));
            if (destructive)
            {
                state.Setters.Add(new Setter(Border.BorderBrushProperty, background, "CloseSurface"));
                state.Setters.Add(new Setter(TextElement.ForegroundProperty, Brushes.White, "CloseGlyph"));
            }
            template.Triggers.Add(state);
        }
    }
}
