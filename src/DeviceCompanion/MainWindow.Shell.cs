// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace DeviceCompanion
{
    public sealed partial class MainWindow : Window
    {
        private Grid sidebarRail;
        private Button sidebarToggle;
        private NativeMenu trayMenu = new NativeMenu();
        private NativeMenuItem mouseTrayItem, headsetTrayItem;

        private void BuildShell()
        {
            var shell = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            sidebar = new Border { Background = Ui.Sidebar, Width = 260 };
            // Auto column follows the animated width; the final state is the contract.
            sidebar.Transitions = new Transitions
            {
                new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(180), Easing = new CubicEaseOut() }
            };
            sidebarRail = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(16, 28, 16, 20) };
            // The collapse control sits on the rail it controls, under the brand.
            var header = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 24) };
            brandText = Ui.Text(AppIdentity.Name, 24, Ui.SidebarText);
            brandText.Margin = new Thickness(14, 0, 0, 0);
            header.Children.Add(brandText);
            sidebarToggle = new Button
            {
                Content = new NavigationGlyph(8),
                Width = 40,
                Height = 32,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 8, 0)
            };
            // Same template hooks as the nav buttons: transparent on the rail, hover/press states.
            sidebarToggle.Classes.Add("navigation");
            AutomationProperties.SetAutomationId(sidebarToggle, "sidebar-toggle");
            sidebarToggle.Click += delegate { manualCollapsed = !collapsed; Adapt(); };
            header.Children.Add(sidebarToggle);
            sidebarRail.Children.Add(header);
            var links = new StackPanel { Spacing = 6 };
            navButtons = new Button[pages.Length];
            navLabels = new TextBlock[pages.Length];
            for (int i = 0; i < pages.Length; i++)
            {
                int index = i;
                string name = PageNames[i];
                var button = Ui.Button(name, () => SelectPage(index));
                button.Classes.Add("navigation");
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                AutomationProperties.SetAutomationId(button, "nav-" + i);
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
                content.Children.Add(new NavigationGlyph(i));
                var label = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                label.Transitions = new Transitions
                {
                    new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(100) }
                };
                Grid.SetColumn(label, 1);
                content.Children.Add(label);
                button.Content = content;
                AutomationProperties.SetName(button, name);
                navButtons[i] = button;
                navLabels[i] = label;
                links.Children.Add(button);
            }
            var linksScroll = Ui.Scroll(links);
            Grid.SetRow(linksScroll, 1);
            sidebarRail.Children.Add(linksScroll);
            sidebar.Child = sidebarRail;
            shell.Children.Add(sidebar);

            var workspace = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
            Grid.SetColumn(workspace, 1);
            shell.Children.Add(workspace);
            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10, Margin = new Thickness(28, 22, 28, 18) };
            topBarHost = top;
            var hide = Ui.Button(L.Get(PlatformServices.Current.CloseToTray ? "Shell.HideTray" : "Desktop.Minimize"), HideWindow);
            Grid.SetColumn(hide, 1);
            top.Children.Add(hide);
            workspace.Children.Add(top);

            // One page header owns the title; the switcher sits under it as page context.
            pageTitle = Ui.Text("", 28);
            pageHeaderHost = new StackPanel { Spacing = 14, Margin = new Thickness(28, 0, 28, 16) };
            pageHeaderHost.Children.Add(pageTitle);
            mouseChip = CreateDeviceChip(DeviceKind.Mouse, L.Get("Shell.DeviceTypeMouse"), "device-mouse");
            headsetChip = CreateDeviceChip(DeviceKind.Headset, L.Get("Shell.DeviceTypeHeadset"), "device-headset");
            deviceSwitcher = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            deviceSwitcher.Children.Add(mouseChip.Button);
            deviceSwitcher.Children.Add(headsetChip.Button);
            pageHeaderHost.Children.Add(deviceSwitcher);
            Grid.SetRow(pageHeaderHost, 1);
            workspace.Children.Add(pageHeaderHost);

            pageHost.Margin = new Thickness(28, 0, 28, 24);
            Grid.SetRow(pageHost, 2);
            workspace.Children.Add(pageHost);
            Content = shell;
            SizeChanged += delegate { Adapt(); };
            Opened += delegate { Adapt(); };
            SelectPage(0);
            ApplyCollapse();
        }

        // The shell renders the page title; a page owns only its content.
        private Control Page(params Control[] controls)
        {
            var body = new StackPanel { Spacing = 18 };
            foreach (var control in controls) body.Children.Add(control);
            return Ui.Scroll(body);
        }

        private void SelectPage(int index)
        {
            if (pages == null || pageHost == null) return;
            pageIndex = Math.Clamp(index, 0, pages.Length - 1);
            tester.StopTesting();
            if (pageTitle != null) pageTitle.Text = PageNames[pageIndex];
            pageHost.Content = pages[pageIndex];
            for (int i = 0; i < navButtons.Length; i++) navButtons[i].Classes.Set("selected", i == pageIndex);
            RefreshDeviceAccess();
            UpdateDeviceChrome();
        }

        // Narrow windows start collapsed; the toggle then owns the manual state.
        private void Adapt()
        {
            if (sidebar == null) return;
            collapsed = Bounds.Width < 980 || manualCollapsed;
            bool narrow = Bounds.Width < 850;
            pageHost.Margin = new Thickness(narrow ? 20 : 28, 0, narrow ? 20 : 28, 24);
            pageHeaderHost.Margin = new Thickness(narrow ? 20 : 28, 0, narrow ? 20 : 28, 16);
            if (topBarHost != null) topBarHost.Margin = new Thickness(narrow ? 20 : 28, 22, narrow ? 20 : 28, 18);
            ApplyCollapse();
        }

        private void ApplyCollapse()
        {
            if (sidebar == null) return;
            sidebar.Width = collapsed ? 72 : 260;
            sidebarRail.Margin = new Thickness(collapsed ? 8 : 16, 28, collapsed ? 8 : 16, 20);
            brandText.Text = collapsed ? "DC" : AppIdentity.Name;
            brandText.FontSize = collapsed ? 20 : 24;
            brandText.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            brandText.Margin = new Thickness(collapsed ? 0 : 14, 0, 0, 0);
            for (int i = 0; i < navButtons.Length; i++)
            {
                // The glyph re-centers as the label leaves; a translation would
                // push it off the 72px rail's optical center.
                navLabels[i].Opacity = collapsed ? 0 : 1;
                navLabels[i].IsVisible = !collapsed;
                navButtons[i].HorizontalContentAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
                ToolTip.SetTip(navButtons[i], collapsed ? PageNames[i] : null);
            }
            if (sidebarToggle != null)
            {
                sidebarToggle.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Right;
                sidebarToggle.Margin = new Thickness(0, 0, collapsed ? 0 : 8, 0);
                string name = L.Get(collapsed ? "Shell.SidebarExpand" : "Shell.SidebarCollapse");
                AutomationProperties.SetName(sidebarToggle, name);
                ToolTip.SetTip(sidebarToggle, name);
            }
        }

        private void SetupTray()
        {
            BuildTrayMenu();
            if (tray == null) return;
            pauseMenu.Click += delegate { if (PlatformServices.Current.SupportsMappings) toggleMappings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); };
            tray.Menu = trayMenu;
            tray.ToolTipText = L.Get("Shell.TrayConnecting", AppIdentity.Name);
            tray.Clicked += delegate { ActivateExisting(); };
            UpdateTray(0);
            tray.IsVisible = true;
            TrayIcon.SetIcons(Application.Current, new TrayIcons { tray });
        }

        // Rebuilt on device visibility changes: an unseen device never gets a row.
        private void BuildTrayMenu()
        {
            if (trayMenu == null) return;
            trayMenu.Items.Clear();
            mouseTrayItem = null;
            headsetTrayItem = null;
            void Add(string text, Action action)
            {
                var item = new NativeMenuItem(text);
                item.Click += delegate { action(); };
                trayMenu.Items.Add(item);
            }
            Add(L.Get("Shell.OpenApp", AppIdentity.Name), ActivateExisting);
            if (mouseSeen)
            {
                mouseTrayItem = new NativeMenuItem("") { IsEnabled = false };
                trayMenu.Items.Add(mouseTrayItem);
            }
            if (headsetSeen)
            {
                headsetTrayItem = new NativeMenuItem("") { IsEnabled = false };
                trayMenu.Items.Add(headsetTrayItem);
            }
            trayMenu.Items.Add(new NativeMenuItemSeparator());
            Add(L.Get("Shell.RefreshDevices"), async () => await Refresh(false));
            if (pauseMenu != null) trayMenu.Items.Add(pauseMenu);
            if (profileMenu != null) trayMenu.Items.Add(profileMenu);
            Add(L.Get("Shell.BatteryHistory"), () => { ActivateExisting(); SelectPage(3); });
            Add(L.Get("Shell.InputTester"), () => { ActivateExisting(); SelectPage(4); });
            trayMenu.Items.Add(new NativeMenuItemSeparator());
            Add(L.Get("Shell.Exit"), async () => { exiting = true; await Exit(); });
            UpdateTrayText();
        }

        private void UpdateTrayText()
        {
            string mouseLine = MouseTrayLine();
            string headsetLine = HeadsetTrayLine();
            if (tray != null) tray.ToolTipText = TrayStatusText(AppIdentity.Name, mouseLine, headsetLine);
            if (mouseTrayItem != null) mouseTrayItem.Header = L.Get("Shell.DeviceLine", L.Get("Shell.DeviceTypeMouse"), mouseLine);
            if (headsetTrayItem != null) headsetTrayItem.Header = L.Get("Shell.DeviceLine", L.Get("Shell.DeviceTypeHeadset"), headsetLine);
        }

        private void Post(Action action) { Dispatcher.UIThread.Post(() => { if (!closing) action(); }); }
        public void ActivateExisting() { Show(); WindowState = WindowState.Normal; Activate(); diagnostics.Write(DiagnosticLevel.Info, "session", "activated", "window activated", L.Get("Views.Diagnostics.SessionActivated")); if (pageIndex == 4) tester.EnsureObserving(); }
        private void HideWindow() { tester.StopTesting(); if (closeToTray) Hide(); else WindowState = WindowState.Minimized; }
        private async Task Exit()
        {
            if (closing || busy || confirming) return;
            tester.StopTesting();
            if (input != null && !input.BeginShutdown()) { status.Text = L.Get("Shell.ReleaseToExit"); ActivateExisting(); await Task.Delay(200); await Exit(); return; }
            try { tester.Dispose(); }
            catch (InvalidOperationException e) { exiting = false; ActivateExisting(); await Ui.Message(this, L.Get("Shell.CleanupTitle"), L.Get("Shell.CleanupBody", e.Message)); return; }
            closing = true; await monitor.StopAsync(); await headset.StopAsync(); history.MarkGap("Application closed"); history.Flush(); timer.Stop();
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
