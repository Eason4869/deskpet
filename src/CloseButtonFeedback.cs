using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dafeiyu
{
    internal static class CloseButtonFeedback
    {
        static readonly Brush Hover = Ui.FixedBrush("#D92536");
        static readonly Brush Pressed = Ui.FixedBrush("#B91E2D");
        static readonly ControlTemplate Inline = MakeTemplate(9);
        static readonly ControlTemplate Caption = MakeTemplate(8);

        internal static void Apply(Button button, bool caption = false)
        {
            var glyph = IconPath(button.Content);
            if (glyph != null)
            {
                button.Foreground = glyph.Stroke;
                BindInk(glyph, Shape.StrokeProperty, glyph.Stroke);
            }
            button.Template = caption ? Caption : Inline;
        }

        internal static void BindIcon(FrameworkElement icon)
        {
            var glyph = IconPath(icon);
            if (glyph != null) BindInk(glyph, Shape.StrokeProperty, glyph.Stroke);
        }

        static Path IconPath(object content)
        {
            var viewbox = content as Viewbox;
            var canvas = viewbox == null ? null : viewbox.Child as Canvas;
            return canvas != null && canvas.Children.Count == 1 ? canvas.Children[0] as Path : null;
        }

        internal static void BindInk(FrameworkElement element, DependencyProperty property, Brush fallback)
        {
            element.SetBinding(property, new Binding
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ContentPresenter), 1),
                Path = new PropertyPath("(0)", TextElement.ForegroundProperty),
                FallbackValue = fallback
            });
        }

        static ControlTemplate MakeTemplate(double radius)
        {
            var surface = new FrameworkElementFactory(typeof(Border), "CloseSurface");
            surface.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            surface.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            surface.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            surface.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            var content = new FrameworkElementFactory(typeof(ContentPresenter), "CloseGlyph");
            content.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ContentControl.ContentProperty));
            content.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Button.PaddingProperty));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetValue(TextElement.ForegroundProperty, new TemplateBindingExtension(Button.ForegroundProperty));
            surface.AppendChild(content);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = surface };
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Ui.FixedBrush("#829CFF"), "CloseSurface"));
            template.Triggers.Add(focus);
            AddState(template, UIElement.IsMouseOverProperty, Hover);
            AddState(template, ButtonBase.IsPressedProperty, Pressed);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "CloseSurface"));
            template.Triggers.Add(disabled);
            return template;
        }

        static void AddState(ControlTemplate template, DependencyProperty property, Brush background)
        {
            var state = new MultiTrigger();
            state.Conditions.Add(new Condition(property, true));
            state.Conditions.Add(new Condition(UIElement.IsEnabledProperty, true));
            state.Setters.Add(new Setter(Border.BackgroundProperty, background, "CloseSurface"));
            state.Setters.Add(new Setter(Border.BorderBrushProperty, background, "CloseSurface"));
            state.Setters.Add(new Setter(TextElement.ForegroundProperty, Brushes.White, "CloseGlyph"));
            template.Triggers.Add(state);
        }
    }
}
