// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace DeviceCompanion
{
    internal static class Ui
    {
        internal static readonly Color AccentColor = Color.Parse("#146D65");
        internal static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#596C74"));
        internal static readonly IBrush Accent = new SolidColorBrush(AccentColor);
        internal static readonly IBrush Warning = new SolidColorBrush(Color.Parse("#805200"));
        internal static readonly IBrush Surface = Brushes.White;
        internal static readonly IBrush Background = new SolidColorBrush(Color.Parse("#F5F6F3"));
        internal static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#1C3038"));
        internal static readonly IBrush Sidebar = new SolidColorBrush(Color.Parse("#142D38"));
        internal static readonly IBrush SidebarText = new SolidColorBrush(Color.Parse("#E6EFF0"));
        internal static readonly IBrush SidebarMuted = new SolidColorBrush(Color.Parse("#ACBEC4"));
        internal static readonly IBrush Stroke = new SolidColorBrush(Color.Parse("#DDE5E7"));
        internal static readonly IBrush AccentSoft = new SolidColorBrush(Color.Parse("#E3F1EF"));
        internal static readonly IBrush BatteryCharging = new SolidColorBrush(Color.Parse("#245DA8"));
        internal static readonly IBrush BatteryChargingSoft = new SolidColorBrush(Color.Parse("#E8EFF9"));
        private static readonly IBrush ButtonHover = new SolidColorBrush(Color.Parse("#EDF2F1"));
        private static readonly IBrush ButtonPressed = new SolidColorBrush(Color.Parse("#DFE8E6"));
        private static readonly IBrush ButtonStroke = new SolidColorBrush(Color.Parse("#BAC8C9"));
        private static readonly IBrush AccentHover = new SolidColorBrush(Color.Parse("#115F58"));
        private static readonly IBrush AccentPressed = new SolidColorBrush(Color.Parse("#0D504A"));
        private static readonly IBrush DisabledSurface = new SolidColorBrush(Color.Parse("#EBEFED"));
        private static readonly IBrush DisabledText = new SolidColorBrush(Color.Parse("#87938F"));
        private static readonly IBrush NavigationHover = new SolidColorBrush(Color.Parse("#203F49"));
        private static readonly IBrush NavigationSelected = new SolidColorBrush(Color.Parse("#285653"));
        private static readonly IBrush NavigationSelectedHover = new SolidColorBrush(Color.Parse("#30645F"));
        internal static TextBlock Text(string text, double size = 14, IBrush foreground = null)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = foreground ?? Ink,
                FontWeight = size >= 18 ? FontWeight.SemiBold : FontWeight.Normal,
                TextWrapping = TextWrapping.Wrap, LineHeight = size * (size >= 18 ? 1.3 : 1.5) };
        }
        internal static StackPanel Stack(params Control[] children)
        {
            var panel = new StackPanel { Spacing = 12 };
            foreach (var child in children) panel.Children.Add(child);
            return panel;
        }
        internal static WrapPanel Row(params Control[] children)
        {
            var panel = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var child in children) { child.Margin = new Thickness(0, 0, 12, 12); panel.Children.Add(child); }
            return panel;
        }
        internal static Border Card(Control content)
        {
            return new Border { Background = Surface, BorderBrush = Stroke, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Padding = new Thickness(20), Child = content };
        }
        internal static Button Button(string text, Action action)
        {
            var button = new Button { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, MinHeight = 40, Padding = new Thickness(16, 8) };
            AutomationProperties.SetName(button, text);
            button.Click += delegate { action(); };
            return button;
        }
        internal static Control Field(string label, Control input)
        {
            AutomationProperties.SetName(input, label);
            input.MinHeight = 36;
            return Stack(Text(label, 14, Muted), input);
        }
        internal static ScrollViewer Scroll(Control content)
        {
            return new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        }
        internal static void Primary(Button button) { button.Classes.Add("accent"); }
        internal static void Style(Window window)
        {
            window.FontFamily = PlatformServices.Current.DefaultFont; window.FontSize = 14;
            window.Background = Background; window.Foreground = Ink;
            // Fluent reads these resources directly on PART_ContentPresenter for each state.
            SetButtonResources(window.Resources, "Button", "", Surface, Ink, ButtonStroke);
            SetButtonResources(window.Resources, "Button", "PointerOver", ButtonHover, Ink, ButtonStroke);
            SetButtonResources(window.Resources, "Button", "Pressed", ButtonPressed, Ink, ButtonStroke);
            SetButtonResources(window.Resources, "Button", "Disabled", DisabledSurface, DisabledText, Stroke);
            SetButtonResources(window.Resources, "AccentButton", "", Accent, Brushes.White, Accent);
            SetButtonResources(window.Resources, "AccentButton", "PointerOver", AccentHover, Brushes.White, AccentHover);
            SetButtonResources(window.Resources, "AccentButton", "Pressed", AccentPressed, Brushes.White, AccentPressed);
            SetButtonResources(window.Resources, "AccentButton", "Disabled", DisabledSurface, DisabledText, Stroke);
            window.Styles.Add(new Style(s => s.OfType<Button>()) { Setters = {
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(8)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
                new Setter(Animatable.TransitionsProperty, null) } });
            window.Styles.Add(new Style(s => s.OfType<Button>().Class(":pressed")) { Setters = {
                new Setter(Visual.RenderTransformProperty, null) } });
            window.Styles.Add(new Style(s => s.OfType<Button>().Class("navigation")) { Setters = {
                new Setter(TemplatedControl.ForegroundProperty, SidebarText),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Left) } });
            AddNavigationState(window, s => s.OfType<Button>().Class("navigation"), Brushes.Transparent, SidebarText);
            AddNavigationState(window, s => s.OfType<Button>().Class("navigation").Class(":pointerover"), NavigationHover, SidebarText);
            AddNavigationState(window, s => s.OfType<Button>().Class("navigation").Class("selected"), NavigationSelected, Brushes.White);
            AddNavigationState(window, s => s.OfType<Button>().Class("navigation").Class("selected").Class(":pointerover"), NavigationSelectedHover, Brushes.White);
            AddNavigationState(window, s => s.OfType<Button>().Class("navigation").Class(":pressed"), Accent, Brushes.White);
            AddNavigationState(window, s => s.OfType<Button>().Class("navigation").Class(":disabled"), Brushes.Transparent, SidebarMuted);
        }
        private static void SetButtonResources(IResourceDictionary resources, string prefix, string state,
            IBrush background, IBrush foreground, IBrush border)
        {
            resources[prefix + "Background" + state] = background;
            resources[prefix + "Foreground" + state] = foreground;
            resources[prefix + "BorderBrush" + state] = border;
        }
        private static void AddNavigationState(Window window, Func<Selector, Selector> selector, IBrush background, IBrush foreground)
        {
            // Keep the Fluent template and its native keyboard focus adorner intact.
            window.Styles.Add(new Style(s => selector(s).Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")) { Setters = {
                new Setter(ContentPresenter.BackgroundProperty, background),
                new Setter(ContentPresenter.ForegroundProperty, foreground),
                new Setter(ContentPresenter.BorderBrushProperty, Brushes.Transparent) } });
        }
        internal static async Task<bool> Confirm(Window owner, string title, string message, string accept = null)
        {
            var dialog = new Window { Title = title, Width = 500, MaxWidth = Math.Max(300, owner.Bounds.Width - 40),
                SizeToContent = SizeToContent.Height, MaxHeight = Math.Max(320, owner.Bounds.Height - 40),
                WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = true, ShowInTaskbar = false };
            Style(dialog);
            var cancel = Button(L.Get("Shell.Cancel"), () => dialog.Close(false)); cancel.IsCancel = true;
            var confirm = Button(accept ?? L.Get("Shell.Confirm"), () => dialog.Close(true)); Primary(confirm);
            dialog.Content = Scroll(new StackPanel { Margin = new Thickness(24), Spacing = 20, Children = {
                Text(title, 22), Text(message), Row(cancel, confirm) } });
            dialog.Opened += delegate { cancel.Focus(); };
            return await dialog.ShowDialog<bool>(owner);
        }
        internal static async Task Message(Window owner, string title, string message)
        {
            var dialog = new Window { Title = title, Width = 500, MaxWidth = Math.Max(300, owner.Bounds.Width - 40),
                SizeToContent = SizeToContent.Height, MaxHeight = Math.Max(320, owner.Bounds.Height - 40),
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
            Style(dialog);
            var close = Button(L.Get("Shell.Close"), () => dialog.Close()); close.IsCancel = true;
            dialog.Content = Scroll(new StackPanel { Margin = new Thickness(24), Spacing = 20, Children = { Text(title, 22), Text(message), close } });
            dialog.Opened += delegate { close.Focus(); };
            await dialog.ShowDialog(owner);
        }
    }
}
