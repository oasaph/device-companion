// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Threading.Tasks;

namespace DeviceCompanion
{
    // One shell-visible value per device, written on the session worker.
    internal sealed class PeripheralSessionState
    {
        internal bool Connected { get; set; }
        internal bool EverConnected { get; set; }
        internal int BatteryPercent { get; set; } = -1;
        internal bool Charging { get; set; }
        internal string Transport { get; set; } = "";
        internal DateTime ObservedAt { get; set; }
    }

    // The uniform contract the shell renders: a profile, one live state and the
    // optional feature seams a codec provides. Workers raise Changed; the shell
    // posts to the UI thread.
    internal interface IPeripheralSession
    {
        IPeripheralProfile Profile { get; }
        PeripheralSessionState State { get; }
        event Action Changed;
        void Start();
        Task StopAsync();
        void Configure(bool live, int reconciliationSeconds);
        void AttachDiagnostics(IDiagnosticSink sink);
        void SetAdmission(DeviceAdmission admission);
        Task RefreshAsync();
        IPointerSession Pointer { get; }
        IAudioSession Audio { get; }
    }

    // Pointer-only features: a verified settings surface and input observation.
    internal interface IPointerSession
    {
        event Action<PointerSnapshot> SnapshotReceived;
        event Action<int> StageChanged;
        event Action<BatteryReading> BatteryChanged;
        event Action<ConnectionReading> ConnectionChanged;
        event Action<string> Unavailable;
        PointerSnapshot Snapshot { get; }
        PeripheralDefinition ActiveModel { get; }
        Task ApplyAsync(PointerSnapshot expected, int[] dpi, int stage, int polling);
    }

    // Audio-only features: write-only settings and battery readings.
    internal interface IAudioSession
    {
        event Action<HeadsetReading> ReadingReceived;
        event Action<HeadsetConnection> ConnectionChanged;
        Task ApplyAsync(int micPercent, int autoOffMinutes);
    }
}
