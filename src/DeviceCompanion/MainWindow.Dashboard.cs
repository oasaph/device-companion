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
        // A reading, not a card: label, value, and one line of context. Nesting
        // boxes inside the device card was the main source of visual noise.
        private Control Metric(string label, TextBlock value, string caption) => Ui.Stat(value, label, caption);
        private Control Overview()
        {
            var metrics = new WrapPanel();
            Control[] values = { batteryMetric = Metric(L.Get("Shell.Battery"), batteryValue, L.Get("Shell.BatteryCaption")), dpiMetric = Metric(L.Get("Shell.Sensitivity"), dpiValue, L.Get("Shell.SensitivityCaption")), pollingMetric = Metric(L.Get("Shell.Polling"), rateValue, L.Get("Shell.PollingCaption")) };
            foreach (var value in values) { metrics.Children.Add(value); }
            metrics.SizeChanged += delegate
            {
                double width = metrics.Bounds.Width;
                int columns = width >= 500 ? 3 : width >= 340 ? 2 : 1;
                double tile = Math.Max(150, Math.Floor((width - 16 * (columns - 1)) / columns));
                for (int i = 0; i < values.Length; i++)
                    values[i].Margin = new Thickness(0, 0, i % columns == columns - 1 ? 0 : 16, 8);
                foreach (var value in values) value.Width = tile;
            };
            lowBattery.IsVisible = false;
            deviceCards = new StackPanel { Spacing = 12 };
            deviceCards.Children.Add(MouseCard(metrics));
            deviceCards.Children.Add(HeadsetCard());
            return Page(deviceCards, NoDevicesCard(), freshness, Ui.Row(refresh));
        }
        private void AcceptConnection(ConnectionReading reading)
        {
            bool modelChanged = connectionModelId != reading.ModelId;
            bool changed = connection != reading.State || transport != reading.Transport || modelChanged ||
                !String.Equals(connectionPhysicalId, reading.PhysicalId, StringComparison.Ordinal);
            bool transportChanged = transport != reading.Transport;
            connection = reading.State; transport = reading.Transport; connectionModelId = reading.ModelId; connectionPhysicalId = reading.PhysicalId; diagnostics.SetConnection(connection);
            if (MouseConnected && !mouseSeen) { mouseSeen = true; BuildTrayMenu(); }
            if (transportChanged) diagnostics.Write(DiagnosticLevel.Info, "transport", "changed", transport.ToString(), TransportName());
            if (!changed && (connection != PointerConnectionState.PointerOnline || current)) return;
            current = false; stale = true; if (modelChanged || transportChanged || connection != PointerConnectionState.PointerOnline) history.MarkGap("Mouse connection: " + connection + " / " + transport, MouseModelId);
            if (reading.Transport == PointerTransport.Bluetooth)
            {
                if (connection == PointerConnectionState.PointerOnline) tester.SetDevice(reading.PhysicalId);
                else tester.SetDevice(null);
            }
            else if (modelChanged || transportChanged || connection != PointerConnectionState.PointerOnline) tester.SetDevice(null);
            PresentConnection(); UpdateActions(); NormalizeDeviceSelection(); UpdateDeviceChrome();
        }
        private void PresentConnection()
        {
            if (transport == PointerTransport.Bluetooth)
            {
                status.Text = L.Get(connection == PointerConnectionState.PointerOnline ? "Shell.BluetoothOnline" : "Shell.BluetoothOffline");
                batteryValue.Text = "—"; dpiValue.Text = "—"; rateValue.Text = "—";
                lowBattery.IsVisible = false;
                details.Text = L.Get("Shell.BluetoothInputOnly");
                UpdateTray(0); UpdateDeviceChrome();
                return;
            }
            status.Text = connection switch { PointerConnectionState.PointerOffline => transport == PointerTransport.UsbCable ? L.Get("Shell.CableOffline") : L.Get("Shell.ReceiverOffline"), PointerConnectionState.ReceiverMissing => L.Get("Shell.Missing"), PointerConnectionState.ReceiverUnavailable => L.Get("Shell.Unavailable"), PointerConnectionState.PointerOnline => L.Get("Shell.OnlineRefreshing"), _ => L.Get("Shell.CheckingConnection") };
            batteryValue.Text = battery.Percent < 0 ? "—" : L.Get("Shell.BatteryLastKnown", battery.Percent);
            dpiValue.Text = snapshot == null || displayedStage < 1 || displayedStage > snapshot.Dpi.Length ? "—" : L.Get("Shell.DpiLastKnown", snapshot.Dpi[displayedStage - 1]); rateValue.Text = "—";
            details.Text = L.Get("Shell.ConnectHelp"); UpdateTray(0); UpdateDeviceChrome();
        }
        private void AcceptSnapshot(PointerSnapshot value)
        {
            if (connection != PointerConnectionState.PointerOnline) return;
            if (snapshot?.Model.Id != value.Model.Id) historyView.SetModel(value.Model.Id);
            current = true; snapshot = value; transport = value.Transport; diagnostics.ReadSucceeded(); displayedStage = value.ActiveStage; battery = new BatteryReading { ModelId = value.Model.Id, Percent = value.BatteryPercent, Charging = value.Charging, ObservedAt = value.ObservedAt }; stale = false; lastRead = value.ObservedAt;
            tester.SetDevice(value.PhysicalId);
            if (reloadEditor || !hardwareDirty) FillEditor(value); reloadEditor = false; PresentSnapshot(); UpdateActions();
            tester.UpdateDpiContext(settings.LiveUpdates && current && value.SupportsDpiNotifications, displayedStage, transport == PointerTransport.UsbCable);
        }
        private void AcceptStage(int value)
        {
            if (!current || snapshot == null || connection != PointerConnectionState.PointerOnline) return;
            diagnostics.Stage(); displayedStage = value; stale = true; PresentSnapshot(); if (!hardwareDirty) { filling = true; stage.Value = value; filling = false; } UpdateActions();
            tester.ObserveDpiStage(value);
        }
        private void AcceptBattery(BatteryReading value)
        {
            if (!current || snapshot == null || connection != PointerConnectionState.PointerOnline || (!string.IsNullOrEmpty(value.ModelId) && value.ModelId != snapshot.Model.Id)) return;
            if (string.IsNullOrEmpty(value.ModelId)) value.ModelId = snapshot.Model.Id;
            battery = value; diagnostics.Battery(value.IsNotification); history.Observe(value); PresentSnapshot();
        }
        private void PresentSnapshot()
        {
            var model = snapshot.Model;
            modelName.Text = model.DisplayName;
            status.Text = L.Get(battery.Charging ? "Shell.OnlineCharging" : "Shell.Online", TransportName());
            batteryValue.Text = battery.Percent < 0 ? "—" : L.Get("Shell.Percent", battery.Percent);
            dpiValue.Text = displayedStage < 1 || displayedStage > snapshot.Dpi.Length ? "—" : L.Get("Shell.Dpi", snapshot.Dpi[displayedStage - 1]);
            rateValue.Text = snapshot.PollingCode < 1 || snapshot.PollingCode > model.Settings.PollingRates.Count ? "—" : L.Get("Shell.Hertz", model.Settings.PollingRates[snapshot.PollingCode - 1]);
            details.Text = L.Get("Shell.DeviceReadings", TransportName(), displayedStage, model.Settings.StageCount, FormatDpi(snapshot.Dpi), snapshot.Firmware);
            UpdateTray(displayedStage);
            bool low = HasCapability(PeripheralCapabilities.Battery) && battery.Percent >= 0 && battery.Percent <= settings.LowBatteryThreshold && !battery.Charging;
            lowBattery.Text = low ? L.Get("Shell.BatteryLowBody", battery.Percent) : "";
            lowBattery.IsVisible = low;
            if (low && !lowNotified)
            {
                lowNotified = true;
                try { batteryNotification.ShowNotification(L.Get("Shell.BatteryLowTitle", model.DisplayName), L.Get("Shell.BatteryLowBody", battery.Percent)); }
                catch (Exception error) { diagnostics.Write(DiagnosticLevel.Warning, "notification", "failed", DiagnosticFault.Detail(error), L.Get("Views.Diagnostics.NotificationFailed", DiagnosticFault.Reason(error))); }
            }
            else if (battery.Charging || battery.Percent > settings.LowBatteryThreshold + 5) lowNotified = false;
            UpdateDeviceChrome();
        }
        private void UpdateTray(int stage)
        {
            // Every connected device owns a gauge half: a low headset must surface even
            // while the mouse is healthy, and vice versa.
            bool mouseReading = MouseConnected && current && snapshot != null;
            ModePalette.BatteryGauge? mouseGauge = MouseConnected
                ? new ModePalette.BatteryGauge(mouseReading ? battery.Percent : -1, mouseReading && battery.Charging)
                : null;
            ModePalette.BatteryGauge? headsetGauge = headsetConnected
                ? new ModePalette.BatteryGauge(headsetReading.Percent, headsetReading.Charging)
                : null;
            // The stage number is a mouse reading; headset-only sessions keep the idle mark.
            int iconStage = mouseReading ? stage : 0;
            var state = (Stage: iconStage, Mouse: mouseGauge, Headset: headsetGauge);
            if (!trayState.HasValue || !trayState.Value.Equals(state))
            {
                if (tray != null) tray.Icon = ModePalette.CreateIcon(iconStage, mouseGauge, headsetGauge);
                trayState = state;
            }
            UpdateStageTiles();
        }
        private void UpdateStageTiles()
        {
            if (tileStage == displayedStage) return;
            tileStage = displayedStage;
            for (int i = 0; i < stageLabels.Length; i++)
            {
                bool selected = displayedStage == i + 1;
                stageLabels[i].Text = L.Get(selected ? "Shell.StageActive" : "Shell.Stage", i + 1);
                stageLabels[i].Foreground = selected ? Brushes.White : Ui.Ink;
                stageCards[i].Background = selected ? Ui.Accent : Ui.Surface;
            }
        }
        private void UpdateFreshness()
        {
            string reading = lastRead == default ? L.Get("Shell.NoRead") : L.Get("Shell.ReadAge", Math.Max(0, (int)(DateTime.UtcNow - lastRead).TotalSeconds));
            freshness.Text = L.Get(busy ? "Shell.FreshnessRefreshing" : "Shell.Freshness", reading, L.Get(settings.LiveUpdates ? "Shell.LiveOn" : "Shell.LivePaused"), L.Get(current ? "Shell.ReadingsCurrent" : "Shell.ReadingsLastKnown"));
        }
        private string TransportName() => L.Get(transport == PointerTransport.UsbCable ? "Shell.TransportUsb" : transport == PointerTransport.WirelessReceiver ? "Shell.TransportWireless" : transport == PointerTransport.Bluetooth ? "Shell.TransportBluetooth" : "Shell.TransportUnknown");
        private static string FormatDpi(int[] values) => string.Join(" / ", values.Select(value => value.ToString(L.Culture)));
        private bool HasCapability(PeripheralCapabilities capability) => ((snapshot?.Model ?? monitor.ActiveModel ?? editorModel).Capabilities & capability) != 0;
    }
}
