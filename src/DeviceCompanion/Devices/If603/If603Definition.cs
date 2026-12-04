// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace DeviceCompanion
{
    internal sealed class If603Definition : PeripheralDefinition
    {
        internal static readonly If603Definition Instance = new If603Definition();
        private static readonly PeripheralSettings settings = new PeripheralSettings(200, 8000, 100, 6, 125, 250, 500, 1000);
        // The BLE HID module reports Xiaomi's vendor/product identity and exposes
        // only standard mouse/consumer/keyboard collections. No vendor control
        // collection exists, so this identity is used for input observation only.
        internal const ushort BluetoothVendorId = 0x2717;
        internal const ushort BluetoothProductId = 0x32b0;
        private static readonly IReadOnlyList<PeripheralTransportIdentity> identities = Array.AsReadOnly(new[] {
            new PeripheralTransportIdentity(PointerTransport.UsbCable, 0xa8a4, 0x2255, 2, 0xff01, 0x10, 0, 64, 64, 0),
            new PeripheralTransportIdentity(PointerTransport.WirelessReceiver, 0xa8a5, 0x2255, 2, 0xff01, 0x10, 0, 64, 64, 0)
        });
        private If603Definition() { }
        public override string Id => "hrebos.osiris-if603"; // Persisted device key; changing it would orphan battery history.
        public override string DisplayName => "HREBOS Osiris IF-603";
        public override string Manufacturer => "Hrebos"; // Device vendor identity; not the project name.
        public override PeripheralCapabilities Capabilities => PeripheralCapabilities.Battery | PeripheralCapabilities.Dpi |
            PeripheralCapabilities.Polling | PeripheralCapabilities.Settings | PeripheralCapabilities.InputTester;
        public override PeripheralSettings Settings => settings;
        public override IReadOnlyList<PeripheralTransportIdentity> SupportedTransports => identities;
        public override bool SupportsSettingsWrites(PointerTransport transport, string firmware) => Protocol.SupportsSettingsWrites(transport, firmware);
        public override bool SupportsDpiNotifications(PointerTransport transport) =>
            transport == PointerTransport.WirelessReceiver || transport == PointerTransport.UsbCable;
        internal override bool TryMatchInput(PeripheralInputIdentity input, out PointerTransport transport)
        {
            transport = PointerTransport.Unknown;
            if (input == null || !input.IsMouse || !input.HasRelativeX || !input.HasRelativeY ||
                !input.HasLeft || !input.HasRight || !input.HasMiddle || String.IsNullOrEmpty(input.PhysicalId)) return false;
            if (input.Bus == HidBus.Bluetooth)
            {
                if (input.VendorId != BluetoothVendorId || input.ProductId != BluetoothProductId) return false;
                transport = PointerTransport.Bluetooth; return true;
            }
            if (input.Bus != HidBus.Usb || input.InterfaceNumber != 0) return false;
            foreach (PeripheralTransportIdentity candidate in identities)
                if (input.VendorId == candidate.VendorId && input.ProductId == candidate.ProductId)
                { transport = candidate.Transport; return true; }
            return false;
        }
        internal override bool TryMatch(HidEndpoint endpoint, out PeripheralTransportIdentity identity)
        {
            identity = null;
            // Cable and receiver remain the only control transports. The BLE
            // mode has no vendor collection and never opens a control session.
            if (endpoint == null || endpoint.Bus != HidBus.Usb) return false;
            foreach (PeripheralTransportIdentity candidate in identities)
                if (endpoint.VendorId == candidate.VendorId && endpoint.ProductId == candidate.ProductId &&
                    endpoint.InterfaceNumber == candidate.InterfaceNumber && endpoint.UsagePage == candidate.UsagePage &&
                    endpoint.Usage == candidate.Usage && endpoint.ReportId == candidate.ReportId &&
                    endpoint.InputPayloadBytes == candidate.InputPayloadBytes && endpoint.OutputPayloadBytes == candidate.OutputPayloadBytes &&
                    endpoint.FeaturePayloadBytes == candidate.FeaturePayloadBytes)
                { identity = candidate; return true; }
            return false;
        }
        internal override PeripheralCandidate SelectDevice(IReadOnlyList<PeripheralCandidate> candidates) => DeviceIdentity.SelectDevice(candidates);
        internal override void ValidateRequested(PointerSnapshot expected, int[] dpi, int stage, int polling)
        {
            DeviceIdentity.RequireSettingsWrite(expected.Transport, expected.Transport);
            Protocol.ValidateRequested(dpi, stage, polling);
        }
        internal override IPeripheralDriver Open(PeripheralCandidate candidate, IHidReportTransport transport) => new MouseDevice(candidate, transport);
    }
}
