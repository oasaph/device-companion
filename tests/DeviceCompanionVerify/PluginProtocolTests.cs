// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;

namespace DeviceCompanion
{
    // Descriptor protocol decode, the read-only session and host composition.
    internal static class PluginProtocolTests
    {
        internal static void Run()
        {
            TestCases.Run("plugin.protocol-decode", Decode);
            TestCases.Run("plugin.session-read-only", SessionReadOnly);
            TestCases.Run("plugin.session-failure-recovery", FailureRecovery);
            TestCases.Run("plugin.session-admission", Admission);
            TestCases.Run("plugin.session-shadowed", Shadowed);
            TestCases.Run("plugin.host-composition", HostComposition);
        }

        private static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("Device plugin: " + message);
        }

        private static void Wait(Func<bool> condition, string message, int milliseconds = 8000)
        {
            var clock = Stopwatch.StartNew();
            while (!condition())
            {
                if (clock.ElapsedMilliseconds > milliseconds) throw new TimeoutException(message);
                Thread.Sleep(10);
            }
        }

        private static DeviceConfig Config(string id = "acme.keyboard", string displayName = "Acme Keyboard", string category = "keyboard")
        {
            string json = "{\"schemaVersion\":1,\"protocol\":\"descriptor.v1\",\"id\":\"" + id + "\",\"displayName\":\"" + displayName +
                "\",\"manufacturer\":\"Acme\",\"category\":\"" + category + "\",\"matches\":[{\"vendorId\":4660,\"productId\":22136," +
                "\"interface\":0,\"usagePage\":65280,\"usage\":1,\"reportId\":0,\"inputBytes\":8,\"outputBytes\":8,\"featureBytes\":0}]," +
                "\"battery\":{\"query\":\"00A1010000000000\",\"prefix\":\"00A1\",\"percentByte\":4,\"percentMask\":255," +
                "\"percentShift\":0,\"chargingByte\":5,\"chargingMask\":3,\"chargingShift\":0,\"chargingValues\":{\"1\":\"discharging\",\"3\":\"charging\"}," +
                "\"invalidPercent\":[255]}}";
            return DeviceConfigLoader.Parse(Encoding.UTF8.GetBytes(json), id + ".json", false);
        }

        private static byte[] Reply(int percent, int charging)
        {
            var payload = new byte[8];
            payload[0] = 0x00; payload[1] = 0xA1; payload[2] = 0x01;
            payload[4] = (byte)percent; payload[5] = (byte)charging;
            return payload;
        }

        private static void Decode()
        {
            DescriptorBattery battery = Config().Battery;
            Check(DescriptorProtocol.TryDecode(battery, Reply(87, 3), out int percent, out bool charging) && percent == 87 && charging,
                "valid reply decodes percent and charging");
            Check(DescriptorProtocol.TryDecode(battery, Reply(40, 1), out percent, out charging) && percent == 40 && !charging,
                "discharging value decodes");
            Check(!DescriptorProtocol.TryDecode(battery, Reply(255, 3), out _, out _), "invalid sentinel is rejected");
            Check(!DescriptorProtocol.TryDecode(battery, Reply(101, 3), out _, out _), "impossible percentage is rejected");
            Check(!DescriptorProtocol.TryDecode(battery, Reply(87, 2), out _, out _), "unmapped charging value is rejected");
            byte[] wrongPrefix = Reply(87, 3); wrongPrefix[1] = 0xA2;
            Check(!DescriptorProtocol.TryDecode(battery, wrongPrefix, out _, out _), "prefix mismatch is rejected");
            Check(!DescriptorProtocol.TryDecode(battery, new byte[] { 0x00, 0xA1, 0x01, 0, 87 }, out _, out _), "short payload is rejected");
        }

        private static void SessionReadOnly()
        {
            DeviceConfig config = Config();
            var backend = new Backend();
            var diagnostics = new DiagnosticsState();
            var session = new DescriptorSession(new DescriptorDefinition(config), backend, null, diagnostics);
            backend.Replies.Enqueue(Reply(87, 3));
            session.Configure(true, 5);
            session.Start();
            try
            {
                Wait(() => session.State.BatteryPercent == 87, "descriptor read populates state");
                Check(session.State.Connected && session.State.Charging && session.State.EverConnected, "connected and charging are recorded");
                Check(session.State.Transport == "USB" && session.State.ObservedAt != default, "transport and observation time");
                Check(backend.Opens == 1 && backend.Writes == 1, "one open and exactly one query write per poll");
                Check(backend.LastWrite.SequenceEqual(config.Battery.Query), "only the declared query bytes are written");
                Check(session.Pointer == null && session.Audio == null, "a descriptor exposes no pointer or audio surface");
                Check(session.Profile.IsPlugin && session.Profile.Capabilities == PeripheralCapabilities.Battery, "profile is read-only battery");
            }
            finally { session.StopAsync().GetAwaiter().GetResult(); }
        }

        private static void FailureRecovery()
        {
            DeviceConfig config = Config();
            var backend = new Backend();
            var diagnostics = new DiagnosticsState();
            var session = new DescriptorSession(new DescriptorDefinition(config), backend, null, diagnostics);
            backend.Replies.Enqueue(Reply(60, 1));
            session.Configure(true, 5);
            session.Start();
            try
            {
                Wait(() => session.State.Connected, "first poll succeeds");
                backend.Silent = true;
                session.RefreshAsync().GetAwaiter().GetResult();
                Check(!session.State.Connected && session.State.BatteryPercent == -1, "a timed-out poll takes the device offline");
                int failures = diagnostics.Snapshot().Count(item => item.Reason == "plugin-read-failed");
                Check(failures == 1, "one warning per failure streak");

                backend.Silent = false;
                backend.Replies.Enqueue(Reply(55, 3));
                session.RefreshAsync().GetAwaiter().GetResult();
                Check(session.State.Connected && session.State.BatteryPercent == 55, "a valid reply recovers the session");
                int recoveries = diagnostics.Snapshot().Count(item => item.Reason == "plugin-recovered");
                Check(recoveries == 1, "recovery is logged once (count=" + recoveries + ")");
                Check(backend.Writes == 3, "each poll sends exactly one query");
            }
            finally { session.StopAsync().GetAwaiter().GetResult(); }
        }

