// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Threading.Tasks;

namespace DeviceCompanion
{
    // Adapter that gives the G535 audio codec the uniform session shape.
    internal sealed class AudioSession : IPeripheralSession, IAudioSession
    {
        private readonly IHeadsetMonitor monitor;
        private readonly PeripheralSessionState state = new PeripheralSessionState();

        internal AudioSession(HeadsetDefinition profile, IHeadsetMonitor monitor)
        {
            Profile = profile ?? throw new ArgumentNullException(nameof(profile));
            this.monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
            monitor.ReadingReceived += OnReading;
            monitor.ConnectionChanged += OnConnection;
        }

        public IPeripheralProfile Profile { get; }
        public PeripheralSessionState State => state;
        public event Action Changed;
        public event Action<HeadsetReading> ReadingReceived;
        public event Action<HeadsetConnection> ConnectionChanged;
        public IPointerSession Pointer => null;
        public IAudioSession Audio => this;

        public void Start() => monitor.Start();
        public Task StopAsync() => monitor.StopAsync();
        public void Configure(bool live, int reconciliationSeconds) => monitor.Configure(live, reconciliationSeconds);
        public void AttachDiagnostics(IDiagnosticSink sink) => monitor.AttachDiagnostics(sink);
        public void SetAdmission(DeviceAdmission admission) => monitor.SetAdmission(admission);
        public Task RefreshAsync() => Task.CompletedTask;
        public Task ApplyAsync(int micPercent, int autoOffMinutes) => monitor.ApplyAsync(micPercent, autoOffMinutes);

        private void OnReading(HeadsetReading reading)
        {
            state.Connected = true;
            state.EverConnected = true;
            state.BatteryPercent = reading.Percent;
            state.Charging = reading.Charging;
            state.ObservedAt = reading.ObservedAt;
            Raise(Changed);
            Action<HeadsetReading> handler = ReadingReceived;
            if (handler != null) handler(reading);
        }

        private void OnConnection(HeadsetConnection reading)
        {
            state.Connected = reading.Connected;
            if (reading.Connected) state.EverConnected = true;
            else state.BatteryPercent = -1;
            state.ObservedAt = reading.ObservedAt;
            Raise(Changed);
            Action<HeadsetConnection> handler = ConnectionChanged;
            if (handler != null) handler(reading);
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
