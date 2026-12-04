// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DeviceCompanion
{
    internal static class RegistryTests
    {
        internal static void Run()
        {
            TestCases.Run("registry.open-selection", OpenSelection);
            TestCases.Run("registry.ambiguous-discovery", AmbiguousDiscovery);
            TestCases.Run("registry.open-identity-change", OpenIdentityChange);
            TestCases.Run("registry.constructor-failure", ConstructorFailure);
            TestCases.Run("registry.invalid-candidate", InvalidCandidate);
        }

        private static void Check(bool value, string description)
        { if (!value) throw new InvalidOperationException("Registry regression: " + description); }
        private static T Reject<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (Exception error)
            {
                if (error.GetType() == typeof(T)) return (T)error;
                throw new InvalidOperationException("Expected exactly " + typeof(T).Name, error);
            }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }

        private sealed class Backend : IHidBackend
        {
            internal IReadOnlyList<HidEndpoint> Endpoints = Array.Empty<HidEndpoint>();
            internal ScriptedHidTransport Transport;
            internal readonly List<HidEndpoint> Opens = new List<HidEndpoint>();
            internal int Enumerations;
            internal Exception OpenFailure;
            public IReadOnlyList<HidEndpoint> Enumerate() { Enumerations++; return Endpoints; }
            public IHidReportTransport Open(HidEndpoint endpoint)
            {
                Opens.Add(endpoint);
                if (OpenFailure != null) throw OpenFailure;
                return Transport;
            }
        }

        private static void OpenSelection()
        {
            foreach (bool cable in new[] { true, false })
            {
                var transport = new ScriptedHidTransport(cable).Snapshot(cable);
                HidEndpoint receiver = new ScriptedHidTransport(false).Endpoint with { NativePath = "receiver-only-node" };
                var backend = new Backend {
                    Transport = transport,
                    Endpoints = cable ? new[] { receiver, transport.Endpoint, receiver with { NativePath = "second-receiver" } } : new[] { transport.Endpoint }
                };
                var registry = new PeripheralRegistry(backend, DeviceConfigCatalog.If603);
                using (IPeripheralDriver driver = registry.Open())
                {
                    Check(backend.Enumerations == 1 && backend.Opens.SequenceEqual(new[] { transport.Endpoint }), "Opens only selected cable or sole receiver");
                    Check(transport.Writes.Count == 0 && !transport.Disposed, "Construction transfers ownership without probing or closing");
                    PointerSnapshot snapshot = driver.ReadSnapshot();
                    Check(snapshot.Transport == (cable ? PointerTransport.UsbCable : PointerTransport.WirelessReceiver) &&
                        snapshot.PhysicalId == transport.Endpoint.PhysicalId && ReferenceEquals(snapshot.SessionIdentity, transport.SessionIdentity),
                        "Selected real driver publishes opened endpoint/session identity");
                    transport.Complete();
                }
                Check(transport.DisposeCalls == 1, "Successful driver owns transport until disposal");
            }
        }

        private static void AmbiguousDiscovery()
        {
            HidEndpoint cable = new ScriptedHidTransport().Endpoint, receiver = new ScriptedHidTransport(false).Endpoint;
            foreach (HidEndpoint[] endpoints in new[] {
                new[] { cable, cable with { NativePath = "second-cable", PhysicalId = "second-usb" } },
                new[] { receiver, receiver with { NativePath = "second-receiver", PhysicalId = "second-usb" } } })
            {
                var backend = new Backend { Endpoints = endpoints };
                Reject<IOException>(() => new PeripheralRegistry(backend, DeviceConfigCatalog.If603).Open());
                Check(backend.Opens.Count == 0, "Ambiguous physical devices fail before native open");
            }
            var empty = new Backend { Endpoints = new[] { cable with { Usage = 0x11 }, cable with { InterfaceNumber = 0 } } };
            Reject<ReceiverNotFoundException>(() => new PeripheralRegistry(empty, DeviceConfigCatalog.If603).Open());
            Check(empty.Opens.Count == 0, "Unsupported collections never open");
            var overlap = new Backend { Endpoints = new[] { cable } };
            Reject<IOException>(() => new PeripheralRegistry(overlap, DeviceConfigCatalog.If603, new Model()).Open());
            Check(overlap.Opens.Count == 0, "Overlapping model identities cannot use registration order");
            var mixed = new Backend { Endpoints = new[] { cable, receiver } };
            Reject<IOException>(() => new PeripheralRegistry(mixed, new Model(0xa8a4), new Model(0xa8a5)).Open());
            Check(mixed.Opens.Count == 0, "Mixed registered models do not let cable preference choose a model");
        }

        private static void OpenIdentityChange()
        {
            HidEndpoint observed = new ScriptedHidTransport().Endpoint;
            foreach (HidEndpoint changed in new[] {
                observed with { NativePath = "replacement-node" }, observed with { PhysicalId = "replacement-usb" },
                observed with { Revision = 0x101 }, observed with { InterfaceNumber = 0 }, observed with { Bus = HidBus.Other },
                observed with { VendorId = 0xa8a5 }, observed with { ProductId = 0x1234 },
                observed with { UsagePage = 1 }, observed with { Usage = 0x11 }, observed with { ReportId = 1 },
                observed with { InputPayloadBytes = 63 }, observed with { OutputPayloadBytes = 63 }, observed with { FeaturePayloadBytes = 1 } })
            {
                var opened = new ScriptedHidTransport(changed);
                var backend = new Backend { Endpoints = new[] { observed }, Transport = opened };
                Reject<IOException>(() => new PeripheralRegistry(backend, DeviceConfigCatalog.If603).Open());
                Check(backend.Opens.SequenceEqual(new[] { observed }) && opened.DisposeCalls == 1 && opened.Writes.Count == 0 && opened.ReadAttempts == 0,
                    "Enumeration/open identity changes release exactly the opened handle before any protocol I/O");
                opened.Complete();
            }
            var same = new ScriptedHidTransport(observed with { });
            var equal = new Backend { Endpoints = new[] { observed }, Transport = same };
            using (IPeripheralDriver driver = new PeripheralRegistry(equal, DeviceConfigCatalog.If603).Open())
                Check(!same.Disposed, "Equal endpoint values need not share a record instance");
            Check(same.DisposeCalls == 1, "Value-equal reopened transport ownership is preserved");
            same.Complete();
        }

        private static void ConstructorFailure()
        {
            var opened = new ScriptedHidTransport();
            var fault = new InvalidDataException("Synthetic driver constructor failure");
            var model = new Model { ConstructorFailure = fault };
            var backend = new Backend { Endpoints = new[] { opened.Endpoint }, Transport = opened };
            Check(ReferenceEquals(Reject<InvalidDataException>(() => new PeripheralRegistry(backend, model).Open()), fault), "Constructor error is preserved");
            Check(model.OpenCalls == 1 && opened.DisposeCalls == 1 && opened.Writes.Count == 0, "Registry releases transport when driver construction throws");
            opened.Complete();

            var candidateSource = new ScriptedHidTransport();
            var changed = new ScriptedHidTransport(true, "different-physical-device");
            Reject<InvalidOperationException>(() => new MouseDevice(candidateSource.Candidate, changed));
            Check(changed.DisposeCalls == 1 && changed.Writes.Count == 0, "Direct real-driver constructor rejects and closes mismatched endpoint");
            changed.Complete();

            var denied = new UnauthorizedAccessException("Synthetic backend permission refusal");
            var backendFailure = new Backend { Endpoints = new[] { candidateSource.Endpoint }, OpenFailure = denied };
            Check(ReferenceEquals(Reject<UnauthorizedAccessException>(() => new PeripheralRegistry(backendFailure, DeviceConfigCatalog.If603).Open()), denied) &&
                backendFailure.Opens.Count == 1, "Backend failure propagates without retry or fallback selection");
        }

        private static void InvalidCandidate()
        {
            var opened = new ScriptedHidTransport();
            var backend = new Backend { Transport = opened };
            var registry = new PeripheralRegistry(backend, DeviceConfigCatalog.If603);
            var unregistered = new PeripheralCandidate(opened.Endpoint, new Model(), opened.Candidate.Identity);
            Reject<IOException>(() => registry.Open(unregistered));
            var unsupported = new PeripheralCandidate(opened.Endpoint with { InputPayloadBytes = 63 }, DeviceConfigCatalog.If603, opened.Candidate.Identity);
            Reject<IOException>(() => registry.Open(unsupported));
            Check(backend.Opens.Count == 0 && !opened.Disposed, "Invalid candidates never acquire or close any native resource");
            opened.Complete();
            var dishonest = new Model { ReturnForeignSelection = true };
            var discovery = new Backend { Endpoints = new[] { opened.Endpoint } };
            Reject<IOException>(() => new PeripheralRegistry(discovery, dishonest).Open());
            Check(discovery.Opens.Count == 0, "A model cannot select an endpoint outside discovered candidates");
        }

        private sealed class Model : PeripheralDefinition
        {
            private readonly ushort vendor;
            internal Exception ConstructorFailure;
            internal bool ReturnForeignSelection;
            internal int OpenCalls;
            internal Model(ushort vendor = 0) { this.vendor = vendor; }
            public override string Id => "fixture-model-" + vendor;
            public override string DisplayName => "Fixture model";
            public override string Manufacturer => "Fixture";
        public override PeripheralCategory Category => PeripheralCategory.Pointer;
        public override bool IsPlugin => false;
        public override bool UseCategoryGlyph => false;
            public override PeripheralCapabilities Capabilities => DeviceConfigCatalog.If603.Capabilities;
            public override PeripheralSettings Settings => DeviceConfigCatalog.If603.Settings;
            public override IReadOnlyList<PeripheralTransportIdentity> SupportedTransports => DeviceConfigCatalog.If603.SupportedTransports;
            public override bool SupportsDpiNotifications(PointerTransport transport) => false;
            public override bool SupportsSettingsWrites(PointerTransport transport, string firmware) => false;
            internal override bool TryMatch(HidEndpoint endpoint, out PeripheralTransportIdentity identity)
            {
                identity = null;
                return (vendor == 0 || endpoint.VendorId == vendor) && DeviceConfigCatalog.If603.TryMatch(endpoint, out identity);
            }
            internal override bool TryMatchInput(PeripheralInputIdentity input, out PointerTransport transport)
            { transport = PointerTransport.Unknown; return false; }
            internal override PeripheralCandidate SelectDevice(IReadOnlyList<PeripheralCandidate> candidates) => ReturnForeignSelection
                ? new PeripheralCandidate(candidates[0].Endpoint, this, candidates[0].Identity) : candidates[0];
            internal override void ValidateRequested(PointerSnapshot expected, int[] dpi, int stage, int polling) => throw new NotSupportedException();
            internal override IPeripheralDriver Open(PeripheralCandidate candidate, IHidReportTransport transport)
            {
                OpenCalls++;
                throw ConstructorFailure ?? new InvalidOperationException("Unexpected fixture model open");
            }
        }
    }
}
