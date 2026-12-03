// SPDX-License-Identifier: AGPL-3.0-only
using System;
namespace DeviceCompanion
{
    internal sealed class TesterTelemetry
    {
        internal long TravelX, TravelY, MovementReports, DpiEvents;
        internal long DeltaX, DeltaY;
        internal int Stage, PreviousStage;
        internal double FloorX, FloorY;
        private long movementUntil, dpiUntil;
        internal void ObserveMotion(ushort flags, int x, int y, long now, bool animate)
        {
            if ((flags & 1) != 0 || (x == 0 && y == 0)) return;
            ObserveMotion((long)x, y, now, animate);
        }
        internal void ObserveMotion(long x, long y, long now, bool animate)
        {
            if (x == 0 && y == 0) return;
            DeltaX = x; DeltaY = y; MovementReports++;
            TravelX += Math.Abs(x); TravelY += Math.Abs(y);
            movementUntil = now + 250;
            if (animate) { FloorX = (FloorX + x * .15) % 24; FloorY = (FloorY + y * .15) % 24; }
        }
        internal void SetBaseline(int stage) { Stage = stage; }
        internal void ObserveDpi(int stage, long now)
        {
            if (stage < 1 || stage > 6) return;
            PreviousStage = Stage; Stage = stage; DpiEvents++; dpiUntil = now + 600;
        }
        internal bool DpiActive(long now) => now < dpiUntil;
        internal bool Moving(long now) => now < movementUntil;
        internal void StopMotion() { movementUntil = 0; DeltaX = DeltaY = 0; }
        internal void Stop() { StopMotion(); dpiUntil = 0; }
        internal void Reset() { TravelX = TravelY = MovementReports = DpiEvents = 0; PreviousStage = 0; FloorX = FloorY = 0; Stop(); }
    }
}
