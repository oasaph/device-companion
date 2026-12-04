// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DeviceCompanion
{
    // Only test data is synthesized. Every operation is executed by the real driver.
    internal sealed class ScriptedHidTransport : IHidReportTransport, IHidBackend
    {
        private sealed record Step(byte[] Write, byte[] Read, Exception Failure, bool Idle);
        private readonly Queue<Step> steps = new Queue<Step>();
        private readonly List<string> violations = new List<string>();
        internal readonly List<string> Trace = new List<string>();
        internal readonly List<int> ReadTimeouts = new List<int>();
        internal readonly List<int> WriteTimeouts = new List<int>();
        internal int ReadAttempts;
        internal int DisposeCalls;
        internal Action AfterWrite;
        internal Action AfterRead;
        internal readonly List<byte[]> Writes = new List<byte[]>();
        internal bool Disposed;
        public HidEndpoint Endpoint { get; }
        public object SessionIdentity { get; } = new object();
        public bool RequiresContinuousSessionForWrites { get; set; } = true;
        internal ScriptedHidTransport(bool cable = true, string physical = "fixture-usb-A")
        { Endpoint = new HidEndpoint("fixture-hidraw0", physical, HidBus.Usb, (ushort)(cable ? 0xa8a4 : 0xa8a5), 0x2255, 0x100, 2, 0xff01, 0x10, 0, 64, 64, 0); }
        internal ScriptedHidTransport(HidEndpoint endpoint) { Endpoint = endpoint; }
        internal PeripheralCandidate Candidate
        {
            get { DeviceConfigCatalog.If603.TryMatch(Endpoint, out PeripheralTransportIdentity identity); return new PeripheralCandidate(Endpoint, DeviceConfigCatalog.If603, identity); }
        }
        internal MouseDevice Device() => new MouseDevice(Candidate, this);
        internal ScriptedHidTransport Expect(byte[] write, params byte[][] replies)
        {
            steps.Enqueue(new Step(write, null, null, false));
            foreach (byte[] reply in replies) steps.Enqueue(new Step(null, reply, null, false));
            return this;
        }
        internal ScriptedHidTransport Receive(byte[] reply) { steps.Enqueue(new Step(null, reply, null, false)); return this; }
        internal ScriptedHidTransport Idle() { steps.Enqueue(new Step(null, null, null, true)); return this; }
        internal ScriptedHidTransport WriteFailure(byte[] write, Exception error) { steps.Enqueue(new Step(write, null, error, false)); return this; }
        internal ScriptedHidTransport ReadFailure(Exception error) { steps.Enqueue(new Step(null, null, error, false)); return this; }
        public bool TryReadPayload(Span<byte> destination, int timeoutMilliseconds)
        {
            ReadAttempts++;
            ReadTimeouts.Add(timeoutMilliseconds);
            Trace.Add("read");
            if (Disposed) throw Violation("Read after disposal");
            if (steps.Count == 0) throw Violation("Unexpected read");
            Step step = steps.Peek();
            if (step.Write != null) throw Violation("Read before expected output");
            steps.Dequeue();
            AfterRead?.Invoke();
            if (step.Failure != null) throw step.Failure;
            if (step.Idle) return false;
            HidReportFraming.DecodeLinux(step.Read, destination); return true;
        }
        public void WritePayload(ReadOnlySpan<byte> payload, int timeoutMilliseconds)
        {
            Writes.Add(payload.ToArray());
            WriteTimeouts.Add(timeoutMilliseconds);
            Trace.Add("write:" + Convert.ToHexString(payload));
            if (Disposed) throw Violation("Output after disposal");
            if (steps.Count == 0) throw Violation("Unexpected output");
            Step step = steps.Peek();
            if (step.Write == null || !payload.SequenceEqual(step.Write)) throw Violation("Output differs from exact script");
            steps.Dequeue();
            AfterWrite?.Invoke();
            if (step.Failure != null) throw step.Failure;
        }
        private InvalidOperationException Violation(string message)
        { violations.Add(message); return new InvalidOperationException(message); }
        internal void Complete()
        {
            if (violations.Count != 0) throw new InvalidOperationException("Script violations: " + String.Join("; ", violations));
            if (steps.Count != 0) throw new InvalidOperationException("Unconsumed scripted operations: " + steps.Count);
        }
        public void Dispose() { DisposeCalls++; Disposed = true; Trace.Add("dispose"); }
        public IReadOnlyList<HidEndpoint> Enumerate() => new[] { Endpoint };
        public IHidReportTransport Open(HidEndpoint endpoint) => this;
        internal static byte[] Payload(string hex)
        {
            byte[] bytes = new byte[64];
            byte[] prefix = hex.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => Convert.ToByte(x, 16)).ToArray();
            prefix.CopyTo(bytes, 0); return bytes;
        }
        // Exact firmware/settings/battery captures: research/wired-usb-check.json and discovery-reads.json.
        internal static byte[] Firmware(bool cable) => Payload(cable ?
            "aa 03 00 32 38 00 00 00 59 4a 58 2e 63 6f 2e 6d 6f 75 73 65 aa 02 03 32 32 30 4e 6f 76 20 20 34 20 32 30 32 35 31 30 3a 35 33 3a 35 35 4d 61 79 20 20 36 20 32 30 32 34 31 35 3a 31 35 3a 34 35" :
            "AA 03 00 08 38 00 00 00 59 4A 58 2E 63 6F 2E 6D 6F 75 73 65 32 37 31 32 32 30 4D 61 72 20 32 30 20 32 30 32 36 31 38 3A 31 32 3A 32 32 46 65 62 20 32 30 20 32 30 32 34 32 30 3A 31 38 3A 31 39");
        internal static byte[] Settings() => Payload("aa 0e 00 e4 38 00 00 00 00 01 03 06 03 20 03 b0 04 40 06 60 09 a0 0f 40 1f 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 02 01 0a ff ff 00 00 00 00 00 00 00 00 00 00");
        internal static byte[] Battery(bool cable) => Payload(cable ? "aa 30 a5 71 0a 01 01 00 64 01" : "aa 30 a5 0b 0a 01 01 00 45 00");
        internal static byte[] Online() => Payload("AA ED 00 03 01 00 00 00 02");
        internal ScriptedHidTransport Snapshot(bool cable, byte[] settings = null, byte[] firmware = null, byte[] notification = null)
        {
            if (!cable) Expect(Payload("55 ed 00 01 2e 00 00 00"), Online());
            Expect(Payload("55 03"), firmware ?? Firmware(cable));
            Expect(Payload("55 0e"), settings ?? Settings());
            if (notification == null) Expect(Payload("55 30 a5 0b 2e 01 01 00 00 00"), Battery(cable));
            else Expect(Payload("55 30 a5 0b 2e 01 01 00 00 00"), notification, Battery(cable));
            if (!cable) Expect(Payload("55 ed 00 01 2e 00 00 00"), Online());
            return this;
        }
    }
}
