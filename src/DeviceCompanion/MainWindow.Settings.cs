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
        private Control SettingsPage()
        {
            deviceAccessRows = new StackPanel { Spacing = 10 };
            deviceAccessCard = Ui.Card(Ui.Stack(Ui.CardHeader(L.Get("Shell.DeviceAccess")), deviceAccessRows));
            deviceAccessCard.IsVisible = false;

            var fields = dpiFields;
            var backups = Ui.Button(L.Get("Shell.OpenBackups"), async () => { try { var path = Path.Combine(AppPaths.DataDirectory, "backups"); Directory.CreateDirectory(path); PlatformServices.Current.OpenFolder(path); } catch (Exception e) { await Ui.Message(this, L.Get("Shell.BackupsError"), e.Message); } });
            var warning = Ui.Text(L.Get("Shell.Experimental"), 14, Ui.Warning);
            warning.FontWeight = FontWeight.SemiBold;
            var warningCard = Ui.Card(Ui.Stack(warning, Ui.Text(L.Get("Shell.RiskSummary"), 13, Ui.Muted)));
            warningCard.Padding = new Thickness(20, 16);
            var dpiHeader = new StackPanel { Spacing = 4 };
            dpiHeader.Children.Add(Ui.CardHeader(L.Get("Shell.SensitivityStages")));
            dpiHeader.Children.Add(dpiRange);
            hardwareStatus.FontSize = 13;
            hardwareStatus.Foreground = Ui.Muted;
            var sensitivityCard = Ui.Card(Ui.Stack(
                dpiHeader,
                fields,
                Ui.Rule(),
                Ui.Row(Ui.Field(L.Get("Shell.ActiveStage"), stage), Ui.Field(L.Get("Shell.PollingSetting"), rate)),
                Ui.Rule(),
                experimental,
                hardwareStatus,
                Ui.Row(apply, reload, backups)));
            settingsMousePanel = new StackPanel { Spacing = 18, Children = { warningCard, sensitivityCard } };

            headsetSettingsValue = Ui.Text("—", 28);
            headsetSettingsStatus = Ui.Text(L.Get("Shell.HeadsetNotConnected"), 13, Ui.Muted);
            var mic = Ui.Text(L.Get("Shell.MicPassthrough"), 13);
            mic.FontWeight = FontWeight.SemiBold;
            var micBlock = new StackPanel { Spacing = 6, Children = { mic, Ui.Row(micPassthrough, micPassthroughValue),
                Ui.Text(L.Get("Shell.MicPassthroughCaption"), 12, Ui.Muted),
                Ui.Text(L.Get("Shell.MicPassthroughNote"), 12, Ui.Muted) } };
            var headsetState = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7,
                Children = { headsetSettingsStatus, Ui.Text("·", 13, Ui.Muted), Ui.Text(L.Get("Shell.HeadsetTransport"), 13, Ui.Muted) } };
            settingsHeadsetPanel = Ui.Card(Ui.Stack(
                Ui.CardHeader(L.Get("Shell.HeadsetSettings"), L.Get("Shell.HeadsetWriteOnly")),
                Ui.Stat(headsetSettingsValue, L.Get("Shell.Battery")),
                headsetState,
                Ui.Rule(),
                micBlock,
                Ui.Field(L.Get("Shell.AutoOff"), autoOff),
                Ui.Row(applyHeadset, headsetApplyStatus)));

            settingsEmpty = Ui.Card(Ui.Stack(
                Ui.CardHeader(L.Get("Shell.NoDevicesTitle"), L.Get("Shell.NoDevicesBody")),
                Ui.Button(L.Get("Shell.Refresh"), async () => await Refresh(false))));

            var page = Page(deviceAccessCard, settingsEmpty, settingsMousePanel, settingsHeadsetPanel);
            RefreshDeviceAccess();
            return page;
        }
        private Control Mappings()
        {
            if (!PlatformServices.Current.SupportsMappings)
            {
                mappings.IsEnabled = feedback.IsEnabled = profiles.IsEnabled = saveProfiles.IsEnabled = false;
                return Page(Ui.Card(Ui.Text(L.Get("Desktop.LinuxUnavailableMappings"))));
            }
            var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
            var header = Ui.Stack(Ui.Text(L.Get("Shell.ProfilesScope"), 14, Ui.Muted), Ui.Row(mappings, feedback));
            header.Margin = new Thickness(0, 0, 0, 12);
            layout.Children.Add(header);
            Grid.SetRow(profiles, 2); layout.Children.Add(profiles);
            var footer = new StackPanel { Spacing = 12, Margin = new Thickness(0, 12, 0, 0), Children = { Ui.Rule(), Ui.Row(profileFeedback, saveProfiles) } };
            Grid.SetRow(footer, 3); layout.Children.Add(footer);
            return layout;
        }
        private void ConfigureInput()
        {
            if (input == null)
            {
                profileStatus.Text = L.Get("Desktop.LinuxUnavailableMappings");
                toggleMappings.Content = Ui.Text(L.Get("Shell.EnableSaved"));
                AutomationProperties.SetName(toggleMappings, L.Get("Shell.EnableSaved"));
                toggleMappings.IsEnabled = false;
                return;
            }
            input.Configure(new CompanionSettings { Language = settings.Language, Enabled = settings.Enabled && !testing, LowBatteryThreshold = settings.LowBatteryThreshold, ReconciliationSeconds = settings.ReconciliationSeconds, LiveUpdates = settings.LiveUpdates, ProfileFeedback = settings.ProfileFeedback, Profiles = settings.Profiles, AddedDevices = new System.Collections.Generic.List<string>(settings.AddedDevices), DeclinedDevices = new System.Collections.Generic.List<string>(settings.DeclinedDevices) });
            var label = settings.Enabled ? L.Get("Shell.PauseMappings") : L.Get("Shell.EnableSaved"); if (pauseMenu != null) pauseMenu.Header = label; toggleMappings.Content = Ui.Text(label); AutomationProperties.SetName(toggleMappings, label);
            if (profileMenu != null) profileMenu.Header = L.Get(input.IsEnabled ? "Shell.Profile" : "Shell.ProfilePaused", ProfileName(input.ActiveProfile));
        }
        private void MarkProfilesDirty() { if (!PlatformServices.Current.SupportsMappings) return; profileDirty = true; saveProfiles.IsEnabled = true; profileFeedback.Text = L.Get("Shell.ProfilesUnsaved"); }
        private async Task SaveMappings()
        {
            if (!PlatformServices.Current.SupportsMappings) return;
            try { var next = new CompanionSettings { Language = settings.Language, Theme = settings.Theme, Enabled = mappings.IsChecked == true, LowBatteryThreshold = (int)(threshold.Value ?? settings.LowBatteryThreshold), Profiles = profiles.ReadProfiles(), ReconciliationSeconds = settings.ReconciliationSeconds, LiveUpdates = settings.LiveUpdates, ProfileFeedback = feedback.IsChecked == true, AddedDevices = new System.Collections.Generic.List<string>(settings.AddedDevices), DeclinedDevices = new System.Collections.Generic.List<string>(settings.DeclinedDevices) }; next.Save(settingsPath ?? CompanionSettings.SettingsPath); settings = next; ConfigureInput(); profileDirty = false; saveProfiles.IsEnabled = false; lowNotified = false; profileFeedback.Text = L.Get(settings.Enabled ? "Shell.ProfilesSavedEnabled" : "Shell.ProfilesSavedPaused"); diagnostics.Write(DiagnosticLevel.Info, "settings", "mappings-saved", "enabled=" + (settings.Enabled ? "on" : "off") + " profiles=" + settings.Profiles.Count, L.Get("Views.Diagnostics.MappingsSaved", settings.Enabled ? "on" : "off", settings.Profiles.Count)); }
            catch (Exception e) { diagnostics.Write(DiagnosticLevel.Warning, "settings", "save-failed", DiagnosticFault.Detail(e) + " field=mappings", L.Get("Views.Diagnostics.SettingsSaveFailed", "mappings")); await dialogs.Message(this, L.Get("Shell.ProfilesError"), L.Get("Shell.ProfilesErrorBody", e.Message)); }
        }
        private void ConfigureHardwareFields(PeripheralDefinition model)
        {
            filling = true;
            editorModel = model;
            var limits = model.Settings;
            dpiFields.Children.Clear(); stageTiles.Children.Clear();
            dpi = new NumericUpDown[limits.StageCount];
            stageLabels = new TextBlock[limits.StageCount]; stageCards = new Border[limits.StageCount];
            for (int i = 0; i < limits.StageCount; i++) {
                dpi[i] = Number(limits.DpiMinimum, limits.DpiMaximum, limits.DpiStep, limits.DpiMinimum);
                dpi[i].ValueChanged += delegate { HardwareEdited(); };
                var field = Ui.Field(L.Get("Shell.StageDpi", i + 1), dpi[i]);
                field.Margin = new Thickness(0, 0, 16, 16); dpiFields.Children.Add(field);
                stageLabels[i] = Ui.Text(L.Get("Shell.Stage", i + 1));
                stageCards[i] = new Border { Child = stageLabels[i], Padding = new Thickness(12, 8), Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(6), Background = Ui.Surface };
                stageTiles.Children.Add(stageCards[i]);
            }
            stage.Maximum = limits.StageCount;
            rate.ItemsSource = limits.PollingRates.Select(value => L.Get("Shell.Hertz", value)).ToArray();
            rate.SelectedIndex = 0;
            dpiRange.Text = L.Get("Shell.DpiRange", limits.DpiMinimum, limits.DpiMaximum, limits.DpiStep);
            trayState = null;
            tileStage = -1;
            filling = false;
        }
        private void FillEditor(PointerSnapshot value)
        {
            var limits = value.Model.Settings;
            if (value.Dpi.Length != limits.StageCount || value.Dpi.Any(x => x < limits.DpiMinimum || x > limits.DpiMaximum || x % limits.DpiStep != 0)) { editorSnapshot = null; hardwareStatus.Text = L.Get("Shell.UnsupportedDpi"); return; }
            if (editorModel.Id != value.Model.Id) ConfigureHardwareFields(value.Model);
            filling = true; for (int i = 0; i < dpi.Length; i++) dpi[i].Value = value.Dpi[i]; stage.Value = value.ActiveStage; rate.SelectedIndex = value.PollingCode - 1; editorSnapshot = value; hardwareDirty = false; filling = false;
        }
        private bool EditorMatches() => current && connection == PointerConnectionState.PointerOnline && !stale && snapshot != null && editorSnapshot != null && HasCapability(PeripheralCapabilities.Settings) && snapshot.Model.SupportsSettingsWrites(snapshot.Transport, snapshot.Firmware) && snapshot.Model.Id == editorModel.Id && snapshot.Transport == editorSnapshot.Transport && snapshot.PhysicalId == editorSnapshot.PhysicalId && snapshot.DevicePath == editorSnapshot.DevicePath && snapshot.Firmware == editorSnapshot.Firmware && snapshot.RawSettings.SequenceEqual(editorSnapshot.RawSettings) && (!PlatformServices.Current.RequiresContinuousSessionForWrites || (settings.LiveUpdates && snapshot.SessionIdentity != null && ReferenceEquals(snapshot.SessionIdentity, editorSnapshot.SessionIdentity)));
        private void HardwareEdited() { if (filling) return; hardwareDirty = editorSnapshot == null || stage.Value != displayedStage || rate.SelectedIndex + 1 != editorSnapshot.PollingCode; if (editorSnapshot != null) for (int i = 0; i < dpi.Length; i++) hardwareDirty |= dpi[i].Value != editorSnapshot.Dpi[i]; UpdateActions(); }
        private void UpdateActions()
        {
            tester.UpdateDpiContext(settings.LiveUpdates && current && snapshot != null && snapshot.SupportsDpiNotifications && connection == PointerConnectionState.PointerOnline, displayedStage, transport == PointerTransport.UsbCable, transport == PointerTransport.Bluetooth);
            apply.IsEnabled = !busy && !confirming && experimental.IsChecked == true && hardwareDirty && EditorMatches(); refresh.IsEnabled = !busy && !confirming; reload.IsEnabled = !busy && !confirming && transport != PointerTransport.Bluetooth;
            bool editable = !writing && transport != PointerTransport.Bluetooth && HasCapability(PeripheralCapabilities.Settings);
            foreach (var field in dpi) field.IsEnabled = editable && HasCapability(PeripheralCapabilities.Dpi);
            stage.IsEnabled = editable && HasCapability(PeripheralCapabilities.Dpi); rate.IsEnabled = editable && HasCapability(PeripheralCapabilities.Polling); experimental.IsEnabled = editable;
            batteryMetric.IsVisible = transport != PointerTransport.Bluetooth && HasCapability(PeripheralCapabilities.Battery);
            dpiMetric.IsVisible = stagesCard.IsVisible = transport != PointerTransport.Bluetooth && HasCapability(PeripheralCapabilities.Dpi);
            pollingMetric.IsVisible = transport != PointerTransport.Bluetooth && HasCapability(PeripheralCapabilities.Polling);
            customizeButton.IsEnabled = transport != PointerTransport.Bluetooth && HasCapability(PeripheralCapabilities.Settings);
            tester.IsEnabled = HasCapability(PeripheralCapabilities.InputTester);
            saveProfiles.IsEnabled = PlatformServices.Current.SupportsMappings && profileDirty;
            toggleMappings.IsEnabled = PlatformServices.Current.SupportsMappings;
            if (!writing) hardwareStatus.Text = transport == PointerTransport.Bluetooth && !current ? L.Get("Shell.BluetoothNoSettings") : PlatformServices.Current.RequiresContinuousSessionForWrites && !settings.LiveUpdates ? L.Get("Desktop.LinuxWriteNeedsLive") : !HasCapability(PeripheralCapabilities.Settings) ? L.Get("Shell.UnsupportedSettings") : !current ? L.Get("Shell.NeedFresh") : snapshot == null || !snapshot.Model.SupportsSettingsWrites(snapshot.Transport, snapshot.Firmware) ? L.Get("Shell.UnverifiedFirmware") : editorSnapshot == null ? L.Get("Shell.UnsupportedSettings") : stale ? L.Get("Shell.Reconciling") : hardwareDirty && !EditorMatches() ? L.Get("Shell.ChangedWhileEditing") : hardwareDirty ? L.Get("Shell.HardwareUnsaved") : L.Get("Shell.HardwareSynced");
            UpdateFreshness();
        }
        private async Task ApplyHardware()
        {
            if (busy || confirming || !hardwareDirty || experimental.IsChecked != true || !EditorMatches()) return;
            var limits = editorModel.Settings;
            if (dpi.Any(x => x.Value == null || x.Value < limits.DpiMinimum || x.Value > limits.DpiMaximum || x.Value % limits.DpiStep != 0) || stage.Value == null || stage.Value < 1 || stage.Value > limits.StageCount || stage.Value != decimal.Truncate(stage.Value.Value)) { await dialogs.Message(this, L.Get("Shell.CheckValues"), L.Get("Shell.CheckValuesBody", limits.DpiMinimum, limits.DpiMaximum, limits.DpiStep, limits.StageCount)); return; }
            int[] requested = dpi.Select(x => (int)x.Value.Value).ToArray(); int selectedStage = (int)stage.Value.Value, selectedRate = rate.SelectedIndex + 1; var expected = editorSnapshot;
            confirming = true; UpdateActions(); bool accepted;
            try { accepted = await dialogs.Confirm(this, L.Get("Shell.ApplyTitle", editorModel.DisplayName), L.Get("Shell.ApplyBody", TransportName(), FormatDpi(requested), selectedStage, rate.SelectedItem), L.Get("Shell.WriteSettings")); }
            finally { confirming = false; UpdateActions(); }
            if (!accepted || exiting)
            {
                if (!accepted && !exiting) diagnostics.Write(DiagnosticLevel.Info, "settings", "write-declined", "write declined", L.Get("Views.Diagnostics.WriteDeclined"));
                if (exiting) await Exit();
                return;
            }
            if (!EditorMatches() || !ReferenceEquals(expected, editorSnapshot)) { await dialogs.Message(this, L.Get("Shell.SettingsChanged"), L.Get("Shell.ChangedDuringConfirmation")); return; }
            busy = writing = true; UpdateActions(); hardwareStatus.Text = L.Get("Shell.Writing");
            diagnostics.Write(DiagnosticLevel.Info, "settings", "write-started", "stage=" + selectedStage + " polling=" + selectedRate + " presets=" + requested.Length,
                L.Get("Views.Diagnostics.WriteStarted", selectedStage, selectedRate, requested.Length));
            long writeStarted = Environment.TickCount64;
            try
            {
                reloadEditor = true;
                await monitor.ApplyAsync(expected, requested, selectedStage, selectedRate);
                long elapsed = Math.Max(0, Environment.TickCount64 - writeStarted);
                diagnostics.NoteSettingsWrite(true);
                diagnostics.Write(DiagnosticLevel.Info, "settings", "write-verified", "elapsed=" + elapsed, L.Get("Views.Diagnostics.WriteVerified", elapsed));
                await dialogs.Message(this, L.Get("Shell.WriteVerified"), L.Get("Shell.WriteVerifiedBody"));
            }
            catch (Exception e)
            {
                long elapsed = Math.Max(0, Environment.TickCount64 - writeStarted);
                diagnostics.NoteSettingsWrite(false);
                diagnostics.Write(DiagnosticLevel.Warning, "settings", "write-failed", DiagnosticFault.Detail(e) + " elapsed=" + elapsed, L.Get("Views.Diagnostics.WriteFailed", elapsed));
                snapshot = editorSnapshot = null; current = false; stale = true; reloadEditor = false; UpdateTray(0); await dialogs.Message(this, L.Get("Shell.WriteUnconfirmed"), L.Get("Shell.WriteUnconfirmedBody", e.Message));
            }
            finally { busy = writing = false; UpdateActions(); if (exiting) await Exit(); }
        }
    }
}
