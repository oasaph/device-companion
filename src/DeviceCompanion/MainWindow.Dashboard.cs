// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace DeviceCompanion
{
    public sealed partial class MainWindow : Window
    {
        private Control Overview()
        {
            deviceCards = new StackPanel { Spacing = 12 };
            foreach (PeripheralView view in views) deviceCards.Children.Add(view.Card);
            PointerView pointer = views.OfType<PointerView>().FirstOrDefault();
            Control footer = pointer == null ? new StackPanel() : pointer.Footer;
            return Page(deviceCards, NoDevicesCard(), footer);
        }

        private Control NoDevicesCard()
        {
            noDevices = Ui.Card(Ui.Stack(
                Ui.CardHeader(L.Get("Shell.NoDevicesTitle"), L.Get("Shell.NoDevicesBody")),
                Ui.Button(L.Get("Shell.Refresh"), async () => await Refresh(false))));
            return noDevices;
        }

        private Control HistoryEmptyCard()
        {
            historyEmpty = Ui.Card(Ui.Stack(
                Ui.CardHeader(L.Get("Shell.NoDevicesTitle"), L.Get("Shell.NoDevicesBody")),
                Ui.Button(L.Get("Shell.Refresh"), async () => await Refresh(false))));
            return historyEmpty;
        }

        private Control InputTesterPage()
        {
            addPointerCard = Ui.Card(Ui.Stack(
                Ui.CardHeader(L.Get("Shell.InputTester"), L.Get("Shell.AddPointerFirst")),
                Ui.Button(L.Get("Shell.Refresh"), async () => await Refresh(false))));
            var panel = new DockPanel();
            DockPanel.SetDock(addPointerCard, Dock.Top);
            panel.Children.Add(addPointerCard);
            panel.Children.Add(tester);
            return panel;
        }

        // Tooltip: up to three device lines plus a remainder count.
        internal static string TrayStatusText(string app, IReadOnlyList<string> lines)
        {
            var shown = lines == null ? new List<string>() : lines.Where(line => !String.IsNullOrEmpty(line)).ToList();
            if (shown.Count == 0) return L.Get("Shell.TrayConnecting", app);
            if (shown.Count > 3)
            {
                int more = shown.Count - 3;
                shown = shown.Take(3).ToList();
                shown.Add(L.Get("Shell.TrayMore", more));
            }
            return L.Get("Shell.TrayStatus", app, String.Join(" | ", shown));
        }

        private static ModePalette.BatteryGauge Gauge(IPeripheralSession session)
        {
            PeripheralSessionState state = session.State;
            return new ModePalette.BatteryGauge(state.Connected ? state.BatteryPercent : -1, state.Connected && state.Charging);
        }

        private void UpdateTray(int stage)
        {
            // The first two seen battery sessions own the split gauge, in host order.
            var battery = views.Where(view => Seen(view.Session) && (view.Profile.Capabilities & PeripheralCapabilities.Battery) != 0)
                .Select(view => view.Session).Take(2).ToList();
            ModePalette.BatteryGauge? first = battery.Count > 0 ? Gauge(battery[0]) : null;
            ModePalette.BatteryGauge? second = battery.Count > 1 ? Gauge(battery[1]) : null;
            var state = (Stage: stage, First: first, Second: second);
            if (!trayState.HasValue || !trayState.Value.Equals(state))
            {
                if (tray != null) tray.Icon = ModePalette.CreateIcon(stage, first, second);
                trayState = state;
            }
            PointerView pointer = SelectedPointer;
            pointer?.UpdateActions();
        }

        private string TrayLine(PeripheralView view)
        {
            PeripheralSessionState state = view.Session.State;
            if (state.Connected && state.BatteryPercent >= 0)
                return L.Get(state.Charging ? "Shell.TrayDeviceCharging" : "Shell.TrayDeviceBattery",
                    view.Profile.DisplayName, L.Get("Shell.Percent", state.BatteryPercent));
            return L.Get("Shell.TrayDeviceOffline", view.Profile.DisplayName);
        }
    }
}
