// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Threading.Tasks;

namespace DeviceCompanion
{
    // The shell talks to the headset worker only through this seam, so headless
    // tests can script readings without a HID backend.
    internal interface IHeadsetMonitor
    {
        event Action<HeadsetReading> ReadingReceived;
        event Action<HeadsetConnection> ConnectionChanged;
        void AttachDiagnostics(IDiagnosticSink sink);
        void SetAdmission(DeviceAdmission admission);
        void Start();
        void Configure(bool live, int reconciliationSeconds);
        Task StopAsync();
        Task ApplyAsync(int micPassthrough, int autoOffMinutes);
    }
}
