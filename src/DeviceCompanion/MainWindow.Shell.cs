// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace DeviceCompanion
{
    public sealed partial class MainWindow : Window
    {
        private void BuildShell()
        {
            var shell = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*") };
            var rail = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(16, 28, 16, 20) };
            var brand = Ui.Stack(Ui.Text(AppIdentity.Name, 24, Ui.SidebarText));
            brand.Margin = new Thickness(14, 0, 0, 34); rail.Children.Add(brand);
            var links = new StackPanel { Spacing = 6 };
            var navButtons = new Button[pages.Length];
            for (int i = 0; i < pages.Length; i++)
            {
                int index = i; string name = ((string[])navigation.ItemsSource)[i];
                var button = Ui.Button(name, () => navigation.SelectedIndex = index);
                button.Classes.Add("navigation"); button.HorizontalAlignment = HorizontalAlignment.Stretch;
                AutomationProperties.SetAutomationId(button, "nav-" + i);
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
                content.Children.Add(new NavigationGlyph(i));
                var label = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(label, 1); content.Children.Add(label);
                button.Content = content; AutomationProperties.SetName(button, name);
                navButtons[i] = button; links.Children.Add(button);
            }
            var linksScroll = Ui.Scroll(links); Grid.SetRow(linksScroll, 1); rail.Children.Add(linksScroll);
            var footer = Ui.Stack(Ui.Text(L.Get("Shell.SupportedDevices", string.Join(", ", PeripheralRegistry.Default.Models.Select(model => model.DisplayName))), 13, Ui.SidebarText));
            footer.Margin = new Thickness(14, 24, 0, 0); Grid.SetRow(footer, 2); rail.Children.Add(footer);
            var sidebar = new Border { Background = Ui.Sidebar, Child = rail }; shell.Children.Add(sidebar);
            var workspace = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") }; Grid.SetColumn(workspace, 1); shell.Children.Add(workspace);
            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(28, 22, 28, 18) };
            var hide = Ui.Button(L.Get(PlatformServices.Current.CloseToTray ? "Shell.HideTray" : "Desktop.Minimize"), HideWindow); Grid.SetColumn(hide, 1); top.Children.Add(hide); workspace.Children.Add(top);
            var compactNav = Ui.Field(L.Get("Shell.Page"), navigation); compactNav.Margin = new Thickness(20, 0, 20, 16); Grid.SetRow(compactNav, 1); workspace.Children.Add(compactNav);
            pageHost.Margin = new Thickness(28, 0, 28, 24); Grid.SetRow(pageHost, 2); workspace.Children.Add(pageHost); Content = shell;
            void Adapt()
            {
                bool compact = Bounds.Width < 850;
                sidebar.IsVisible = !compact; shell.ColumnDefinitions[0].Width = new GridLength(compact ? 0 : 260);
                compactNav.IsVisible = compact; pageHost.Margin = new Thickness(compact ? 20 : 28, 0, compact ? 20 : 28, 24);
            }
            void SelectPage()
            {
                tester.StopTesting(); int index = Math.Max(0, navigation.SelectedIndex); pageHost.Content = pages[index];
                for (int i = 0; i < navButtons.Length; i++) navButtons[i].Classes.Set("selected", i == index);
            }
            navigation.SelectionChanged += delegate { SelectPage(); };
            SizeChanged += delegate { Adapt(); }; Opened += delegate { Adapt(); }; SelectPage();
        }
        private Control Page(string title, string subtitle, params Control[] controls)
        {
            var body = Ui.Stack(Ui.Text(title, 28)); body.Spacing = 18;
            if (!string.IsNullOrEmpty(subtitle)) body.Children.Add(Ui.Text(subtitle, 14, Ui.Muted));
            foreach (var control in controls) body.Children.Add(control);
            return Ui.Scroll(body);
        }
        private void SetupTray()
        {
            if (tray == null) return;
            var menu = new NativeMenu();
            void Add(string text, Action action) { var item = new NativeMenuItem(text); item.Click += delegate { action(); }; menu.Items.Add(item); }
            Add(L.Get("Shell.OpenApp", AppIdentity.Name), ActivateExisting); Add(L.Get("Shell.RefreshDevice"), async () => await Refresh(false));
            pauseMenu.Click += delegate { if (PlatformServices.Current.SupportsMappings) toggleMappings.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); }; menu.Items.Add(pauseMenu); menu.Items.Add(profileMenu);
            Add(L.Get("Shell.BatteryHistory"), () => { ActivateExisting(); navigation.SelectedIndex = 3; }); Add(L.Get("Shell.InputTester"), () => { ActivateExisting(); navigation.SelectedIndex = 4; });
            menu.Items.Add(new NativeMenuItemSeparator()); Add(L.Get("Shell.Exit"), async () => { exiting = true; await Exit(); });
            tray.Menu = menu; tray.ToolTipText = L.Get("Shell.TrayConnecting", AppIdentity.Name); tray.Clicked += delegate { ActivateExisting(); }; UpdateTray(0); tray.IsVisible = true;
            TrayIcon.SetIcons(Application.Current, new TrayIcons { tray });
        }
        private void Post(Action action) { Dispatcher.UIThread.Post(() => { if (!closing) action(); }); }
        public void ActivateExisting() { Show(); WindowState = WindowState.Normal; Activate(); diagnostics.Write(DiagnosticLevel.Info, "session", "activated", "window activated", L.Get("Views.Diagnostics.SessionActivated")); if (navigation.SelectedIndex == 4) tester.EnsureObserving(); }
        private void HideWindow() { tester.StopTesting(); if (closeToTray) Hide(); else WindowState = WindowState.Minimized; }
        private async Task Exit()
        {
            if (closing || busy || confirming) return;
            tester.StopTesting();
            if (input != null && !input.BeginShutdown()) { status.Text = L.Get("Shell.ReleaseToExit"); ActivateExisting(); await Task.Delay(200); await Exit(); return; }
            try { tester.Dispose(); }
            catch (InvalidOperationException e) { exiting = false; ActivateExisting(); await Ui.Message(this, L.Get("Shell.CleanupTitle"), L.Get("Shell.CleanupBody", e.Message)); return; }
            closing = true; await monitor.StopAsync(); history.MarkGap("Application closed"); history.Flush(); timer.Stop();
            historyView.Dispose(); diagnosticsView.Dispose(); input?.Dispose(); batteryNotification.Dispose(); history.Dispose();
#if DEVICE_WINDOWS
            profileToast.Dispose();
#endif
            if (tray != null) { TrayIcon.SetIcons(Application.Current, null); tray.Dispose(); }
            diagnostics.Write(DiagnosticLevel.Info, "lifecycle", "exit", "exiting", L.Get("Views.Diagnostics.SessionExit"));
            diagnostics.MarkCleanExit();
            if (shutdown != null) shutdown();
            else if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
        }
    }
}
