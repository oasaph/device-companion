// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace DeviceCompanion
{
    // Synthesized Linux input_event fixtures, not re-labelled Windows capture data.
    public static class EvdevTests
    {
        public static void Run()
        {
            FramesAndLongMotion(); HighResolutionAxes(); FragmentedRecords();
            DroppedFramesAndBaseline(); ResetAndReconnect(); BoundedOverflow();
            SelectionAndAvailability(); ReentrantStop();
        }
        private static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException("Evdev regression: " + reason);
        }
        private static byte[] Event(ushort type, ushort code, int value)
        {
            byte[] bytes = new byte[24];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(16), type);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(18), code);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20), value);
            return bytes;
        }
        private static void Send(EvdevDecoder decoder, ushort type, ushort code, int value = 0) => decoder.Feed(Event(type, code, value));
        private sealed class Capture
        {
            internal readonly InputTestState State = new();
            internal readonly TesterTelemetry Motion = new();
            internal readonly List<MouseObservation> Events = new();
            internal int Synchronizations;
            internal EvdevDecoder Decoder;
            internal Capture(bool highVertical = false, bool highHorizontal = false)
            {
                Decoder = new EvdevDecoder(highVertical, highHorizontal, Observe, Synchronize);
            }
            private void Observe(MouseObservation value)
            {
                Events.Add(value); State.Apply(value, 100);
                if (value.Kind == MouseObservationKind.RelativeMotion) Motion.ObserveMotion(value.X, value.Y, 100, false);
            }
            private void Synchronize()
            {
                Synchronizations++;
                for (int i = 0; i < 5; i++) Observe(new(MouseObservationKind.ButtonBaseline, i, i == 2 ? 1 : 0));
            }
        }
        private static void FramesAndLongMotion()
        {
            var c = new Capture();
            Send(c.Decoder, 2, 0, 10); Send(c.Decoder, 1, 0x110, 1);
            Send(c.Decoder, 2, 1, -5); Send(c.Decoder, 1, 0x110, 0);
            Send(c.Decoder, 1, 0x110, 2); Send(c.Decoder, 1, 30, 1); Send(c.Decoder, 0, 0);
            Check(c.State.Reports == 1 && c.State.X == 10 && c.State.Y == -5, "one SYN frame is one report");
            Check(c.Motion.MovementReports == 1 && c.Motion.TravelX == 10 && c.Motion.TravelY == 5, "motion emitted once per frame");
            Check(c.Events[1].Kind == MouseObservationKind.Button && c.Events[1].X == 1 && c.Events[2].X == 0,
                "button order preserved, repeat and unrelated key ignored");
            Check(c.State.Downs[0] == 1 && c.State.Ups[0] == 1 && !c.State.Held[0], "quick click counted");
            Send(c.Decoder, 2, 0, int.MaxValue); Send(c.Decoder, 2, 0, int.MaxValue);
            Send(c.Decoder, 2, 1, int.MinValue); Send(c.Decoder, 2, 1, int.MinValue); Send(c.Decoder, 0, 0);
            Check(c.Motion.DeltaX == 4294967294L && c.Motion.DeltaY == -4294967296L, "frame sum stays 64-bit");
            Check(c.Motion.MovementReports == 2 && c.State.X == 4294967304L, "no narrowing in state or telemetry");
            Send(c.Decoder, 1, 30, 1); Send(c.Decoder, 0, 0); Send(c.Decoder, 0, 0);
            Check(c.State.Reports == 2, "irrelevant and empty frames do not invent reports");
        }
        private static void HighResolutionAxes()
        {
            var c = new Capture(true, false);
            Send(c.Decoder, 2, 11, 60); Send(c.Decoder, 2, 8, 1);
            Send(c.Decoder, 2, 6, -2); Send(c.Decoder, 2, 12, 70); Send(c.Decoder, 0, 0);
            Check(c.State.VerticalDelta == 60 && c.State.HorizontalDelta == -240, "highres capability is per-axis and companions ignored");
            c = new Capture(false, true);
            Send(c.Decoder, 2, 8, int.MaxValue); Send(c.Decoder, 2, 12, -60);
            Send(c.Decoder, 2, 6, 1); Send(c.Decoder, 0, 0);
            Check(c.State.VerticalDelta == (long)int.MaxValue * 120 && c.State.HorizontalDelta == -60, "legacy multiply does not overflow int");
        }
        private static void FragmentedRecords()
        {
            var c = new Capture(); byte[] move = Event(2, 0, 37);
            for (int i = 0; i < move.Length; i++) c.Decoder.Feed(move.AsSpan(i, 1));
            byte[] syn = Event(0, 0, 0);
            c.Decoder.Feed(syn.AsSpan(0, 19)); Check(c.State.Reports == 0, "partial SYN not emitted");
            c.Decoder.Feed(syn.AsSpan(19));
            Check(c.State.Reports == 1 && c.State.X == 37, "fragmented record decoded exactly once");
        }
        private static void DroppedFramesAndBaseline()
        {
            var c = new Capture();
            Send(c.Decoder, 1, 0x110, 1); Send(c.Decoder, 0, 0);
            Send(c.Decoder, 1, 0x110, 0); Send(c.Decoder, 2, 0, 999);
            Send(c.Decoder, 0, 3); Send(c.Decoder, 1, 0x111, 1); Send(c.Decoder, 0, 0);
            Check(c.Synchronizations == 1 && c.State.Reports == 1 && c.State.X == 0, "SYN_DROPPED discards partial and remaining frame");
            Check(c.State.Downs[0] == 1 && c.State.Ups[0] == 0 && c.State.Downs[1] == 0, "lost edges not invented");
            Check(!c.State.Held[0] && c.State.Held[2] && c.State.Known[2] && c.State.Downs[2] == 0, "baseline restores knowledge without counters");
            c.State.InvalidateButtonKnowledge();
            Check(!c.State.Held[2] && !c.State.Known[2] && !c.State.HasLongHold(9000) && c.State.Downs[0] == 1,
                "disconnect clears held knowledge and timestamps, retains counters");
        }
        private static void ResetAndReconnect()
        {
            var c = new Capture(); byte[] down = Event(1, 0x110, 1);
            c.Decoder.Feed(down.AsSpan(0, 13)); c.Decoder.Reset();
            c.Decoder.Feed(down.AsSpan(13)); Send(c.Decoder, 2, 0, 500); Send(c.Decoder, 0, 0);
            Check(c.Synchronizations == 1 && c.State.Reports == 0 && c.State.Downs[0] == 0, "reset preserves byte alignment but discards unfinished frame");
            Send(c.Decoder, 2, 0, 3); Send(c.Decoder, 0, 0);
            Check(c.State.X == 3 && c.State.Reports == 1, "fresh frame resumes after boundary");
            c.Decoder.Feed(down.AsSpan(0, 8)); c.Decoder.Reset(false);
            Send(c.Decoder, 2, 1, 4); Send(c.Decoder, 0, 0);
            Check(c.State.Y == 4 && c.State.Downs[0] == 0, "new session discards old byte fragment");
        }
        private static void BoundedOverflow()
        {
            var c = new Capture();
            for (int i = 0; i <= EvdevDecoder.MaximumButtons; i++) Send(c.Decoder, 1, 0x110, i % 2);
            Send(c.Decoder, 0, 0);
            Check(c.State.Reports == 0 && c.State.Downs[0] == 0 && c.Synchronizations == 1, "button overflow loses entire frame, never truncates");
            for (int i = 0; i <= EvdevDecoder.MaximumFrameRecords; i++) Send(c.Decoder, 2, 0, int.MaxValue);
            Send(c.Decoder, 0, 0);
            Check(c.State.X == 0 && c.Synchronizations == 2, "unbounded frame rejected and baseline requested");
        }
        private static void SelectionAndAvailability()
        {
            var input = new PeripheralInputIdentity("/dev/input/event5", "physical-A", HidBus.Usb, 0xA8A5, 0x2255, 0, true, true, true, true, true, true);
            Check(EvdevSelection.SameOpenedDevice(input, input), "unchanged opened identity accepted");
            Check(!EvdevSelection.SameOpenedDevice(input, input with { PhysicalId = "physical-B" }), "same-model node reuse rejected using opened fd physical ancestry");
            Check(!EvdevSelection.SameOpenedDevice(input, input with { InterfaceNumber = 2 }), "interface reuse rejected");
            Check(!EvdevSelection.SameOpenedDevice(input, input with { HasRelativeY = false }), "opened capabilities rechecked");
            Check(EvdevSelection.Availability(false, false, true, null) == MouseObservationStatus.UnsupportedKernel, "explicit disabled kernel precedes missing selection");
            Check(EvdevSelection.Availability(false, false, false, null) == MouseObservationStatus.UnsupportedDevice, "unknown config never fabricates kernel fact");
            Check(EvdevSelection.Availability(true, false, false, null) == MouseObservationStatus.MissingDevice, "available subsystem requires selection");
            Check(EvdevSelection.Availability(true, true, false, "physical-A") == MouseObservationStatus.Ready, "selected subsystem eligible for metadata checks");
        }
        private static void ReentrantStop()
        {
            EvdevDecoder decoder = null; int emitted = 0;
            decoder = new EvdevDecoder(false, false, _ => { emitted++; decoder.Reset(false); }, () => { throw new Exception("stale sync callback"); });
            Send(decoder, 1, 0x110, 1); Send(decoder, 0, 0);
            Check(emitted == 1, "stop/reset during Report rejects remaining old-session callbacks");
            Send(decoder, 0, 3); Send(decoder, 0, 0);
            Check(emitted == 2, "stop/reset during discontinuity rejects stale baseline callback");
        }
    }
}
