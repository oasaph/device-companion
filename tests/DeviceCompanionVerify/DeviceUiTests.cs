// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text.Json;

namespace DeviceCompanion
{
    // Device-centric shell, admission and per-model history checks. Every test
    // runs headless and never opens a real HID handle.
    internal static class DeviceUiTests
    {
        internal static void Run()
        {
            ObservationLifecycleTests.EnsureHeadless();
            TestCases.Run("shell.device-switcher-and-overview", SwitcherAndOverview);
            TestCases.Run("shell.sidebar-collapse", SidebarCollapse);
            TestCases.Run("history.per-model-sessions", PerModelSessions);
            TestCases.Run("diagnostics.retry-quiet", RetryQuiet);
            TestCases.Run("admission.no-reads-before-add", NoReadsBeforeAdd);
            TestCases.Run("admission.unseen-device-hidden", UnseenDeviceHidden);
            TestCases.Run("settings.device-decisions", DeviceDecisions);
            TestCases.Run("shell.add-device-dialog", AddDeviceDialog);
            TestCases.Run("shell.tray-status", TrayStatus);
            TestCases.Run("shell.generic-profiles", GenericProfiles);
            TestCases.Run("history.descriptor-battery", DescriptorBattery);
            TestCases.Run("shell.device-support-card", DeviceSupportCard);
            TestCases.Run("shell.support-report-devices", SupportReportDevices);
            TestCases.Run("shell.seen-from-history", SeenFromHistory);
        }

        private static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("Device UI: " + message);
        }

