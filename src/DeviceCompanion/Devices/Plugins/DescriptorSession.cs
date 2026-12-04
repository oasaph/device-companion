// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace DeviceCompanion
{
    // Read-only descriptor.v1 session: one background thread, one declared
    // output report per poll, one reply layout. No settings, no input, no code.
    internal sealed class DescriptorSession : IPeripheralSession
    {
        private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);
        internal const int ReadTimeoutMilliseconds = 1000;

        private readonly object gate = new object();
        private readonly Queue<TaskCompletionSource<bool>> commands = new Queue<TaskCompletionSource<bool>>();
        private readonly TaskCompletionSource<bool> stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly DescriptorDefinition definition;
        private readonly IHidBackend backend;
        private readonly Func<HidEndpoint, string> rejectEndpoint;
        private readonly PeripheralSessionState state = new PeripheralSessionState();
        private readonly Func<long> elapsedMilliseconds;
        private readonly Action<object, int> waitForWork;
        private readonly Stopwatch clock;
        private IDiagnosticSink diagnostics;
        private DeviceAdmission admission;
        private bool started, stopping, live = true, failureLogged, rejectLogged, connected;
        private int intervalSeconds = 30;
        private long nextPollAt;

        internal DescriptorSession(DescriptorDefinition definition, IHidBackend backend,
            Func<HidEndpoint, string> rejectEndpoint = null, IDiagnosticSink diagnostics = null,
            Func<long> elapsedMilliseconds = null, Action<object, int> waitForWork = null)
        {
            this.definition = definition ?? throw new ArgumentNullException(nameof(definition));
            this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
            this.rejectEndpoint = rejectEndpoint;
            this.diagnostics = diagnostics;
            this.elapsedMilliseconds = elapsedMilliseconds;
            this.waitForWork = waitForWork;
            if (elapsedMilliseconds == null) clock = Stopwatch.StartNew();
        }

        public IPeripheralProfile Profile => definition;
        public PeripheralSessionState State => state;
        public event Action Changed;
        public IPointerSession Pointer => null;
        public IAudioSession Audio => null;
        internal DescriptorDefinition Definition => definition;

        public void Start()
        {
            lock (gate)
            {
                if (stopping) throw new ObjectDisposedException("DescriptorSession");
                if (started) return;
                started = true;
                Thread worker = new Thread(Work);
                worker.IsBackground = true;
                worker.Name = "Device Companion descriptor monitor";
                worker.Start();
            }
        }

        public void Configure(bool live, int reconciliationSeconds)
        {
            if (reconciliationSeconds < 5 || reconciliationSeconds > 300)
                throw new ArgumentOutOfRangeException(nameof(reconciliationSeconds), L.Get("Device.ReconcileRange"));
            lock (gate)
            {
                if (stopping) throw new ObjectDisposedException("DescriptorSession");
                this.live = live;
                intervalSeconds = reconciliationSeconds;
                nextPollAt = 0;
                Monitor.PulseAll(gate);
            }
        }

        public void AttachDiagnostics(IDiagnosticSink sink) => diagnostics = sink;

        public void SetAdmission(DeviceAdmission admission)
        {
            this.admission = admission;
            if (admission != null) admission.Changed += Wake;
        }

        // An explicit accept retries now instead of waiting out the retry delay.
        private void Wake()
        {
            nextPollAt = 0;
            lock (gate) Monitor.PulseAll(gate);
        }

        public Task RefreshAsync()
        {
            var command = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (gate)
            {
                if (stopping) throw new ObjectDisposedException("DescriptorSession");
                if (!started) throw new InvalidOperationException(L.Get("Device.StartMonitor"));
                commands.Enqueue(command);
                nextPollAt = 0;
                Monitor.PulseAll(gate);
            }
            return command.Task;
        }

        public Task StopAsync()
        {
            lock (gate)
            {
                stopping = true;
                while (commands.Count != 0) commands.Dequeue().TrySetCanceled();
                Monitor.PulseAll(gate);
                if (!started) stopped.TrySetResult(true);
                return stopped.Task;
            }
        }

        private long Now => elapsedMilliseconds == null ? clock.ElapsedMilliseconds : elapsedMilliseconds();

        private void Work()
        {
            try
            {
                Log(DiagnosticLevel.Info, "plugin", "started", "model=" + definition.PersistedId,
                    L.Get("Views.Diagnostics.PluginStarted", definition.DisplayName));
                while (true)
                {
                    TaskCompletionSource<bool> command = null;
                    bool watch;
                    int interval;
                    long due;
                    lock (gate)
                    {
                        if (stopping) break;
                        watch = live;
                        interval = intervalSeconds;
                        if (commands.Count != 0) command = commands.Dequeue();
                        due = nextPollAt - Now;
                    }
                    if (!watch)
                    {
                        Wait(Timeout.Infinite);
                        continue;
                    }
                    if (command == null && due > 0)
                    {
                        Wait((int)Math.Min(due, 3000));
                        continue;
                    }
                    bool ok = Poll();
                    nextPollAt = Now + (ok ? interval * 1000L : (long)RetryDelay.TotalMilliseconds);
                    command?.TrySetResult(ok);
                }
            }
            finally
            {
                lock (gate)
                {
                    stopping = true;
                    while (commands.Count != 0) commands.Dequeue().TrySetCanceled();
                }
                stopped.TrySetResult(true);
            }
        }

        // One poll: enumerate, match exactly one endpoint, send one query, read.
        private bool Poll()
        {
            HidEndpoint endpoint = null;
            int count = 0;
            foreach (HidEndpoint candidate in backend.Enumerate())
                if (definition.Matches(candidate)) { endpoint = candidate; count++; }
            if (count == 0)
            {
                Offline();
                return false;
            }
            if (count > 1)
            {
                Reject("plugin-ambiguous", L.Get("Views.Diagnostics.PluginAmbiguous", definition.DisplayName));
                Offline();
                return false;
            }
            string rejected = rejectEndpoint?.Invoke(endpoint);
            if (rejected != null)
            {
                Reject(rejected, L.Get(rejected == "plugin-shadowed"
                    ? "Views.Diagnostics.PluginShadowed" : "Views.Diagnostics.PluginAmbiguous", definition.DisplayName));
                Offline();
                return false;
            }
            if (admission != null && !admission.IsAccepted(definition.PersistedId))
            {
                // Identify without opening: an unadded descriptor never costs a handle.
                admission.Detect(new DeviceCandidate(definition.PersistedId, definition.DisplayName, definition.Manufacturer));
                Offline();
                return false;
            }
            IHidReportTransport transport = null;
            long started = Now;
            try
            {
                transport = backend.Open(endpoint);
                transport.WritePayload(definition.Battery.Query, ReadTimeoutMilliseconds);
                byte[] reply = new byte[endpoint.InputPayloadBytes];
                long deadline = Now + ReadTimeoutMilliseconds;
                while (true)
                {
                    int remaining = (int)(deadline - Now);
                    if (remaining <= 0) throw new TimeoutException(L.Get("Views.Diagnostics.PluginTimeout"));
                    if (!transport.TryReadPayload(reply, remaining)) continue;
                    if (!DescriptorProtocol.TryDecode(definition.Battery, reply, out int percent, out bool charging)) continue;
                    Observe(percent, charging);
                    if (failureLogged)
                    {
                        failureLogged = false;
                        Log(DiagnosticLevel.Info, "plugin", "plugin-recovered", "model=" + definition.PersistedId + " elapsed=" + (Now - started),
                            L.Get("Views.Diagnostics.PluginRecovered", definition.DisplayName));
                    }
                    return true;
                }
            }
            catch (Exception error)
            {
                if (!failureLogged)
                {
                    failureLogged = true;
                    Log(DiagnosticLevel.Warning, "plugin", "plugin-read-failed",
                        DiagnosticFault.Detail(error) + " model=" + definition.PersistedId,
                        L.Get("Views.Diagnostics.PluginReadFailed", definition.DisplayName));
                }
                Offline();
                return false;
            }
            finally { transport?.Dispose(); }
        }

        private void Reject(string reason, string display)
        {
            if (rejectLogged) return;
            rejectLogged = true;
            Log(DiagnosticLevel.Warning, "plugin", reason, "model=" + definition.PersistedId, display);
        }

        private void Observe(int percent, bool charging)
        {
            connected = true;
            state.Connected = true;
            state.EverConnected = true;
            state.BatteryPercent = percent;
            state.Charging = charging;
            state.Transport = "USB";
            state.ObservedAt = DateTime.UtcNow;
            Raise(Changed);
        }

        private void Offline()
        {
            if (!connected) return;
            connected = false;
            state.Connected = false;
            state.BatteryPercent = -1;
            state.Charging = false;
            state.ObservedAt = DateTime.UtcNow;
            Raise(Changed);
        }

        private void Wait(int milliseconds)
        {
            lock (gate)
            {
                if (stopping || commands.Count != 0) return;
                if (milliseconds == Timeout.Infinite && live) return;
                if (milliseconds != Timeout.Infinite && !live) return;
                if (waitForWork == null) Monitor.Wait(gate, milliseconds);
                else waitForWork(gate, milliseconds);
            }
        }

        private void Log(DiagnosticLevel level, string kind, string reason, string detail, string display)
        {
            IDiagnosticSink sink = diagnostics;
            if (sink != null) sink.Write(level, kind, reason, detail, display);
        }

        private void Raise(Action handler)
        {
            if (handler == null) return;
            foreach (Action subscriber in Delegate.EnumerateInvocationList(handler))
            {
                lock (gate) { if (stopping) return; }
                try { subscriber(); }
                catch (Exception error)
                {
                    Log(DiagnosticLevel.Warning, "plugin", "subscriber-fault", DiagnosticFault.Detail(error), L.Get("Views.Diagnostics.SubscriberFault"));
                }
            }
        }
    }
}
