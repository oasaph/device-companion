// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace DeviceCompanion
{
    // Pure state tests: no registration, window, device I/O or input injection.
    public static class InputTesterTests
    {
        public static void Run()
        {
            TestCases.Run("tester.state.five-buttons", FiveButtonTransitions);
            TestCases.Run("tester.state.hold-warning", ObservedFlagsAndHoldWarning);
            TestCases.Run("tester.state.wheels", WheelDirectionAndDelta);
            TestCases.Run("tester.state.motion", SignedRelativeMotion);
            TestCases.Run("tester.state.reset", ResetDoesNotInventRelease);
            TestCases.Run("tester.state.identity", ExactInputIdentity);
            TestCases.Run("tester.state.quick-click-projection", ProjectionRetainsQuickClicks);
            TestCases.Run("tester.state.telemetry", MovementAndDpiTelemetry);
        }

        private static void ProjectionRetainsQuickClicks()
        {
            var projection = new InputProjection();
            for (int i = 0; i < 5; i++)
            {
                projection.Reset();
                projection.Observe(new(MouseObservationKind.Button, i, 1), 100);
                projection.Observe(new(MouseObservationKind.Button, i, 0), 110);
                Check(projection.RecentButtons(150) == (1 << i), "quick click highlights the corresponding physical button after release");
                Check(projection.RecentButtons(400) == 0, "recent click indication expires");
            }
            projection.Observe(new(MouseObservationKind.VerticalWheel, X: 120), 500);
            Check(projection.WheelDirection(550) == 1, "upward wheel indication");
            projection.Observe(new(MouseObservationKind.VerticalWheel, X: -120), 560);
            Check(projection.WheelDirection(570) == -1, "new wheel direction supersedes old indication");
            projection.Observe(new(MouseObservationKind.HorizontalWheel, X: 120), 580);
            Check(projection.WheelDirection(590) == -1, "horizontal reports do not pretend the physical wheel scrolled vertically");
            projection.Reset();
            Check(projection.RecentButtons(590) == 0 && projection.WheelDirection(590) == 0, "stop/reset clears visual activity");
        }

        private static void MovementAndDpiTelemetry()
        {
            var value = new TesterTelemetry();
            value.ObserveMotion(0, 10, -5, 100, true);
            value.ObserveMotion(0, -10, 5, 110, true);
            Check(value.TravelX == 20 && value.TravelY == 10 && value.MovementReports == 2, "return movement still contributes travel");
            Check(value.FloorX == 0 && value.FloorY == 0, "opposite motion restores floor position");
            value.ObserveMotion(1, 900, 900, 120, true);
            Check(value.TravelX == 20, "absolute input excluded from relative motion visualization");
            value.ObserveMotion(0, int.MinValue, 3, 130, false);
            Check(value.TravelX == 2147483668L && value.FloorX == 0, "disabled animation retains counts and handles signed minimum");
            value.SetBaseline(4); value.ObserveDpi(5, 140);
            Check(value.PreviousStage == 4 && value.Stage == 5 && value.DpiEvents == 1 && value.DpiActive(200), "vendor DPI stage change retained");
            value.ObserveDpi(9, 150); Check(value.DpiEvents == 1, "invalid DPI events ignored");
            Check(!value.DpiActive(740) && !value.Moving(740), "activity expires without more input");
            value.Reset(); Check(value.TravelX == 0 && value.DpiEvents == 0 && value.Stage == 5, "reset clears observations but retains current stage baseline");
        }

        private static void Check(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException("Input tester regression: " + description);
        }

        private static void FiveButtonTransitions()
        {
            var state = new InputTestState();
            for (int i = 0; i < 5; i++)
            {
                Check(!state.Known[i] && !state.Held[i], "initial state is unobserved");
                Apply(state, 0, (ushort)(1 << (2 * i)), 0, 0, 0, 10);
                Check(state.Known[i] && state.Held[i] && state.Downs[i] == 1 && state.Ups[i] == 0,
                    "button down " + i);
                Apply(state, 0, (ushort)(2 << (2 * i)), 0, 0, 0, 20);
                Check(state.Known[i] && !state.Held[i] && state.Downs[i] == 1 && state.Ups[i] == 1,
                    "button up " + i);
            }
            Check(state.Reports == 10, "all reports counted once");
            Apply(state, 0, 0x0155, 0, 0, 0, 30);
            for (int i = 0; i < 5; i++) Check(state.Held[i] && state.Downs[i] == 2, "simultaneous downs");
            Apply(state, 0, 0x02AA, 0, 0, 0, 40);
            for (int i = 0; i < 5; i++) Check(!state.Held[i] && state.Ups[i] == 2, "simultaneous ups");
        }

        private static void ObservedFlagsAndHoldWarning()
        {
            var state = new InputTestState();
            Apply(state, 0, 1, 0, 0, 0, 100);
            Apply(state, 0, 1, 0, 0, 0, 1000);
            Check(state.Downs[0] == 2, "repeated observed flags are counted");
            Check(!state.HasLongHold(5100) && state.HasLongHold(5101), "hold threshold uses initial down and exceeds five seconds");
            Apply(state, 0, 2, 0, 0, 0, 5200);
            Check(!state.HasLongHold(99999), "release clears hold warning");
            Apply(state, 0, 3, 0, 0, 0, 5300);
            Check(!state.Held[0] && state.Downs[0] == 3 && state.Ups[0] == 2, "down and up in one report are both retained");
            Apply(state, 0, 8, 0, 0, 0, 5400);
            Check(state.Known[1] && !state.Held[1] && state.Downs[1] == 0 && state.Ups[1] == 1,
                "an unmatched release does not invent a down");
        }

        private static void WheelDirectionAndDelta()
        {
            var state = new InputTestState();
            Apply(state, 0, 0x0400, 120, 0, 0, 0);
            Apply(state, 0, 0x0400, -240, 0, 0, 1);
            Apply(state, 0, 0x0400, 15, 0, 0, 2);
            Apply(state, 0, 0x0400, 0, 0, 0, 3);
            Apply(state, 0, 0x0800, -120, 0, 0, 4);
            Apply(state, 0, 0x0800, 240, 0, 0, 5);
            Apply(state, 0, 0, 120, 0, 0, 6);
            Check(state.VerticalPositive == 2 && state.VerticalNegative == 1 && state.VerticalDelta == -105,
                "vertical directions, high-resolution deltas, and multi-notch reports");
            Check(state.HorizontalPositive == 1 && state.HorizontalNegative == 1 && state.HorizontalDelta == 120,
                "horizontal directions and signed delta remain separate");
            Apply(state, 0, 0x0C00, -15, 0, 0, 7);
            Check(state.VerticalNegative == 2 && state.HorizontalNegative == 2 && state.VerticalDelta == -120 && state.HorizontalDelta == 105,
                "both wheel flags use the signed payload");
            Check(state.Reports == 8, "zero/flagless wheel payload still counts as a report");
        }

        private static void SignedRelativeMotion()
        {
            var state = new InputTestState();
            Apply(state, 0, 0, 0, -20, 10, 0);
            Apply(state, 0, 0, 0, 7, -40, 1);
            Check(state.X == -13 && state.Y == -30, "signed movement summed without absolute values");
            Apply(state, 1, 1, 0, 65535, 65535, 2);
            Check(state.AbsoluteReports == 1 && state.X == -13 && state.Y == -30 && state.Held[0],
                "absolute coordinates excluded without dropping buttons");
            Apply(state, 2, 0, 0, Int32.MaxValue, Int32.MinValue, 3);
            Apply(state, 0, 0, 0, Int32.MaxValue, Int32.MinValue, 4);
            Check(state.X == 4294967281L && state.Y == -4294967326L, "relative accumulation is 64-bit; virtual-desktop flag alone is not absolute");
            Check(state.Reports == 5, "relative and absolute reports counted");
        }

        private static void ResetDoesNotInventRelease()
        {
            var state = new InputTestState();
            Apply(state, 0, 0x0D55, -120, -1, 2, 10);
            state.Reset();
            for (int i = 0; i < 5; i++)
                Check(!state.Known[i] && !state.Held[i] && state.Downs[i] == 0 && state.Ups[i] == 0, "reset clears knowledge without release counts");
            Check(state.Reports == 0 && state.X == 0 && state.Y == 0 && state.AbsoluteReports == 0 &&
                state.VerticalPositive == 0 && state.VerticalNegative == 0 && state.VerticalDelta == 0 &&
                state.HorizontalPositive == 0 && state.HorizontalNegative == 0 && state.HorizontalDelta == 0,
                "reset clears all counters");
            Check(!state.HasLongHold(99999), "reset discards old hold timestamps");
            Apply(state, 0, 2, 0, 0, 0, 100000);
            Check(state.Ups[0] == 1 && state.Downs[0] == 0, "release after reset remains an unmatched observed release");
        }

        private static void ExactInputIdentity()
        {
            var input = new PeripheralInputIdentity("/dev/input/event5", "/sys/devices/usb1/1-2", HidBus.Usb,
                0xA8A5, 0x2255, 0, true, true, true, true, true, true);
            Check(EvdevSelection.Matches(input, input.PhysicalId), "structured receiver input accepted");
            Check(EvdevSelection.Matches(input with { VendorId = 0xA8A4 }, input.PhysicalId), "structured cable input accepted");
            Check(!EvdevSelection.Matches(input with { InterfaceNumber = 2 }, input.PhysicalId), "configuration interface rejected");
            Check(!EvdevSelection.Matches(input with { Bus = HidBus.Other }, input.PhysicalId), "non-USB input rejected");
            Check(!EvdevSelection.Matches(input with { HasRelativeX = false }, input.PhysicalId), "absolute-only node rejected");
            Check(!EvdevSelection.Matches(input with { IsMouse = false }, input.PhysicalId), "keyboard node rejected");
            Check(!EvdevSelection.Matches(input with { HasMiddle = false }, input.PhysicalId), "auxiliary node rejected");
            Check(!EvdevSelection.Matches(input, null), "missing selection never observes all mice");
            Check(!EvdevSelection.Matches(input, "/sys/devices/usb1/1-3"), "different physical mouse rejected");
        }

        private static void Apply(InputTestState state, ushort motion, ushort buttons, short wheel, int x, int y, long time)
        {
            RawMouseDecoder.Emit(motion, buttons, wheel, x, y, observation => state.Apply(observation, time));
        }
    }
}
