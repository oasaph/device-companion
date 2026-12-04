// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;

namespace DeviceCompanion
{
    public sealed class PeripheralRegistry
    {
        public static PeripheralRegistry Default { get; } = new PeripheralRegistry(PlatformServices.Current.Hid, DeviceConfigCatalog.If603);
        public IReadOnlyList<PeripheralDefinition> Models { get; }
        private readonly IHidBackend backend;
        internal PeripheralRegistry(IHidBackend backend, params PeripheralDefinition[] models)
        { this.backend = backend; Models = Array.AsReadOnly((PeripheralDefinition[])models.Clone()); }

        internal bool TryMatchInput(PeripheralInputIdentity input, out PeripheralDefinition model, out PointerTransport transport)
        {
            model = null;
            transport = PointerTransport.Unknown;
            foreach (PeripheralDefinition candidate in Models)
            {
                if ((candidate.Capabilities & PeripheralCapabilities.InputTester) == 0 ||
                    !candidate.TryMatchInput(input, out PointerTransport candidateTransport)) continue;
                // Raw input is not an error surface: ignore ambiguous identities.
                if (model != null) { model = null; transport = PointerTransport.Unknown; return false; }
                model = candidate;
                transport = candidateTransport;
            }
            return model != null;
        }

        // Bluetooth HID input is discovery-only: it has no vendor control
        // collection, so it can bind the input tester but not a settings session.
        internal bool TryDiscoverBluetoothInput(out PeripheralDefinition model, out PeripheralInputIdentity input)
        {
            model = null;
            input = null;
            if (!(backend is IBluetoothInputDiscovery discovery)) return false;
            foreach (PeripheralInputIdentity candidate in discovery.EnumerateBluetoothInputs())
            {
                if (!TryMatchInput(candidate, out PeripheralDefinition match, out PointerTransport transport) ||
                    transport != PointerTransport.Bluetooth) continue;
                if (model != null) { model = null; input = null; return false; }
                model = match; input = candidate;
            }
            return model != null;
        }

        // Never use registration order to resolve overlapping model identities.
        internal bool TryMatch(HidEndpoint endpoint, out PeripheralCandidate match)
        {
            match = null;
            foreach (PeripheralDefinition model in Models)
            {
                if (!model.TryMatch(endpoint, out PeripheralTransportIdentity identity)) continue;
                if (match != null) throw new IOException(L.Get("Device.AmbiguousModel"));
                match = new PeripheralCandidate(endpoint, model, identity);
            }
            return match != null;
        }

        internal PeripheralCandidate Select(IReadOnlyList<PeripheralCandidate> candidates)
        {
            if (candidates.Count == 0) throw new ReceiverNotFoundException(L.Get("Device.NoSupportedPeripheral"));
            PeripheralDefinition model = candidates[0].Model;
            foreach (PeripheralCandidate candidate in candidates)
            {
                if (!ReferenceEquals(candidate.Model, model)) throw new IOException(L.Get("Device.AmbiguousModel"));
            }
            PeripheralCandidate selected = model.SelectDevice(candidates);
            foreach (PeripheralCandidate candidate in candidates)
                if (ReferenceEquals(candidate, selected)) return candidate;
            throw new IOException(L.Get("Device.InvalidCandidate"));
        }

        internal PeripheralCandidate Discover(PeripheralDefinition onlyModel = null)
        {
            List<PeripheralCandidate> candidates = new List<PeripheralCandidate>();
            foreach (HidEndpoint endpoint in backend.Enumerate())
                if (TryMatch(endpoint, out PeripheralCandidate candidate) && (onlyModel == null || ReferenceEquals(candidate.Model, onlyModel)))
                    candidates.Add(candidate);
            return Select(candidates);
        }
        internal IHidReportTransport OpenTransport(PeripheralCandidate candidate)
        {
            if (!Contains(candidate.Model) || !candidate.Model.TryMatch(candidate.Endpoint, out _))
                throw new IOException(L.Get("Device.InvalidCandidate"));
            IHidReportTransport opened = backend.Open(candidate.Endpoint);
            if (opened.Endpoint != candidate.Endpoint)
            {
                opened.Dispose();
                throw new IOException(L.Get("Device.IdentityChanged"));
            }
            return opened;
        }
        internal IPeripheralDriver Open() => Open(Discover());
        internal IPeripheralDriver Open(PeripheralCandidate candidate)
        {
            IHidReportTransport opened = OpenTransport(candidate);
            try { return candidate.Model.Open(candidate, opened); }
            catch { opened.Dispose(); throw; }
        }
        internal void ValidateRequested(PointerSnapshot expected, int[] dpi, int stage, int polling)
        {
            PeripheralDefinition model = expected.Model;
            if (model == null || !Contains(model) || expected.SessionIdentity == null)
                throw new InvalidOperationException(L.Get("Device.UnknownSnapshotModel"));
            model.ValidateRequested(expected, dpi, stage, polling);
        }
        private bool Contains(PeripheralDefinition model)
        {
            foreach (PeripheralDefinition known in Models) if (ReferenceEquals(known, model)) return true;
            return false;
        }
    }
}
