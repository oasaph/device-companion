// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace DeviceCompanion
{
    public static class PointerMonitorTests
    {
        public static void Run()
        {
            TestCases.Run("monitor.telemetry.receive-order", TelemetryOrder);
            TestCases.Run("monitor.connection.command-gap", CommandGap);
            TestCases.Run("monitor.connection.bluetooth-input", BluetoothInputConnection);
            TestCases.Run("monitor.connection.receiver-offline-bluetooth", ReceiverOfflineBluetooth);
            TestCases.Run("monitor.connection.stale-until-reconciled", ConnectionGap);
            TestCases.Run("monitor.queue.freeze-and-reselect", QueueAndFreeze);
            TestCases.Run("monitor.pause.close-and-reacquire", PauseAndReacquire);
            TestCases.Run("monitor.reconnect.deadline-and-recovery", Reconnect);
            TestCases.Run("monitor.shutdown.in-flight-and-pending", Shutdown);
            TestCases.Run("monitor.subscribers.failure-and-stop", SubscriberSafety);
            TestCases.Run("diagnostics.monitor-faults", DiagnosticsFaults);
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Mouse monitor: " + message);
        }
        private static void Wait(ManualResetEventSlim signal, string name)
        {
            Check(signal.Wait(TimeSpan.FromSeconds(10)), "timed out waiting for " + name);
        }
        private static void Done(Task task) => task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        private static T Done<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        private static void Canceled(Task task)
        {
            try { Done(task); }
            catch (OperationCanceledException) { return; }
            throw new InvalidOperationException("Mouse monitor: request was not canceled");
        }

        private static void TelemetryOrder()
        {
            using var f = new Fixture();
            Driver driver = f.Add("first");
            var events = new ConcurrentQueue<string>();
            driver.Snapshot = d =>
            {
                d.Stage(1); // Older than the settings response: do not replay it.
                PointerSnapshot snapshot = d.Fresh();
                d.BatteryEvent(40);
                d.BatteryEvent(61);
                d.Stage(3);
                return snapshot;
            };
            f.Monitor.SnapshotReceived += _ => events.Enqueue("snapshot");
            f.Monitor.BatteryChanged += b => events.Enqueue("battery:" + b.Percent);
            f.Monitor.StageChanged += s => events.Enqueue("stage:" + s);
            f.Monitor.Start();
            Wait(driver.Idle, "first idle read");
            Check(String.Join(",", events) == "snapshot,battery:61,stage:3", "snapshot precedes latest battery and later stage, with no command-time duplicates");
            using var delivered = new ManualResetEventSlim();
            driver.Notify(d => { d.Stage(4); d.BatteryEvent(70); delivered.Set(); });
            Wait(delivered, "idle telemetry");
            Check(String.Join(",", events) == "snapshot,battery:61,stage:3,stage:4,battery:70", "idle telemetry is delivered once");
        }

        private static void ConnectionGap()
        {
            using var f = new Fixture();
            Driver driver = f.Add("receiver");
            var events = new ConcurrentQueue<string>();
            Block reconcile = f.Block();
            int reads = 0;
            driver.Snapshot = d =>
            {
                if (++reads == 2) reconcile.Hold();
                return d.Fresh();
            };
            f.Monitor.ConnectionChanged += r => events.Enqueue("connection:" + r.State);
            f.Monitor.SnapshotReceived += _ => events.Enqueue("snapshot");
            f.Monitor.StageChanged += _ => events.Enqueue("stage");
            f.Monitor.BatteryChanged += _ => events.Enqueue("battery");
            f.Monitor.Start();
            Wait(driver.Idle, "online snapshot");
            driver.Notify(d =>
            {
                d.ConnectionEvent(PointerConnectionState.PointerOffline);
                d.Stage(2);
                d.ConnectionEvent(PointerConnectionState.PointerOnline);
                d.Stage(3);
                d.BatteryEvent(50);
            });
            Wait(reconcile.Entered, "wake reconciliation");
            Check(String.Join(",", events) == "connection:Unknown,connection:PointerOnline,snapshot,connection:PointerOffline,connection:PointerOnline", "connection gap is visible and telemetry stays stale before a fresh snapshot");
            using var fresh = new ManualResetEventSlim();
            f.Monitor.BatteryChanged += _ => fresh.Set();
            reconcile.Release.Set();
            Wait(fresh, "reconciled snapshot");
            f.Stop();
            Check(reads == 2, "wake causes one reconciliation on the existing session");
            Check(String.Join(",", events).EndsWith("snapshot,battery", StringComparison.Ordinal), "fresh snapshot restores telemetry in order");
        }

        private static void CommandGap()
        {
            using var f = new Fixture();
            Driver driver = f.Add("command-gap");
            Block secondRead = f.Block();
            var events = new ConcurrentQueue<string>();
            int reads = 0;
            driver.Snapshot = d =>
            {
                if (++reads == 1)
                {
                    d.Fresh();
                    d.ConnectionEvent(PointerConnectionState.PointerOffline);
                    d.ConnectionEvent(PointerConnectionState.PointerOnline);
                    d.Stage(2);
                    d.BatteryEvent(42);
                    return null; // Real drivers discard a response spanning a connection epoch.
                }
                secondRead.Hold();
                return d.Fresh();
            };
            f.Monitor.ConnectionChanged += r => events.Enqueue(r.State.ToString());
            f.Monitor.SnapshotReceived += _ => events.Enqueue("snapshot");
            f.Monitor.StageChanged += _ => events.Enqueue("stage");
            f.Monitor.BatteryChanged += _ => events.Enqueue("battery");
            f.Monitor.Start();
            Wait(secondRead.Entered, "discarded command reconciliation");
            Check(String.Join(",", events) == "Unknown,PointerOnline,PointerOffline,PointerOnline", "command-time connection edges survive while stale snapshot and telemetry are withheld");
            secondRead.Release.Set();
            Wait(driver.Idle, "fresh command-gap snapshot");
            Check(String.Join(",", events).EndsWith("snapshot,battery", StringComparison.Ordinal) && reads == 2 && f.Backend.Opens == 1, "discarded online read reconciles without reconnect or duplicate stage");
        }

        private static void QueueAndFreeze()
        {
            using var f = new Fixture();
            Driver first = f.Add("first");
            Driver second = f.Add("replacement");
            Block reading = f.Block();
            Block applying = f.Block();
            first.Snapshot = d => { reading.Hold(); return d.Fresh(); };
            PointerSnapshot expected = first.Fresh();
            object session = expected.SessionIdentity;
            DeviceConnectionState connection = expected.ConnectionIdentity;
            byte[] raw = expected.RawSettings;
            int[] dpi = { 400, 800 };
            var calls = new ConcurrentQueue<string>();
            first.Applying = (d, frozen, values, stage, polling) =>
            {
                calls.Enqueue("apply:" + stage);
                Check(frozen.Model == f.Model && frozen.DevicePath == "first" && frozen.PhysicalId == "physical-first", "Apply freezes model and locator identity");
                Check(ReferenceEquals(frozen.SessionIdentity, session) && ReferenceEquals(frozen.ConnectionIdentity, connection) && frozen.ConnectionGeneration == 1, "Apply preserves exact session and connection epoch");
                Check(frozen.Transport == PointerTransport.WirelessReceiver && frozen.Firmware == "fixture", "Apply freezes transport and firmware");
                Check(frozen.RawSettings[0] == 17 && !ReferenceEquals(frozen.RawSettings, raw) && values[0] == 400 && !ReferenceEquals(values, dpi), "Apply clones caller-owned settings and requested DPI");
                Check(polling == 2, "Apply forwards polling");
                if (stage == 0) applying.Hold();
                return d.Fresh();
            };
            second.Snapshot = d => { calls.Enqueue("refresh"); return d.Fresh(); };
            f.Monitor.Start();
            Wait(reading.Entered, "blocked snapshot");
            Task<PointerSnapshot> apply1 = f.Monitor.ApplyAsync(expected, dpi, 0, 2);
            Task<PointerSnapshot> apply2 = f.Monitor.ApplyAsync(expected, dpi, 1, 2);
            Task<PointerSnapshot> refresh = f.Monitor.RefreshAsync();
            raw[0] = 99;
            dpi[0] = 9900;
            expected.Model = null;
            expected.DevicePath = "mutated";
            expected.PhysicalId = "mutated";
            expected.SessionIdentity = new object();
            expected.ConnectionIdentity = new DeviceConnectionState();
            expected.ConnectionGeneration = 999;
            expected.Firmware = "mutated";
            expected.Transport = PointerTransport.Unknown;
            Check(!apply1.IsCompleted && !apply2.IsCompleted && !refresh.IsCompleted && f.Backend.Opens == 1, "requests wait behind the active read");
            reading.Release.Set();
            Wait(applying.Entered, "blocked Apply");
            Check(!apply1.IsCompleted && !apply2.IsCompleted && !refresh.IsCompleted && !first.Disposed.IsSet && f.Backend.Opens == 1, "queued refresh cannot close a session during Apply");
            applying.Release.Set();
            Done(apply1);
            Done(apply2);
            Check(Done(refresh).DevicePath == "replacement", "explicit refresh reselects the backend endpoint");
            Check(String.Join(",", calls) == "apply:0,apply:1,refresh", "requests execute FIFO with no concurrent driver calls");
            Check(first.Disposed.IsSet && first.DisposeThread == first.WorkerThread, "cutover disposes the old session on its worker");
            Check(f.Backend.Opens == 2 && f.Monitor.ActiveModel == f.Model, "refresh acquires and exposes the selected model");
        }

        private static void PauseAndReacquire()
        {
            using var f = new Fixture();
            Driver first = f.Add("live");
            Driver manual = f.Add("manual");
            Driver resumed = f.Add("resumed");
            f.Monitor.Start();
            Wait(first.Idle, "live idle");
            f.Monitor.Configure(false, 30);
            first.Notify(_ => { });
            Wait(first.Disposed, "pause closing live handle");
            Check(Done(f.Monitor.RefreshAsync()).DevicePath == "manual", "paused refresh temporarily reacquires");
            Check(manual.Disposed.IsSet && manual.DisposeThread == manual.WorkerThread, "paused command closes before completion on the worker");
            Check(f.Monitor.ActiveModel == null, "paused refresh clears the active model before completion");
            f.Monitor.Configure(true, 30);
            Wait(resumed.Idle, "resumed live handle");
            Check(f.Backend.Opens == 3 && !resumed.Disposed.IsSet, "resuming holds a fresh live session");
        }
        private static void Reconnect()
        {
            using var scheduler = new Scheduler();
            using var f = new Fixture(scheduler);
            Driver failed = f.Add("lost");
            Driver recovered = f.Add("recovered");
            var events = new ConcurrentQueue<string>();
            f.Monitor.Unavailable += _ => throw new InvalidOperationException("synthetic unavailable subscriber failure");
            f.Monitor.Unavailable += _ => events.Enqueue("unavailable");
            f.Monitor.SnapshotReceived += s => events.Enqueue(s.DevicePath);
            f.Monitor.Start();
            Wait(failed.Idle, "initial connection");
            failed.Notify(_ => throw new IOException("synthetic disconnect"));
            Check(scheduler.NextWait() == 3000, "disconnect schedules the full reconnect interval");
            Check(failed.Disposed.IsSet && f.Backend.Opens == 1, "disconnect closes before waiting, without immediate reopen");
            scheduler.Now = 2999;
            f.Monitor.Configure(true, 30);
            Check(scheduler.NextWait() == 1 && f.Backend.Opens == 1, "wake before deadline does not reconnect early");
            scheduler.Now = 3000;
            f.Monitor.Configure(true, 30);
            Wait(recovered.Idle, "recovered session");
            Check(String.Join(",", events) == "lost,unavailable,recovered", "reconnection restores snapshots after one failure notification");
            Check(f.Backend.Opens == 2, "reconnect opens exactly one replacement");
        }

        private static void Shutdown()
        {
            using var f = new Fixture();
            Driver driver = f.Add("blocked");
            Block reading = f.Block();
            driver.Snapshot = d => { reading.Hold(); d.Stage(4); d.BatteryEvent(70); d.ConnectionEvent(PointerConnectionState.PointerOffline); return d.Fresh(); };
            f.Monitor.Configure(false, 30);
            f.Monitor.Start();
            Task<PointerSnapshot> active = f.Monitor.RefreshAsync();
            Wait(reading.Entered, "in-flight read");
            Task<PointerSnapshot> pending = f.Monitor.RefreshAsync();
            int events = 0;
            f.Monitor.SnapshotReceived += _ => Interlocked.Increment(ref events);
            f.Monitor.StageChanged += _ => Interlocked.Increment(ref events);
            f.Monitor.BatteryChanged += _ => Interlocked.Increment(ref events);
            f.Monitor.ConnectionChanged += _ => Interlocked.Increment(ref events);
            f.Monitor.Unavailable += _ => Interlocked.Increment(ref events);
            Task stop = f.Monitor.StopAsync();
            Canceled(pending);
            Check(!stop.IsCompleted && !active.IsCompleted && !driver.Disposed.IsSet, "shutdown retains in-flight ownership until native work returns");
            reading.Release.Set();
            Done(stop);
            Canceled(active);
            Check(events == 0 && f.Backend.Opens == 1, "shutdown suppresses late events and never executes canceled work");
            Check(driver.DisposeThread == driver.WorkerThread && driver.DisposeThread != Environment.CurrentManagedThreadId, "shutdown disposal remains on worker");
            Check(ReferenceEquals(stop, f.Monitor.StopAsync()), "repeated stop returns the same completion");
            driver.Stage(1);
            driver.BatteryEvent(20);
            driver.ConnectionEvent(PointerConnectionState.PointerOnline);
            Check(events == 0, "disposed driver callbacks are unsubscribed");
            try { f.Monitor.RefreshAsync(); throw new InvalidOperationException("refresh accepted after stop"); }
            catch (ObjectDisposedException) { }
        }

        private static void SubscriberSafety()
        {
            using var f = new Fixture();
            Driver driver = f.Add("subscriber");
            var observed = new ConcurrentQueue<string>();
            int unavailable = 0;
            f.Monitor.SnapshotReceived += _ => throw new InvalidOperationException("synthetic subscriber failure");
            f.Monitor.SnapshotReceived += _ => observed.Enqueue("snapshot");
            f.Monitor.BatteryChanged += _ => throw new InvalidOperationException("synthetic battery subscriber failure");
            f.Monitor.BatteryChanged += _ => observed.Enqueue("battery");
            f.Monitor.StageChanged += _ => throw new InvalidOperationException("synthetic stage subscriber failure");
            f.Monitor.StageChanged += _ => observed.Enqueue("stage");
            f.Monitor.ConnectionChanged += _ => throw new InvalidOperationException("synthetic connection subscriber failure");
            f.Monitor.ConnectionChanged += _ => observed.Enqueue("connection");
            f.Monitor.Unavailable += _ => Interlocked.Increment(ref unavailable);
            driver.Snapshot = d => { PointerSnapshot s = d.Fresh(); d.BatteryEvent(30); d.Stage(2); return s; };
            f.Monitor.Start();
            Wait(driver.Idle, "surviving subscribers");
            Check(String.Join(",", observed) == "connection,connection,snapshot,battery,stage" && unavailable == 0 && !driver.Disposed.IsSet, "subscriber exceptions neither starve other consumers nor disconnect");
            using var stoppedInSubscriber = new ManualResetEventSlim();
            int late = 0;
            f.Monitor.StageChanged += _ => { f.Monitor.StopAsync(); stoppedInSubscriber.Set(); };
            f.Monitor.StageChanged += _ => Interlocked.Increment(ref late);
            driver.Notify(d => d.Stage(5));
            Wait(stoppedInSubscriber, "stop from subscriber");
            Done(f.Monitor.StopAsync());
            Check(late == 0, "stop in one subscriber suppresses later subscribers in the same dispatch");
        }

        // Failure rows come from the monitor, not from the UI: one warning per
        // attempt, one error per streak, and counters that a success resets.
        private static void DiagnosticsFaults()
        {
            using var scheduler = new Scheduler();
            var state = new DiagnosticsState();
            using var f = new Fixture(scheduler, state);
            // A reconnect consumes a freshly discovered endpoint, so each attempt owns a driver.
            var drivers = new List<Driver>();
            int reads = 0;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                Driver driver = f.Add("faulty-" + attempt);
                driver.Snapshot = d =>
                {
                    reads++;
                    if (reads <= 3) throw new TimeoutException("synthetic read timeout");
                    return d.Fresh();
                };
                drivers.Add(driver);
            }
            using var recovered = new ManualResetEventSlim();
            f.Monitor.SnapshotReceived += _ => recovered.Set();
            f.Monitor.Start();
            Check(scheduler.NextWait() == 3000, "first failure does not schedule the reconnect interval");
            scheduler.Now = 3000;
            f.Monitor.Configure(true, 30);
            Check(scheduler.NextWait() == 3000, "second failure does not schedule the reconnect interval");
            scheduler.Now = 6000;
            f.Monitor.Configure(true, 30);
            Check(scheduler.NextWait() == 3000, "third failure does not schedule the reconnect interval");
            scheduler.Now = 9000;
            f.Monitor.Configure(true, 30);
            Wait(recovered, "recovered read");
            f.Stop();
            DiagnosticEvent[] events = state.Snapshot();
            Check(events.Count(item => item.Level == "warning" && item.Kind == "device" && item.Reason == "read-failed") == 1,
                "repeated failed attempts collapse into one device warning per streak");
            Check(events.Count(item => item.Level == "info" && item.Kind == "device" && item.Reason == "recovered") == 1,
                "the first successful read records one recovery row");
            Check(events.Count(item => item.Level == "error" && item.Kind == "monitor" && item.Reason == "unavailable") == 1,
                "persistent failures are not escalated exactly once");
            Check(state.ReadFailures == 3 && state.ReadAttempts == 4 && state.ConsecutiveFailures == 0,
                "failure counters are wrong or were not reset by the successful read");
            Check(ReferenceEquals(drivers[0].Diagnostics, state), "the driver never received the diagnostics sink");
        }

        private static void BluetoothInputConnection()
        {
            var backend = new BluetoothBackend();
            var monitor = new PointerMonitor(new PeripheralRegistry(backend, DeviceConfigCatalog.If603));
            using var signal = new ManualResetEventSlim();
            ConnectionReading observed = default;
            bool seen = false;
            monitor.ConnectionChanged += r =>
            {
                if (r.Transport != PointerTransport.Bluetooth || r.State != PointerConnectionState.PointerOnline) return;
                observed = r; seen = true; signal.Set();
            };
            monitor.Start();
            try
            {
                Wait(signal, "Bluetooth input-only connection");
                Check(seen && observed.ModelId == DeviceConfigCatalog.If603.Id && observed.PhysicalId == BluetoothBackend.Physical,
                    "Bluetooth fallback publishes model and physical identity without a control driver");
            }
            finally { Done(monitor.StopAsync()); }
        }

        private static void ReceiverOfflineBluetooth()
        {
            var backend = new HybridBackend();
            var monitor = new PointerMonitor(new PeripheralRegistry(backend, backend.Model));
            using var signal = new ManualResetEventSlim();
            ConnectionReading observed = default;
            bool seen = false;
            monitor.ConnectionChanged += r =>
            {
                if (r.Transport != PointerTransport.Bluetooth || r.State != PointerConnectionState.PointerOnline) return;
                observed = r; seen = true; signal.Set();
            };
            monitor.Start();
            try
            {
                Wait(signal, "Bluetooth after offline receiver");
                Check(seen && observed.PhysicalId == HybridBackend.Physical, "Offline receiver falls back to Bluetooth input");
                Check(backend.Driver.Disposed, "Offline receiver control session is closed before Bluetooth binding");
            }
            finally { Done(monitor.StopAsync()); }
        }

        private sealed class HybridDefinition : PeripheralDefinition
        {
            internal static readonly HybridDefinition Instance = new HybridDefinition();
            private readonly PeripheralTransportIdentity identity = new(PointerTransport.WirelessReceiver, 1, 2, 2, 0xff01, 0x10, 0, 64, 64, 0);
            public override string Id => "hybrid-fixture";
            public override string DisplayName => "Hybrid fixture";
            public override string Manufacturer => "Test";
        public override PeripheralCategory Category => PeripheralCategory.Pointer;
        public override bool IsPlugin => false;
        public override bool UseCategoryGlyph => false;
            public override PeripheralCapabilities Capabilities => PeripheralCapabilities.InputTester;
            public override PeripheralSettings Settings { get; } = new(100, 8000, 100, 1, 125);
            public override IReadOnlyList<PeripheralTransportIdentity> SupportedTransports => new[] { identity };
            public override bool SupportsDpiNotifications(PointerTransport transport) => false;
            public override bool SupportsSettingsWrites(PointerTransport transport, string firmware) => false;
            internal override bool TryMatch(HidEndpoint endpoint, out PeripheralTransportIdentity match)
            { match = identity; return endpoint.VendorId == 1 && endpoint.ProductId == 2; }
            internal override bool TryMatchInput(PeripheralInputIdentity input, out PointerTransport transport)
            {
                transport = PointerTransport.Unknown;
                if (input == null || input.Bus != HidBus.Bluetooth || input.VendorId != 3 || input.ProductId != 4 ||
                    !input.IsMouse || !input.HasRelativeX || !input.HasRelativeY ||
                    !input.HasLeft || !input.HasRight || !input.HasMiddle || String.IsNullOrEmpty(input.PhysicalId)) return false;
                transport = PointerTransport.Bluetooth; return true;
            }
            internal override PeripheralCandidate SelectDevice(IReadOnlyList<PeripheralCandidate> candidates) => candidates[0];
            internal override void ValidateRequested(PointerSnapshot expected, int[] dpi, int stage, int polling) { }
            internal override IPeripheralDriver Open(PeripheralCandidate candidate, IHidReportTransport transport) => (IPeripheralDriver)transport;
        }

        private sealed class HybridBackend : IHidBackend, IBluetoothInputDiscovery
        {
            internal const string Physical = "bluetooth-container";
            internal readonly HybridDefinition Model = HybridDefinition.Instance;
            internal HybridTransport Driver;
            public IReadOnlyList<HidEndpoint> Enumerate() => new[] {
                new HidEndpoint("control", "physical-control", HidBus.Usb, 1, 2, 0, 2, 0xff01, 0x10, 0, 64, 64, 0)
            };
            public IHidReportTransport Open(HidEndpoint endpoint) => Driver = new HybridTransport(this, endpoint);
            public IReadOnlyList<PeripheralInputIdentity> EnumerateBluetoothInputs() => new[] {
                new PeripheralInputIdentity("bluetooth-hid", Physical, HidBus.Bluetooth, 3, 4, -1,
                    true, true, true, true, true, true)
            };
        }

        private sealed class HybridTransport : IHidReportTransport, IPeripheralDriver
        {
            private readonly HybridBackend backend;
            private readonly HidEndpoint endpoint;
            internal HybridTransport(HybridBackend backend, HidEndpoint endpoint) { this.backend = backend; this.endpoint = endpoint; }
            public HidEndpoint Endpoint => endpoint;
            public object SessionIdentity => this;
            public bool RequiresContinuousSessionForWrites => false;
            internal IDiagnosticSink Diagnostics;
            public void AttachDiagnostics(IDiagnosticSink sink) { Diagnostics = sink; }
            internal bool Disposed { get; private set; }
            public PeripheralDefinition Model => backend.Model;
            public PointerTransport Transport => PointerTransport.WirelessReceiver;
            public bool IsConnected => !Disposed;
            public DeviceConnectionState Connection { get; } = new DeviceConnectionState();
            public BatteryState Battery => Connection.Battery;
            public StageNotificationOrder Notifications { get; } = new StageNotificationOrder();
            public event Action<int> StageChanged { add { } remove { } }
            public event Action<BatteryReading> BatteryChanged { add { } remove { } }
            public event Action<ConnectionReading> ConnectionChanged { add { } remove { } }
            public bool TryReadPayload(Span<byte> destination, int timeoutMilliseconds) => false;
            public void WritePayload(ReadOnlySpan<byte> payload, int timeoutMilliseconds) => throw new InvalidOperationException("fixture has no control I/O");
            public PointerSnapshot ReadSnapshot()
            {
                Connection.Observe(PointerConnectionState.PointerOffline);
                return null;
            }
            public PointerSnapshot Apply(PointerSnapshot expected, int[] dpi, int activeStage, int pollingCode) => throw new InvalidOperationException("fixture has no writes");
            public bool ReadNotification(int timeoutMilliseconds) => false;
            public void Dispose() { Disposed = true; }
        }

        private sealed class BluetoothBackend : IHidBackend, IBluetoothInputDiscovery
        {
            internal const string Physical = "bluetooth-container";
            public IReadOnlyList<HidEndpoint> Enumerate() => Array.Empty<HidEndpoint>();
            public IHidReportTransport Open(HidEndpoint endpoint) => throw new InvalidOperationException("Bluetooth input has no control transport");
            public IReadOnlyList<PeripheralInputIdentity> EnumerateBluetoothInputs() => new[] {
                new PeripheralInputIdentity("bluetooth-hid", Physical, HidBus.Bluetooth,
                    DeviceConfigCatalog.BluetoothInput.VendorId, DeviceConfigCatalog.BluetoothInput.ProductId, -1,
                    true, true, true, true, true, true)
            };
        }

        private sealed class Block : IDisposable
        {
            internal readonly ManualResetEventSlim Entered = new();
            internal readonly ManualResetEventSlim Release = new();
            internal void Hold() { Entered.Set(); Wait(Release, "test barrier release"); }
            public void Dispose() { Entered.Dispose(); Release.Dispose(); }
        }

        private sealed class Scheduler : IDisposable
        {
            private long now;
            private readonly BlockingCollection<int> waits = new();
            internal long Now { get => Interlocked.Read(ref now); set => Interlocked.Exchange(ref now, value); }
            internal void WaitForWork(object gate, int milliseconds)
            {
                waits.Add(milliseconds);
                // The production gate makes publishing this wait and releasing the
                // lock atomic relative to Configure's pulse: no timing sleeps.
                System.Threading.Monitor.Wait(gate);
            }
            internal int NextWait()
            {
                Check(waits.TryTake(out int milliseconds, TimeSpan.FromSeconds(10)), "reconnect did not enter its scheduled wait");
                return milliseconds;
            }
            public void Dispose() => waits.Dispose();
        }

        private sealed class Fixture : IDisposable
        {
            internal readonly Backend Backend = new();
            internal readonly Definition Model;
            internal readonly PointerMonitor Monitor;
            private readonly List<Driver> drivers = new();
            private readonly List<Block> blocks = new();
            internal Fixture(Scheduler scheduler = null, IDiagnosticSink diagnostics = null)
            {
                Model = new Definition();
                Monitor = new PointerMonitor(new PeripheralRegistry(Backend, Model),
                    scheduler == null ? () => 0 : () => scheduler.Now,
                    scheduler == null ? null : scheduler.WaitForWork, diagnostics);
            }
            internal Driver Add(string path)
            {
                var driver = new Driver(Model, path);
                drivers.Add(driver);
                Backend.Pending.Enqueue(driver);
                return driver;
            }
            internal Block Block() { var block = new Block(); blocks.Add(block); return block; }
            internal void Stop()
            {
                Task stopping = Monitor.StopAsync();
                foreach (Block block in blocks) block.Release.Set();
                foreach (Driver driver in drivers) driver.ReleaseReads();
                Done(stopping);
            }
            public void Dispose()
            {
                Stop();
                foreach (Block block in blocks) block.Dispose();
                foreach (Driver driver in drivers) driver.DisposeSignals();
            }
        }

        private sealed class Backend : IHidBackend
        {
            internal readonly ConcurrentQueue<Driver> Pending = new();
            private int opens;
            internal int Opens => Volatile.Read(ref opens);
            public IReadOnlyList<HidEndpoint> Enumerate()
            {
                Check(Pending.TryPeek(out Driver next), "unexpected discovery with no scripted driver");
                return new[] { next.Endpoint };
            }
            public IHidReportTransport Open(HidEndpoint endpoint)
            {
                Check(Pending.TryDequeue(out Driver next) && next.Endpoint == endpoint, "opened endpoint differs from discovery");
                Interlocked.Increment(ref opens);
                next.CheckWorker();
                return new Transport(next);
            }
        }

        private sealed class Transport : IHidReportTransport
        {
            internal readonly Driver Driver;
            internal Transport(Driver driver) { Driver = driver; }
            public HidEndpoint Endpoint => Driver.Endpoint;
            public object SessionIdentity => Driver.Session;
            public bool RequiresContinuousSessionForWrites => true;
            public bool TryReadPayload(Span<byte> destination, int timeoutMilliseconds) => throw new InvalidOperationException("fixture driver does not use native I/O");
            public void WritePayload(ReadOnlySpan<byte> payload, int timeoutMilliseconds) => throw new InvalidOperationException("fixture driver does not use native I/O");
            public void Dispose() => Driver.Dispose();
        }

        private sealed class Definition : PeripheralDefinition
        {
            private readonly PeripheralTransportIdentity identity = new(PointerTransport.WirelessReceiver, 1, 2, 2, 0xff01, 0x10, 0, 64, 64, 0);
            internal Definition() { }
            public override string Id => "monitor-fixture";
            public override string DisplayName => "Monitor fixture";
            public override string Manufacturer => "Test";
        public override PeripheralCategory Category => PeripheralCategory.Pointer;
        public override bool IsPlugin => false;
        public override bool UseCategoryGlyph => false;
            public override PeripheralCapabilities Capabilities => PeripheralCapabilities.Settings | PeripheralCapabilities.Battery | PeripheralCapabilities.Dpi;
            public override PeripheralSettings Settings { get; } = new(100, 8000, 100, 2, 125, 1000);
            public override IReadOnlyList<PeripheralTransportIdentity> SupportedTransports => new[] { identity };
            public override bool SupportsDpiNotifications(PointerTransport transport) => true;
            public override bool SupportsSettingsWrites(PointerTransport transport, string firmware) => true;
            internal override bool TryMatch(HidEndpoint endpoint, out PeripheralTransportIdentity match)
            { match = identity; return endpoint.VendorId == 1 && endpoint.ProductId == 2; }
            internal override bool TryMatchInput(PeripheralInputIdentity input, out PointerTransport transport)
            { transport = PointerTransport.Unknown; return false; }
            internal override PeripheralCandidate SelectDevice(IReadOnlyList<PeripheralCandidate> candidates)
            { Check(candidates.Count == 1, "fixture discovery must be unambiguous"); return candidates[0]; }
            internal override void ValidateRequested(PointerSnapshot expected, int[] dpi, int stage, int polling)
            { Check(dpi != null && dpi.Length == 2, "invalid fixture DPI request"); }
            internal override IPeripheralDriver Open(PeripheralCandidate candidate, IHidReportTransport transport) => ((Transport)transport).Driver;
        }

        private sealed class Driver : IPeripheralDriver
        {
            internal readonly HidEndpoint Endpoint;
            internal readonly object Session = new();
            internal readonly ManualResetEventSlim Idle = new();
            internal readonly ManualResetEventSlim Disposed = new();
            private readonly AutoResetEvent notificationReady = new(false);
            private readonly ConcurrentQueue<Action<Driver>> notifications = new();
            private volatile bool releaseReads;
            internal int WorkerThread;
            internal int DisposeThread;
            internal Func<Driver, PointerSnapshot> Snapshot = d => d.Fresh();
            internal Func<Driver, PointerSnapshot, int[], int, int, PointerSnapshot> Applying;
            internal Driver(Definition model, string path)
            {
                Model = model;
                Endpoint = new HidEndpoint(path, "physical-" + path, HidBus.Usb, 1, 2, 0, 2, 0xff01, 0x10, 0, 64, 64, 0);
            }
            public PeripheralDefinition Model { get; }
            public PointerTransport Transport => PointerTransport.WirelessReceiver;
            public bool IsConnected => !Disposed.IsSet;
            public DeviceConnectionState Connection { get; } = new();
            public BatteryState Battery => Connection.Battery;
            public StageNotificationOrder Notifications { get; } = new();
            public event Action<int> StageChanged;
            public event Action<BatteryReading> BatteryChanged;
            public event Action<ConnectionReading> ConnectionChanged;
            internal void CheckWorker()
            {
                int current = Environment.CurrentManagedThreadId;
                if (WorkerThread == 0) WorkerThread = current;
                Check(WorkerThread == current && !Disposed.IsSet, "driver accessed concurrently or after disposal");
            }
            public void AttachDiagnostics(IDiagnosticSink sink) { Diagnostics = sink; }
            internal IDiagnosticSink Diagnostics;
            public PointerSnapshot ReadSnapshot() { CheckWorker(); return Snapshot(this); }
            public PointerSnapshot Apply(PointerSnapshot expected, int[] dpi, int activeStage, int pollingCode)
            { CheckWorker(); return Applying(this, expected, dpi, activeStage, pollingCode); }
            public bool ReadNotification(int timeoutMilliseconds)
            {
                CheckWorker();
                Idle.Set();
                if (releaseReads) return false;
                Check(notificationReady.WaitOne(TimeSpan.FromSeconds(10)), "idle driver was not released by the test");
                if (notifications.TryDequeue(out Action<Driver> action)) { action(this); return true; }
                return false;
            }
            internal void Notify(Action<Driver> action) { notifications.Enqueue(action); notificationReady.Set(); }
            internal void ReleaseReads() { releaseReads = true; notificationReady.Set(); }
            internal PointerSnapshot Fresh()
            {
                ConnectionEvent(PointerConnectionState.PointerOnline);
                Connection.EstablishSnapshot(Connection.Generation);
                return new PointerSnapshot
                {
                    Model = Model, DevicePath = Endpoint.NativePath, PhysicalId = Endpoint.PhysicalId,
                    SessionIdentity = Session, Firmware = "fixture", Transport = Transport,
                    RawSettings = new byte[] { 17, 22 }, Dpi = new[] { 400, 800 },
                    ConnectionIdentity = Connection, ConnectionGeneration = Connection.Generation,
                    NotificationRevision = Notifications.Revision
                };
            }
            internal void Stage(int stage) { Notifications.Observe(stage); StageChanged?.Invoke(stage); }
            internal void BatteryEvent(int percent) { Battery.Observe(percent, false, true, Model.Id); BatteryChanged?.Invoke(Battery.Current); }
            internal void ConnectionEvent(PointerConnectionState state)
            {
                if (Connection.Observe(state)) ConnectionChanged?.Invoke(new ConnectionReading { State = state, Transport = Transport, ModelId = Model.Id });
            }
            public void Dispose()
            {
                CheckWorker();
                DisposeThread = Environment.CurrentManagedThreadId;
                Disposed.Set();
            }
            internal void DisposeSignals() { Idle.Dispose(); Disposed.Dispose(); notificationReady.Dispose(); }
        }
    }
}
