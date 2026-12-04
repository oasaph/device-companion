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
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DeviceCompanion
{
    internal static class ShellBehaviorTests
    {
        internal static void Run()
        {
            ObservationLifecycleTests.EnsureHeadless();
            TestCases.Run("shell.telemetry-stale-apply-and-recovery", Hardware);
            TestCases.Run("shell.bluetooth-input-only", BluetoothInput);
            TestCases.Run("shell.preferences-persistence-errors", Preferences);
            TestCases.Run("shell.dialog-cancel-and-accept", Dialogs);
            TestCases.Run("shell.about-page", AboutPage);
        }
        internal static void Pump(Func<bool> condition)
        {
            var deadline = Stopwatch.StartNew();
            while (!condition())
            {
                Dispatcher.UIThread.RunJobs();
                if (deadline.ElapsedMilliseconds > 10000) throw new TimeoutException("Headless UI condition not reached");
                Thread.Yield();
            }
            Dispatcher.UIThread.RunJobs();
        }
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
        private static IEnumerable<T> Controls<T>(Control root) where T : Control => root.GetLogicalDescendants().OfType<T>();
        private static T Named<T>(Control root, string name) where T : Control => Controls<T>(root).Single(c => AutomationProperties.GetName(c) == name);
        private static Button Button(Control root, string key) => Controls<Button>(root).First(button => AutomationProperties.GetName(button) == L.Get(key));
        private static void Click(Button button) { Check(button.IsEnabled, "Action unexpectedly disabled: " + AutomationProperties.GetName(button)); button.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
        private static bool HasText(Control root, string value) => Controls<TextBlock>(root).Any(t => t.Text == value);
        private static void Navigate(Window window, int page)
        {
            var button = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "nav-" + page);
            Click(button);
        }
        private static void AboutPage()
        {
            using var fixture = new Fixture();
            var w = fixture.Window;
            Navigate(w, 7);
            var nav = w.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "nav-7");
            Check(AutomationProperties.GetName(nav) == L.Get("Shell.About"), "About entry is labelled");
            Check(AppInfo.Commit.Length != 0 && AppInfo.Runtime.Length != 0, "test host carries build metadata");
            Check(HasText(w, L.Get("Shell.AboutVersion", AppInfo.Version)), "About shows the assembly version");
            Check(HasText(w, L.Get("Shell.AboutBuild", AppInfo.Commit + " · " + AppInfo.Runtime)), "About shows commit and runtime");
            Check(HasText(w, AppInfo.IssuesUrl) && HasText(w, AppInfo.ContactEmail), "About shows both contact addresses");
            Check(Named<Button>(w, L.Get("Shell.AboutProject")) != null && Named<Button>(w, L.Get("Shell.AboutEmail")) != null, "About exposes both contact actions");
        }
        private static void Hardware()
        {
            using var fixture = new Fixture();
            var w = fixture.Window; var d = fixture.Device;
            Pump(() => HasText(w, L.Get("Shell.Percent", 75)));
            Check(HasText(w, L.Get("Shell.Dpi", 800)), "Snapshot populates actual dashboard DPI");
            Navigate(w, 1);
            var stage = Named<NumericUpDown>(w, L.Get("Shell.ActiveStage"));
            var risk = Named<CheckBox>(w, L.Get("Shell.AcceptRisk"));
            var apply = Button(w, "Shell.Apply");
            stage.Value = 2;
            Check(!apply.IsEnabled, "Unacknowledged hardware edits cannot apply");
            risk.IsChecked = true; Check(apply.IsEnabled, "Fresh acknowledged edit can apply");
            fixture.Dialogs.Accept = false; Click(apply);
            Check(d.ApplyCount == 0 && apply.IsEnabled, "Cancel preserves edits without applying");
            fixture.Dialogs.Accept = true; Click(apply);
            Pump(() => fixture.Dialogs.Messages.Contains(L.Get("Shell.WriteVerified")));
            Check(d.ApplyCount == 1 && d.Stage == 2 && !apply.IsEnabled, "Verified write reloads editor, without repeated apply");
            stage.Value = 3;
            d.Notify(() => { d.Stage = 4; d.Notifications.Observe(4); d.StageChangedEvent(4); });
            Pump(() => !apply.IsEnabled);
            Check(stage.Value == 3, "Physical stage event preserves unsaved editor");
            fixture.Dialogs.Accept = false; Click(Button(w, "Shell.Reload"));
            Check(stage.Value == 3, "Cancelled reload preserves unsaved edit");
            fixture.Dialogs.Accept = true; Click(Button(w, "Shell.Reload"));
            Pump(() => stage.Value == 4 && Button(w, "Shell.Reload").IsEnabled);
            stage.Value = 2;
            fixture.Dialogs.Pending = new TaskCompletionSource<bool>();
            Click(apply);
            d.Notify(() => d.ConnectionEvent(PointerConnectionState.PointerOffline));
            Pump(() => HasText(w, L.Get("Shell.NeedFresh")));
            fixture.Dialogs.Pending.SetResult(true);
            Pump(() => fixture.Dialogs.Messages.Contains(L.Get("Shell.SettingsChanged")));
            Check(d.ApplyCount == 1, "Device change during confirmation prevents output");
            fixture.Dialogs.Pending = null;
            Click(Button(w, "Shell.Reload"));
            Pump(() => stage.Value == 4 && Button(w, "Shell.Reload").IsEnabled);
            stage.Value = 2; d.FailApply = true; Click(apply);
            Pump(() => fixture.Dialogs.Messages.Contains(L.Get("Shell.WriteUnconfirmed")));
            Check(!apply.IsEnabled && d.ApplyCount == 2, "Uncertain write clears authorization and never retries");
            d.FailApply = false;
            Navigate(w, 0); Click(Button(w, "Shell.Refresh"));
            Pump(() => HasText(w, L.Get("Shell.Percent", 75)));
            d.Notify(() => d.BatteryEvent(10, false));
            Pump(() => HasText(w, L.Get("Shell.BatteryLowBody", 10)));
            d.Notify(() => d.BatteryEvent(90, true));
            Pump(() => HasText(w, L.Get("Shell.Percent", 90)));
            Check(!Controls<TextBlock>(w).Any(t => t.IsVisible && t.Text == L.Get("Shell.BatteryLowBody", 10)), "Charging clears low battery indication");
            w.WindowState = WindowState.Minimized; w.ActivateExisting();
            Check(w.IsVisible && w.WindowState == WindowState.Normal, "Activation restores minimized application");
        }
        private static void BluetoothInput()
        {
            using var fixture = new BluetoothFixture();
            var window = fixture.Window;
            Pump(() => HasText(window, L.Get("Shell.BluetoothOnline")));
            Check(HasText(window, L.Get("Shell.BluetoothInputOnly")), "Bluetooth status explains input-only mode");
            Check(!Controls<TextBlock>(window).Any(t => t.Text == L.Get("Shell.Battery") && t.IsEffectivelyVisible), "Bluetooth hides battery metric");
            Check(!Named<Button>(window, L.Get("Shell.Customize")).IsEnabled, "Bluetooth disables hardware customization");
            Navigate(window, 1);
            Check(!Named<NumericUpDown>(window, L.Get("Shell.ActiveStage")).IsEnabled, "Bluetooth disables settings fields");
            Check(!Named<Button>(window, L.Get("Shell.Reload")).IsEnabled, "Bluetooth disables hardware reload");
            Check(HasText(window, L.Get("Shell.BluetoothNoSettings")), "Bluetooth settings page explains the missing control channel");
            Navigate(window, 4);
            Check(HasText(window, L.Get("Views.Tester.DpiUnavailableBluetooth")), "Bluetooth tester explains the missing vendor telemetry");
        }
        private static void Preferences()
        {
            using var f = new Fixture(); var w = f.Window;
            try
            {
                Pump(() => HasText(w, L.Get("Shell.Percent", 75)));
                Navigate(w, 6);
                var theme = Controls<ComboBox>(w).Single(c => AutomationProperties.GetAutomationId(c) == "preferences-theme");
                Check(theme.SelectedIndex == 0, "Theme defaults to System");
                theme.SelectedIndex = 2;
                Check(CompanionSettings.Load(f.Path).Theme == "dark", "Theme selection persists through GUI handler");
                Pump(() => Ui.IsDark);
                Check(HasText(w, L.Get("Shell.ThemeSaved")), "Theme change reports success");
                var language = Controls<ComboBox>(w).Single(c => AutomationProperties.GetAutomationId(c) == "preferences-language");
                language.SelectedIndex = 2;
                Check(CompanionSettings.Load(f.Path).Language == "pt-BR", "Language selection persists through GUI handler");
                var threshold = Named<NumericUpDown>(w, L.Get("Shell.BatteryThreshold")); threshold.Value = 27;
                Click(Button(w, "Shell.SaveThreshold"));
                var live = Named<CheckBox>(w, L.Get("Shell.LiveUpdates")); live.IsChecked = false;
                var interval = Named<NumericUpDown>(w, L.Get("Shell.RefreshInterval")); interval.Value = 45;
                Click(Button(w, "Shell.SaveInterval"));
                var saved = CompanionSettings.Load(f.Path);
                Check(saved.LowBatteryThreshold == 27 && !saved.LiveUpdates && saved.ReconciliationSeconds == 45 && saved.Profiles[1].SideBack == MouseAction.Copy,
                    "GUI preference saves retain profiles and update requested values");
                var startup = Named<CheckBox>(w, L.Get(PlatformServices.Current.CloseToTray ? "Shell.StartWithApp" : "Desktop.LinuxStartWithSession", AppIdentity.Name));
                startup.IsChecked = true; Check(f.Startup.Enabled, "Startup option calls registration");
                f.Startup.Fail = true; startup.IsChecked = false;
                Check(startup.IsChecked == true && f.Startup.Enabled, "Startup failure rolls back checkbox");
                File.WriteAllText(f.Path, "broken");
                language.SelectedIndex = 1;
                Check(language.SelectedIndex == 2 && File.ReadAllText(f.Path) == "broken", "Language failure preserves file and prior selection");
                theme.SelectedIndex = 1;
                Check(theme.SelectedIndex == 2 && f.Dialogs.Messages.Contains(L.Get("Shell.ThemeError")) && Ui.IsDark,
                    "Theme failure preserves file and prior selection");
                Click(Button(w, "Shell.SaveThreshold")); live.IsChecked = true;
                Check(live.IsChecked == false && f.Dialogs.Messages.Contains(L.Get("Shell.AlertError")) && f.Dialogs.Messages.Contains(L.Get("Shell.LiveError")), "Failed saves restore live UI and report errors");
            }
            finally { Ui.ApplyTheme("system"); }
        }
        private static void Dialogs()
        {
            var owner = new Window { Width = 640, Height = 480 }; owner.Show();
            try
            {
                var cancel = Ui.Confirm(owner, "Confirm test", "Keep original", "Commit");
                var dialog = owner.OwnedWindows.Single();
                Click(Named<Button>(dialog, L.Get("Shell.Cancel"))); Pump(() => cancel.IsCompleted);
                Check(!cancel.Result, "Cancel yields false");
                var accept = Ui.Confirm(owner, "Confirm test", "Change", "Commit");
                Click(Named<Button>(owner.OwnedWindows.Single(), "Commit")); Pump(() => accept.IsCompleted);
                Check(accept.Result, "Accept yields true");
                var message = Ui.Message(owner, "Message", "Details");
                var notice = owner.OwnedWindows.Single();
                Check(HasText(notice, "Details"), "Message displays supplied details");
                Click(Named<Button>(notice, L.Get("Shell.Close"))); Pump(() => message.IsCompleted);
                Check(!owner.OwnedWindows.Any(), "Closing message removes owned dialog");
            }
            finally { foreach (var child in owner.OwnedWindows.ToArray()) child.Close(); owner.Close(); }
        }
        private sealed class DialogBoundary : ViewDialogs
        {
            internal bool Accept = true;
            internal TaskCompletionSource<bool> Pending;
            internal readonly List<string> Messages = new();
            internal override Task<bool> Confirm(Window owner, string title, string message, string accept = null, string cancel = null) => Pending?.Task ?? Task.FromResult(Accept);
            internal override Task Message(Window owner, string title, string message) { Messages.Add(title); return Task.CompletedTask; }
        }
        private sealed class StartupBoundary : IStartupRegistration
        {
            public bool Enabled { get; private set; }
            internal bool Fail;
            public void SetEnabled(bool value) { if (Fail) throw new IOException("fixture startup denied"); Enabled = value; }
        }
        private sealed class Fixture : IDisposable
        {
            private readonly string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "device-companion-shell-" + Guid.NewGuid().ToString("N"));
            internal string Path => System.IO.Path.Combine(root, "settings.json");
            internal readonly Driver Device;
            internal readonly MainWindow Window;
            internal readonly DialogBoundary Dialogs = new();
            internal readonly StartupBoundary Startup = new();
            private readonly PointerMonitor monitor;
            private bool stopped;
            internal Fixture()
            {
                Directory.CreateDirectory(root);
                var settings = new CompanionSettings { LiveUpdates = true };
                settings.AddedDevices.Add("shell-fixture");
                settings.Profiles.Add(new AppProfile { Executable = "fixture.exe", SideBack = MouseAction.Copy }); settings.Save(Path);
                var model = new Definition(); Device = new Driver(model); model.Device = Device;
                monitor = new PointerMonitor(new PeripheralRegistry(new Backend(Device), model));
                Window = new MainWindow(settings, false, TestHosts.Create(model, monitor), new BatteryHistoryStore(root), new InputTester(new Source(), () => 0), null,
                    false, () => { stopped = true; Window.Close(); }, Path, Startup, Dialogs);
                Window.Show();
            }
            public void Dispose()
            {
                Dialogs.Pending?.TrySetResult(false);
                Window.Close(); Pump(() => stopped);
                Device.Wake.Dispose();
                Directory.Delete(root, true);
            }
        }
        private sealed class BluetoothFixture : IDisposable
        {
            private readonly string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "device-companion-bt-" + Guid.NewGuid().ToString("N"));
            private readonly PointerMonitor monitor;
            private bool stopped;
            internal readonly MainWindow Window;
            internal BluetoothFixture()
            {
                Directory.CreateDirectory(root);
                var settings = new CompanionSettings { LiveUpdates = true };
                settings.AddedDevices.Add(DeviceConfigCatalog.If603.Id);
                settings.Save(System.IO.Path.Combine(root, "settings.json"));
                monitor = new PointerMonitor(new PeripheralRegistry(new BluetoothBackend(), DeviceConfigCatalog.If603));
                Window = new MainWindow(settings, false, TestHosts.Create(DeviceConfigCatalog.If603, monitor), new BatteryHistoryStore(root), new InputTester(new Source(), () => 0), null,
                    false, () => { stopped = true; Window.Close(); }, System.IO.Path.Combine(root, "settings.json"), new StartupBoundary(), new DialogBoundary());
                Window.Show();
            }
            public void Dispose()
            {
                Window.Close(); Pump(() => stopped);
                Directory.Delete(root, true);
            }
        }
        private sealed class BluetoothBackend : IHidBackend, IBluetoothInputDiscovery
        {
            private const string Physical = "bluetooth-container";
            public IReadOnlyList<HidEndpoint> Enumerate() => Array.Empty<HidEndpoint>();
            public IHidReportTransport Open(HidEndpoint endpoint) => throw new InvalidOperationException("Bluetooth input has no control transport");
            public IReadOnlyList<PeripheralInputIdentity> EnumerateBluetoothInputs() => new[] {
                new PeripheralInputIdentity("bluetooth-hid", Physical, HidBus.Bluetooth,
                    DeviceConfigCatalog.BluetoothInput.VendorId, DeviceConfigCatalog.BluetoothInput.ProductId, -1,
                    true, true, true, true, true, true)
            };
        }
        private sealed class Source : IMouseObservationSource
        {
            public event Action<MouseObservation> Observed { add { } remove { } }
            public event Action<MouseObservationStatus> StatusChanged { add { } remove { } }
            public bool IsRunning => false;
            public bool TryStart(string id, out MouseObservationStatus status) { status = MouseObservationStatus.MissingDevice; return false; }
            public bool TryStop(out MouseObservationStatus status) { status = MouseObservationStatus.Stopped; return true; }
            public void ResetBoundary() { }
            public void Dispose() { }
        }
        private sealed class Backend(Driver driver) : IHidBackend
        {
            public IReadOnlyList<HidEndpoint> Enumerate() => new[] { driver.Endpoint };
            public IHidReportTransport Open(HidEndpoint endpoint) => new Transport(driver);
        }
        private sealed class Transport(Driver driver) : IHidReportTransport
        {
            public HidEndpoint Endpoint => driver.Endpoint;
            public object SessionIdentity => driver.Session;
            public bool RequiresContinuousSessionForWrites => false;
            public bool TryReadPayload(Span<byte> destination, int timeoutMilliseconds) => throw new Exception("No raw fixture traffic");
            public void WritePayload(ReadOnlySpan<byte> payload, int timeoutMilliseconds) => throw new Exception("No raw fixture traffic");
            public void Dispose() { }
        }
        private sealed class Definition : PeripheralDefinition
        {
            internal Driver Device;
            private readonly PeripheralTransportIdentity identity = new(PointerTransport.UsbCable, 1, 2, 2, 0xff01, 0x10, 0, 64, 64, 0);
            public override string Id => "shell-fixture";
            public override string DisplayName => "Shell fixture";
            public override string Manufacturer => "Tests";
        public override PeripheralCategory Category => PeripheralCategory.Pointer;
        public override bool IsPlugin => false;
        public override bool UseCategoryGlyph => false;
            public override PeripheralCapabilities Capabilities => PeripheralCapabilities.Battery | PeripheralCapabilities.Dpi | PeripheralCapabilities.Polling | PeripheralCapabilities.Settings | PeripheralCapabilities.InputTester;
            public override PeripheralSettings Settings { get; } = new(200, 8000, 100, 6, 125, 250, 500, 1000);
            public override IReadOnlyList<PeripheralTransportIdentity> SupportedTransports => new[] { identity };
            public override bool SupportsDpiNotifications(PointerTransport transport) => true;
            public override bool SupportsSettingsWrites(PointerTransport transport, string firmware) => firmware == "fixture";
            internal override bool TryMatch(HidEndpoint endpoint, out PeripheralTransportIdentity match) { match = identity; return endpoint.VendorId == 1; }
            internal override bool TryMatchInput(PeripheralInputIdentity input, out PointerTransport transport) { transport = PointerTransport.Unknown; return false; }
            internal override PeripheralCandidate SelectDevice(IReadOnlyList<PeripheralCandidate> candidates) => candidates.Single();
            internal override void ValidateRequested(PointerSnapshot snapshot, int[] dpi, int stage, int polling) { if (dpi.Length != 6) throw new ArgumentException(); }
            internal override IPeripheralDriver Open(PeripheralCandidate candidate, IHidReportTransport transport) => Device;
        }
        private sealed class Driver(Definition model) : IPeripheralDriver
        {
            internal readonly HidEndpoint Endpoint = new("fixture", "physical", HidBus.Usb, 1, 2, 0, 2, 0xff01, 0x10, 0, 64, 64, 0);
            internal readonly object Session = new();
            internal readonly AutoResetEvent Wake = new(false);
            private readonly ConcurrentQueue<Action> events = new();
            internal int Stage = 1, ApplyCount;
            internal bool FailApply;
            public PeripheralDefinition Model => model;
            public PointerTransport Transport => PointerTransport.UsbCable;
            public bool IsConnected => true;
            public DeviceConnectionState Connection { get; } = new();
            public BatteryState Battery => Connection.Battery;
            public StageNotificationOrder Notifications { get; } = new();
            public event Action<int> StageChanged;
            public event Action<BatteryReading> BatteryChanged;
            public event Action<ConnectionReading> ConnectionChanged;
            internal readonly List<IDiagnosticSink> Sinks = new();
            public void AttachDiagnostics(IDiagnosticSink sink) { Sinks.Add(sink); }
            internal void StageChangedEvent(int stage) => StageChanged?.Invoke(stage);
            internal void Notify(Action action) { events.Enqueue(action); Wake.Set(); }
            internal void ConnectionEvent(PointerConnectionState state) { Connection.Observe(state); ConnectionChanged?.Invoke(new ConnectionReading { State = state, Transport = Transport, ModelId = model.Id }); }
            internal void BatteryEvent(int percent, bool charging) { Battery.Observe(percent, charging, true, model.Id); BatteryChanged?.Invoke(Battery.Current); }
            public PointerSnapshot ReadSnapshot()
            {
                ConnectionEvent(PointerConnectionState.PointerOnline); Connection.EstablishSnapshot(Connection.Generation); Battery.Observe(75, false, false, model.Id);
                return new PointerSnapshot { Model = model, DevicePath = "fixture", PhysicalId = "physical", SessionIdentity = Session,
                    Firmware = "fixture", Transport = Transport, Dpi = new[] { 800, 1200, 1600, 2400, 4000, 8000 }, RawSettings = new byte[] { (byte)Stage },
                    ActiveStage = Stage, PollingCode = 3, BatteryPercent = 75, ObservedAt = DateTime.UtcNow, NotificationRevision = Notifications.Revision };
            }
            public PointerSnapshot Apply(PointerSnapshot expected, int[] dpi, int stage, int polling)
            { ApplyCount++; if (FailApply) throw new IOException("fixture uncertain write"); Stage = stage; return ReadSnapshot(); }
            public bool ReadNotification(int timeoutMilliseconds)
            { if (!events.TryDequeue(out var action)) { Wake.WaitOne(timeoutMilliseconds); if (!events.TryDequeue(out action)) return false; } action(); return true; }
            public void Dispose() { }
        }
    }
}