        private static void Pump(Func<bool> condition)
        {
            var deadline = Stopwatch.StartNew();
            while (!condition())
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                if (deadline.ElapsedMilliseconds > 10000) throw new TimeoutException("Headless UI condition not reached");
                Thread.Sleep(1);
            }
            Dispatcher.UIThread.RunJobs();
        }

        private static void Wait(Func<bool> condition, string message)
        {
            var deadline = Stopwatch.StartNew();
            while (!condition())
            {
                if (deadline.ElapsedMilliseconds > 10000) throw new TimeoutException(message);
                Thread.Sleep(5);
            }
        }

        private static IEnumerable<T> Controls<T>(Control root) where T : Control => root.GetLogicalDescendants().OfType<T>();
        private static IEnumerable<T> Visuals<T>(Control root) where T : Control => root.GetVisualDescendants().OfType<T>();
        private static bool HasText(Control root, string value) => Controls<TextBlock>(root).Any(block => block.Text == value);
        private static bool ShowsText(Control root, string value) =>
            Controls<TextBlock>(root).Any(block => block.Text == value && block.IsEffectivelyVisible);
        private static bool ShowsPart(Control root, string value) =>
            Controls<TextBlock>(root).Any(block => block.Text != null && block.Text.Contains(value, StringComparison.Ordinal) && block.IsEffectivelyVisible);

        private static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }

        private static void Navigate(Window window, int page)
        {
            Button button = Visuals<Button>(window).Single(item => AutomationProperties.GetAutomationId(item) == "nav-" + page);
            Click(button);
        }

        private static Button VisualButton(Control root, string automationId) =>
            Visuals<Button>(root).Single(item => AutomationProperties.GetAutomationId(item) == automationId);

        private static void SwitcherAndOverview()
        {
            using var fixture = new ShellFixture(addHeadset: true, connectHeadset: true, headsetPercent: 90, headsetCharging: false);
            var window = fixture.Window;
            Pump(() => ShowsText(window, "IF-603") && ShowsText(window, DeviceConfigCatalog.G535.DisplayName));
            Check(fixture.MouseView.Card.IsVisible, "the mouse card is visible while the mouse is online");
            Check(fixture.HeadsetView.Card.IsVisible, "the headset card is visible while the headset is online");
            Check(!ViewTestSupport.Field<Control>(window, "noDevices").IsVisible, "connected devices never show the empty card");
            Check(ShowsText(window, L.Get("Shell.CategoryPointer")) && ShowsText(window, L.Get("Shell.CategoryAudio")),
                "each card states the device category");
            Check(ShowsText(window, L.Get("Shell.HeadsetTransport")), "the headset card names its transport");
            Check(!Controls<TextBlock>(window).Any(block => block.Text.Contains("Supported devices", StringComparison.OrdinalIgnoreCase)),
                "supported-device copy is gone from the shell");

            Navigate(window, 1);
            Button headsetChip = VisualButton(window, "device-chip-" + DeviceConfigCatalog.G535.Id);
            Check(headsetChip.IsVisible, "a seen headset owns a switcher chip");
            Click(VisualButton(window, "device-chip-" + fixture.Model.Id));
            Pump(() => fixture.MouseView.SettingsPanel.IsVisible);
            Check(!fixture.HeadsetView.SettingsPanel.IsVisible, "selecting the mouse hides the headset fields");
            Click(headsetChip);
            Pump(() => fixture.HeadsetView.SettingsPanel.IsVisible);
            Check(!fixture.MouseView.SettingsPanel.IsVisible, "selecting the headset hides the mouse fields");
            Check(ShowsText(window, L.Get("Shell.MicPassthrough")) && ShowsText(window, L.Get("Shell.AutoOff")),
                "headset settings are reachable from its chip");

            fixture.Headset.Disconnect();
            Pump(() => AutomationProperties.GetName(headsetChip).EndsWith(L.Get("Shell.DeviceOffline"), StringComparison.Ordinal));
            Check(fixture.HeadsetView.Card.IsVisible, "a seen headset keeps its card while offline");
            Check(fixture.MouseView.Card.IsVisible, "the mouse card survives a headset disconnect");
            Check(!ViewTestSupport.Field<Control>(window, "noDevices").IsVisible, "a seen device is not an empty shell");
            Check(headsetChip.IsVisible, "a seen-but-offline headset keeps its chip");
        }

        private static void SidebarCollapse()
        {
            using var fixture = new ShellFixture(addHeadset: true, connectHeadset: true);
            var window = fixture.Window;
            Pump(() => HasText(window, "IF-603"));
            var sidebar = ViewTestSupport.Field<Border>(window, "sidebar");
            var labels = ViewTestSupport.Field<TextBlock[]>(window, "navLabels");
            Button toggle = VisualButton(window, "sidebar-toggle");
            Check(Visuals<Button>(sidebar).Contains(toggle), "the collapse toggle sits on the rail it controls");
            string[] names = { "Shell.Overview", "Shell.Settings", "Shell.Profiles", "Shell.BatteryHistory", "Shell.InputTester", "Shell.Diagnostics", "Shell.Preferences", "Shell.About" };
            string[] accessible = names.Select(name => AutomationProperties.GetName(VisualButton(window, "nav-" + Array.IndexOf(names, name)))).ToArray();

            Click(toggle);
            Pump(() => labels.All(label => !label.IsVisible) && sidebar.Width == 72);
            Check(AutomationProperties.GetName(toggle) == L.Get("Shell.SidebarExpand"), "the toggle announces how to expand");
            for (int i = 0; i < names.Length; i++)
                Check(AutomationProperties.GetName(VisualButton(window, "nav-" + i)) == accessible[i], "collapsing never changes a navigation accessible name");

            Click(toggle);
            Pump(() => labels.All(label => label.IsVisible) && sidebar.Width == 260);
            Check(AutomationProperties.GetName(toggle) == L.Get("Shell.SidebarCollapse"), "the toggle announces how to collapse");

            window.Width = 900;
            Pump(() => sidebar.Width == 72 && labels.All(label => !label.IsVisible));
            window.Width = 1200;
            Pump(() => sidebar.Width == 260 && labels.All(label => label.IsVisible));

            Click(toggle);
            Pump(() => sidebar.Width == 72);
            window.Width = 860;
            Pump(() => sidebar.Width == 72);
            window.Width = 1200;
            Pump(() => labels.All(label => label.IsVisible) || sidebar.Width == 72);
            Check(sidebar.Width == 72, "a manual collapse survives crossing the automatic threshold");
        }

        private static void PerModelSessions()
        {
            string directory = ViewTestSupport.TempDirectory();
            try
            {
                var clock = new FixedClock();
                using var store = new BatteryHistoryStore(directory, clock.Now);
                store.Observe(clock.Reading(89, false));
                clock.Advance(60);
                BatteryReading headset = clock.Reading(90, true);
                headset.ModelId = DeviceConfigCatalog.G535.Id;
                store.Observe(headset);
                clock.Advance(60);
                store.Observe(clock.Reading(88, false));
                BatteryHistorySnapshot snapshot = store.Snapshot();
                Check(snapshot.Samples.Count == 3, "both devices record samples");
                Check(snapshot.Samples.Count(sample => sample.ModelId == DeviceConfigCatalog.G535.Id) == 1,
                    "the headset sample stays in its own series");
                BatteryChargeSession session = snapshot.Sessions.Single();
                Check(session.ModelId == DeviceConfigCatalog.G535.Id && session.State == "Active", "the headset owns the only charge session");
                store.MarkGap("Mouse connection: PointerOffline / UsbCable", DeviceConfigCatalog.If603.Id);
                Check(store.Snapshot().Sessions.Single().State == "Active", "a mouse gap never clears the headset session");
                var view = new BatteryHistoryView(store, DeviceConfigCatalog.G535.Id);
                try
                {
                    Check(HasText(view, L.Get("Views.History.Model", DeviceConfigCatalog.G535.DisplayName)), "history labels the selected headset");
                    Check(ViewTestSupport.Field<TextBlock>(view, "latestLevel").Text == L.Get("Views.History.Percent", 90),
                        "history reads only the selected device series");
                    BatteryHistorySnapshot scoped = store.Snapshot();
                    scoped.Samples.RemoveAll(sample => sample.ModelId != DeviceConfigCatalog.G535.Id);
                    Check(scoped.Samples.Count == 1 && scoped.Samples[0].Percent == 90, "the headset series holds only headset samples");
                }
                finally { view.Dispose(); }
            }
            finally { Directory.Delete(directory, true); }
        }

        private static void RetryQuiet()
        {
            using var clock = new ManualClock();
            var state = new DiagnosticsState();
            var model = new TestDefinition();
            var backend = new CountedBackend();
            for (int attempt = 0; attempt < 5; attempt++)
            {
                var failing = new TestDriver(model);
                failing.Snapshot = _ => throw new TimeoutException("synthetic retry");
                backend.Pending.Enqueue(failing);
            }
            backend.Pending.Enqueue(new TestDriver(model));
            var monitor = new PointerMonitor(new PeripheralRegistry(backend, model), () => clock.Now, clock.Wait, state);
            using var recovered = new ManualResetEventSlim();
            monitor.SnapshotReceived += _ => recovered.Set();
            monitor.Start();
            try
            {
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    Check(clock.NextWait() == 3000, "a failed read retries after the reconnect interval");
                    clock.Now += 3000;
                    monitor.Configure(true, 30);
                }
                Check(recovered.Wait(5000), "the first successful read recovers");
            }
            finally { monitor.StopAsync().GetAwaiter().GetResult(); }
            DiagnosticEvent[] events = state.Snapshot();
            Check(events.Count(item => item.Level == "warning" && item.Kind == "device" && item.Reason == "read-failed") == 1,
                "five failed reads produce one quiet warning row");
            Check(events.Count(item => item.Level == "error" && item.Kind == "monitor" && item.Reason == "unavailable") == 1,
                "the outage escalates exactly once");
            Check(events.Count(item => item.Level == "info" && item.Kind == "device" && item.Reason == "recovered") == 1,
                "the first successful read records one recovery row");
            Check(state.ReadFailures == 5 && state.ConsecutiveFailures == 0, "counters still count attempts and reset on success");
        }

        private static void NoReadsBeforeAdd()
        {
            using var clock = new ManualClock();
            var admission = new DeviceAdmission(Array.Empty<string>(), Array.Empty<string>());
            using var mouseCandidate = new ManualResetEventSlim();
            using var headsetCandidate = new ManualResetEventSlim();
            admission.CandidateDetected += candidate =>
            {
                if (candidate.ModelId == DeviceConfigCatalog.G535.Id) headsetCandidate.Set();
                else mouseCandidate.Set();
            };
            var mouseBackend = new CountedBackend();
            var model = new TestDefinition();
            mouseBackend.Pending.Enqueue(new TestDriver(model));
            var headsetBackend = new HeadsetBackend();
            var monitor = new PointerMonitor(new PeripheralRegistry(mouseBackend, model), () => clock.Now, clock.Wait);
            var headset = new HeadsetMonitor(headsetBackend);
            monitor.SetAdmission(admission);
            headset.SetAdmission(admission);
            monitor.Configure(true, 30);
            headset.Configure(true, 30);
            monitor.Start();
            headset.Start();
            try
            {
                Check(mouseCandidate.Wait(5000) && headsetCandidate.Wait(5000), "both monitors identify their device while unadded");
                Check(mouseBackend.Opens == 0, "an unadded mouse is never opened");
                Check(headsetBackend.Opens == 0, "an unadded headset is never opened");

                admission.Decline(DeviceConfigCatalog.G535.Id);
                headset.Configure(true, 30);
                Thread.Sleep(150);
                Check(headsetBackend.Opens == 0, "a declined headset stays unopened across a retry interval");

                admission.Accept(model.Id);
                Wait(() => mouseBackend.Opens >= 1, "accepting the mouse wakes its monitor");
                admission.Accept(DeviceConfigCatalog.G535.Id);
                Wait(() => headsetBackend.Opens >= 1, "accepting the headset wakes its monitor");
            }
            finally
            {
                headset.StopAsync().GetAwaiter().GetResult();
                monitor.StopAsync().GetAwaiter().GetResult();
            }
        }

        private static void UnseenDeviceHidden()
        {
            using var fixture = new ShellFixture(addHeadset: false);
            var window = fixture.Window;
            Pump(() => ShowsText(window, "IF-603"));
            Navigate(window, 1);
            Check(!fixture.HeadsetView.SettingsPanel.IsVisible, "an unseen headset has no settings panel");
            Check(!ViewTestSupport.Field<Control>(window, "settingsEmpty").IsVisible, "the seen mouse keeps the empty state away");
            Check(!VisualButton(window, "device-chip-" + DeviceConfigCatalog.G535.Id).IsVisible, "an unseen headset has no switcher chip");
            Check(!fixture.HeadsetView.Card.IsVisible, "an unseen headset has no overview card");
            var diagnostics = ViewTestSupport.Field<DiagnosticsView>(window, "diagnosticsView");
            Check(!DiagnosticsRows(diagnostics).Any(row => row.Contains(DeviceConfigCatalog.G535.DisplayName, StringComparison.Ordinal)),
                "an unseen headset has no diagnostics row");
            Check(!TrayItems(window).ContainsKey(DeviceConfigCatalog.G535.Id), "an unseen headset has no tray row");

            fixture.Dialogs.Answers.Enqueue(true);
            ViewTestSupport.Field<DeviceAdmission>(window, "admission").Detect(new DeviceCandidate(DeviceConfigCatalog.G535.Id,
                DeviceConfigCatalog.G535.DisplayName, DeviceConfigCatalog.G535.Manufacturer));
            Pump(() => CompanionSettings.Load(fixture.SettingsPath).AddedDevices.Contains(DeviceConfigCatalog.G535.Id));
            fixture.Headset.Script(90, true);
            fixture.Headset.Publish();
            Pump(() => fixture.HeadsetView.Card.IsVisible);
            fixture.Headset.Disconnect();
            Pump(() => AutomationProperties.GetName(VisualButton(window, "device-chip-" + DeviceConfigCatalog.G535.Id)).EndsWith(L.Get("Shell.DeviceOffline"), StringComparison.Ordinal));
            Check(fixture.HeadsetView.Card.IsVisible, "a seen headset keeps its card while offline");

            Navigate(window, 1);
            Button chip = VisualButton(window, "device-chip-" + DeviceConfigCatalog.G535.Id);
            Check(chip.IsVisible, "a seen device keeps its offline chip");
            Check(AutomationProperties.GetName(chip) == L.Get("Shell.DeviceChoice", DeviceConfigCatalog.G535.DisplayName, L.Get("Shell.DeviceOffline")),
                "the offline chip announces its state");
            Click(chip);
            Pump(() => fixture.HeadsetView.SettingsPanel.IsVisible);
            Check(ShowsText(window, L.Get("Shell.HeadsetNotConnected")), "the offline headset settings state is explicit");
            Check(DiagnosticsRows(diagnostics).Any(row => row.Contains(L.Get("Shell.DeviceOffline"), StringComparison.Ordinal)),
                "diagnostics lists the offline headset");
            Check(TrayItems(window).TryGetValue(DeviceConfigCatalog.G535.Id, out NativeMenuItem headsetRow) &&
                headsetRow.Header.Contains(DeviceConfigCatalog.G535.DisplayName, StringComparison.Ordinal), "the tray gains a headset row once seen");
        }

        private static void DeviceDecisions()
        {
            string directory = ViewTestSupport.TempDirectory();
            try
            {
                string path = Path.Combine(directory, "settings.json");
                var settings = new CompanionSettings { AddedDevices = { DeviceConfigCatalog.If603.Id }, DeclinedDevices = { DeviceConfigCatalog.G535.Id } };
                settings.Save(path);
                CompanionSettings loaded = CompanionSettings.Load(path);
                Check(loaded.AddedDevices.SequenceEqual(new[] { DeviceConfigCatalog.If603.Id }), "added devices round trip");
                Check(loaded.DeclinedDevices.SequenceEqual(new[] { DeviceConfigCatalog.G535.Id }), "declined devices round trip");

                var duplicate = new CompanionSettings { AddedDevices = { DeviceConfigCatalog.If603.Id, DeviceConfigCatalog.If603.Id } };
                Check(Throws<InvalidDataException>(() => duplicate.Save(path)) != null, "duplicate ids are rejected");
                var conflicting = new CompanionSettings
                {
                    AddedDevices = { DeviceConfigCatalog.If603.Id },
                    DeclinedDevices = { DeviceConfigCatalog.If603.Id }
                };
                Check(Throws<InvalidDataException>(() => conflicting.Save(path)) != null, "an id cannot be both added and declined");

#if DEVICE_WINDOWS
                using var fixture = new ShellFixture(addHeadset: false, declineHeadset: true);
                var definition = fixture.Model;
                var save = typeof(MainWindow).GetMethod("SaveMappings", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var task = (Task)save.Invoke(fixture.Window, null);
                task.GetAwaiter().GetResult();
                Dispatcher.UIThread.RunJobs();
                var saved = CompanionSettings.Load(fixture.SettingsPath);
                Check(saved.AddedDevices.Contains(definition.Id), "saving profile mappings keeps added devices");
                Check(saved.DeclinedDevices.Contains(DeviceConfigCatalog.G535.Id), "saving profile mappings keeps declined devices");
#endif
            }
            finally { Directory.Delete(directory, true); }
        }

        private static void AddDeviceDialog()
        {
            using (var accept = new ShellFixture(addHeadset: false))
            {
                accept.Dialogs.Answers.Enqueue(true);
                Pump(() => ShowsText(accept.Window, "IF-603"));
                DeviceCandidate candidate = new DeviceCandidate(DeviceConfigCatalog.G535.Id, DeviceConfigCatalog.G535.DisplayName, DeviceConfigCatalog.G535.Manufacturer);
                accept.Admission.Detect(candidate);
                Pump(() => accept.Dialogs.Confirms.Count == 1);
                var confirm = accept.Dialogs.Confirms[0];
                Check(confirm.Title == L.Get("Shell.AddDeviceTitle"), "the add dialog has its own title");
                Check(confirm.Body == L.Get("Shell.AddDeviceBody", candidate.DisplayName), "the add dialog names the device");
                Check(confirm.Accept == L.Get("Shell.AddDevice") && confirm.Cancel == L.Get("Shell.NotNow"), "the add dialog offers add and not-now");
                Pump(() => CompanionSettings.Load(accept.SettingsPath).AddedDevices.Contains(DeviceConfigCatalog.G535.Id));
                Check(!CompanionSettings.Load(accept.SettingsPath).DeclinedDevices.Contains(DeviceConfigCatalog.G535.Id), "accepting clears any decline");
                Pump(() => accept.Headset.Reads > 0);
            }
            using (var decline = new ShellFixture(addHeadset: false))
            {
                decline.Dialogs.Answers.Enqueue(false);
                Pump(() => ShowsText(decline.Window, "IF-603"));
                decline.Admission.Detect(new DeviceCandidate(DeviceConfigCatalog.G535.Id, DeviceConfigCatalog.G535.DisplayName, DeviceConfigCatalog.G535.Manufacturer));
                Pump(() => decline.Dialogs.Confirms.Count == 1);
                Pump(() => CompanionSettings.Load(decline.SettingsPath).DeclinedDevices.Contains(DeviceConfigCatalog.G535.Id));
                Check(decline.Headset.Reads == 0, "a declined device is never read");
                Check(!decline.HeadsetView.Card.IsVisible, "a declined device stays unseen");

                Navigate(decline.Window, 1);
                var rows = ViewTestSupport.Field<StackPanel>(decline.Window, "deviceAccessRows");
                Pump(() => ViewTestSupport.Field<Control>(decline.Window, "deviceAccessCard").IsVisible && rows.Children.Count == 1);
                Check(ShowsText(decline.Window, L.Get("Shell.DeviceAccess")), "the device access card explains the decline");
                Button add = rows.Children.OfType<Grid>().SelectMany(grid => grid.Children).OfType<Button>().Single();
                Click(add);
                Pump(() => CompanionSettings.Load(decline.SettingsPath).AddedDevices.Contains(DeviceConfigCatalog.G535.Id));
                Check(!CompanionSettings.Load(decline.SettingsPath).DeclinedDevices.Contains(DeviceConfigCatalog.G535.Id), "the manual add clears the decline");
                Pump(() => decline.Headset.Reads > 0);
            }
        }

        private static Button NamedButton(Control root, string name) =>
            Visuals<Button>(root).FirstOrDefault(button => AutomationProperties.GetName(button) == name);

        private static void GenericProfiles()
        {
            DescriptorFixtureSession descriptor = TestHosts.Descriptor("acme.keyboard", "Acme Keyboard", "keyboard");
            using var fixture = new ShellFixture(addHeadset: true, connectHeadset: true, descriptor: descriptor);
            var window = fixture.Window;
            Pump(() => ShowsText(window, "IF-603") && ShowsText(window, descriptor.Profile.DisplayName));
            descriptor.Publish(80, false);
            Pump(() => fixture.DescriptorView.Card.IsVisible);
            Check(window.Views.Count == 3, "three profiles render one view each");

            Navigate(window, 1);
            foreach (PeripheralView view in window.Views)
                Check(VisualButton(window, "device-chip-" + view.Profile.Id).IsVisible, "every seen profile owns a chip: " + view.Profile.Id);
            Check(ShowsText(window, L.Get("Shell.CategoryKeyboard")), "the descriptor card states its category");

            Click(VisualButton(window, "device-chip-" + descriptor.Profile.Id));
            Pump(() => fixture.DescriptorView.SettingsPanel.IsVisible);
            Check(!fixture.MouseView.SettingsPanel.IsVisible && !fixture.HeadsetView.SettingsPanel.IsVisible,
                "selecting a descriptor hides the other settings panels");
            var history = ViewTestSupport.Field<BatteryHistoryView>(window, "historyView");
            Check(ViewTestSupport.Field<string>(history, "modelId") == descriptor.Profile.Id, "history follows the selected session");
            Check(DiagnosticsRows(ViewTestSupport.Field<DiagnosticsView>(window, "diagnosticsView"))
                .Any(row => row.Contains("Acme Keyboard", StringComparison.Ordinal)), "diagnostics lists every seen session");
            InputTester tester = ViewTestSupport.Field<InputTester>(window, "tester");
            Check(String.IsNullOrEmpty(ViewTestSupport.Field<string>(tester, "physicalId")),
                "selecting a non-pointer session unbinds the input tester");

            Check(fixture.History.Snapshot().Samples.Any(sample =>
                sample.ModelId == descriptor.Profile.Id && sample.Percent == 80), "descriptor readings enter battery history");

            var tray = TrayItems(window);
            Check(tray.Count == 3 && tray.ContainsKey(descriptor.Profile.Id), "one tray row per seen session");
            Check(tray[descriptor.Profile.Id].Header.Contains("Acme Keyboard", StringComparison.Ordinal), "the tray row names the descriptor");
            var summary = window.TraySummary;
            Check(summary.HasValue && summary.Value.FirstPercent == 89 && summary.Value.SecondPercent == 90,
                "the gauge takes the first two battery sessions in profile order");
            Check(summary.Value.Stage == 1, "the stage badge follows the first seen pointer when a descriptor is selected");
        }

        private static void DescriptorBattery()
        {
            DescriptorFixtureSession descriptor = TestHosts.Descriptor("acme.health", "Acme Health", "other");
            using var fixture = new ShellFixture(addHeadset: false, descriptor: descriptor);
            var window = fixture.Window;
            Pump(() => ShowsText(window, "IF-603"));
            descriptor.Publish(10, false);
            Pump(() => fixture.DescriptorView.Card.IsVisible && fixture.History.Snapshot().Samples.Any(sample =>
                sample.ModelId == descriptor.Profile.Id && sample.Percent == 10));
            var lowNotified = ViewTestSupport.Field<HashSet<string>>(window, "lowNotified");
            Pump(() => lowNotified.Contains(descriptor.Profile.Id));
            descriptor.Publish(90, true);
            Pump(() => !lowNotified.Contains(descriptor.Profile.Id));
            Check(fixture.History.Snapshot().Samples.Count(sample => sample.ModelId == descriptor.Profile.Id) >= 2,
                "descriptor history keeps each observation");
            descriptor.Disconnect();
            Check(fixture.DescriptorView.Card.IsVisible, "a seen descriptor keeps its card while offline");
        }

        private static void DeviceSupportCard()
        {
            DescriptorFixtureSession descriptor = TestHosts.Descriptor("acme.support", "Acme Support", "controller");
            var issues = new[] { new PluginIssue("bad.json", "invalid-json"), new PluginIssue("big.json", "file-too-large") };
            using var fixture = new ShellFixture(addHeadset: false, descriptor: descriptor, issues: issues);
            var window = fixture.Window;
            Pump(() => ShowsText(window, "IF-603"));
            descriptor.Publish(70, false);
            Navigate(window, 1);
            Check(ShowsText(window, L.Get("Shell.DeviceSupport")), "the Device support card is always visible");
            Check(ShowsText(window, fixture.MouseView.Profile.DisplayName) && ShowsText(window, fixture.HeadsetView.Profile.DisplayName),
                "built-in profiles are listed");
            Check(ShowsText(window, "Acme Support") && ShowsText(window, L.Get("Shell.PluginReadOnly")), "accepted descriptors are listed");
            Check(ShowsPart(window, "bad.json") && ShowsPart(window, L.Get("Shell.PluginInvalid")), "a rejected file keeps its name and reason");
            Check(ShowsPart(window, "big.json") && ShowsPart(window, L.Get("Shell.PluginErrorTooLarge")), "oversized descriptors state the limit");
            Check(NamedButton(window, L.Get("Shell.OpenDevicesFolder")) != null, "the devices folder action is available");
        }

        private static void SupportReportDevices()
        {
            DescriptorFixtureSession descriptor = TestHosts.Descriptor("acme.report", "Acme Report", "keyboard");
            using var fixture = new ShellFixture(addHeadset: true, connectHeadset: true, descriptor: descriptor);
            var window = fixture.Window;
            Pump(() => ShowsText(window, "IF-603"));
            descriptor.Publish(66, false);
            Pump(() => fixture.DescriptorView.Card.IsVisible);
            var method = typeof(MainWindow).GetMethod("CreateSupportJson", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            string json = (string)method.Invoke(window, null);
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            string[] ids = root.GetProperty("Devices").EnumerateArray().Select(device => device.GetProperty("Id").GetString()).ToArray();
            Check(ids.Contains(fixture.Model.Id) && ids.Contains(DeviceConfigCatalog.G535.Id) && ids.Contains(descriptor.Profile.Id),
                "the support report lists every seen device");
            Check(root.GetProperty("Devices").EnumerateArray().Any(device =>
                device.GetProperty("Id").GetString() == descriptor.Profile.Id &&
                device.GetProperty("Category").GetString() == "Keyboard" &&
                device.GetProperty("BatteryPercent").GetInt32() == 66), "descriptor rows carry category and battery");
            Check(root.GetProperty("Exclusions").GetString().Contains("Descriptor", StringComparison.Ordinal),
                "the exclusions text covers descriptor contents");
            Check(!json.Contains("00A1010000000000", StringComparison.Ordinal), "raw descriptor queries never reach the report");
        }

        private static void SeenFromHistory()
        {
            // Stored history makes a profile seen before any session event, so
            // startup selection runs against an already-created history view.
            using var fixture = new ShellFixture(seedHistory: true);
            Pump(() => fixture.MouseView.Card.IsVisible);
            Check(ViewTestSupport.Field<string>(fixture.Window, "selectedSessionId") == fixture.Model.Id,
                "startup selects the profile that already has history");
            Check(fixture.History.Snapshot().Samples.Any(sample => sample.ModelId == fixture.Model.Id && sample.Percent == 80),
                "seeded history survives startup");
        }

        private static void TrayStatus()
        {
            string app = AppIdentity.Name;
            string mouseLine = L.Get("Shell.TrayDeviceBattery", DeviceConfigCatalog.If603.DisplayName, L.Get("Shell.Percent", 89));
            string headsetLine = L.Get("Shell.TrayDeviceCharging", DeviceConfigCatalog.G535.DisplayName, L.Get("Shell.Percent", 90));
            Check(MainWindow.TrayStatusText(app, new[] { mouseLine, headsetLine }) == L.Get("Shell.TrayStatus", app, mouseLine + " | " + headsetLine),
                "both device lines join into one tooltip");
            string offline = L.Get("Shell.TrayDeviceOffline", DeviceConfigCatalog.If603.DisplayName);
            Check(MainWindow.TrayStatusText(app, new[] { offline, headsetLine }) == L.Get("Shell.TrayStatus", app, offline + " | " + headsetLine),
                "an offline device keeps its explicit line");
            Check(MainWindow.TrayStatusText(app, new[] { "", headsetLine }) == L.Get("Shell.TrayStatus", app, headsetLine), "an unseen device contributes no line");
            Check(MainWindow.TrayStatusText(app, Array.Empty<string>()) == L.Get("Shell.TrayConnecting", app), "no seen device reports connecting");
        }

        private static IEnumerable<string> DiagnosticsRows(DiagnosticsView view) =>
            ViewTestSupport.Field<StackPanel>(view, "deviceRows").Children.OfType<TextBlock>().Select(block => block.Text);

        private static Dictionary<string, NativeMenuItem> TrayItems(MainWindow window) =>
            ViewTestSupport.Field<Dictionary<string, NativeMenuItem>>(window, "trayDeviceItems");

        private static T Throws<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T error) { return error; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }

        private sealed class FixedClock
        {
            // Inside the view's one-day window: the history view reads the wall clock.
            internal DateTime Value = DateTime.UtcNow.AddMinutes(-3);
            internal DateTime Now() => Value;
            internal void Advance(int seconds) { Value = Value.AddSeconds(seconds); }
            internal BatteryReading Reading(int percent, bool charging) =>
                new BatteryReading { ModelId = DeviceConfigCatalog.If603.Id, Percent = percent, Charging = charging, IsNotification = false, ObservedAt = Value };
        }

        private sealed class ManualClock : IDisposable
        {
            internal long Now;
            private readonly BlockingCollection<int> waits = new BlockingCollection<int>();
            internal void Wait(object gate, int milliseconds) { waits.Add(milliseconds); Monitor.Wait(gate); }
            internal int NextWait() => waits.TryTake(out int milliseconds, TimeSpan.FromSeconds(10))
                ? milliseconds : throw new TimeoutException("monitor did not schedule a retry");
            public void Dispose() => waits.Dispose();
        }

        private sealed class TestDefinition : PeripheralDefinition
        {
            private readonly PeripheralTransportIdentity identity = new(PointerTransport.UsbCable, 1, 2, 2, 0xff01, 0x10, 0, 64, 64, 0);
            public override string Id => "device-ui-mouse";
            public override string DisplayName => "IF-603";
            public override string Manufacturer => "Tests";
        public override PeripheralCategory Category => PeripheralCategory.Pointer;
        public override bool IsPlugin => false;
        public override bool UseCategoryGlyph => false;
            public override PeripheralCapabilities Capabilities => PeripheralCapabilities.Battery | PeripheralCapabilities.Dpi |
                PeripheralCapabilities.Polling | PeripheralCapabilities.Settings | PeripheralCapabilities.InputTester;
            public override PeripheralSettings Settings { get; } = new(100, 8000, 100, 6, 125, 250, 500, 1000);
            public override IReadOnlyList<PeripheralTransportIdentity> SupportedTransports => new[] { identity };
            public override bool SupportsDpiNotifications(PointerTransport transport) => true;
            public override bool SupportsSettingsWrites(PointerTransport transport, string firmware) => true;
            internal override bool TryMatch(HidEndpoint endpoint, out PeripheralTransportIdentity match) { match = identity; return endpoint.VendorId == 1 && endpoint.ProductId == 2; }
            internal override bool TryMatchInput(PeripheralInputIdentity input, out PointerTransport transport) { transport = PointerTransport.Unknown; return false; }
            internal override PeripheralCandidate SelectDevice(IReadOnlyList<PeripheralCandidate> candidates) => candidates[0];
            internal override void ValidateRequested(PointerSnapshot snapshot, int[] dpi, int stage, int polling) { }
            internal override IPeripheralDriver Open(PeripheralCandidate candidate, IHidReportTransport transport) => ((TestTransport)transport).Driver;
        }

        private sealed class CountedBackend : IHidBackend
        {
            internal readonly Queue<TestDriver> Pending = new Queue<TestDriver>();
            private int opens;
            internal int Opens => Volatile.Read(ref opens);
            public IReadOnlyList<HidEndpoint> Enumerate() => Pending.Count == 0 ? Array.Empty<HidEndpoint>() : new[] { Pending.Peek().Endpoint };
            public IHidReportTransport Open(HidEndpoint endpoint)
            {
                Check(Pending.Count != 0 && Pending.Peek().Endpoint == endpoint, "opened endpoint differs from discovery");
                TestDriver driver = Pending.Dequeue();
                Interlocked.Increment(ref opens);
                return new TestTransport(driver);
            }
        }

        private sealed class TestTransport : IHidReportTransport
        {
            internal readonly TestDriver Driver;
            internal TestTransport(TestDriver driver) { Driver = driver; }
            public HidEndpoint Endpoint => Driver.Endpoint;
            public object SessionIdentity => Driver.Session;
            public bool RequiresContinuousSessionForWrites => false;
            public bool TryReadPayload(Span<byte> destination, int timeoutMilliseconds) => throw new InvalidOperationException("fixture has no native I/O");
            public void WritePayload(ReadOnlySpan<byte> payload, int timeoutMilliseconds) => throw new InvalidOperationException("fixture has no native I/O");
            public void Dispose() { }
        }

        private sealed class TestDriver : IPeripheralDriver
        {
            internal readonly HidEndpoint Endpoint = new("device-ui", "device-ui-physical", HidBus.Usb, 1, 2, 0, 2, 0xff01, 0x10, 0, 64, 64, 0);
            internal readonly object Session = new object();
            internal Func<TestDriver, PointerSnapshot> Snapshot;
            internal TestDriver(TestDefinition model) { Model = model; Snapshot = driver => driver.Fresh(); }
            public PeripheralDefinition Model { get; }
            public PointerTransport Transport => PointerTransport.UsbCable;
            public bool IsConnected => true;
            public DeviceConnectionState Connection { get; } = new DeviceConnectionState();
            public BatteryState Battery => Connection.Battery;
            public StageNotificationOrder Notifications { get; } = new StageNotificationOrder();
            public event Action<int> StageChanged { add { } remove { } }
            public event Action<BatteryReading> BatteryChanged { add { } remove { } }
            public event Action<ConnectionReading> ConnectionChanged;
            public void AttachDiagnostics(IDiagnosticSink sink) { }
            public PointerSnapshot ReadSnapshot()
            {
                if (Connection.Observe(PointerConnectionState.PointerOnline))
                    ConnectionChanged?.Invoke(new ConnectionReading { State = PointerConnectionState.PointerOnline, Transport = Transport, ModelId = Model.Id });
                Connection.EstablishSnapshot(Connection.Generation);
                Battery.Observe(89, false, true, Model.Id);
                return Snapshot(this);
            }
            internal PointerSnapshot Fresh() => new PointerSnapshot
            {
                Model = Model, DevicePath = Endpoint.NativePath, PhysicalId = Endpoint.PhysicalId,
                SessionIdentity = Session, Firmware = "fixture", Transport = Transport,
                RawSettings = new byte[] { 1 }, Dpi = new[] { 800, 1200, 1600, 2400, 4000, 8000 },
                ConnectionIdentity = Connection, ConnectionGeneration = Connection.Generation,
                ActiveStage = 1, PollingCode = 1, BatteryPercent = 89, ObservedAt = DateTime.UtcNow,
                NotificationRevision = Notifications.Revision
            };
            public PointerSnapshot Apply(PointerSnapshot expected, int[] dpi, int activeStage, int pollingCode) => Fresh();
            public bool ReadNotification(int timeoutMilliseconds) { Thread.Sleep(5); return false; }
            public void Dispose() { }
        }

        private sealed class HeadsetBackend : IHidBackend
        {
            internal readonly HidEndpoint Endpoint = new("device-ui-g535", "device-ui-g535-container", HidBus.Usb, 0x046d, 0x0ac4, 0x900,
                3, 0xff43, 0x0202, 0x11, 19, 19, 0);
            private int opens, writes;
            internal int Opens => Volatile.Read(ref opens);
            internal int Writes => Volatile.Read(ref writes);
            public IReadOnlyList<HidEndpoint> Enumerate() => new[] { Endpoint };
            public IHidReportTransport Open(HidEndpoint endpoint)
            {
                Interlocked.Increment(ref opens);
                return new HeadsetTransport(this);
            }
            internal sealed class HeadsetTransport : IHidReportTransport
            {
                private readonly HeadsetBackend owner;
                private readonly byte[] reply = new byte[19];
                internal HeadsetTransport(HeadsetBackend owner)
                {
                    this.owner = owner;
                    reply[0] = 0xff; reply[1] = 0x05; reply[2] = 0x0d;
                    reply[3] = 0x0f; reply[4] = 0xe5; reply[5] = 0x03; // 4069 mV, charging
                }
                public HidEndpoint Endpoint => owner.Endpoint;
                public object SessionIdentity { get; } = new object();
                public bool RequiresContinuousSessionForWrites => false;
                public bool TryReadPayload(Span<byte> destination, int timeoutMilliseconds) { reply.AsSpan().CopyTo(destination); return true; }
                public void WritePayload(ReadOnlySpan<byte> payload, int timeoutMilliseconds) => Interlocked.Increment(ref owner.writes);
                public void Dispose() { }
            }
        }

        private sealed class FakeHeadset : IHeadsetMonitor
        {
            private DeviceAdmission admission;
            private bool connected;
            private int percent = -1;
            private bool charging;
            private event Action<HeadsetReading> Reading;
            private event Action<HeadsetConnection> Connection;
            internal int Reads, Applies;

            event Action<HeadsetReading> IHeadsetMonitor.ReadingReceived { add { Reading += value; } remove { Reading -= value; } }
            event Action<HeadsetConnection> IHeadsetMonitor.ConnectionChanged { add { Connection += value; } remove { Connection -= value; } }
            void IHeadsetMonitor.AttachDiagnostics(IDiagnosticSink sink) { }
            void IHeadsetMonitor.Configure(bool live, int reconciliationSeconds) { }
            Task IHeadsetMonitor.StopAsync() => Task.CompletedTask;
            Task IHeadsetMonitor.ApplyAsync(int micPassthrough, int autoOffMinutes) { Applies++; return Task.CompletedTask; }

            void IHeadsetMonitor.SetAdmission(DeviceAdmission value)
            {
                admission = value;
                if (value != null) value.Changed += TryRead;
            }

            void IHeadsetMonitor.Start()
            {
                if (connected) Publish();
            }

            // Only an admitted device is read; the accept event is the wake-up.
            private void TryRead()
            {
                if (admission == null || !admission.IsAccepted(DeviceConfigCatalog.G535.Id)) return;
                Reads++;
                if (connected) Publish();
            }

            internal void Script(int value, bool isCharging)
            {
                connected = true;
                percent = value;
                charging = isCharging;
            }

            internal void Publish()
            {
                Connection?.Invoke(new HeadsetConnection { ModelId = DeviceConfigCatalog.G535.Id, Connected = true, ObservedAt = DateTime.UtcNow });
                Reading?.Invoke(new HeadsetReading
                {
                    ModelId = DeviceConfigCatalog.G535.Id, Percent = percent, Charging = charging,
                    Millivolts = 4069, ObservedAt = DateTime.UtcNow
                });
            }

            internal void Disconnect()
            {
                connected = false;
                percent = -1;
                Connection?.Invoke(new HeadsetConnection { ModelId = DeviceConfigCatalog.G535.Id, Connected = false, ObservedAt = DateTime.UtcNow });
            }
        }

        private sealed class DialogLog : ViewDialogs
        {
            internal readonly List<(string Title, string Body, string Accept, string Cancel)> Confirms = new();
            internal readonly Queue<bool> Answers = new();
            internal readonly List<string> Messages = new();
            internal override Task<bool> Confirm(Window owner, string title, string message, string accept = null, string cancel = null)
            {
                Confirms.Add((title, message, accept, cancel));
                return Task.FromResult(Answers.Count == 0 || Answers.Dequeue());
            }
            internal override Task Message(Window owner, string title, string message) { Messages.Add(title); return Task.CompletedTask; }
        }

        private sealed class StartupBoundary : IStartupRegistration
        {
            public bool Enabled { get; private set; }
            public void SetEnabled(bool value) => Enabled = value;
        }

        private sealed class SilentSource : IMouseObservationSource
        {
            public event Action<MouseObservation> Observed { add { } remove { } }
            public event Action<MouseObservationStatus> StatusChanged { add { } remove { } }
            public bool IsRunning => false;
            public bool TryStart(string id, out MouseObservationStatus status) { status = MouseObservationStatus.MissingDevice; return false; }
            public bool TryStop(out MouseObservationStatus status) { status = MouseObservationStatus.Stopped; return true; }
            public void ResetBoundary() { }
            public void Dispose() { }
        }

        private sealed class ShellFixture : IDisposable
        {
            private readonly string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "device-companion-device-ui-" + Guid.NewGuid().ToString("N"));
            private readonly PointerMonitor monitor;
            private bool stopped;
            internal readonly TestDefinition Model = new TestDefinition();
            internal readonly CountedBackend MouseBackend = new CountedBackend();
            internal readonly FakeHeadset Headset = new FakeHeadset();
            internal readonly DialogLog Dialogs = new DialogLog();
            internal readonly MainWindow Window;
            internal readonly string SettingsPath;
            internal readonly BatteryHistoryStore History;
            internal readonly DescriptorFixtureSession Descriptor;
            internal readonly IReadOnlyList<PluginIssue> Issues;
            internal DeviceAdmission Admission => ViewTestSupport.Field<DeviceAdmission>(Window, "admission");
            internal PeripheralView MouseView => Window.Views.Single(view => view.Profile.Id == Model.Id);
            internal PeripheralView HeadsetView => Window.Views.Single(view => view.Profile.Id == DeviceConfigCatalog.G535.Id);

            internal ShellFixture(bool addMouse = true, bool addHeadset = false, bool connectHeadset = false,
                int headsetPercent = 90, bool headsetCharging = true, bool declineHeadset = false,
                DescriptorFixtureSession descriptor = null, PluginIssue[] issues = null, bool seedHistory = false)
            {
                Directory.CreateDirectory(root);
                SettingsPath = System.IO.Path.Combine(root, "settings.json");
                var settings = new CompanionSettings { LiveUpdates = true };
                if (addMouse) settings.AddedDevices.Add(Model.Id);
                if (addHeadset) settings.AddedDevices.Add(DeviceConfigCatalog.G535.Id);
                if (declineHeadset) settings.DeclinedDevices.Add(DeviceConfigCatalog.G535.Id);
                Descriptor = descriptor;
                if (descriptor != null) settings.AddedDevices.Add(descriptor.Profile.Id);
                Issues = issues ?? Array.Empty<PluginIssue>();
                settings.Save(SettingsPath);
                MouseBackend.Pending.Enqueue(new TestDriver(Model));
                monitor = new PointerMonitor(new PeripheralRegistry(MouseBackend, Model));
                if (connectHeadset) Headset.Script(headsetPercent, headsetCharging);
                if (seedHistory)
                {
                    using (var seeded = new BatteryHistoryStore(root))
                    {
                        seeded.Observe(new BatteryReading { ModelId = Model.Id, Percent = 80, Charging = false, ObservedAt = DateTime.UtcNow });
                        seeded.Flush();
                    }
                }
                History = new BatteryHistoryStore(root);
                Window = new MainWindow(settings, false, TestHosts.Create(Model, monitor, Headset,
                    descriptor == null ? null : new IPeripheralSession[] { descriptor }, Issues), History,
                    new InputTester(new SilentSource(), () => 0), null, false,
                    () => { stopped = true; Window.Close(); }, SettingsPath, new StartupBoundary(), Dialogs);
                Window.Show();
            }

            internal PeripheralView DescriptorView => Descriptor == null ? null : Window.Views.Single(view => view.Profile.Id == Descriptor.Profile.Id);

            public void Dispose()
            {
                try { Window.Close(); Pump(() => stopped); }
                finally
                {
                    try { Directory.Delete(root, true); } catch (IOException) { }
                }
            }
        }
    }
}
