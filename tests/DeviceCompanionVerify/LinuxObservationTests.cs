// SPDX-License-Identifier: AGPL-3.0-only
#if DEVICE_LINUX
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace DeviceCompanion
{
    internal static class LinuxObservationTests
    {
        internal static void Run()
        {
            TestCases.Run("evdev.source.open-revalidation", Revalidation);
            TestCases.Run("evdev.source.baseline-read-errors", BaselineAndErrors);
            TestCases.Run("evdev.source.reset-session", ResetSession);
        }
        private static void Check(bool value, string message)
        { if (!value) throw new InvalidOperationException("Linux observation: " + message); }
        private static void Revalidation()
        {
            var native = new Native { OpenedPhysical = "B" };
            using var source = new LinuxEvdevObservationSource(native);
            int observations = 0; source.Observed += _ => observations++;
            Check(!source.TryStart("A", out var failure) && failure == MouseObservationStatus.UnsupportedDevice, "same model node reused for different physical device is refused by real open path");
            Check(native.Handles.Single().IsClosed && native.Reads == 0 && observations == 0, "rejected open is closed before reading or observations");
            native.OpenedPhysical = "A"; native.Capable = false;
            Check(!source.TryStart("A", out failure) && native.Handles[1].IsClosed, "changed opened capabilities close fd");
            native.Capable = true; native.OpenError = 13;
            Check(!source.TryStart("A", out failure) && failure == MouseObservationStatus.PermissionDenied, "open access error remains distinguishable");
            native.OpenError = 0; native.Ambiguous = true;
            Check(!source.TryStart("A", out failure) && failure == MouseObservationStatus.AmbiguousDevice && native.Handles.Count == 2, "ambiguous nodes never opened");
        }
        private static void BaselineAndErrors()
        {
            var native = new Native();
            using var source = new LinuxEvdevObservationSource(native);
            var events = new List<MouseObservation>(); var statuses = new List<MouseObservationStatus>();
            source.Observed += events.Add; source.StatusChanged += statuses.Add;
            Check(source.TryStart("A", out _), "source starts");
            Check(events.Count == 0 && statuses.Count == 0, "start never calls consumer synchronously");
            native.Results.Enqueue((null, 4)); native.Results.Enqueue((null, 11));
            source.ReadAvailable();
            Check(events.Count == 5 && events[0] == new MouseObservation(MouseObservationKind.ButtonBaseline, 0, 1), "first tick restores button baseline without edges");
            Check(statuses.SequenceEqual(new[] { MouseObservationStatus.Ready }) && native.Reads == 2 && source.IsRunning, "EINTR retries and EAGAIN is idle");
            native.Results.Enqueue((Array.Empty<byte>(), 0)); source.ReadAvailable();
            Check(!source.IsRunning && native.Handles[0].IsClosed && events[^1].Kind == MouseObservationKind.Discontinuity && statuses[^1] == MouseObservationStatus.MissingDevice, "EOF invalidates knowledge and closes once");
            Check(source.TryStart("A", out _), "restart after EOF");
            native.KeysOk = false; int reads = native.Reads; source.ReadAvailable();
            Check(!source.IsRunning && native.Reads == reads && statuses[^1] == MouseObservationStatus.LostSynchronization && native.Handles[1].IsClosed, "baseline ioctl failure closes before reading events");
            native.KeysOk = true; Check(source.TryStart("A", out _), "restart after baseline failure");
            native.Results.Enqueue((null, 13)); source.ReadAvailable();
            Check(statuses[^1] == MouseObservationStatus.PermissionDenied && !source.IsRunning, "read permission error does not pretend idle");
            Check(source.TryStart("A", out _), "restart for interrupt storm");
            for (int i = 0; i < 17; i++) native.Results.Enqueue((null, 4));
            reads = native.Reads; source.ReadAvailable();
            Check(native.Reads - reads == 17 && source.IsRunning, "interrupt storm is bounded without disconnect");
        }
        private static void ResetSession()
        {
            var native = new Native();
            using var source = new LinuxEvdevObservationSource(native);
            var state = new InputTestState(); source.Observed += observation => state.Apply(observation, 0);
            Check(source.TryStart("A", out _), "start reset case"); source.ReadAvailable();
            byte[] frame = Frame((2, 0, 10), (2, 1, -5), (1, 0x110, 0), (0, 0, 0));
            native.Results.Enqueue((frame[..13], 0)); source.ReadAvailable();
            source.ResetBoundary();
            Check(native.Handles[0].IsClosed && native.Handles.Count == 2, "reset closes and revalidates a new fd, discarding old partial bytes");
            native.Results.Enqueue((frame, 0)); source.ReadAvailable();
            Check(state.Reports == 1 && state.X == 10 && state.Y == -5 && state.Ups[0] == 1, "new session frame decoded once after partial old record");
            native.Results.Enqueue((Frame((1, 0x110, 1), (0, 3, 0), (1, 0x110, 0), (0, 0, 0)), 0)); source.ReadAvailable();
            Check(state.Downs[0] == 0 && state.Ups[0] == 1 && state.Held[0], "dropped frame restores key baseline without inventing edges");
            Action<MouseObservation> stopAtReport = observation => { if (observation.Kind == MouseObservationKind.Report) source.TryStop(out _); };
            source.Observed += stopAtReport;
            native.Results.Enqueue((frame, 0)); source.ReadAvailable();
            Check(!source.IsRunning && state.X == 10 && state.Ups[0] == 1, "stop from report callback suppresses rest of decoded frame");
        }
        private static byte[] Frame(params (ushort type, ushort code, int value)[] records)
        {
            byte[] bytes = new byte[records.Length * 24];
            for (int i = 0; i < records.Length; i++)
            {
                var record = bytes.AsSpan(i * 24);
                BinaryPrimitives.WriteUInt16LittleEndian(record[16..], records[i].type);
                BinaryPrimitives.WriteUInt16LittleEndian(record[18..], records[i].code);
                BinaryPrimitives.WriteInt32LittleEndian(record[20..], records[i].value);
            }
            return bytes;
        }
        private sealed class Native : LinuxEvdevObservationSource.NativeBoundary
        {
            internal string OpenedPhysical = "A";
            internal bool Capable = true, KeysOk = true, Ambiguous;
            internal int OpenError, Reads;
            internal readonly List<EvdevHandle> Handles = new();
            internal readonly Queue<(byte[] bytes, int error)> Results = new();
            internal override MouseObservationStatus Availability(string physicalId) => MouseObservationStatus.Ready;
            internal override IEnumerable<string> Enumerate() => Ambiguous ? new[] { "event5", "event6" } : new[] { "event5" };
            internal override bool Identity(string path, out PeripheralInputIdentity identity)
            {
                identity = new("/dev/input/event5", path == "opened" ? OpenedPhysical : "A", HidBus.Usb, 0xA8A5, 0x2255, 0, true, true, true, true, true, true);
                return true;
            }
            internal override EvdevHandle Open(string path, out int error)
            { error = OpenError; if (error != 0) return null; var handle = new EvdevHandle(123, false); Handles.Add(handle); return handle; }
            internal override string DeviceSysPath(EvdevHandle handle) => "opened";
            internal override bool Capabilities(EvdevHandle handle, PeripheralInputIdentity identity, out bool vertical, out bool horizontal)
            { vertical = horizontal = true; return Capable; }
            internal override bool Keys(EvdevHandle handle, byte[] keys)
            { keys[0x110 / 8] |= 1; return KeysOk; }
            internal override nint Read(EvdevHandle handle, byte[] buffer, int count, out int error)
            {
                Reads++; if (Results.Count == 0) { error = 11; return -1; }
                var result = Results.Dequeue(); error = result.error;
                if (error != 0) return -1;
                Check(result.bytes.Length <= count, "script read stays within source budget");
                result.bytes.CopyTo(buffer, 0); return result.bytes.Length;
            }
        }
    }
}
#endif
