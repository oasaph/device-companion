// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DeviceCompanion
{
    // Independent worker for headset receivers, so a mouse session and a
    // headset session never share a handle, a thread or a failure domain.
    // Events run on the worker; subscribers must post to the UI.
    public sealed class HeadsetMonitor : IHeadsetMonitor
    {
        private sealed class Command
        {
            internal Action<HeadsetDevice> Run;
            internal int MicPercent, AutoOffMinutes;
            internal readonly TaskCompletionSource<bool> Completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);
        private readonly IHidBackend backend;
        private readonly object gate = new object();
        private readonly TaskCompletionSource<bool> stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Queue<Command> commands = new Queue<Command>();
        private IDiagnosticSink diagnostics;
        private DeviceAdmission admission;
        private HeadsetDevice device;
        private bool started, stopping, live = true, failureLogged;
        private int intervalSeconds = 30, loggedPercent = -2;
        private bool loggedCharging;

        internal event Action<HeadsetReading> ReadingReceived;
        internal event Action<HeadsetConnection> ConnectionChanged;

        event Action<HeadsetReading> IHeadsetMonitor.ReadingReceived
        {
            add { ReadingReceived += value; }
            remove { ReadingReceived -= value; }
        }

        event Action<HeadsetConnection> IHeadsetMonitor.ConnectionChanged
        {
            add { ConnectionChanged += value; }
            remove { ConnectionChanged -= value; }
        }

        // A null admission keeps allow-all behavior for direct monitor tests.
        internal void SetAdmission(DeviceAdmission value)
        {
            lock (gate) { admission = value; }
            if (value != null) value.Changed += Wake;
        }

        private void Wake()
        {
            lock (gate) { Monitor.PulseAll(gate); }
        }

        void IHeadsetMonitor.AttachDiagnostics(IDiagnosticSink sink) { AttachDiagnostics(sink); }

        void IHeadsetMonitor.SetAdmission(DeviceAdmission value) { SetAdmission(value); }

        Task IHeadsetMonitor.ApplyAsync(int micPassthrough, int autoOffMinutes) => ApplyAsync(micPassthrough, autoOffMinutes);

        public HeadsetMonitor() : this(PlatformServices.Current.Hid, null) { }

        internal HeadsetMonitor(IHidBackend backend, IDiagnosticSink diagnostics = null)
        {
            this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
            this.diagnostics = diagnostics;
        }

        internal void AttachDiagnostics(IDiagnosticSink sink) { diagnostics = sink; }

        public void Start()
        {
            lock (gate)
            {
                if (stopping) throw new ObjectDisposedException("HeadsetMonitor");
                if (started) return;
                started = true;
                var worker = new Thread(Work);
                worker.IsBackground = true;
                worker.Name = "Device Companion headset monitor";
                worker.Start();
            }
        }

        public void Configure(bool live, int reconciliationSeconds)
        {
            if (reconciliationSeconds < 5 || reconciliationSeconds > 300)
                throw new ArgumentOutOfRangeException("reconciliationSeconds", L.Get("Device.ReconcileRange"));
            lock (gate)
            {
                if (stopping) throw new ObjectDisposedException("HeadsetMonitor");
                this.live = live;
                intervalSeconds = reconciliationSeconds;
                Monitor.PulseAll(gate);
            }
        }

        public Task StopAsync()
        {
            lock (gate)
            {
                stopping = true;
                CancelCommands();
                Monitor.PulseAll(gate);
                if (!started) stopped.TrySetResult(true);
                return stopped.Task;
            }
        }

        // Writes run on the owning worker, between reads, so a command can
        // never interleave with a pending query on the same handle.
        internal Task ApplyAsync(int micPassthrough, int autoOffMinutes)
        {
            if (micPassthrough < HeadsetSettings.MicPassthroughMinimum || micPassthrough > HeadsetSettings.MicPassthroughMaximum)
                throw new ArgumentOutOfRangeException(nameof(micPassthrough));
            if (!HeadsetSettings.IsAutoOff(autoOffMinutes)) throw new ArgumentOutOfRangeException(nameof(autoOffMinutes));
            var command = new Command
            {
                MicPercent = micPassthrough,
                AutoOffMinutes = autoOffMinutes,
                Run = device =>
                {
                    device.SetMicPassthrough(micPassthrough);
                    device.SetAutoOff(autoOffMinutes);
                }
            };
            lock (gate)
            {
                if (stopping) throw new ObjectDisposedException("HeadsetMonitor");
                if (!started) throw new InvalidOperationException(L.Get("Device.StartMonitor"));
                commands.Enqueue(command);
                Monitor.PulseAll(gate);
            }
            return command.Completion.Task;
        }

        private void CancelCommands()
        {
            while (commands.Count != 0) commands.Dequeue().Completion.TrySetCanceled();
        }

        private void Work()
        {
            try
            {
                while (true)
                {
                    bool watch;
                    int interval;
                    Command command = null;
                    lock (gate)
                    {
                        if (stopping) break;
                        watch = live;
                        interval = intervalSeconds;
                        if (commands.Count != 0) command = commands.Dequeue();
                    }
                    if (command != null)
                    {
                        try
                        {
                            // Settings controls stay hidden until the headset is
                            // seen, so this is defensive: never open an unadded device.
                            if (!Admit())
                            {
                                command.Completion.TrySetCanceled();
                                Wait((int)RetryDelay.TotalMilliseconds);
                                continue;
                            }
                            if (device == null)
                            {
                                HeadsetReading probe = Open();
                                Raise(ReadingReceived, probe);
                            }
                            command.Run(device);
                            failureLogged = false;
                            Log(DiagnosticLevel.Info, "headset", "settings",
                                "mic=" + command.MicPercent + " auto-off=" + command.AutoOffMinutes,
                                L.Get("Views.Diagnostics.HeadsetSettings", command.MicPercent, command.AutoOffMinutes));
                            command.Completion.TrySetResult(true);
                            bool release;
                            lock (gate) { release = !live || stopping; }
                            if (release) Close();
                        }
                        catch (Exception error)
                        {
                            ReportFailure(error);
                            Close();
                            command.Completion.TrySetException(error);
                            Wait((int)RetryDelay.TotalMilliseconds);
                        }
                        continue;
                    }
                    if (!watch)
                    {
                        Close();
                        Wait(Timeout.Infinite);
                        continue;
                    }
                    try
                    {
                        if (!Admit())
                        {
                            Wait((int)RetryDelay.TotalMilliseconds);
                            continue;
                        }
                        HeadsetReading reading = device == null
                            ? Open()
                            : device.Read(HeadsetDefinition.ReadTimeoutMilliseconds);
                        failureLogged = false;
                        if (reading.Percent != loggedPercent || reading.Charging != loggedCharging)
                        {
                            loggedPercent = reading.Percent;
                            loggedCharging = reading.Charging;
                            Log(DiagnosticLevel.Info, "headset", "battery",
                                "percent=" + reading.Percent + " charging=" + (reading.Charging ? "on" : "off") + " mv=" + reading.Millivolts,
                                L.Get("Views.Diagnostics.HeadsetBattery", reading.Percent,
                                    L.Get(reading.Charging ? "Shell.HeadsetCharging" : "Shell.HeadsetOnBattery")));
                        }
                        Raise(ReadingReceived, reading);
                        Wait(interval * 1000);
                    }
                    catch (Exception error)
                    {
                        ReportFailure(error);
                        Close();
                        Wait((int)RetryDelay.TotalMilliseconds);
                    }
                }
            }
            finally
            {
                Close();
                lock (gate) { stopping = true; CancelCommands(); }
                stopped.TrySetResult(true);
            }
        }

        // Enumeration only identifies the endpoint; nothing is opened for a
        // device the user has not added. A discovery failure is not a read
        // failure here, so an unadded device stays quiet in the timeline.
        private bool Admit()
        {
            DeviceAdmission value = admission;
            if (value == null || value.IsAccepted(HeadsetDefinition.Instance.Id)) return true;
            try
            {
                if (HeadsetDefinition.Instance.Candidates(backend).Count != 0)
                    value.Detect(new DeviceCandidate(HeadsetDefinition.Instance.Id, HeadsetDefinition.Instance.DisplayName, HeadsetDefinition.Instance.Manufacturer));
            }
            catch (Exception) { }
            return false;
        }

        private HeadsetReading Open()
        {
            Exception failure = null;
            foreach (HidEndpoint endpoint in HeadsetDefinition.Instance.Candidates(backend))
            {
                IHidReportTransport transport = null;
                try
                {
                    transport = backend.Open(endpoint);
                    var candidate = new HeadsetDevice(transport);
                    HeadsetReading reading = candidate.Read(HeadsetDefinition.ReadTimeoutMilliseconds);
                    transport = null;
                    device = candidate;
                    failureLogged = false;
                    Log(DiagnosticLevel.Info, "headset", "opened",
                        "model=" + HeadsetDefinition.Instance.Id + " usage=" + endpoint.UsagePage.ToString("x4") + ":" + endpoint.Usage.ToString("x4"),
                        L.Get("Views.Diagnostics.HeadsetOpened", HeadsetDefinition.Instance.DisplayName));
                    Raise(ConnectionChanged, Connected(true));
                    return reading;
                }
                catch (Exception error)
                {
                    failure = error;
                    transport?.Dispose();
                }
            }
            throw failure ?? new ReceiverNotFoundException(L.Get("Headset.NotDetected"));
        }

        private void ReportFailure(Exception error)
        {
            // Record before publishing: a subscriber that reacts to the
            // disconnected event can rely on the log already containing it.
            if (!failureLogged)
            {
                failureLogged = true;
                Log(DiagnosticLevel.Warning, "headset", "read-failed", DiagnosticFault.Detail(error),
                    L.Get("Views.Diagnostics.HeadsetReadFailed", DiagnosticFault.Reason(error)));
            }
            Raise(ConnectionChanged, Connected(false));
        }

        private static HeadsetConnection Connected(bool connected) => new HeadsetConnection
        {
            ModelId = HeadsetDefinition.Instance.Id,
            Connected = connected,
            ObservedAt = DateTime.UtcNow
        };

        private void Close()
        {
            HeadsetDevice current = device;
            device = null;
            if (current != null)
            {
                Log(DiagnosticLevel.Info, "headset", "closed", "model=" + HeadsetDefinition.Instance.Id,
                    L.Get("Views.Diagnostics.HeadsetClosed", HeadsetDefinition.Instance.DisplayName));
                current.Dispose();
            }
        }

        private void Wait(int milliseconds)
        {
            lock (gate)
            {
                if (stopping || commands.Count != 0) return;
                if (milliseconds == Timeout.Infinite && live) return;
                if (milliseconds != Timeout.Infinite && !live) return;
                Monitor.Wait(gate, milliseconds);
            }
        }

        private void Log(DiagnosticLevel level, string kind, string reason, string detail, string display)
        {
            IDiagnosticSink sink = diagnostics;
            if (sink != null) sink.Write(level, kind, reason, detail, display);
        }

        private void Raise<T>(Action<T> handler, T value)
        {
            if (handler == null) return;
            foreach (Action<T> subscriber in Delegate.EnumerateInvocationList(handler))
            {
                lock (gate) { if (stopping) return; }
                try { subscriber(value); }
                catch (Exception error) { Log(DiagnosticLevel.Warning, "headset", "subscriber-fault", DiagnosticFault.Detail(error), L.Get("Views.Diagnostics.SubscriberFault")); }
            }
        }
    }
}
