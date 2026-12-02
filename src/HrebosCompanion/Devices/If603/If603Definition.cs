using System;
using System.Collections.Generic;

namespace Hrebos
{
    internal sealed class If603Definition : PeripheralDefinition
    {
        internal static readonly If603Definition Instance = new If603Definition();
        private static readonly PeripheralSettings settings = new PeripheralSettings(200, 8000, 100, 6, 125, 250, 500, 1000);
        private static readonly IReadOnlyList<PeripheralTransportIdentity> identities = Array.AsReadOnly(new[] {
            new PeripheralTransportIdentity(MouseTransport.UsbCable, 0xa8a4, 0x2255, 2, 0xff01, 0x10, 0, 64, 64, 0),
            new PeripheralTransportIdentity(MouseTransport.WirelessReceiver, 0xa8a5, 0x2255, 2, 0xff01, 0x10, 0, 64, 64, 0)
        });
        private If603Definition() { }
        public override string Id => "hrebos.osiris-if603";
        public override string DisplayName => "Osiris IF-603";
        public override string Manufacturer => "Hrebos";
        public override PeripheralCapabilities Capabilities => PeripheralCapabilities.Battery | PeripheralCapabilities.Dpi |
            PeripheralCapabilities.Polling | PeripheralCapabilities.Settings | PeripheralCapabilities.InputTester;
        public override PeripheralSettings Settings => settings;
        public override IReadOnlyList<PeripheralTransportIdentity> SupportedTransports => identities;
        public override bool SupportsSettingsWrites(MouseTransport transport, string firmware) => Protocol.SupportsSettingsWrites(transport, firmware);
        public override bool SupportsDpiNotifications(MouseTransport transport) =>
            transport == MouseTransport.WirelessReceiver || transport == MouseTransport.UsbCable;
        internal override bool TryMatchInput(PeripheralInputIdentity input, out MouseTransport transport)
        {
            transport = MouseTransport.Unknown;
            if (input == null || input.Bus != HidBus.Usb || input.InterfaceNumber != 0 || !input.IsMouse ||
                !input.HasRelativeX || !input.HasRelativeY || !input.HasLeft || !input.HasRight || !input.HasMiddle ||
                String.IsNullOrEmpty(input.PhysicalId)) return false;
            foreach (PeripheralTransportIdentity candidate in identities)
                if (input.VendorId == candidate.VendorId && input.ProductId == candidate.ProductId)
                { transport = candidate.Transport; return true; }
            return false;
        }
        internal override bool TryMatch(HidEndpoint endpoint, out PeripheralTransportIdentity identity)
        {
            identity = null;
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
        internal override void ValidateRequested(MouseSnapshot expected, int[] dpi, int stage, int polling)
        {
            DeviceIdentity.RequireSettingsWrite(expected.Transport, expected.Transport);
            Protocol.ValidateRequested(dpi, stage, polling);
        }
        internal override IPeripheralDriver Open(PeripheralCandidate candidate, IHidReportTransport transport) => new MouseDevice(candidate, transport);
    }
}
