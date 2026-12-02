using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
namespace Dafeiyu.Tests
{
    public static class UiResourceTests
    {
        static int checks;
        static readonly BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        static void Check(bool value, string text) { if (!value) throw new Exception(text); checks++; Console.WriteLine("PASS " + text); }
        static void Pump(int milliseconds)
        {
            var frame = new DispatcherFrame(); var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; }; timer.Start(); Dispatcher.PushFrame(frame);
        }
        static void Receive(MessageUpdatePump pump, string id, string text)
        { typeof(MessageUpdatePump).GetMethod("Receive", Hidden).Invoke(pump, new object[] { Snapshot(id, text) }); }
        static ChatMessage Snapshot(string id, string text) { var message = new ChatMessage("assistant", text); typeof(ChatMessage).GetProperty("Id").SetValue(message, id, null); return message; }
        static DispatcherTimer Clock(MessageUpdatePump pump) { return (DispatcherTimer)typeof(MessageUpdatePump).GetField("timer", Hidden).GetValue(pump); }
        static void CheckCloseFeedback(Button button, string label, bool destructive)
        {
            foreach (var state in new[] { new { Property = UIElement.IsMouseOverProperty, Color = "#FFD92536" },
                new { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Color = "#FFB91E2D" } })
            {
                var trigger = button.Template.Triggers.OfType<MultiTrigger>().FirstOrDefault(t =>
                    t.Conditions.Any(condition => condition.Property == state.Property && Equals(condition.Value, true)) &&
                    t.Conditions.Any(condition => condition.Property == UIElement.IsEnabledProperty && Equals(condition.Value, true)));
                string background = destructive ? state.Color : state.Property == UIElement.IsMouseOverProperty ? "#10000000" : "#20000000";
                Check(trigger != null && trigger.Setters.OfType<Setter>().Any(setter =>
                    setter.Property == Border.BackgroundProperty && setter.Value.ToString() == background), label + " uses the requested close highlight");
                Check(trigger.Setters.OfType<Setter>().Any(setter =>
                    setter.Property == TextElement.ForegroundProperty && setter.Value.ToString() == "#FFFFFFFF") == destructive,
                    label + " uses white ink only for a red close surface");
            }
            button.Measure(new Size(56, 56));
            button.Arrange(new Rect(0, 0, 56, 56));
            var content = (ContentPresenter)button.Template.FindName("CloseGlyph", button);
            var glyph = (System.Windows.Shapes.Path)((Canvas)((Viewbox)button.Content).Child).Children[0];
            Check(ReferenceEquals(content.Content, button.Content) && VisualTreeHelper.GetParent(glyph) != null,
                label + " still renders the original close icon");
            var surface = (Border)button.Template.FindName("CloseSurface", button);
            var inkBounds = glyph.TransformToVisual(surface).TransformBounds(glyph.RenderedGeometry.Bounds);
            Check(Math.Abs(inkBounds.Left + inkBounds.Width / 2 - surface.ActualWidth / 2) < .6 &&
                Math.Abs(inkBounds.Top + inkBounds.Height / 2 - surface.ActualHeight / 2) < .6,
                label + " centers the X on the hover surface");
            if (destructive)
            {
                content.SetValue(TextElement.ForegroundProperty, Brushes.White);
                Pump(15);
                Check(glyph.Stroke.ToString() == "#FFFFFFFF", label + " carries the presenter color to the rendered X");
            }
        }
        [STAThread]
        public static int Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; PetWindow pet = null; Window host = null;
            try
            {
                var cfg = new PetSettings { AutoUpdate = false, GreetingEnabled = false, ReadReplies = false, ShowPredictedMessages = false };
                foreach (var key in cfg.Hotkeys.Keys.ToArray()) cfg.Hotkeys[key] = "";
                pet = new PetWindow(null, cfg, new SettingsStore(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "resource-" + Guid.NewGuid().ToString("N"), "settings.json")), null);
                var caption = ShellIcons.Button("close", "Close window", null);
                CloseButtonFeedback.Apply(caption, destructive: true, caption: true);
                CheckCloseFeedback(caption, "window close", true);
                var quick = UiIcons.Button("close", "Dismiss");
                CloseButtonFeedback.Apply(quick, destructive: true);
                CheckCloseFeedback(quick, "quick chat close", true);
                var compact = UiIcons.Button("close", "Dismiss");
                compact.Width = compact.Height = compact.MinHeight = 28;
                compact.Padding = new Thickness(6);
                CheckCloseFeedback(compact, "28-DIP dialog close", false);
                var tabClose = UiIcons.Button("close", "Dismiss");
                tabClose.Width = tabClose.Height = tabClose.MinHeight = 24;
                tabClose.Padding = new Thickness(4);
                CheckCloseFeedback(tabClose, "24-DIP file tab close", false);
                Check(!ShellIcons.Button("minimize", "Minimize", null).Template.Triggers.OfType<MultiTrigger>().Any(),
                    "minimize retains its standard chrome feedback");
                var received = new List<ChatMessage>(); var pump = new MessageUpdatePump(pet.Conversation, received.Add);
                Check(!Clock(pump).IsEnabled, "message pump has no idle polling timer");
                Task.Run(delegate { for (int i = 0; i < 100; i++) Receive(pump, "one", i.ToString()); Receive(pump, "two", "other"); }).Wait();
                Pump(160); Check(received.Count == 2 && received.Single(m => m.Id == "one").Content == "99", "worker bursts coalesce to the latest snapshot for each message");
                Check(!Clock(pump).IsEnabled, "drained message pump returns to idle without polling");
                Receive(pump, "one", "next"); Pump(160); Check(received.Count == 3 && received.Last().Content == "next", "new activity restarts delivery after idle");
                Receive(pump, "one", "discard"); pump.Dispose(); Pump(160); Check(received.Count == 3 && !Clock(pump).IsEnabled, "dispose cancels scheduled delivery and timer");
                var navigation = new AgentWorkspaceNavigation(pet, delegate { }); host = new Window { Content = navigation, Width = 300, Height = 600, ShowInTaskbar = false }; host.Show(); Pump(50);
                var sidebar = (ProjectSidebar)typeof(AgentWorkspaceNavigation).GetField("projectNav", Hidden).GetValue(navigation);
                var popup = sidebar.HoverDetails; popup.Child = new Border(); popup.PlacementTarget = sidebar; popup.IsOpen = true; Pump(30); navigation.Dispose();
                Check(!popup.IsOpen && !Object.ReferenceEquals(popup,sidebar.HoverDetails) && sidebar.HoverDetails.Child==null && popup.Child!=null && popup.PlacementTarget==sidebar, "disposing navigation retires the old popup intact for native teardown and keeps no reusable content");
                Check(typeof(AgentWorkspaceNavigation).GetField("project", Hidden) == null, "obsolete invisible project label is removed");
                var art = new AdditionalInteractions(); var skin = pet.Catalog.Find("e-bao"); var first = art.Get(skin, "lifted");
                var frame = first.Frame(0); int stride = frame.PixelWidth * 4; var pixels = new byte[stride * frame.PixelHeight]; frame.CopyPixels(pixels, stride, 0);
                foreach (string action in AdditionalInteractions.Actions) art.Get(skin, action);
                var cache = (System.Collections.IDictionary)typeof(AdditionalInteractions).GetField("clips", Hidden).GetValue(art);
                Check(cache.Count <= 3, "trying every action retains at most three decoded clips");
                var reloaded = art.Get(skin, "lifted"); var actual = new byte[pixels.Length]; reloaded.Frame(0).CopyPixels(actual, stride, 0);
                Check(!ReferenceEquals(first, reloaded) && pixels.SequenceEqual(actual), "evicted action reloads with identical original pixels");
                Check(ReferenceEquals(reloaded, art.Get(skin, "lifted")), "repeated frames reuse the current decoded action");
                art.Get(new SkinDefinition("e-bao", "custom", "", null, false), "idle");
                Check(cache.Count == 0, "switching to a custom skin releases built-in clips even without a matching action");
                pet.Show(); Pump(40); var tail = new System.Windows.Shapes.Polygon();
                BubblePlacement.Follow(host, pet, tail); var geometry = tail.Points; BubblePlacement.Follow(host, pet, tail);
                Check(ReferenceEquals(geometry, tail.Points), "stationary quick chat reuses its tail geometry");
                var windowHandle = new System.Windows.Interop.WindowInteropHelper(host).Handle;
                var petHandle = new System.Windows.Interop.WindowInteropHelper(pet).Handle;
                var area = DesktopInterop.WorkArea(petHandle); DesktopInterop.Move(petHandle, new Point(area.Left + area.Width * .45, area.Top + area.Height * .65));
                BubblePlacement.Follow(host, pet, tail); var before = DesktopInterop.Bounds(windowHandle);
                DesktopInterop.Move(petHandle, new Point(area.Left + area.Width * .6, area.Top + area.Height * .65)); BubblePlacement.Follow(host, pet, tail);
                Check(Math.Abs(DesktopInterop.Bounds(windowHandle).Left - before.Left) > 10, "quick chat still follows an actual pet movement");
                Console.WriteLine("UI resource tests: " + checks + " passed"); return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally { if (host != null) host.Close(); if (pet != null) pet.Close(); app.Shutdown(); }
        }
    }
}
