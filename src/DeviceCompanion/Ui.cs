// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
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
using Avalonia.VisualTree;

namespace DeviceCompanion
{
    internal static class Ui
    {
        internal static readonly Color LightAccent = Color.Parse("#146D65");
        internal static readonly Color DarkAccent = Color.Parse("#1F7D73");
        internal static readonly SolidColorBrush Muted = new(Color.Parse("#596C74"));
        internal static readonly SolidColorBrush Accent = new(LightAccent);
        internal static readonly SolidColorBrush Warning = new(Color.Parse("#805200"));
        internal static readonly SolidColorBrush Surface = new(Colors.White);
        internal static readonly SolidColorBrush Background = new(Color.Parse("#F5F6F3"));
        internal static readonly SolidColorBrush Ink = new(Color.Parse("#1C3038"));
        internal static readonly SolidColorBrush Sidebar = new(Color.Parse("#142D38"));
        internal static readonly SolidColorBrush SidebarText = new(Color.Parse("#E6EFF0"));
        internal static readonly SolidColorBrush SidebarMuted = new(Color.Parse("#ACBEC4"));
        internal static readonly SolidColorBrush Stroke = new(Color.Parse("#DDE5E7"));
        internal static readonly SolidColorBrush AccentSoft = new(Color.Parse("#E3F1EF"));
        internal static readonly SolidColorBrush BatteryCharging = new(Color.Parse("#245DA8"));
        internal static readonly SolidColorBrush BatteryChargingSoft = new(Color.Parse("#E8EFF9"));
        internal static readonly SolidColorBrush ArtworkShell = new(Color.Parse("#F5F6F3"));
        private static readonly SolidColorBrush ButtonHover = new(Color.Parse("#EDF2F1"));
        private static readonly SolidColorBrush ButtonPressed = new(Color.Parse("#DFE8E6"));
        private static readonly SolidColorBrush ButtonStroke = new(Color.Parse("#BAC8C9"));
        private static readonly SolidColorBrush AccentHover = new(Color.Parse("#115F58"));
        private static readonly SolidColorBrush AccentPressed = new(Color.Parse("#0D504A"));
        private static readonly SolidColorBrush DisabledSurface = new(Color.Parse("#EBEFED"));
        private static readonly SolidColorBrush DisabledText = new(Color.Parse("#87938F"));
        private static readonly SolidColorBrush NavigationHover = new(Color.Parse("#203F49"));
        private static readonly SolidColorBrush NavigationSelected = new(Color.Parse("#285653"));
        private static readonly SolidColorBrush NavigationSelectedHover = new(Color.Parse("#30645F"));
        private static readonly List<WeakReference<Window>> windows = new();
        private static bool isDark;
        private static bool paletteApplied;
        internal static bool IsDark => isDark;
        // Custom visuals read these instances at render time, so mutation plus invalidation is the whole repaint path.
        internal static bool ApplyPalette(bool dark)
        {
            bool changed = !paletteApplied || isDark != dark;
            isDark = dark;
            paletteApplied = true;
            if (!changed) return false;
            Background.Color = Color.Parse(dark ? "#151B1F" : "#F5F6F3");
            Surface.Color = Color.Parse(dark ? "#1F272C" : "#FFFFFF");
            Ink.Color = Color.Parse(dark ? "#E7EDEF" : "#1C3038");
            Muted.Color = Color.Parse(dark ? "#9AAAB0" : "#596C74");
            Stroke.Color = Color.Parse(dark ? "#334047" : "#DDE5E7");
            Accent.Color = dark ? DarkAccent : LightAccent;
            AccentSoft.Color = Color.Parse(dark ? "#1F3B38" : "#E3F1EF");
            Warning.Color = Color.Parse(dark ? "#E5B567" : "#805200");
            BatteryCharging.Color = Color.Parse(dark ? "#7FB6F0" : "#245DA8");
            BatteryChargingSoft.Color = Color.Parse(dark ? "#1A2B3F" : "#E8EFF9");
            ButtonHover.Color = Color.Parse(dark ? "#273239" : "#EDF2F1");
            ButtonPressed.Color = Color.Parse(dark ? "#2F3B43" : "#DFE8E6");
            ButtonStroke.Color = Color.Parse(dark ? "#44535B" : "#BAC8C9");
            AccentHover.Color = Color.Parse("#115F58");
            AccentPressed.Color = Color.Parse("#0D504A");
            DisabledSurface.Color = Color.Parse(dark ? "#242C31" : "#EBEFED");
            DisabledText.Color = Color.Parse(dark ? "#78868C" : "#87938F");
            Sidebar.Color = Color.Parse("#142D38");
            SidebarText.Color = Color.Parse("#E6EFF0");
            SidebarMuted.Color = Color.Parse("#ACBEC4");
            NavigationHover.Color = Color.Parse("#203F49");
            NavigationSelected.Color = Color.Parse("#285653");
            NavigationSelectedHover.Color = Color.Parse("#30645F");
            ArtworkShell.Color = Color.Parse(dark ? "#2A343A" : "#F5F6F3");
            return true;
        }
        internal static void ApplyTheme(string preference)
        {
            var app = Application.Current;
            ThemeVariant variant = preference switch
            {
                "light" => ThemeVariant.Light,
                "dark" => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
            if (app != null) app.RequestedThemeVariant = variant;
            bool dark = variant == ThemeVariant.Dark ||
                (variant == ThemeVariant.Default && app?.ActualThemeVariant == ThemeVariant.Dark);
            if (ApplyPalette(dark)) RefreshWindows();
        }
        internal static void SyncTheme(Application application = null)
        {
            var app = application ?? Application.Current;
            if (app == null) return;
            if (ApplyPalette(app.ActualThemeVariant == ThemeVariant.Dark)) RefreshWindows();
        }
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
        internal static Border Rule() => new Border { Height = 1, Background = Stroke };
        internal static TextBlock Eyebrow(string text)
        {
            var label = Text(text, 11, Muted);
            label.FontWeight = FontWeight.SemiBold;
            return label;
        }
        internal static TextBlock Heading(string text)
        {
            var heading = Text(text, 16);
            heading.FontWeight = FontWeight.SemiBold;
            return heading;
        }
        internal static Control CardHeader(string title, string hint = null)
        {
            var stack = new StackPanel { Spacing = 4 };
            stack.Children.Add(Heading(title));
            if (!string.IsNullOrEmpty(hint)) stack.Children.Add(Text(hint, 13, Muted));
            return stack;
        }
        // A reading in the shared device-card language: label, value, optional context.
        internal static Control Stat(TextBlock value, string label, string caption = null, double size = 28)
        {
            value.FontSize = size;
            var stack = new StackPanel { Spacing = 2 };
            stack.Children.Add(Eyebrow(label));
            stack.Children.Add(value);
            if (!string.IsNullOrEmpty(caption)) stack.Children.Add(Text(caption, 12, Muted));
            return stack;
        }
        internal static Control Disclosure(string title, Control content, bool expanded = false) => Disclosure(title, null, content, expanded);
        // One text-link toggle replaces the themed Expander bars; content stays in the page flow.
        internal static Control Disclosure(string title, string hint, Control content, bool expanded = false)
        {
            var heading = Text(title, 14, Ink);
            heading.FontWeight = FontWeight.SemiBold;
            var chevron = Text(expanded ? "▾" : "▸", 14, Accent);
            var column = new StackPanel { Spacing = 2 };
            column.Children.Add(heading);
            if (!string.IsNullOrEmpty(hint)) column.Children.Add(Text(hint, 12, Muted));
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            row.Children.Add(column);
            chevron.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(chevron, 1);
            row.Children.Add(chevron);
            var toggle = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
            toggle.Classes.Add("link");
            AutomationProperties.SetName(toggle, title);
            var panel = new Border { Child = content, IsVisible = expanded, Margin = new Thickness(0, 10, 0, 0) };
            toggle.Click += delegate { panel.IsVisible = !panel.IsVisible; chevron.Text = panel.IsVisible ? "▾" : "▸"; };
            var stack = new StackPanel();
            stack.Children.Add(toggle);
            stack.Children.Add(panel);
            return stack;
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
            // A capped star column keeps forms readable on wide pages without centring them.
            var host = new Grid();
            host.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star) { MaxWidth = 460 });
            host.Children.Add(input);
            return Stack(Text(label, 14, Muted), host);
        }
        internal static ScrollViewer Scroll(Control content)
        {
            return new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        }
        internal static void Primary(Button button) { button.Classes.Add("accent"); }
        internal static NumericUpDown Number(decimal min, decimal max, decimal step, decimal value) =>
            new NumericUpDown { Minimum = min, Maximum = max, Increment = step, Value = value, MinWidth = 110, FormatString = "0", NumberFormat = L.Culture.NumberFormat };
        internal static void Style(Window window)
        {
            windows.RemoveAll(reference => !reference.TryGetTarget(out _));
            windows.Add(new WeakReference<Window>(window));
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
            // Device chips reuse the navigation template hooks, so selection
            // survives pointer states without a second style system.
            window.Styles.Add(new Style(s => s.OfType<Button>().Class("chip")) { Setters = {
                new Setter(TemplatedControl.PaddingProperty, new Thickness(12, 8)) } });
            AddNavigationState(window, s => s.OfType<Button>().Class("chip"), Surface, Ink);
            AddNavigationState(window, s => s.OfType<Button>().Class("chip").Class(":pointerover"), ButtonHover, Ink);
            AddNavigationState(window, s => s.OfType<Button>().Class("chip").Class("selected"), Accent, Brushes.White);
            AddNavigationState(window, s => s.OfType<Button>().Class("chip").Class("selected").Class(":pointerover"), AccentHover, Brushes.White);
            // Text-only controls: they must read as a link, not as another box.
            window.Styles.Add(new Style(s => s.OfType<Button>().Class("link")) { Setters = {
                new Setter(TemplatedControl.PaddingProperty, new Thickness(0)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                new Setter(Layoutable.MinHeightProperty, 0.0),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold) } });
            AddNavigationState(window, s => s.OfType<Button>().Class("link"), Brushes.Transparent, Accent);
            AddNavigationState(window, s => s.OfType<Button>().Class("link").Class(":pointerover"), AccentSoft, Accent);
            AddNavigationState(window, s => s.OfType<Button>().Class("link").Class(":pressed"), AccentSoft, Accent);
        }
        private static void RefreshWindows()
        {
            foreach (var reference in windows.ToArray())
            {
                if (!reference.TryGetTarget(out Window window)) { windows.Remove(reference); continue; }
                window.InvalidateVisual();
                foreach (var visual in window.GetVisualDescendants()) visual.InvalidateVisual();
            }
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
        internal static async Task<bool> Confirm(Window owner, string title, string message, string accept = null, string cancel = null)
        {
            var dialog = new Window { Title = title, Width = 500, MaxWidth = Math.Max(300, owner.Bounds.Width - 40),
                SizeToContent = SizeToContent.Height, MaxHeight = Math.Max(320, owner.Bounds.Height - 40),
                WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = true, ShowInTaskbar = false };
            Style(dialog);
            var dismiss = Button(cancel ?? L.Get("Shell.Cancel"), () => dialog.Close(false)); dismiss.IsCancel = true;
            var confirm = Button(accept ?? L.Get("Shell.Confirm"), () => dialog.Close(true)); Primary(confirm);
            dialog.Content = Scroll(new StackPanel { Margin = new Thickness(24), Spacing = 20, Children = {
                Text(title, 22), Text(message), Row(dismiss, confirm) } });
            dialog.Opened += delegate { dismiss.Focus(); };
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
