// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace DeviceCompanion
{
    public sealed partial class MainWindow : Window
    {
        private readonly Dictionary<string, NativeMenuItem> trayDeviceItems = new Dictionary<string, NativeMenuItem>(StringComparer.Ordinal);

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
                if (accepted) AcceptDevice(candidate.ModelId);
                else DeclineCandidate(candidate.ModelId);
            }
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
            foreach (PeripheralView view in views)
            {
                if (String.Equals(view.Profile.Id, modelId, StringComparison.Ordinal)) return view.Profile.DisplayName;
                if (view.Profile is DescriptorDefinition descriptor && String.Equals(descriptor.PersistedId, modelId, StringComparison.Ordinal))
                    return view.Profile.DisplayName;
            }
            return fallback;
        }

        // Rebuilt on device visibility changes: an unseen device never gets a row.
        private void BuildTrayMenu()
        {
            if (trayMenu == null) return;
            trayMenu.Items.Clear();
            trayDeviceItems.Clear();
            void Add(string text, Action action)
            {
                var item = new NativeMenuItem(text);
                item.Click += delegate { action(); };
                trayMenu.Items.Add(item);
            }
            Add(L.Get("Shell.OpenApp", AppIdentity.Name), ActivateExisting);
            foreach (PeripheralView view in views.Where(item => Seen(item.Session)))
            {
                var item = new NativeMenuItem("") { IsEnabled = false };
                trayDeviceItems[view.Profile.Id] = item;
                trayMenu.Items.Add(item);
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
            var lines = views.Where(item => Seen(item.Session)).Select(TrayLine).ToList();
            if (tray != null) tray.ToolTipText = TrayStatusText(AppIdentity.Name, lines);
            foreach (PeripheralView view in views)
            {
                if (!trayDeviceItems.TryGetValue(view.Profile.Id, out NativeMenuItem item)) continue;
                item.Header = L.Get("Shell.DeviceLine", PeripheralView.CategoryLabel(view.Profile.Category), TrayLine(view));
            }
        }
    }
}
