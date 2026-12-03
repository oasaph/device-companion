// SPDX-License-Identifier: AGPL-3.0-only
using System;
namespace DeviceCompanion
{
    internal interface IMouseObservationSource : IDisposable
    {
        event Action<MouseObservation> Observed;
        event Action<MouseObservationStatus> StatusChanged;
        // Ownership, not callback delivery: remains true if native unregister fails.
        // A failed stop must suppress observations while retaining resources for retry.
        bool IsRunning { get; }
        bool TryStart(string physicalId, out MouseObservationStatus failure);
        bool TryStop(out MouseObservationStatus failure);
        void ResetBoundary();
    }
}