        private static void Admission()
        {
            DeviceConfig config = Config();
            var backend = new Backend();
            backend.Replies.Enqueue(Reply(70, 1));
            var admission = new DeviceAdmission(Array.Empty<string>(), Array.Empty<string>());
            var detected = 0;
            admission.CandidateDetected += candidate => Interlocked.Increment(ref detected);
            var session = new DescriptorSession(new DescriptorDefinition(config), backend);
            session.SetAdmission(admission);
            session.Configure(true, 5);
            session.Start();
            try
            {
                Wait(() => Volatile.Read(ref detected) == 1, "an unadded descriptor is detected");
                Check(backend.Opens == 0, "an unadded descriptor is never opened");

                admission.Decline("plugin.acme.keyboard");
                session.RefreshAsync();
                Thread.Sleep(100);
                Check(backend.Opens == 0, "a declined descriptor stays closed");

                admission.Accept("plugin.acme.keyboard");
                Wait(() => session.State.Connected, "accepting wakes the descriptor session");
                Check(backend.Opens == 1, "an accepted descriptor is opened");
            }
            finally { session.StopAsync().GetAwaiter().GetResult(); }
        }

        private static void Shadowed()
        {
            DeviceConfig config = Config();
            var backend = new Backend();
            backend.Replies.Enqueue(Reply(70, 1));
            var diagnostics = new DiagnosticsState();
            var session = new DescriptorSession(new DescriptorDefinition(config), backend,
                _ => "plugin-shadowed", diagnostics);
            session.Configure(true, 5);
            session.Start();
            try
            {
                Wait(() => diagnostics.Snapshot().Any(item => item.Reason == "plugin-shadowed"), "built-in precedence is logged");
                Check(backend.Opens == 0 && !session.State.Connected, "a shadowed endpoint never opens");
            }
            finally { session.StopAsync().GetAwaiter().GetResult(); }
        }

        private static void HostComposition()
        {
            var plugins = new[] { new DescriptorDefinition(Config("acme.zeta", "Zeta", "controller")), new DescriptorDefinition(Config("acme.alpha", "Alpha", "keyboard")) };
            var issues = new[] { new PluginIssue("bad.json", "invalid-json") };
            var host = new PeripheralHost(new EmptyBackend(), new DiagnosticsState(),
                new DeviceAdmission(Array.Empty<string>(), Array.Empty<string>()), plugins, issues);
            try
            {
                Check(host.Sessions.Count == 4, "pointer, audio and two descriptor sessions");
                Check(host.Profiles.Select(profile => profile.Id).SequenceEqual(new[]
                    { "hrebos.osiris-if603", "logitech.g535", "acme.alpha", "acme.zeta" }), "plugins follow built-ins sorted by name");
                Check(host.PluginIssues.Count == 1 && host.PluginIssues[0].ReasonCode == "invalid-json", "issues are exposed");
                Check(host.Sessions[0].Pointer != null && host.Sessions[1].Audio != null &&
                    host.Sessions[2].Pointer == null && host.Sessions[2].Audio == null, "feature seams follow the profile type");
                host.Configure(false, 30);
                host.AttachDiagnostics(new DiagnosticsState());
                host.SetAdmission(new DeviceAdmission(Array.Empty<string>(), Array.Empty<string>()));
            }
            finally { host.Dispose(); }
        }

        private sealed class EmptyBackend : IHidBackend
        {
            public IReadOnlyList<HidEndpoint> Enumerate() => Array.Empty<HidEndpoint>();
            public IHidReportTransport Open(HidEndpoint endpoint) => throw new InvalidOperationException("no endpoints");
        }

        private sealed class Backend : IHidBackend
        {
            internal readonly HidEndpoint Endpoint = new("native", "physical", HidBus.Usb, 4660, 22136, 0, 0, 65280, 1, 0, 8, 8, 0);
            internal readonly Queue<byte[]> Replies = new Queue<byte[]>();
            internal int Opens, Writes;
            internal byte[] LastWrite;
            internal volatile bool Silent;
            public IReadOnlyList<HidEndpoint> Enumerate() => new[] { Endpoint };
            public IHidReportTransport Open(HidEndpoint endpoint)
            {
                Interlocked.Increment(ref Opens);
                return new Transport(this);
            }

            private sealed class Transport : IHidReportTransport
            {
                private readonly Backend owner;
                internal Transport(Backend owner) { this.owner = owner; }
                public HidEndpoint Endpoint => owner.Endpoint;
                public object SessionIdentity { get; } = new object();
                public bool RequiresContinuousSessionForWrites => false;
                public bool TryReadPayload(Span<byte> destination, int timeoutMilliseconds)
                {
                    if (owner.Silent || owner.Replies.Count == 0) { Thread.Sleep(5); return false; }
                    byte[] reply = owner.Replies.Dequeue();
                    reply.AsSpan().CopyTo(destination);
                    return true;
                }
                public void WritePayload(ReadOnlySpan<byte> payload, int timeoutMilliseconds)
                {
                    Interlocked.Increment(ref owner.Writes);
                    owner.LastWrite = payload.ToArray();
                }
                public void Dispose() { }
            }
        }
    }
}
