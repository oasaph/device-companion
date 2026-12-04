// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;

namespace DeviceCompanion
{
    internal static class DeviceIdentity
    {

        // Candidates have already passed metadata/report validation. Never guess
        // between devices; a single direct cable takes priority over receivers.
        internal static PeripheralCandidate SelectDevice(IReadOnlyList<PeripheralCandidate> candidates)
        {
            PeripheralCandidate cable = null, receiver = null;
            int cables = 0, receivers = 0;
            foreach (PeripheralCandidate candidate in candidates)
            {
                if (!candidate.Model.TryMatch(candidate.Endpoint, out PeripheralTransportIdentity identity) || identity != candidate.Identity)
                    throw new ArgumentException(L.Get("Device.InvalidCandidate"), nameof(candidates));
                if (identity.Transport == PointerTransport.UsbCable) { cable = candidate; cables++; }
                else if (identity.Transport == PointerTransport.WirelessReceiver) { receiver = candidate; receivers++; }
                else throw new ArgumentException(L.Get("Device.InvalidCandidate"), nameof(candidates));
            }
            if (cables > 1 || (cables == 0 && receivers > 1))
                throw new IOException(L.Get("Device.AmbiguousTransport"));
            if (cables == 1) return cable;
            if (receivers == 1) return receiver;
            throw new ReceiverNotFoundException(L.Get("Device.NoIf603"));
        }

        internal static void RequireSettingsWrite(PointerTransport transport, PointerTransport snapshotTransport)
        {
            if ((transport != PointerTransport.WirelessReceiver && transport != PointerTransport.UsbCable) || transport != snapshotTransport)
                throw new InvalidOperationException(L.Get("Device.SnapshotTransport"));
        }
    }
}
