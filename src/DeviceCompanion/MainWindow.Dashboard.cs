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
        private Control Metric(string label, TextBlock value, string caption)
        {
            var card = Ui.Card(Ui.Stack(Ui.Text(label, 13, Ui.Muted), value, Ui.Text(caption, 12, Ui.Muted))); card.MinWidth = 192; return card;
        }
        private Control Overview()
        {
            modelName.Text = AppIdentity.Name;
            modelDescription.Text = L.Get("Shell.SupportedDevices", string.Join(", ", PeripheralRegistry.Default.Models.Select(model => model.DisplayName)));
            var identity = Ui.Stack(modelName, modelDescription);
            identity.VerticalAlignment = VerticalAlignment.Center;
            var heroLayout = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            heroLayout.Children.Add(identity); var artwork = new DeviceArtwork(); Grid.SetColumn(artwork, 1); heroLayout.Children.Add(artwork);
            var hero = new Border { Background = Ui.Sidebar, CornerRadius = new CornerRadius(16), Padding = new Thickness(24), Child = heroLayout };
            hero.SizeChanged += delegate { artwork.IsVisible = hero.Bounds.Width >= 440; };
            var metrics = new WrapPanel();
            Control[] values = { batteryMetric = Metric(L.Get("Shell.Battery"), batteryValue, L.Get("Shell.BatteryCaption")), dpiMetric = Metric(L.Get("Shell.Sensitivity"), dpiValue, L.Get("Shell.SensitivityCaption")), pollingMetric = Metric(L.Get("Shell.Polling"), rateValue, L.Get("Shell.PollingCaption")) };
            foreach (var value in values) { value.Margin = new Thickness(0, 0, 12, 12); metrics.Children.Add(value); }
            metrics.SizeChanged += delegate { double width = metrics.Bounds.Width; double tile = width >= 624 ? (width - 24) / 3 : width >= 408 ? (width - 12) / 2 : width; for (int i = 0; i < values.Length; i++) { values[i].Width = Math.Max(192, tile); values[i].Margin = new Thickness(0, 0, width >= 624 && i == 2 ? 0 : 12, 12); } };
            lowBattery.IsVisible = false;
            return Page(L.Get("Shell.Overview"), null, hero,
                Ui.Stack(status, freshness), metrics, lowBattery,
                stagesCard = Ui.Card(Ui.Stack(Ui.Text(L.Get("Shell.DpiStages"), 16), stageTiles)),
                Ui.Row(refresh, customizeButton = Ui.Button(L.Get("Shell.Customize"), () => navigation.SelectedIndex = 1)),
                Ui.Card(Ui.Stack(Ui.Text(L.Get("Shell.Profiles"), 16), profileStatus, toggleMappings)),
                new Expander { Header = L.Get("Shell.DeviceDetails"), Content = Ui.Card(details) });
        }
        private void AcceptConnection(ConnectionReading reading)
        {
            bool modelChanged = connectionModelId != reading.ModelId;
            bool changed = connection != reading.State || transport != reading.Transport || modelChanged ||
                !String.Equals(connectionPhysicalId, reading.PhysicalId, StringComparison.Ordinal);
            bool transportChanged = transport != reading.Transport;
            connection = reading.State; transport = reading.Transport; connectionModelId = reading.ModelId; connectionPhysicalId = reading.PhysicalId; diagnostics.SetConnection(connection);
            if (transportChanged) diagnostics.Write(DiagnosticLevel.Info, "transport", "changed", transport.ToString(), TransportName());
            if (!changed && (connection != MouseConnectionState.MouseOnline || current)) return;
            current = false; stale = true; if (modelChanged || transportChanged || connection != MouseConnectionState.MouseOnline) history.MarkGap("Mouse connection: " + connection + " / " + transport);
            if (reading.Transport == MouseTransport.Bluetooth)
            {
                if (connection == MouseConnectionState.MouseOnline) tester.SetDevice(reading.PhysicalId);
                else tester.SetDevice(null);
            }
            else if (modelChanged || transportChanged || connection != MouseConnectionState.MouseOnline) tester.SetDevice(null);
            PresentConnection(); UpdateActions();
        }
        private void PresentConnection()
        {
            if (transport == MouseTransport.Bluetooth)
            {
                status.Text = L.Get(connection == MouseConnectionState.MouseOnline ? "Shell.BluetoothOnline" : "Shell.BluetoothOffline");
                batteryValue.Text = "—"; dpiValue.Text = "—"; rateValue.Text = "—";
                lowBattery.IsVisible = false;
                details.Text = L.Get("Shell.BluetoothInputOnly");
                UpdateTray(0); if (tray != null) tray.ToolTipText = L.Get("Shell.TrayStatus", AppIdentity.Name, status.Text);
                return;
            }
            status.Text = connection switch { MouseConnectionState.MouseOffline => transport == MouseTransport.UsbCable ? L.Get("Shell.CableOffline") : L.Get("Shell.ReceiverOffline"), MouseConnectionState.ReceiverMissing => L.Get("Shell.Missing"), MouseConnectionState.ReceiverUnavailable => L.Get("Shell.Unavailable"), MouseConnectionState.MouseOnline => L.Get("Shell.OnlineRefreshing"), _ => L.Get("Shell.CheckingConnection") };
            batteryValue.Text = battery.Percent < 0 ? "—" : L.Get("Shell.BatteryLastKnown", battery.Percent);
            dpiValue.Text = snapshot == null || displayedStage < 1 || displayedStage > snapshot.Dpi.Length ? "—" : L.Get("Shell.DpiLastKnown", snapshot.Dpi[displayedStage - 1]); rateValue.Text = "—";
            details.Text = L.Get("Shell.ConnectHelp"); UpdateTray(0); if (tray != null) tray.ToolTipText = L.Get("Shell.TrayStatus", AppIdentity.Name, status.Text);
        }
        private void AcceptSnapshot(MouseSnapshot value)
        {
            if (connection != MouseConnectionState.MouseOnline) return;
            if (snapshot?.Model.Id != value.Model.Id) historyView.SetModel(value.Model.Id);
            current = true; snapshot = value; transport = value.Transport; diagnostics.ReadSucceeded(); displayedStage = value.ActiveStage; battery = new BatteryReading { ModelId = value.Model.Id, Percent = value.BatteryPercent, Charging = value.Charging, ObservedAt = value.ObservedAt }; stale = false; lastRead = value.ObservedAt;
            tester.SetDevice(value.PhysicalId);
            if (reloadEditor || !hardwareDirty) FillEditor(value); reloadEditor = false; PresentSnapshot(); UpdateActions();
            tester.UpdateDpiContext(settings.LiveUpdates && current && value.SupportsDpiNotifications, displayedStage, transport == MouseTransport.UsbCable);
        }
        private void AcceptStage(int value)
        {
            if (!current || snapshot == null || connection != MouseConnectionState.MouseOnline) return;
            diagnostics.Stage(); displayedStage = value; stale = true; PresentSnapshot(); if (!hardwareDirty) { filling = true; stage.Value = value; filling = false; } UpdateActions();
            tester.ObserveDpiStage(value);
        }
        private void AcceptBattery(BatteryReading value)
        {
            if (!current || snapshot == null || connection != MouseConnectionState.MouseOnline || (!string.IsNullOrEmpty(value.ModelId) && value.ModelId != snapshot.Model.Id)) return;
            if (string.IsNullOrEmpty(value.ModelId)) value.ModelId = snapshot.Model.Id;
            battery = value; diagnostics.Battery(value.IsNotification); history.Observe(value); PresentSnapshot();
        }
        private void PresentSnapshot()
        {
            var model = snapshot.Model;
            modelName.Text = model.DisplayName;
            modelDescription.Text = L.Get("Shell.DeviceConnection", model.Manufacturer, TransportName());
            status.Text = L.Get(battery.Charging ? "Shell.OnlineCharging" : "Shell.Online", TransportName());
            batteryValue.Text = battery.Percent < 0 ? "—" : L.Get("Shell.Percent", battery.Percent);
            dpiValue.Text = displayedStage < 1 || displayedStage > snapshot.Dpi.Length ? "—" : L.Get("Shell.Dpi", snapshot.Dpi[displayedStage - 1]);
            rateValue.Text = snapshot.PollingCode < 1 || snapshot.PollingCode > model.Settings.PollingRates.Count ? "—" : L.Get("Shell.Hertz", model.Settings.PollingRates[snapshot.PollingCode - 1]);
            details.Text = L.Get("Shell.DeviceReadings", TransportName(), displayedStage, model.Settings.StageCount, FormatDpi(snapshot.Dpi), snapshot.Firmware);
            UpdateTray(displayedStage); if (tray != null) tray.ToolTipText = L.Get(battery.Charging ? "Shell.TrayReadingsCharging" : "Shell.TrayReadings", AppIdentity.Name, TransportName(), displayedStage, batteryValue.Text, dpiValue.Text);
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
        }
        private void UpdateTray(int mode)
        {
            int percent = current && snapshot != null ? battery.Percent : -1; bool charging = current && battery.Charging;
            if (trayStage != mode || trayPercent != percent || trayCharging != charging)
            {
                if (tray != null) tray.Icon = ModePalette.CreateIcon(mode, percent, charging);
                trayStage = mode; trayPercent = percent; trayCharging = charging;
                for (int i = 0; i < stageLabels.Length; i++) { bool selected = mode == i + 1; stageLabels[i].Text = L.Get(selected ? "Shell.StageActive" : "Shell.Stage", i + 1); stageLabels[i].Foreground = selected ? Brushes.White : Ui.Ink; stageCards[i].Background = selected ? Ui.Accent : Ui.Surface; }
            }
        }
        private void UpdateFreshness()
        {
            string reading = lastRead == default ? L.Get("Shell.NoRead") : L.Get("Shell.ReadAge", Math.Max(0, (int)(DateTime.UtcNow - lastRead).TotalSeconds));
            freshness.Text = L.Get(busy ? "Shell.FreshnessRefreshing" : "Shell.Freshness", reading, L.Get(settings.LiveUpdates ? "Shell.LiveOn" : "Shell.LivePaused"), L.Get(current ? "Shell.ReadingsCurrent" : "Shell.ReadingsLastKnown"));
        }
        private string TransportName() => L.Get(transport == MouseTransport.UsbCable ? "Shell.TransportUsb" : transport == MouseTransport.WirelessReceiver ? "Shell.TransportWireless" : transport == MouseTransport.Bluetooth ? "Shell.TransportBluetooth" : "Shell.TransportUnknown");
        private static string FormatDpi(int[] values) => string.Join(" / ", values.Select(value => value.ToString(L.Culture)));
        private bool HasCapability(PeripheralCapabilities capability) => ((snapshot?.Model ?? monitor.ActiveModel ?? editorModel).Capabilities & capability) != 0;
    }
}
