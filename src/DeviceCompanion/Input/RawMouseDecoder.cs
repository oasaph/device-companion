// SPDX-License-Identifier: AGPL-3.0-only
using System;
namespace DeviceCompanion
{
    // Windows RAWMOUSE normalization is pure; no platform calls or path inference.
    internal static class RawMouseDecoder
    {
        internal static void Emit(ushort motionFlags, ushort buttonFlags, short wheelDelta, int x, int y, Action<MouseObservation> emit)
        {
            emit(new(MouseObservationKind.Report));
            for (int i = 0; i < 5; i++)
            {
                if ((buttonFlags & (1 << (2 * i))) != 0) emit(new(MouseObservationKind.Button, i, 1));
                if ((buttonFlags & (2 << (2 * i))) != 0) emit(new(MouseObservationKind.Button, i, 0));
            }
            if ((buttonFlags & 0x0400) != 0) emit(new(MouseObservationKind.VerticalWheel, X: wheelDelta));
            if ((buttonFlags & 0x0800) != 0) emit(new(MouseObservationKind.HorizontalWheel, X: wheelDelta));
            emit(new((motionFlags & 1) == 0 ? MouseObservationKind.RelativeMotion : MouseObservationKind.AbsoluteMotion, X: x, Y: y));
        }
    }
}
