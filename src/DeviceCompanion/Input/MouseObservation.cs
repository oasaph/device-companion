// SPDX-License-Identifier: AGPL-3.0-only
namespace DeviceCompanion
{
    internal enum MouseObservationKind
    {
        Report, Button, RelativeMotion, AbsoluteMotion, VerticalWheel, HorizontalWheel,
        Discontinuity, ButtonBaseline
    }
    internal readonly record struct MouseObservation(MouseObservationKind Kind, int Code = 0, long X = 0, long Y = 0);
    internal enum MouseObservationStatus
    {
        Stopped, Ready, MissingDevice, PermissionDenied, AmbiguousDevice, UnsupportedKernel,
        UnsupportedDevice, LostSynchronization, CleanupFailed
    }
}
