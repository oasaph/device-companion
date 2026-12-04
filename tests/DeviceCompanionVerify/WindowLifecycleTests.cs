// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DeviceCompanion
{
    internal static class WindowLifecycleTests
    {
        internal static void Run()
        {
            ObservationLifecycleTests.EnsureHeadless();
            TestCases.Run("window.visible-launch-close-and-mapping-ownership", Lifecycle);
        }

        private static void Lifecycle()
        {
            string root = Path.Combine(Path.GetTempPath(), "device-companion-window-" + Guid.NewGuid().ToString("N"));
            var backend = new EmptyBackend();
            var monitor = new PointerMonitor(new PeripheralRegistry(backend, DeviceConfigCatalog.If603));
            var source = new Source();
            var tester = new InputTester(source, () => 0);
            var mapping = new Mapping();
            var settings = new CompanionSettings { Enabled = true, LiveUpdates = true };
            settings.AddedDevices.Add(DeviceConfigCatalog.If603.Id);
            settings.Profiles.Add(new AppProfile { Executable = "preserve.exe", SideBack = MouseAction.Copy });
            MainWindow window = null;
            bool stopped = false;
            try
            {
                var history = new BatteryHistoryStore(root);
                window = new MainWindow(settings, true, TestHosts.Create(DeviceConfigCatalog.If603, monitor), history, tester,
#if DEVICE_WINDOWS
                    mapping,
#else
                    null,
#endif
                    false, () => { stopped = true; window.Close(); });
                window.Show();
                Dispatcher.UIThread.RunJobs();
                Check(window.IsVisible && window.WindowState != WindowState.Minimized, "No-tray desktop honors visible --tray launch");
                Check(backend.Enumerated.Wait(5000), "Monitor started against isolated backend");
                tester.SetDevice("fixture");
                ClickNavigation(window, 4);
                tester.EnsureObserving();
                Check(tester.IsTesting && source.IsRunning, "Tester owns selected input source");
#if DEVICE_WINDOWS
                Check(!mapping.IsEnabled, "Observation pauses saved mappings");
                source.FailStop = true;
                tester.StopTesting();
                Check(tester.IsTesting && !mapping.IsEnabled, "Failed cleanup cannot resume mappings while registration remains owned");
                source.FailStop = false;
#endif
                ClickNavigation(window, 0);
                Check(!tester.IsTesting && !source.IsRunning, "Leaving tester releases input ownership");
#if DEVICE_WINDOWS
                Check(mapping.IsEnabled, "Mappings resume only after successful release");
#else
                ClickNavigation(window, 2);
                Check(window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == L.Get("Desktop.LinuxUnavailableMappings")), "Linux profiles explain unavailability");
#endif
                Check(settings.Enabled && settings.Profiles.Count == 2 && settings.Profiles[1].SideBack == MouseAction.Copy,
                    "Unavailable or temporarily paused mapping preserves saved profile intent");
                window.Close();
                PumpUntil(() => stopped);
                Check(!window.IsVisible && source.Disposed && monitor.StopAsync().IsCompleted, "Close releases source and monitor before shutting down");
#if DEVICE_WINDOWS
                Check(mapping.Disposed, "Close disposes mapping controller");
#endif
            }
            finally
            {
                source.FailStop = false;
                window?.Close();
                PumpUntil(() => window == null || stopped);
                monitor.StopAsync().GetAwaiter().GetResult();
                backend.Enumerated.Dispose();
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }
        private static void ClickNavigation(Window window, int index)
        {
            var button = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "nav-" + index);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        private static void PumpUntil(Func<bool> condition)
        {
            var deadline = Stopwatch.StartNew();
            while (!condition())
            {
                Dispatcher.UIThread.RunJobs();
                if (deadline.ElapsedMilliseconds > 5000) throw new TimeoutException("Window cleanup did not complete");
                Thread.Yield();
            }
        }
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
        private sealed class EmptyBackend : IHidBackend
        {
            internal readonly ManualResetEventSlim Enumerated = new();
            public IReadOnlyList<HidEndpoint> Enumerate() { Enumerated.Set(); return Array.Empty<HidEndpoint>(); }
            public IHidReportTransport Open(HidEndpoint endpoint) => throw new Exception("No hardware may be opened");
        }
        private sealed class Source : IMouseObservationSource
        {
            public event Action<MouseObservation> Observed { add { } remove { } }
            public event Action<MouseObservationStatus> StatusChanged { add { } remove { } }
            public bool IsRunning { get; private set; }
            internal bool FailStop, Disposed;
            public bool TryStart(string physicalId, out MouseObservationStatus failure) { IsRunning = true; failure = MouseObservationStatus.Ready; return true; }
            public bool TryStop(out MouseObservationStatus failure)
            { failure = FailStop ? MouseObservationStatus.CleanupFailed : MouseObservationStatus.Stopped; if (!FailStop) IsRunning = false; return !FailStop; }
            public void ResetBoundary() { }
            public void Dispose() { Disposed = true; IsRunning = false; }
        }
        private sealed class Mapping : IInputMappingController
        {
            public event Action<string> ProfileChanged { add { } remove { } }
            public string ActiveProfile => "*";
            public string LastError => "";
            public string LastErrorReason => "";
            public bool IsEnabled { get; private set; }
            public bool HasPendingRelease => false;
            internal bool Disposed;
            public void Configure(CompanionSettings settings) => IsEnabled = settings.Enabled;
            public bool BeginShutdown() => true;
            public void Dispose() => Disposed = true;
        }
    }
}
