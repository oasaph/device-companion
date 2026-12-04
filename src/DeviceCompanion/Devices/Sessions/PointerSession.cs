// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Threading.Tasks;

namespace DeviceCompanion
{
    // Adapter that gives the verified pointer codec the uniform session shape.
    // No behavior change: every member forwards to the owning PointerMonitor.
    internal sealed class PointerSession : IPeripheralSession, IPointerSession
    {
        private readonly PointerMonitor monitor;
        private readonly PeripheralSessionState state = new PeripheralSessionState();

        internal PointerSession(PeripheralDefinition profile, PointerMonitor monitor)
        {
            Profile = profile ?? throw new ArgumentNullException(nameof(profile));
            this.monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
            monitor.SnapshotReceived += OnSnapshot;
            monitor.StageChanged += OnStage;
            monitor.BatteryChanged += OnBattery;
            monitor.ConnectionChanged += OnConnection;
            monitor.Unavailable += OnUnavailable;
        }

        public IPeripheralProfile Profile { get; }
        public PeripheralSessionState State => state;
        public event Action Changed;
        public event Action<PointerSnapshot> SnapshotReceived;
        public event Action<int> StageChanged;
        public event Action<BatteryReading> BatteryChanged;
        public event Action<ConnectionReading> ConnectionChanged;
        public event Action<string> Unavailable;
        public IPointerSession Pointer => this;
        public IAudioSession Audio => null;
        public PointerSnapshot Snapshot { get; private set; }
        public PeripheralDefinition ActiveModel => monitor.ActiveModel;

        public void Start() => monitor.Start();
        public Task StopAsync() => monitor.StopAsync();
        public void Configure(bool live, int reconciliationSeconds) => monitor.Configure(live, reconciliationSeconds);
        public void AttachDiagnostics(IDiagnosticSink sink) => monitor.AttachDiagnostics(sink);
        public void SetAdmission(DeviceAdmission admission) => monitor.SetAdmission(admission);
        public Task RefreshAsync() => monitor.RefreshAsync();
        public Task ApplyAsync(PointerSnapshot expected, int[] dpi, int stage, int polling) =>
            monitor.ApplyAsync(expected, dpi, stage, polling);

        private void OnSnapshot(PointerSnapshot value)
        {
            Snapshot = value;
            state.Connected = true;
            state.EverConnected = true;
            state.BatteryPercent = value.BatteryPercent;
            state.Charging = value.Charging;
            state.Transport = value.Transport.ToString();
            state.ObservedAt = value.ObservedAt;
            Raise(Changed);
            Action<PointerSnapshot> handler = SnapshotReceived;
            if (handler != null) handler(value);
        }

        private void OnStage(int stage)
        {
            Action<int> handler = StageChanged;
            if (handler != null) handler(stage);
        }

        private void OnBattery(BatteryReading reading)
        {
            state.BatteryPercent = reading.Percent;
            state.Charging = reading.Charging;
            state.ObservedAt = reading.ObservedAt;
            Raise(Changed);
            Action<BatteryReading> handler = BatteryChanged;
            if (handler != null) handler(reading);
        }

        private void OnConnection(ConnectionReading reading)
        {
            state.Connected = reading.State == PointerConnectionState.PointerOnline;
            if (state.Connected) state.EverConnected = true;
            if (!state.Connected) state.BatteryPercent = -1;
            state.Transport = reading.Transport.ToString();
            state.ObservedAt = reading.ObservedAt;
            Raise(Changed);
            Action<ConnectionReading> handler = ConnectionChanged;
            if (handler != null) handler(reading);
        }

        private void OnUnavailable(string error)
        {
            Action<string> handler = Unavailable;
            if (handler != null) handler(error);
        }

        private void Raise(Action handler)
        {
            if (handler == null) return;
            foreach (Action subscriber in Delegate.EnumerateInvocationList(handler))
            {
                try { subscriber(); }
                catch (Exception) { }
            }
        }
    }
}
