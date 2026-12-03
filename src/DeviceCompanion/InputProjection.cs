// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace DeviceCompanion
{
    // UI-only retention makes a quick down/up visible across the 50ms paint cadence.
    // This never changes the native input state or synthesizes clicks.
    internal sealed class InputProjection
    {
        private readonly long[] buttonUntil = new long[5];
        private long wheelUntil;
        private int wheelDirection;
        internal void Observe(MouseObservation observation, long now)
        {
            if (observation.Kind == MouseObservationKind.Discontinuity) { Reset(); return; }
            if (observation.Kind == MouseObservationKind.Button && observation.X != 0)
                buttonUntil[observation.Code] = now + 300;
            if (observation.Kind == MouseObservationKind.VerticalWheel && observation.X != 0)
            { wheelDirection = Math.Sign(observation.X); wheelUntil = now + 300; }
        }
        internal int RecentButtons(long now)
        {
            int mask = 0;
            for (int i = 0; i < 5; i++) if (now < buttonUntil[i]) mask |= 1 << i;
            return mask;
        }
        internal int WheelDirection(long now) => now < wheelUntil ? wheelDirection : 0;
        internal void Reset() { Array.Clear(buttonUntil, 0, buttonUntil.Length); wheelUntil = 0; wheelDirection = 0; }
    }
}
