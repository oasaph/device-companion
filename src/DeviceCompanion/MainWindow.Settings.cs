// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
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
            settingsPanels = new StackPanel { Spacing = 18 };
            foreach (PeripheralView view in views) settingsPanels.Children.Add(view.SettingsPanel);
            settingsEmpty = Ui.Card(Ui.Stack(
                Ui.CardHeader(L.Get("Shell.NoDevicesTitle"), L.Get("Shell.NoDevicesBody")),
                Ui.Button(L.Get("Shell.Refresh"), async () => await Refresh(false))));

            var page = Page(DeviceSupportCard(), deviceAccessCard, settingsEmpty, settingsPanels);
            RefreshDeviceAccess();
            return page;
        }

        // Always visible: descriptor inventory plus the folder action. A restart
        // applies changes; there is no live reload.
        private Control DeviceSupportCard()
        {
            var rows = new StackPanel { Spacing = 8 };
            foreach (PeripheralView builtIn in views.Where(view => !view.Profile.IsPlugin))
            {
                var row = new StackPanel { Spacing = 2 };
                row.Children.Add(Ui.Text(builtIn.Profile.DisplayName, 14));
                row.Children.Add(Ui.Text(PeripheralView.CategoryLabel(builtIn.Profile.Category) + " · " + L.Get("Shell.PluginBuiltIn"), 12, Ui.Muted));
                rows.Children.Add(row);
            }
            var plugins = views.Where(view => view.Profile.IsPlugin).ToList();
            if (plugins.Count == 0) rows.Children.Add(Ui.Text(L.Get("Shell.NoPlugins"), 13, Ui.Muted));
            foreach (PeripheralView view in plugins)
            {
                var row = new StackPanel { Spacing = 2 };
                row.Children.Add(Ui.Text(view.Profile.DisplayName, 14));
                row.Children.Add(Ui.Text(PeripheralView.CategoryLabel(view.Profile.Category) + " · " + L.Get("Shell.PluginReadOnly"), 12, Ui.Muted));
                rows.Children.Add(row);
            }
            foreach (PluginIssue issue in host.PluginIssues)
            {
                string reason = issue.ReasonCode == "file-too-large" ? L.Get("Shell.PluginErrorTooLarge")
                    : issue.ReasonCode == "too-many-files" ? L.Get("Shell.PluginErrorTooMany")
                    : L.Get("Shell.PluginInvalid");
                rows.Children.Add(Ui.Text(issue.FileName + " — " + reason, 13, Ui.Muted));
            }
            var open = Ui.Button(L.Get("Shell.OpenDevicesFolder"), OpenDevicesFolder);
            var body = Ui.Stack(
                Ui.CardHeader(L.Get("Shell.DeviceSupport"), L.Get("Shell.PluginReadOnly")),
                Ui.Text(L.Get("Shell.DeviceSupportBody"), 13, Ui.Muted),
                rows,
                Ui.Row(open));
            return Ui.Card(body);
        }

        private void OpenDevicesFolder()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.PluginDirectory);
                PlatformServices.Current.OpenFolder(AppPaths.PluginDirectory);
            }
            catch (Exception error) { _ = dialogs.Message(this, L.Get("Shell.DevicesFolderError"), error.Message); }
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
            input.Configure(new CompanionSettings { Language = settings.Language, Enabled = settings.Enabled && !testing, LowBatteryThreshold = settings.LowBatteryThreshold, ReconciliationSeconds = settings.ReconciliationSeconds, LiveUpdates = settings.LiveUpdates, ProfileFeedback = settings.ProfileFeedback, Profiles = settings.Profiles, AddedDevices = new List<string>(settings.AddedDevices), DeclinedDevices = new List<string>(settings.DeclinedDevices) });
            string label = settings.Enabled ? L.Get("Shell.PauseMappings") : L.Get("Shell.EnableSaved"); if (pauseMenu != null) pauseMenu.Header = label; toggleMappings.Content = Ui.Text(label); AutomationProperties.SetName(toggleMappings, label);
            if (profileMenu != null) profileMenu.Header = L.Get(input.IsEnabled ? "Shell.Profile" : "Shell.ProfilePaused", ProfileName(input.ActiveProfile));
        }

        private async Task SaveMappings()
        {
            if (!PlatformServices.Current.SupportsMappings) return;
            try
            {
                var next = new CompanionSettings { Language = settings.Language, Theme = settings.Theme, Enabled = mappings.IsChecked == true, LowBatteryThreshold = (int)(threshold.Value ?? settings.LowBatteryThreshold), Profiles = profiles.ReadProfiles(), ReconciliationSeconds = settings.ReconciliationSeconds, LiveUpdates = settings.LiveUpdates, ProfileFeedback = feedback.IsChecked == true, AddedDevices = new List<string>(settings.AddedDevices), DeclinedDevices = new List<string>(settings.DeclinedDevices) };
                next.Save(settingsPath ?? CompanionSettings.SettingsPath); settings = next; ConfigureInput(); profileDirty = false; saveProfiles.IsEnabled = false; lowNotified.Clear();
                profileFeedback.Text = L.Get(settings.Enabled ? "Shell.ProfilesSavedEnabled" : "Shell.ProfilesSavedPaused");
                diagnostics.Write(DiagnosticLevel.Info, "settings", "mappings-saved", "enabled=" + (settings.Enabled ? "on" : "off") + " profiles=" + settings.Profiles.Count, L.Get("Views.Diagnostics.MappingsSaved", settings.Enabled ? "on" : "off", settings.Profiles.Count));
            }
            catch (Exception error) { diagnostics.Write(DiagnosticLevel.Warning, "settings", "save-failed", DiagnosticFault.Detail(error) + " field=mappings", L.Get("Views.Diagnostics.SettingsSaveFailed", "mappings")); await dialogs.Message(this, L.Get("Shell.ProfilesError"), L.Get("Shell.ProfilesErrorBody", error.Message)); }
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
                Button add = Ui.Button(L.Get("Shell.AddDevice"), () => AcceptDevice(modelId));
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
