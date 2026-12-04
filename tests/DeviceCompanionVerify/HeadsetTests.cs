// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DeviceCompanion
{
    internal static class HeadsetTests
    {
        internal static void Run()
        {
            TestCases.Run("headset.curve", Curve);
            TestCases.Run("headset.reply-parsing", ReplyParsing);
            TestCases.Run("headset.definition-match", DefinitionMatch);
            TestCases.Run("headset.device-read", DeviceRead);
            TestCases.Run("headset.device-timeout", DeviceTimeout);
            TestCases.Run("headset.device-offline", DeviceOffline);
            TestCases.Run("headset.setting-writes", SettingWrites);
            TestCases.Run("headset.monitor-apply", MonitorApply);
            TestCases.Run("headset.monitor-reads", MonitorReads);
            TestCases.Run("headset.monitor-failure", MonitorFailure);
            TestCases.Run("headset.parallel-with-mouse", ParallelWithMouse);
            TestCases.Run("headset.numbered-framing", NumberedFraming);
            TestCases.Run("headset.descriptor", Descriptor);
        }

        private static void Check(bool value, string description)
        { if (!value) throw new InvalidOperationException("Headset regression: " + description); }
        private static T Throws<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T error) { return error; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }

        private static HidEndpoint Endpoint(int interfaceNumber = 3, ushort usagePage = 0xff43, ushort usage = 0x0202,
            byte reportId = 0x11, int input = 19, int output = 19) =>
            new HidEndpoint("fixture-g535", "fixture-container", HidBus.Usb, 0x046d, 0x0ac4, 0x900,
                interfaceNumber, usagePage, usage, reportId, input, output, 0);

        private static byte[] Payload(ushort millivolts, byte state)
        {
            var reply = new byte[19];
            reply[0] = 0xff; reply[1] = 0x05; reply[2] = 0x0d;
            reply[3] = (byte)(millivolts >> 8); reply[4] = (byte)millivolts; reply[5] = state;
            return reply;
        }

        private sealed class Scripted : IHidReportTransport
        {
            internal readonly Queue<byte[]> Replies = new Queue<byte[]>();
            internal readonly List<byte[]> Writes = new List<byte[]>();
            internal readonly HidEndpoint Identity;
            public HidEndpoint Endpoint => Identity;
            public object SessionIdentity { get; } = new object();
            public bool RequiresContinuousSessionForWrites => false;
            internal Scripted(HidEndpoint endpoint, params byte[][] replies)
            { Identity = endpoint; foreach (byte[] reply in replies) Replies.Enqueue(reply); }
            public bool TryReadPayload(Span<byte> destination, int timeoutMilliseconds)
            {
                if (Replies.Count == 0) return false;
                byte[] reply = Replies.Dequeue();
                reply.AsSpan().CopyTo(destination);
                return true;
            }
            public void WritePayload(ReadOnlySpan<byte> payload, int timeoutMilliseconds) => Writes.Add(payload.ToArray());
            public void Dispose() { }
        }

        private sealed class Backend : IHidBackend
        {
            internal readonly List<HidEndpoint> Endpoints = new List<HidEndpoint>();
            internal readonly List<HidEndpoint> Opened = new List<HidEndpoint>();
            internal Func<HidEndpoint, IHidReportTransport> OpenHook;
            public IReadOnlyList<HidEndpoint> Enumerate() => Endpoints;
            public IHidReportTransport Open(HidEndpoint endpoint)
            {
                Opened.Add(endpoint);
                return OpenHook(endpoint);
            }
        }

        private sealed class Capture : IDiagnosticSink
        {
            internal readonly List<string> Lines = new List<string>();
            public void Write(DiagnosticLevel level, string kind, string reason, string detail, string display)
                => Lines.Add(level + "/" + kind + "/" + reason);
        }

        private static void Curve()
        {
            Check(HeadsetBatteryCurve.Percent(4175) == 100, "top knot");
            Check(HeadsetBatteryCurve.Percent(4200) == 100, "above top knot clamps");
            Check(HeadsetBatteryCurve.Percent(3817) == 50, "second knot");
            Check(HeadsetBatteryCurve.Percent(3766) == 30, "third knot");
            Check(HeadsetBatteryCurve.Percent(3730) == 20, "fourth knot");
            Check(HeadsetBatteryCurve.Percent(3664) == 5, "fifth knot");
            Check(HeadsetBatteryCurve.Percent(3310) == 0, "floor knot");
            Check(HeadsetBatteryCurve.Percent(3309) == -1, "below the floor is not a reading");
            Check(HeadsetBatteryCurve.Percent(3850) == 54, "hardware voltage 3850 mV maps to 54%");
            Check(HeadsetBatteryCurve.Percent(4069) == 85, "documented 4069 mV maps to 85%");
            Check(HeadsetBatteryCurve.Percent(0) == -1, "zero is not a reading");
        }

        private static void ReplyParsing()
        {
            Check(HeadsetDevice.TryReadBattery(Payload(3850, 0x01), out int millivolts, out bool charging) &&
                millivolts == 3850 && !charging, "discharging long reply");
            Check(HeadsetDevice.TryReadBattery(Payload(4069, 0x03), out millivolts, out charging) &&
                charging, "charging long reply");
            Check(!HeadsetDevice.TryReadBattery(Payload(3850, 0x00), out _, out _), "unknown state is ignored");
            var foreign = Payload(3850, 0x01); foreign[2] = 0x06;
            Check(!HeadsetDevice.TryReadBattery(foreign, out _, out _), "another register is ignored");
            Check(!HeadsetDevice.TryReadBattery(new byte[6], out _, out _), "short reply is ignored");
        }

        private static void DefinitionMatch()
        {
            Check(DeviceConfigCatalog.G535.TryMatch(Endpoint(), out int rank) && rank == 0, "vendor collection matches first");
            Check(DeviceConfigCatalog.G535.TryMatch(Endpoint(usagePage: 0x000c, usage: 0x0001), out rank) && rank == 1,
                "consumer collection is a fallback candidate");
            Check(!DeviceConfigCatalog.G535.TryMatch(Endpoint(reportId: 0), out _), "unnumbered collection rejected");
            Check(!DeviceConfigCatalog.G535.TryMatch(Endpoint(output: 0), out _), "collection without output rejected");
            Check(!DeviceConfigCatalog.G535.TryMatch(Endpoint() with { ProductId = 0x0acb }, out _), "other product rejected");
            Check(!DeviceConfigCatalog.G535.TryMatch(Endpoint() with { Bus = HidBus.Bluetooth }, out _), "Bluetooth rejected");

            var backend = new Backend();
            backend.Endpoints.Add(Endpoint(usagePage: 0x000c, usage: 0x0001));
            backend.Endpoints.Add(Endpoint());
            var candidates = DeviceConfigCatalog.G535.Candidates(backend);
            Check(candidates.Count == 2 && candidates[0].UsagePage == 0xff43, "vendor collection is probed before the consumer one");
        }

        private static void DeviceRead()
        {
            var transport = new Scripted(Endpoint(), Payload(3850, 0x01));
            using var device = new HeadsetDevice(transport, DeviceConfigCatalog.G535);
            HeadsetReading reading = device.Read(200);
            Check(reading.Percent == 54 && reading.Millivolts == 3850 && !reading.Charging, "reading decoded");
            Check(reading.ModelId == "logitech.g535", "model recorded");
            Check(transport.Writes.Count == 1 && transport.Writes[0].Length == 19 &&
                transport.Writes[0][0] == 0xff && transport.Writes[0][1] == 0x05 && transport.Writes[0][2] == 0x0d,
                "charge query uses register 0x05 parameter 0x0d and the declared payload");
            var ignored = new Scripted(Endpoint());
            ignored.Replies.Enqueue(new byte[19]);
            ignored.Replies.Enqueue(Payload(4069, 0x03));
            using var second = new HeadsetDevice(ignored, DeviceConfigCatalog.G535);
            Check(second.Read(200).Charging, "unrelated frame is skipped until the register reply");
        }

        private static void DeviceTimeout()
        {
            var transport = new Scripted(Endpoint());
            using var device = new HeadsetDevice(transport, DeviceConfigCatalog.G535);
            Throws<TimeoutException>(() => device.Read(30));
            Check(transport.Writes.Count == 1, "query still sent before the timeout");
        }

        private static void DeviceOffline()
        {
            var error = new byte[19];
            error[0] = 0xff; error[1] = 0xff; error[2] = 0x05; error[3] = 0x0d; error[4] = 0x02;
            var transport = new Scripted(Endpoint(), error);
            using var device = new HeadsetDevice(transport, DeviceConfigCatalog.G535);
            HeadsetOfflineException failure = Throws<HeadsetOfflineException>(() => device.Read(200));
            Check(DiagnosticFault.Reason(failure) == "offline", "offline maps to its own reason");
            Check(DiagnosticFault.Detail(failure).StartsWith("offline (hresult=0x"), "offline detail is invariant");
        }

        private static byte[] Echo(byte register, byte parameter, byte value)
        {
            var reply = new byte[19];
            reply[0] = 0xff; reply[1] = register; reply[2] = parameter; reply[3] = value;
            return reply;
        }

        private static void SettingWrites()
        {
            var transport = new Scripted(Endpoint(), Echo(0x04, 0x1d, 40), Echo(0x05, 0x2d, 30));
            using var device = new HeadsetDevice(transport, DeviceConfigCatalog.G535);
            device.SetMicPassthrough(40);
            device.SetAutoOff(30);
            Check(transport.Writes.Count == 2, "one frame per setting");
            Check(transport.Writes[0].Length == 19 && transport.Writes[0][0] == 0xff &&
                transport.Writes[0][1] == 0x04 && transport.Writes[0][2] == 0x1d && transport.Writes[0][3] == 40,
                "mic passthrough uses register 04 parameter 1d");
            Check(transport.Writes[1][1] == 0x05 && transport.Writes[1][2] == 0x2d && transport.Writes[1][3] == 30,
                "auto-off uses register 05 parameter 2d");
            Throws<ArgumentOutOfRangeException>(() => device.SetMicPassthrough(101));
            Throws<ArgumentOutOfRangeException>(() => device.SetMicPassthrough(-1));
            Throws<ArgumentOutOfRangeException>(() => device.SetAutoOff(3));
        }

        private static void MonitorApply()
        {
            var backend = new Backend();
            HidEndpoint endpoint = Endpoint();
            backend.Endpoints.Add(endpoint);
            Scripted transport = null;
            backend.OpenHook = _ => transport = new Scripted(endpoint, Payload(3865, 0x01),
                Echo(0x04, 0x1d, 25), Echo(0x05, 0x2d, 15), Payload(3850, 0x01));
            var diagnostics = new Capture();
            var monitor = new HeadsetMonitor(backend, diagnostics);
            var read = new ManualResetEventSlim();
            monitor.ReadingReceived += _ => read.Set();
            monitor.Configure(true, 30);
            monitor.Start();
            try
            {
                Check(read.Wait(5000), "probe reading before the command");
                Task apply = monitor.ApplyAsync(25, 15);
                Check(apply.Wait(5000), "queued write completes on the worker");
                Check(diagnostics.Lines.Contains("Info/headset/settings"), "settings write is recorded");
                Check(transport.Writes.Count >= 3 && transport.Writes[1][1] == 0x04 && transport.Writes[1][3] == 25 &&
                    transport.Writes[2][1] == 0x05 && transport.Writes[2][3] == 15, "both values written in order");
            }
            finally { monitor.StopAsync().GetAwaiter().GetResult(); }
        }

        private static void MonitorReads()
        {
            var backend = new Backend();
            HidEndpoint endpoint = Endpoint();
            backend.Endpoints.Add(endpoint);
            backend.OpenHook = _ => new Scripted(endpoint, Payload(4069, 0x03), Payload(3850, 0x01));
            var diagnostics = new Capture();
            var monitor = new HeadsetMonitor(backend, diagnostics);
            var read = new ManualResetEventSlim();
            var connected = new ManualResetEventSlim();
            int percent = -1;
            bool charging = false;
            monitor.ReadingReceived += value => { percent = value.Percent; charging = value.Charging; read.Set(); };
            monitor.ConnectionChanged += value => { if (value.Connected) connected.Set(); };
            monitor.Configure(true, 5);
            monitor.Start();
            try
            {
                Check(read.Wait(5000) && connected.IsSet, "monitor publishes the probe reading and a connection");
                Check(percent == 85 && charging, "first hardware reply wins the probe: " + percent + "/" + charging);
                Check(diagnostics.Lines.Contains("Info/headset/opened"), "open is recorded once");
                Check(backend.Opened.Count == 1 && backend.Opened[0] == endpoint, "vendor collection opened first");
            }
            finally { monitor.StopAsync().GetAwaiter().GetResult(); }
        }

        private static void MonitorFailure()
        {
            var backend = new Backend();
            var diagnostics = new Capture();
            var monitor = new HeadsetMonitor(backend, diagnostics);
            var disconnected = new ManualResetEventSlim();
            monitor.ConnectionChanged += value => { if (!value.Connected) disconnected.Set(); };
            monitor.Configure(true, 5);
            monitor.Start();
            try
            {
                Check(disconnected.Wait(5000), "a missing receiver reports disconnected");
                Check(diagnostics.Lines.Contains("Warning/headset/read-failed"), "failure is recorded once");
            }
            finally { monitor.StopAsync().GetAwaiter().GetResult(); }
            Check(Throws<ObjectDisposedException>(() => monitor.Start()) != null, "monitor cannot restart after stop");
        }

        private static void ParallelWithMouse()
        {
            var backend = new Backend();
            HidEndpoint headset = Endpoint();
            HidEndpoint mouse = new HidEndpoint("fixture-mouse", "fixture-mouse-container", HidBus.Usb,
                0xa8a5, 0x2255, 0x100, 2, 0xff01, 0x10, 0, 64, 64, 0);
            backend.Endpoints.Add(mouse);
            backend.Endpoints.Add(headset);
            backend.OpenHook = endpoint => endpoint.VendorId == 0x046d
                ? (IHidReportTransport)new Scripted(headset, Payload(3730, 0x01))
                : throw new System.IO.IOException("fixture mouse unavailable");

            var registry = new PeripheralRegistry(backend, DeviceConfigCatalog.If603);
            var mouseMonitor = new PointerMonitor(registry);
            var headsetMonitor = new HeadsetMonitor(backend);
            var read = new ManualResetEventSlim();
            int percent = -1;
            headsetMonitor.ReadingReceived += value => { percent = value.Percent; read.Set(); };
            headsetMonitor.Configure(true, 5);
            mouseMonitor.Configure(true, 30);
            mouseMonitor.Start();
            headsetMonitor.Start();
            try
            {
                Check(read.Wait(5000), "headset reading arrives while the mouse session is failing");
                Check(percent == 20, "headset reading is independent of the mouse failure");
            }
            finally
            {
                headsetMonitor.StopAsync().GetAwaiter().GetResult();
                mouseMonitor.StopAsync().GetAwaiter().GetResult();
            }
        }

        private static void NumberedFraming()
        {
            var payload = new byte[19];
            byte[] frame = { 0x11, 0xff, 0x05, 0x0d, 0x0f, 0x0a, 0x01 };
            HidReportFraming.DecodeNumbered(frame, payload);
            Check(payload[0] == 0xff && payload[1] == 0x05 && payload[2] == 0x0d && payload[3] == 0x0f &&
                payload[4] == 0x0a && payload[5] == 0x01 && payload[6] == 0, "short numbered frame is unpacked and padded");
            Throws<System.IO.InvalidDataException>(() => HidReportFraming.DecodeNumbered(new byte[] { 0, 1 }, payload));
        }

        private static void Descriptor()
        {
            byte[] descriptor = {
                0x06, 0x43, 0xff,       // Usage Page (Vendor ff43)
                0x0a, 0x02, 0x02,       // Usage (0x0202)
                0xa1, 0x01,             // Collection (Application)
                0x85, 0x11,             // Report ID (0x11)
                0x75, 0x08,             // Report Size (8)
                0x95, 0x13,             // Report Count (19)
                0x81, 0x02,             // Input (Data,Var,Abs)
                0x91, 0x02,             // Output (Data,Var,Abs)
                0xc0                    // End Collection
            };
            HidReportSchema schema = HidReportDescriptor.ParseNumbered(descriptor);
            Check(schema.UsagePage == 0xff43 && schema.Usage == 0x0202 && schema.ReportId == 0x11 &&
                schema.InputPayloadBytes == 19 && schema.OutputPayloadBytes == 19, "numbered vendor collection decoded");
            byte[] unnumbered = {
                0x06, 0x43, 0xff, 0x0a, 0x02, 0x02, 0xa1, 0x01,
                0x75, 0x08, 0x95, 0x13, 0x81, 0x02, 0xc0
            };
            Throws<System.IO.InvalidDataException>(() => HidReportDescriptor.ParseNumbered(unnumbered));
        }
    }
}
