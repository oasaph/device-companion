// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace DeviceCompanion
{
    public sealed partial class MainWindow : Window
    {
        internal enum DeviceKind { Mouse, Headset }

        // One chip = its button plus the text/state this shell mutates. Controls
        // are built once; updates only touch text, classes and visibility.
        private sealed class DeviceChip
        {
            internal Button Button;
            internal TextBlock Type;
            internal TextBlock Name;
            internal Ellipse Dot;
        }

        private DeviceKind selectedDevice = DeviceKind.Mouse;
        private HeadsetReading headsetReading;
        private bool mouseSeen, headsetSeen;
        private DeviceChip mouseChip, headsetChip;
        private StackPanel deviceSwitcher;
        private Control mouseCard, headsetCard, noDevices;
        private StackPanel deviceCards;
        private Ellipse mouseStatusDot, headsetStatusDot;
        private Control settingsMousePanel, settingsHeadsetPanel, settingsEmpty, deviceAccessCard;
        private StackPanel deviceAccessRows;
        private TextBlock headsetSettingsValue, headsetSettingsStatus;
        private Control historyEmpty;
        private int tileStage = -1;
        private readonly Queue<DeviceCandidate> addQueue = new Queue<DeviceCandidate>();
        private bool addPromptOpen, addToastShown;

        private bool MouseConnected => connection == PointerConnectionState.PointerOnline;
        private string MouseModelId => snapshot?.Model.Id ?? monitor.ActiveModel?.Id ?? If603Definition.Instance.Id;
        private string MouseName => snapshot?.Model.DisplayName ?? monitor.ActiveModel?.DisplayName ?? If603Definition.Instance.DisplayName;
        private string HeadsetName => HeadsetDefinition.Instance.DisplayName;
        private bool Seen(DeviceKind kind) => kind == DeviceKind.Mouse ? mouseSeen : headsetSeen;
        private bool AnySeen => mouseSeen || headsetSeen;

        // A device surfaces only after it was added and has connected in this
        // session or left history behind; recognition alone is never enough.
        private void SeedSeenDevices()
        {
            BatteryHistorySnapshot stored = history.Snapshot();
            bool Added(string id) => settings.AddedDevices != null && settings.AddedDevices.Contains(id);
            bool Recorded(string id) => stored.Samples.Any(sample => String.Equals(sample.ModelId, id, StringComparison.Ordinal)) ||
                stored.Sessions.Any(session => String.Equals(session.ModelId, id, StringComparison.Ordinal));
            mouseSeen = Added(If603Definition.Instance.Id) && Recorded(If603Definition.Instance.Id);
            headsetSeen = Added(HeadsetDefinition.Instance.Id) && Recorded(HeadsetDefinition.Instance.Id);
        }

        private void SelectDevice(DeviceKind kind)
        {
            if (!Seen(kind)) return;
            selectedDevice = kind;
            ApplyChipSelection();
            historyView.SetModel(kind == DeviceKind.Mouse ? MouseModelId : HeadsetDefinition.Instance.Id);
            UpdateDeviceChrome();
        }

        // Prefer the connected device when the current one drops, then the
        // first seen device; a seen selection is otherwise left alone.
        private void NormalizeDeviceSelection()
        {
            if (Seen(selectedDevice))
            {
                bool connected = selectedDevice == DeviceKind.Mouse ? MouseConnected : headsetConnected;
                if (connected) return;
                DeviceKind other = selectedDevice == DeviceKind.Mouse ? DeviceKind.Headset : DeviceKind.Mouse;
                bool otherConnected = other == DeviceKind.Mouse ? MouseConnected : headsetConnected;
                if (Seen(other) && otherConnected) SelectDevice(other);
                return;
            }
            if (mouseSeen) SelectDevice(DeviceKind.Mouse);
            else if (headsetSeen) SelectDevice(DeviceKind.Headset);
        }

        private void UpdateDeviceChrome()
        {
            if (deviceSwitcher == null) return;
            deviceSwitcher.IsVisible = AnySeen && (pageIndex == 1 || pageIndex == 3);
            mouseChip.Button.IsVisible = mouseSeen;
            headsetChip.Button.IsVisible = headsetSeen;
            UpdateChip(mouseChip, MouseName, MouseConnected);
            UpdateChip(headsetChip, HeadsetName, headsetConnected);
            ApplyChipSelection();
            if (mouseStatusDot != null) mouseStatusDot.Fill = battery.Charging ? Ui.BatteryCharging : Ui.Accent;
            if (headsetStatusDot != null) headsetStatusDot.Fill = headsetReading.Charging ? Ui.BatteryCharging : Ui.Accent;
            if (mouseCard != null)
            {
                // Seen devices stay on the page and state their offline status.
                // A device that was never added or seen has no card at all.
                mouseCard.IsVisible = mouseSeen;
                headsetCard.IsVisible = headsetSeen;
                noDevices.IsVisible = !AnySeen;
            }
            if (settingsEmpty != null)
            {
                settingsEmpty.IsVisible = !AnySeen;
                settingsMousePanel.IsVisible = selectedDevice == DeviceKind.Mouse && mouseSeen;
                settingsHeadsetPanel.IsVisible = selectedDevice == DeviceKind.Headset && headsetSeen;
            }
            if (historyEmpty != null)
            {
                historyView.IsVisible = AnySeen;
                historyEmpty.IsVisible = !AnySeen;
            }
            if (diagnosticsView != null)
                diagnosticsView.SetDevices(
                    mouseSeen ? DeviceLine(MouseName, status.Text, MouseConnected, battery.Percent) : "",
                    headsetSeen ? DeviceLine(HeadsetName, headsetStatus.Text, headsetConnected, headsetReading.Percent) : "");
            UpdateTrayText();
        }

        private string DeviceLine(string name, string state, bool connected, int percent)
        {
            string line = L.Get("Shell.DeviceLine", name, String.IsNullOrEmpty(state) ? L.Get("Shell.DeviceOffline") : state);
            return connected && percent >= 0 ? L.Get("Shell.DeviceLine", line, L.Get("Shell.Percent", percent)) : line;
        }

        private void UpdateChip(DeviceChip chip, string name, bool online)
        {
            chip.Name.Text = name;
            chip.Dot.Fill = online ? Ui.Accent : Ui.Muted;
            AutomationProperties.SetName(chip.Button, L.Get("Shell.DeviceChoice", name, L.Get(online ? "Shell.DeviceOnline" : "Shell.DeviceOffline")));
        }

        private void ApplyChipSelection()
        {
            if (mouseChip == null) return;
            bool mouseSelected = selectedDevice == DeviceKind.Mouse;
            mouseChip.Button.Classes.Set("selected", mouseSelected);
            headsetChip.Button.Classes.Set("selected", !mouseSelected);
            mouseChip.Name.Foreground = mouseSelected ? Brushes.White : Ui.Ink;
            mouseChip.Type.Foreground = mouseSelected ? Ui.SidebarMuted : Ui.Muted;
            headsetChip.Name.Foreground = mouseSelected ? Ui.Ink : Brushes.White;
            headsetChip.Type.Foreground = mouseSelected ? Ui.Muted : Ui.SidebarMuted;
        }

        private DeviceChip CreateDeviceChip(DeviceKind kind, string typeLabel, string automationId)
        {
            var chip = new DeviceChip
            {
                Type = Ui.Text(typeLabel, 11, Ui.Muted),
                Name = Ui.Text("", 14),
                Dot = new Ellipse { Width = 8, Height = 8, Fill = Ui.Muted, VerticalAlignment = VerticalAlignment.Center }
            };
            chip.Name.FontWeight = FontWeight.SemiBold;
            var text = new StackPanel { Spacing = 2 };
            text.Children.Add(chip.Type);
            text.Children.Add(chip.Name);
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            content.Children.Add(chip.Dot);
            content.Children.Add(text);
            var button = new Button { Content = content, MinHeight = 44 };
            button.Classes.Add("chip");
            AutomationProperties.SetAutomationId(button, automationId);
            button.Click += delegate { SelectDevice(kind); };
            chip.Button = button;
            return chip;
        }

        // One muted line: state dot, state text, optional transport segments.
        private static Control StatusRow(TextBlock text, out Ellipse dot, params Control[] extra)
        {
            dot = new Ellipse { Width = 7, Height = 7, Fill = Ui.Muted, VerticalAlignment = VerticalAlignment.Center };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(dot);
            row.Children.Add(text);
            foreach (Control item in extra) row.Children.Add(item);
            return row;
        }

        private Control StagesSection(Control tiles)
        {
            var title = Ui.Text(L.Get("Shell.DpiStages"), 14);
            title.FontWeight = FontWeight.SemiBold;
            var section = new StackPanel { Spacing = 12 };
            section.Children.Add(new Border { Height = 1, Background = Ui.Stroke });
            section.Children.Add(title);
            section.Children.Add(tiles);
            return section;
        }

        private Control MouseCard(Control metrics)
        {
            modelName.FontSize = 22;
            var identity = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            identity.Children.Add(Ui.Eyebrow(L.Get("Shell.DeviceTypeMouse")));
            identity.Children.Add(modelName);
            identity.Children.Add(StatusRow(status, out mouseStatusDot));
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 20 };
            header.Children.Add(new DeviceArtwork { Width = 78, Height = 128, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(identity, 1);
            header.Children.Add(identity);

            var customize = Ui.Button(L.Get("Shell.Customize"), () => { SelectDevice(DeviceKind.Mouse); SelectPage(1); });
            Ui.Primary(customize);
            customizeButton = customize;
            details.FontSize = 13;
            details.Foreground = Ui.Muted;
            var actions = new WrapPanel { Orientation = Orientation.Horizontal };
            customizeButton.Margin = new Thickness(0, 0, 16, 0);
            actions.Children.Add(customizeButton);

            var body = new StackPanel { Spacing = 20 };
            body.Children.Add(header);
            body.Children.Add(metrics);
            body.Children.Add(lowBattery);
            body.Children.Add(stagesCard = StagesSection(stageTiles));
            body.Children.Add(actions);
            body.Children.Add(Ui.Disclosure(L.Get("Shell.DeviceDetails"), details));
            mouseCard = Ui.Card(body);
            return mouseCard;
        }

        private Control HeadsetCard()
        {
            headsetModel.FontSize = 22;
            var identity = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            identity.Children.Add(Ui.Eyebrow(L.Get("Shell.DeviceTypeHeadset")));
            identity.Children.Add(headsetModel);
            identity.Children.Add(StatusRow(headsetStatus, out headsetStatusDot,
                Ui.Text("·", 13, Ui.Muted), Ui.Text(L.Get("Shell.HeadsetTransport"), 13, Ui.Muted)));
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 20 };
            header.Children.Add(new HeadsetArtwork { Width = 78, Height = 128, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(identity, 1);
            header.Children.Add(identity);

            var metrics = new WrapPanel();
            var battery = Metric(L.Get("Shell.Battery"), headsetValue, L.Get("Shell.BatteryCaption"));
            battery.Margin = new Thickness(0, 0, 40, 4);
            metrics.Children.Add(battery);
            var settings = Ui.Button(L.Get("Shell.OpenSettings"), () => { SelectDevice(DeviceKind.Headset); SelectPage(1); });
            Ui.Primary(settings);
            var actions = new WrapPanel { Orientation = Orientation.Horizontal };
            actions.Children.Add(settings);

            var body = new StackPanel { Spacing = 20 };
            body.Children.Add(header);
            body.Children.Add(metrics);
            body.Children.Add(actions);
            headsetCard = Ui.Card(body);
            return headsetCard;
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

        internal static string TrayStatusText(string app, string mouseLine, string headsetLine)
        {
            var lines = new List<string>(2);
            if (!String.IsNullOrEmpty(mouseLine)) lines.Add(mouseLine);
            if (!String.IsNullOrEmpty(headsetLine)) lines.Add(headsetLine);
            return lines.Count == 0 ? L.Get("Shell.TrayConnecting", app) : L.Get("Shell.TrayStatus", app, String.Join(" | ", lines));
        }

        private string MouseTrayLine()
        {
            if (!mouseSeen) return "";
            return MouseConnected && battery.Percent >= 0
                ? L.Get(battery.Charging ? "Shell.TrayDeviceCharging" : "Shell.TrayDeviceBattery", MouseName, L.Get("Shell.Percent", battery.Percent))
                : L.Get("Shell.TrayDeviceOffline", MouseName);
        }

        private string HeadsetTrayLine()
        {
            if (!headsetSeen) return "";
            return headsetConnected && headsetReading.Percent >= 0
                ? L.Get(headsetReading.Charging ? "Shell.TrayDeviceCharging" : "Shell.TrayDeviceBattery", HeadsetName, L.Get("Shell.Percent", headsetReading.Percent))
                : L.Get("Shell.TrayDeviceOffline", HeadsetName);
        }

        private void OnDeviceCandidate(DeviceCandidate candidate)
        {
            if (admission.IsAccepted(candidate.ModelId) || admission.IsDeclined(candidate.ModelId)) return;
            addQueue.Enqueue(candidate);
            RefreshDeviceAccess();
            ShowNextAddPrompt();
        }

        // Hidden-to-tray launches toast once; a dismissed toast keeps every
        // candidate pending for the Settings "Device access" card.
        private async void ShowNextAddPrompt()
        {
            if (addPromptOpen) return;
            if (closeToTray && !IsVisible)
            {
                if (addToastShown || addQueue.Count == 0) return;
                DeviceCandidate first = addQueue.Peek();
                addToastShown = true;
                try
                {
                    batteryNotification.ShowNotification(L.Get("Shell.DeviceFoundTitle"), L.Get("Shell.DeviceFoundBody", first.DisplayName),
                        L.Get("Shell.ReviewDevice"), () => { ActivateExisting(); ShowNextAddPrompt(); });
                }
                catch (Exception error)
                {
                    diagnostics.Write(DiagnosticLevel.Warning, "notification", "failed", DiagnosticFault.Detail(error),
                        L.Get("Views.Diagnostics.NotificationFailed", DiagnosticFault.Reason(error)));
                }
                return;
            }
            while (addQueue.Count != 0)
            {
                DeviceCandidate candidate = addQueue.Dequeue();
                if (admission.IsAccepted(candidate.ModelId) || admission.IsDeclined(candidate.ModelId)) continue;
                bool accepted;
                addPromptOpen = true;
                try
                {
                    accepted = await dialogs.Confirm(this, L.Get("Shell.AddDeviceTitle"), L.Get("Shell.AddDeviceBody", candidate.DisplayName),
                        L.Get("Shell.AddDevice"), L.Get("Shell.NotNow"));
                }
                finally { addPromptOpen = false; }
                if (accepted) AcceptCandidate(candidate);
                else DeclineCandidate(candidate.ModelId);
            }
        }

        private CompanionSettings SettingsCopy()
        {
            return new CompanionSettings
            {
                Language = settings.Language,
                Theme = settings.Theme,
                Enabled = settings.Enabled,
                LowBatteryThreshold = settings.LowBatteryThreshold,
                ReconciliationSeconds = settings.ReconciliationSeconds,
                LiveUpdates = settings.LiveUpdates,
                ProfileFeedback = settings.ProfileFeedback,
                Profiles = new List<AppProfile>(settings.Profiles),
                AddedDevices = new List<string>(settings.AddedDevices),
                DeclinedDevices = new List<string>(settings.DeclinedDevices)
            };
        }

        private bool SaveDeviceDecision(string modelId, bool accept)
        {
            CompanionSettings next = SettingsCopy();
            next.AddedDevices.Remove(modelId);
            next.DeclinedDevices.Remove(modelId);
            if (accept) next.AddedDevices.Add(modelId);
            else next.DeclinedDevices.Add(modelId);
            try
            {
                next.Save(settingsPath ?? CompanionSettings.SettingsPath);
            }
            catch (Exception error)
            {
                diagnostics.Write(DiagnosticLevel.Warning, "settings", "save-failed",
                    DiagnosticFault.Detail(error) + " field=device", L.Get("Views.Diagnostics.SettingsSaveFailed", "device"));
                _ = dialogs.Message(this, L.Get("Shell.DeviceAddError"), error.Message);
                return false;
            }
            settings.AddedDevices = next.AddedDevices;
            settings.DeclinedDevices = next.DeclinedDevices;
            return true;
        }

        private void AcceptCandidate(DeviceCandidate candidate) => AcceptDevice(candidate.ModelId);

        private void AcceptDevice(string modelId)
        {
            if (!SaveDeviceDecision(modelId, true)) return;
            admission.Accept(modelId);
            diagnostics.Write(DiagnosticLevel.Info, "device", "added", "model=" + modelId, DeviceDisplayName(modelId, modelId));
            RefreshDeviceAccess();
            UpdateDeviceChrome();
            BuildTrayMenu();
        }

        private void DeclineCandidate(string modelId)
        {
            if (!SaveDeviceDecision(modelId, false)) return;
            admission.Decline(modelId);
            diagnostics.Write(DiagnosticLevel.Info, "device", "declined", "model=" + modelId, DeviceDisplayName(modelId, modelId));
            RefreshDeviceAccess();
            UpdateDeviceChrome();
        }

        private string DeviceDisplayName(string modelId, string fallback)
        {
            if (String.Equals(modelId, HeadsetDefinition.Instance.Id, StringComparison.Ordinal))
                return HeadsetDefinition.Instance.DisplayName;
            foreach (PeripheralDefinition model in PeripheralRegistry.Default.Models)
                if (String.Equals(model.Id, modelId, StringComparison.Ordinal)) return model.DisplayName;
            return fallback;
        }

        // Undoes a decline even while the device is absent: Add is the manual
        // path that a dismissed toast or dialog leaves available.
        private void RefreshDeviceAccess()
        {
            if (deviceAccessCard == null) return;
            IReadOnlyList<DeviceCandidate> pending = admission.Pending;
            var rows = new List<KeyValuePair<string, string>>();
            foreach (DeviceCandidate candidate in pending)
                rows.Add(new KeyValuePair<string, string>(candidate.ModelId, DeviceDisplayName(candidate.ModelId, candidate.DisplayName)));
            foreach (string id in settings.DeclinedDevices)
            {
                if (admission.IsAccepted(id) || pending.Any(item => String.Equals(item.ModelId, id, StringComparison.Ordinal))) continue;
                rows.Add(new KeyValuePair<string, string>(id, DeviceDisplayName(id, id)));
            }
            deviceAccessRows.Children.Clear();
            foreach (var row in rows)
            {
                string modelId = row.Key;
                var add = Ui.Button(L.Get("Shell.AddDevice"), () => AcceptDevice(modelId));
                var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
                layout.Children.Add(Ui.Text(row.Value, 14));
                Grid.SetColumn(add, 1);
                layout.Children.Add(add);
                deviceAccessRows.Children.Add(layout);
            }
            deviceAccessCard.IsVisible = rows.Count != 0;
        }
    }
}
