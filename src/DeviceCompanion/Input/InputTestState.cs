// SPDX-License-Identifier: AGPL-3.0-only
using System;
namespace DeviceCompanion
{
    internal sealed class InputTestState
    {
        internal readonly bool[] Held = new bool[5], Known = new bool[5];
        internal readonly long[] Downs = new long[5], Ups = new long[5];
        private readonly long[] heldSince = new long[5];
        internal long Reports, X, Y, AbsoluteReports;
        internal long VerticalPositive, VerticalNegative, VerticalDelta;
        internal long HorizontalPositive, HorizontalNegative, HorizontalDelta;

        internal void Apply(MouseObservation observation, long milliseconds)
        {
            switch (observation.Kind)
            {
                case MouseObservationKind.Report: Reports++; break;
                case MouseObservationKind.Button:
                case MouseObservationKind.ButtonBaseline:
                    int button = observation.Code;
                    if ((uint)button >= 5) throw new ArgumentOutOfRangeException(nameof(observation));
                    bool down = observation.X != 0;
                    if (observation.Kind == MouseObservationKind.Button)
                    {
                        if (down) Downs[button]++; else Ups[button]++;
                    }
                    if (down && !Held[button]) heldSince[button] = milliseconds;
                    if (!down) heldSince[button] = 0;
                    Held[button] = down; Known[button] = true;
                    break;
                case MouseObservationKind.RelativeMotion: X += observation.X; Y += observation.Y; break;
                case MouseObservationKind.AbsoluteMotion: AbsoluteReports++; break;
                case MouseObservationKind.VerticalWheel:
                    if (observation.X > 0) VerticalPositive++;
                    if (observation.X < 0) VerticalNegative++;
                    VerticalDelta += observation.X; break;
                case MouseObservationKind.HorizontalWheel:
                    if (observation.X > 0) HorizontalPositive++;
                    if (observation.X < 0) HorizontalNegative++;
                    HorizontalDelta += observation.X; break;
                case MouseObservationKind.Discontinuity: InvalidateButtonKnowledge(); break;
            }
        }
        internal bool HasLongHold(long milliseconds)
        {
            for (int i = 0; i < Held.Length; i++)
                if (Held[i] && milliseconds - heldSince[i] > 5000) return true;
            return false;
        }
        internal void InvalidateButtonKnowledge()
        {
            Array.Clear(Held); Array.Clear(Known); Array.Clear(heldSince);
        }
        internal void Reset()
        {
            InvalidateButtonKnowledge(); Array.Clear(Downs); Array.Clear(Ups);
            Reports = X = Y = AbsoluteReports = 0;
            VerticalPositive = VerticalNegative = VerticalDelta = 0;
            HorizontalPositive = HorizontalNegative = HorizontalDelta = 0;
        }
    }
}
