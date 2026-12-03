// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;

namespace DeviceCompanion
{
    public static class ObservationLifecycleTests
    {
        public static void Run()
        {
            EnsureHeadless();
#if DEVICE_LINUX
            LinuxObservationTests.Run();
#else
            WindowsObservationTests.Run();
#endif
            TestCases.Run("tester.unavailable.dpi-retry-hide", UnavailableDpi);
            TestCases.Run("tester.device-reset-queued-events", ReplacementAndReset);
            TestCases.Run("tester.registration-cleanup-ownership", CleanupOwnership);
        }
        internal static void EnsureHeadless()
        {
            if (Application.Current != null) return;
            AppBuilder.Configure<Application>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            Application.Current.Styles.Add(new FluentTheme());
        }
        private static void Check(bool value, string message)
        { if (!value) throw new InvalidOperationException("Observation lifecycle: " + message); }
        private static bool HasText(InputTester tester, string text) => tester.GetLogicalDescendants().OfType<TextBlock>().Any(block => block.Text == text);
        private static void UnavailableDpi()
        {
            long now = 0;
            var source = new ControlledSource { Available = false };
            using var tester = new InputTester(source, () => now);
            var window = new Window { Content = tester };
            int ownership = 0; tester.TestingChanged += _ => ownership++;
            try
            {
                tester.SetDevice("A"); tester.UpdateDpiContext(true, 1, false);
                window.Show(); tester.EnsureObserving();
                Check(source.Starts == 1 && !tester.IsTesting && ownership == 0, "unavailable observation never claims mapping ownership");
                tester.ObserveDpiStage(2); tester.RefreshObservations();
                Check(HasText(tester, L.Get("Views.Tester.DpiChanged", 2, 1, 1)), "vendor DPI remains rendered while raw capture unavailable");
                now = 999; tester.RefreshObservations(); Check(source.Starts == 1, "no early retry");
                now = 1000; tester.RefreshObservations(); Check(source.Starts == 2, "visible unavailable source retries at deadline");
                tester.IsVisible = false;
                now = 5000; tester.RefreshObservations(); tester.ObserveDpiStage(3);
                Check(source.Starts == 2 && source.Stops > 0, "hidden page stops source and retry timer");
                tester.IsVisible = true; source.Available = true; tester.EnsureObserving();
                Check(tester.IsTesting && source.Starts == 3 && ownership == 1, "show resumes observation and acquires ownership exactly once");
            }
            finally { tester.StopTesting(); window.Close(); }
        }
        private static void ReplacementAndReset()
        {
            var source = new ControlledSource();
            using var tester = new InputTester(source, () => 10);
            var window = new Window { Content = tester };
            var ownership = new List<bool>(); tester.TestingChanged += ownership.Add;
            try
            {
                tester.SetDevice("A"); window.Show(); tester.EnsureObserving();
                source.Emit(new(MouseObservationKind.Button, 0, 1)); tester.RefreshObservations();
                Action stale = source.Queue(new(MouseObservationKind.Button, 1, 1));
                tester.SetDevice("B"); stale(); tester.RefreshObservations();
                Check(source.Selection == "B" && ownership.SequenceEqual(new[] { true, false, true }), "replacement releases old owner before starting selected device");
                Check(HasText(tester, L.Get("Views.Tester.ButtonState", L.Get("Views.Tester.Left"), L.Get("Views.Tester.NotObserved"), 1, 0)), "replacement invalidates held knowledge without inventing release");
                source.Emit(new(MouseObservationKind.Button, 0, 1));
                stale = source.Queue(new(MouseObservationKind.Button, 1, 1));
                var reset = tester.GetLogicalDescendants().OfType<Button>().Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == L.Get("Views.Tester.Reset"));
                reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); stale(); tester.RefreshObservations();
                Check(source.Resets == 1 && tester.IsTesting, "reset calls source boundary without changing ownership");
                Check(HasText(tester, L.Get("Views.Tester.ButtonState", L.Get("Views.Tester.Right"), L.Get("Views.Tester.NotObserved"), 0, 0)), "pre-reset queued events cannot restore old counters");
                source.Emit(new(MouseObservationKind.Button, 1, 1)); tester.RefreshObservations();
                Check(HasText(tester, L.Get("Views.Tester.ButtonState", L.Get("Views.Tester.Right"), L.Get("Views.Tester.Down"), 1, 0)), "fresh post-reset event reaches consumer");
            }
            finally { tester.StopTesting(); window.Close(); }
        }
        private static void CleanupOwnership()
        {
            var source = new ControlledSource();
            using var tester = new InputTester(source, () => 0);
            var window = new Window { Content = tester };
            var ownership = new List<bool>(); tester.TestingChanged += ownership.Add;
            try
            {
                tester.SetDevice("A"); window.Show(); tester.EnsureObserving();
                source.FailStop = true; tester.StopTesting();
                Check(tester.IsTesting && ownership.SequenceEqual(new[] { true }), "failed unregister must not resume mappings while raw registration remains owned");
                source.Emit(new(MouseObservationKind.Button, 0, 1));
                try { tester.Dispose(); throw new InvalidOperationException("Expected cleanup failure"); }
                catch (InvalidOperationException error) when (error.Message == "scripted cleanup") { }
                Check(!source.Disposed && tester.IsTesting, "failed disposal remains retryable and retains ownership");
                source.FailStop = false; tester.Dispose();
                Check(source.Disposed && !tester.IsTesting && ownership.SequenceEqual(new[] { true, false }), "successful retry releases mapping ownership exactly once");
            }
            finally { source.FailStop = false; tester.StopTesting(); window.Close(); }
        }
        private sealed class ControlledSource : IMouseObservationSource
        {
            public event Action<MouseObservation> Observed;
            public event Action<MouseObservationStatus> StatusChanged { add { } remove { } }
            public bool IsRunning { get; private set; }
            internal bool Available = true, FailStop, Disposed;
            internal int Starts, Stops, Resets;
            internal string Selection;
            private int session;
            public bool TryStart(string physicalId, out MouseObservationStatus failure)
            {
                Starts++; Selection = physicalId;
                failure = Available ? MouseObservationStatus.Ready : MouseObservationStatus.UnsupportedKernel;
                IsRunning = Available; session++; return Available;
            }
            public bool TryStop(out MouseObservationStatus failure)
            {
                Stops++; session++;
                failure = FailStop ? MouseObservationStatus.CleanupFailed : MouseObservationStatus.Stopped;
                if (!FailStop) IsRunning = false;
                return !FailStop;
            }
            public void ResetBoundary() { Resets++; session++; }
            internal void Emit(MouseObservation observation) { if (IsRunning) Observed?.Invoke(observation); }
            internal Action Queue(MouseObservation observation)
            { int queued = session; return () => { if (queued == session) Emit(observation); }; }
            public void Dispose()
            { if (!TryStop(out _)) throw new InvalidOperationException("scripted cleanup"); Disposed = true; }
        }
    }
}
