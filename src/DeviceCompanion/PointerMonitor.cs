// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace DeviceCompanion
{
    // This worker is the sole owner of its device. Events run on the worker;
    // subscribers must post to the UI and must not block waiting for requests.
    // A verified online request emits SnapshotReceived, then latest telemetry.
    // Offline/unknown refreshes complete successfully with null, without a snapshot.
    // Consume snapshots through the event ONLY; task results are not another UI
    // update (a still newer notification may have arrived before an await resumes).
    public sealed class PointerMonitor
    {
        private sealed class Request
        {
            internal Func<IPeripheralDriver, PointerSnapshot> Execute;
            internal bool ReselectTransport;
            internal readonly TaskCompletionSource<PointerSnapshot> Completion = new TaskCompletionSource<PointerSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        private readonly object gate = new object();
        private readonly Queue<Request> requests = new Queue<Request>();
        private readonly TaskCompletionSource<bool> stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Stopwatch clock;
        private readonly Func<long> elapsedMilliseconds;
        private readonly Action<object, int> waitForWork;
        private IDiagnosticSink diagnostics;
        private DeviceAdmission admission;
        private bool unavailableReported;
        private bool failureLogged;
        private bool started;
        private bool stopping;
        private bool live = true;
        private int reconciliationSeconds = 30;
        // Worker-only state.
        private IPeripheralDriver device;
        private readonly PeripheralRegistry registry;
        private volatile PeripheralDefinition activeModel;
        public PeripheralDefinition ActiveModel => activeModel;
        private bool inCommand;
        private long reconnectAt;
        private long lastSnapshotAt;
        private bool refreshDue;
        private bool hasConnectionReading;
        private PointerConnectionState connectionState;
        private PointerTransport connectionTransport;
        private string connectionModelId;
        private string connectionPhysicalId;
        // Worker-only Bluetooth input fallback. The BLE mode exposes no vendor
        // control collection, so it never owns an IPeripheralDriver.
        private string bluetoothModelId;
        private string bluetoothPhysicalId;
        private bool bluetoothFallback;

        public event Action<PointerSnapshot> SnapshotReceived;
        public event Action<int> StageChanged;
        public event Action<BatteryReading> BatteryChanged;
        public event Action<ConnectionReading> ConnectionChanged;
        public event Action<string> Unavailable;

        public PointerMonitor() : this(PeripheralRegistry.Default, null, null) { }

        internal PointerMonitor(PeripheralRegistry registry, Func<long> elapsedMilliseconds = null,
            Action<object, int> waitForWork = null, IDiagnosticSink diagnostics = null)
        {
            this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
            this.elapsedMilliseconds = elapsedMilliseconds;
            this.waitForWork = waitForWork;
            this.diagnostics = diagnostics;
            if (elapsedMilliseconds == null) clock = Stopwatch.StartNew();
        }

        // The shell attaches the sink before Start; driver faults then reach one place.
        internal void AttachDiagnostics(IDiagnosticSink sink) { diagnostics = sink; }

        // A null admission keeps allow-all behavior for direct monitor tests.
        internal void SetAdmission(DeviceAdmission value)
        {
            admission = value;
            if (value != null) value.Changed += Wake;
        }

        private void Wake()
        {
            // An explicit accept retries now instead of waiting out the
            // discovery backoff the gate scheduled.
            reconnectAt = 0;
            lock (gate) { Monitor.PulseAll(gate); }
        }

        private long ElapsedMilliseconds => elapsedMilliseconds == null ? clock.ElapsedMilliseconds : elapsedMilliseconds();

        // Session counters are optional: any sink accepts the events, only the state counts.
        private DiagnosticsState Counters => diagnostics as DiagnosticsState;

        private void Log(DiagnosticLevel level, string kind, string reason, string detail, string display)
        {
            IDiagnosticSink sink = diagnostics;
            if (sink != null) sink.Write(level, kind, reason, detail, display);
        }

        public void Start()
        {
            lock (gate)
            {
                if (stopping) throw new ObjectDisposedException("PointerMonitor");
                if (started) return;
                started = true;
                Thread worker = new Thread(Work);
                worker.IsBackground = true;
                worker.Name = "Device Companion pointer monitor";
                worker.Start();
            }
        }

        public void Configure(bool live, int reconciliationSeconds)
        {
            if (reconciliationSeconds < 5 || reconciliationSeconds > 300)
                throw new ArgumentOutOfRangeException("reconciliationSeconds", L.Get("Device.ReconcileRange"));
            bool changed;
            lock (gate)
            {
                if (stopping) throw new ObjectDisposedException("PointerMonitor");
                changed = this.live != live;
                this.live = live;
                this.reconciliationSeconds = reconciliationSeconds;
                Monitor.PulseAll(gate);
            }
            if (!changed) return;
            Log(DiagnosticLevel.Info, "monitor", live ? "resumed" : "paused", "live=" + (live ? "on" : "off"),
                L.Get(live ? "Views.Diagnostics.MonitorResumed" : "Views.Diagnostics.MonitorPaused"));
        }

        public Task<PointerSnapshot> RefreshAsync()
        {
            return Enqueue(delegate(IPeripheralDriver current) { return current.ReadSnapshot(); }, true);
        }

        public Task<PointerSnapshot> ApplyAsync(PointerSnapshot expected, int[] dpi, int stage, int polling)
        {
            if (expected == null) throw new ArgumentNullException("expected");
            registry.ValidateRequested(expected, dpi, stage, polling);
            // Freeze caller-owned arrays before crossing threads. The raw snapshot
            // is never rebuilt from a displayed stage or an inferred checksum.
            PointerSnapshot frozen = new PointerSnapshot
            {
                Model = expected.Model,
                DevicePath = expected.DevicePath, Firmware = expected.Firmware,
                PhysicalId = expected.PhysicalId, SessionIdentity = expected.SessionIdentity,
                Transport = expected.Transport,
                RawSettings = expected.RawSettings == null ? null : (byte[])expected.RawSettings.Clone(),
                ConnectionIdentity = expected.ConnectionIdentity, ConnectionGeneration = expected.ConnectionGeneration
            };
            int[] requestedDpi = (int[])dpi.Clone();
            return Enqueue(delegate(IPeripheralDriver current) { return current.Apply(frozen, requestedDpi, stage, polling); });
        }

        private Task<PointerSnapshot> Enqueue(Func<IPeripheralDriver, PointerSnapshot> operation, bool reselectTransport = false)
        {
            Request request = new Request { Execute = operation, ReselectTransport = reselectTransport };
            lock (gate)
            {
                if (stopping) throw new ObjectDisposedException("PointerMonitor");
                if (!started) throw new InvalidOperationException(L.Get("Device.StartMonitor"));
                requests.Enqueue(request);
                Monitor.PulseAll(gate);
            }
            return request.Completion.Task;
        }

        public Task StopAsync()
        {
            lock (gate)
            {
                stopping = true;
                CancelPending();
                Monitor.PulseAll(gate);
                if (!started) stopped.TrySetResult(true);
                return stopped.Task;
            }
        }

        private void CancelPending()
        {
            while (requests.Count != 0)
            {
                Request pending = requests.Dequeue();
                pending.Completion.TrySetCanceled();
            }
        }

        private bool IsStopping()
        {
            lock (gate) { return stopping; }
        }

        private void Work()
        {
            try
            {
                bool watching;
                int watchedInterval;
                lock (gate) { watching = live; watchedInterval = reconciliationSeconds; }
                Log(DiagnosticLevel.Info, "monitor", "started",
                    "live=" + (watching ? "on" : "off") + " interval=" + watchedInterval + "s models=" + registry.Models.Count,
                    L.Get("Views.Diagnostics.MonitorStarted", watching ? "on" : "off", watchedInterval, registry.Models.Count));
                PublishConnection(new ConnectionReading { State = PointerConnectionState.Unknown, ObservedAt = DateTime.UtcNow });
                while (true)
                {
                    Request request = null;
                    bool watch;
                    int interval;
                    lock (gate)
                    {
                        if (stopping) break;
                        watch = live;
                        interval = reconciliationSeconds;
                        if (requests.Count != 0) request = requests.Dequeue();
                    }
                    if (!watch) CloseDevice();
                    if (request != null)
                    {
                        Execute(request);
                        continue;
                    }
                    if (!watch)
                    {
                        WaitForWork(Timeout.Infinite);
                        continue;
                    }
                    if (device == null)
                    {
                        long delay = reconnectAt - ElapsedMilliseconds;
                        if (delay > 0) { WaitForWork((int)Math.Min(delay, 3000)); continue; }
                        Execute(null);
                        continue;
                    }
                    if (refreshDue || ElapsedMilliseconds - lastSnapshotAt >= interval * 1000L)
                    {
                        Execute(null);
                        continue;
                    }
                    try { device.ReadNotification(150); }
                    catch (Exception ex) { Disconnect(ex); }
                }
            }
            finally
            {
                CloseDevice();
                lock (gate)
                {
                    stopping = true;
                    CancelPending();
                }
                // No continuations are run under gate or before releasing HID.
                stopped.TrySetResult(true);
            }
        }

        private void WaitForWork(int milliseconds)
        {
            lock (gate)
            {
                if (stopping || requests.Count != 0) return;
                // Avoid losing Configure's wake-up between the loop and this wait.
                if (milliseconds == Timeout.Infinite && live) return;
                if (milliseconds != Timeout.Infinite && !live) return;
                if (waitForWork == null) Monitor.Wait(gate, milliseconds);
                else waitForWork(gate, milliseconds);
            }
        }

        private void Execute(Request request)
        {
            PointerSnapshot result = null;
            Exception error = null;
            long attemptStarted = ElapsedMilliseconds;
            inCommand = true;
            refreshDue = false;
            try
            {
                // Explicit Refresh is the safe transport cutover boundary. The
                // sole worker cannot close a handle in the middle of Apply;
                // periodic reconciliations keep their existing handle.
                if (request != null && request.ReselectTransport) CloseDevice();
                if (device == null)
                {
                    if (bluetoothFallback && registry.TryDiscoverBluetoothInput(out PeripheralDefinition activeBluetooth, out PeripheralInputIdentity activeInput))
                    {
                        UseBluetooth(activeBluetooth, activeInput);
                        return;
                    }
                    bluetoothFallback = false;
                    // Identify without opening: a recognized but unadded device
                    // must never cost a HID handle or a read-failure row.
                    PeripheralDefinition discovered = null;
                    try { discovered = registry.Discover().Model; }
                    catch (ReceiverNotFoundException) { }
                    if (discovered == null && registry.TryDiscoverBluetoothInput(out PeripheralDefinition inputModel, out _))
                        discovered = inputModel;
                    if (discovered == null)
                    {
                        reconnectAt = ElapsedMilliseconds + 3000;
                        return;
                    }
                    if (admission != null && !admission.IsAccepted(discovered.Id))
                    {
                        admission.Detect(new DeviceCandidate(discovered.Id, discovered.DisplayName, discovered.Manufacturer));
                        reconnectAt = ElapsedMilliseconds + 3000;
                        return;
                    }
                    try
                    {
                        device = registry.Open();
                        device.AttachDiagnostics(diagnostics);
                        Counters?.NoteConnect(true);
                        Log(DiagnosticLevel.Info, "device", "opened",
                            "model=" + device.Model.Id + " transport=" + device.Transport,
                            L.Get("Views.Diagnostics.DeviceOpened", device.Model.DisplayName, DiagnosticsState.TransportLabel(device.Transport.ToString())));
                        bluetoothModelId = null; bluetoothPhysicalId = null;
                        activeModel = device.Model;
                        device.StageChanged += OnStageChanged;
                        device.BatteryChanged += OnBatteryChanged;
                        device.ConnectionChanged += OnConnectionChanged;
                    }
                    catch (ReceiverNotFoundException) when (registry.TryDiscoverBluetoothInput(out PeripheralDefinition foundModel, out PeripheralInputIdentity foundInput))
                    {
                        Counters?.NoteConnect(false);
                        Counters?.NoteRead(false, ElapsedMilliseconds - attemptStarted);
                        UseBluetooth(foundModel, foundInput);
                        return;
                    }
                }
                result = request == null ? device.ReadSnapshot() : request.Execute(device);
                Counters?.NoteRead(true, ElapsedMilliseconds - attemptStarted);
                if (failureLogged)
                {
                    failureLogged = false;
                    Log(DiagnosticLevel.Info, "device", "recovered", "transport=" + device.Transport,
                        L.Get("Views.Diagnostics.DeviceRecovered"));
                }
                unavailableReported = false;
                // A receiver can stay enumerated while the mouse is switched to
                // Bluetooth. Prefer Bluetooth input only after the control channel
                // fails to report the mouse online.
                if (result == null && device.Connection.State != PointerConnectionState.PointerOnline &&
                    registry.TryDiscoverBluetoothInput(out PeripheralDefinition bluetoothModel, out PeripheralInputIdentity bluetoothInput))
                {
                    CloseDevice();
                    UseBluetooth(bluetoothModel, bluetoothInput);
                    return;
                }
                lastSnapshotAt = ElapsedMilliseconds;
                if (result != null && !IsStopping())
                {
                    refreshDue = false;
                    Raise(SnapshotReceived, result);
                    if (device.Battery.HasValue) Raise(BatteryChanged, device.Battery.Current);
                    int stage;
                    if (device.Notifications.TryGetAfter(result.NotificationRevision, out stage))
                        Raise(StageChanged, stage);
                }
                // A wake seen during a discarded read is reconciled on the next
                // worker iteration, never recursively inside an event callback.
                if (result == null && device.Connection.State == PointerConnectionState.PointerOnline)
                    refreshDue = true;
            }
            catch (Exception ex)
            {
                error = ex;
                if (device == null) Counters?.NoteConnect(false);
                Counters?.NoteRead(false, ElapsedMilliseconds - attemptStarted);
                if (device != null && device.IsConnected && ex is InvalidOperationException)
                {
                    ReportFailure(ex, false, device.Transport);
                    if (!IsStopping()) Raise(Unavailable, ex.Message);
                }
                else Disconnect(ex);
            }
            finally
            {
                inCommand = false;
                bool cancel;
                bool close;
                lock (gate)
                {
                    cancel = stopping;
                    close = !live || stopping;
                }
                if (close) CloseDevice();
                if (request != null)
                {
                    // Asynchronous continuations cannot block the sole HID owner.
                    if (cancel) request.Completion.TrySetCanceled();
                    else if (error != null) request.Completion.TrySetException(error);
                    else request.Completion.TrySetResult(result);
                }
            }
        }

        private void OnStageChanged(int stage)
        {
            if (!inCommand && device != null && device.Connection.TelemetryCurrent && !IsStopping()) Raise(StageChanged, stage);
        }

        private void OnBatteryChanged(BatteryReading reading)
        {
            if (!inCommand && device != null && device.Connection.TelemetryCurrent && !IsStopping()) Raise(BatteryChanged, reading);
        }

        private void OnConnectionChanged(ConnectionReading reading)
        {
            refreshDue = reading.State == PointerConnectionState.PointerOnline;
            // Do not defer these through inCommand: an offline/online pair is a
            // real history gap even if both arrive while a query is pending.
            PublishConnection(reading);
        }

        private void PublishConnection(ConnectionReading reading)
        {
            if (hasConnectionReading && connectionState == reading.State && connectionTransport == reading.Transport &&
                connectionModelId == reading.ModelId && connectionPhysicalId == reading.PhysicalId) return;
            hasConnectionReading = true;
            connectionState = reading.State;
            connectionTransport = reading.Transport;
            connectionModelId = reading.ModelId;
            connectionPhysicalId = reading.PhysicalId;
            Log(DiagnosticLevel.Info, "connection", "state", connectionState.ToString(),
                DiagnosticsState.ConnectionLabel(connectionState.ToString()));
            if (!IsStopping()) Raise(ConnectionChanged, reading);
        }

        private void UseBluetooth(PeripheralDefinition model, PeripheralInputIdentity input)
        {
            bluetoothFallback = true;
            bluetoothModelId = model.Id;
            bluetoothPhysicalId = input.PhysicalId;
            activeModel = model;
            reconnectAt = ElapsedMilliseconds + 3000;
            Counters?.NoteBluetoothFallback();
            Counters?.NoteReconnect();
            Log(DiagnosticLevel.Warning, "device", "bluetooth-fallback", "transport=Bluetooth model=" + model.Id,
                L.Get("Views.Diagnostics.BluetoothFallback"));
            PublishConnection(new ConnectionReading {
                State = PointerConnectionState.PointerOnline, ModelId = model.Id,
                Transport = PointerTransport.Bluetooth, PhysicalId = bluetoothPhysicalId, ObservedAt = DateTime.UtcNow });
        }

        private void Disconnect(Exception error)
        {
            bool bluetooth = device == null && bluetoothModelId != null;
            bool connecting = device == null && !bluetooth;
            PointerTransport failedTransport = device == null ? (bluetooth ? PointerTransport.Bluetooth : PointerTransport.Unknown) : device.Transport;
            string failedModelId = device?.Model.Id ?? bluetoothModelId;
            string failedPhysicalId = device == null ? bluetoothPhysicalId : null;
            ReportFailure(error, connecting, failedTransport);
            Counters?.NoteReconnect();
            CloseDevice();
            refreshDue = false;
            reconnectAt = ElapsedMilliseconds + 3000;
            bluetoothModelId = null; bluetoothPhysicalId = null; bluetoothFallback = false;
            if (bluetooth) activeModel = null;
            PublishConnection(new ConnectionReading {
                State = failedTransport == PointerTransport.UsbCable || failedTransport == PointerTransport.Bluetooth ? PointerConnectionState.PointerOffline :
                    error is ReceiverNotFoundException ? PointerConnectionState.ReceiverMissing : PointerConnectionState.ReceiverUnavailable,
                ModelId = failedModelId, Transport = failedTransport, PhysicalId = failedPhysicalId, ObservedAt = DateTime.UtcNow });
            if (!IsStopping()) Raise(Unavailable, error.Message);
        }

        // One warning per failure streak plus a single escalation, so a retrying
        // transport cannot flood the timeline with identical rows.
        private void ReportFailure(Exception error, bool connecting, PointerTransport failedTransport)
        {
            if (!failureLogged)
            {
                failureLogged = true;
                Log(DiagnosticLevel.Warning, "device", connecting ? "connect-failed" : "read-failed",
                    DiagnosticFault.Detail(error) + " transport=" + failedTransport + " consecutive=" + (Counters == null ? 0 : Counters.ConsecutiveFailures),
                    L.Get("Views.Diagnostics.DeviceFailed", DiagnosticsState.TransportLabel(failedTransport.ToString())));
            }
            if (unavailableReported || Counters == null || Counters.ConsecutiveFailures < 3) return;
            unavailableReported = true;
            Log(DiagnosticLevel.Error, "monitor", "unavailable",
                "consecutive=" + Counters.ConsecutiveFailures + " transport=" + failedTransport,
                L.Get("Views.Diagnostics.DevicePersistent"));
        }

        private void CloseDevice()
        {
            if (device == null) return;
            Log(DiagnosticLevel.Info, "device", "closed", "model=" + device.Model.Id, L.Get("Views.Diagnostics.DeviceClosed"));
            device.StageChanged -= OnStageChanged;
            device.BatteryChanged -= OnBatteryChanged;
            device.ConnectionChanged -= OnConnectionChanged;
            device.Dispose();
            device = null;
            activeModel = null;
        }

        private void Raise<T>(Action<T> handler, T value)
        {
            if (handler == null) return;
            // Enumerating the invocation list avoids a per-notification array.
            // One failed subscriber must not starve subsequent consumers.
            foreach (Action<T> subscriber in Delegate.EnumerateInvocationList(handler))
            {
                if (IsStopping()) return;
                try { subscriber(value); }
                catch (Exception ex)
                {
                    Log(DiagnosticLevel.Warning, "monitor", "subscriber-fault", DiagnosticFault.Detail(ex), L.Get("Views.Diagnostics.SubscriberFault"));
                }
            }
        }
    }
}
