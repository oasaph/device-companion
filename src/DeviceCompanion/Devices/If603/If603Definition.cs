// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace DeviceCompanion
{
    // The verified IF-603 pointer profile. Identity, matching and editor ranges
    // come from devices/if603.json; the protocol stays in the compiled codec.
    internal sealed class If603Definition : PeripheralDefinition
    {
        private readonly DeviceConfig config;
        private readonly PeripheralSettings settings;
        private readonly IReadOnlyList<PeripheralTransportIdentity> identities;

        internal If603Definition(DeviceConfig config)
        {
            this.config = config ?? throw new ArgumentNullException(nameof(config));
            if (config.Protocol != DeviceProtocols.If603)
                throw new ArgumentException("the config is not a " + DeviceProtocols.If603 + " config", nameof(config));
            var transports = new List<PeripheralTransportIdentity>(config.Matches.Count);
            foreach (DeviceMatch match in config.Matches)
                transports.Add(new PeripheralTransportIdentity(match.Transport, match.VendorId, match.ProductId,
                    match.InterfaceNumber, match.UsagePage, match.Usage, match.ReportId,
                    match.InputBytes, match.OutputBytes, match.FeatureBytes));
            identities = transports.AsReadOnly();
            var rates = new int[config.Pointer.PollingRates.Count];
            for (int i = 0; i < rates.Length; i++) rates[i] = config.Pointer.PollingRates[i];
            settings = new PeripheralSettings(config.Pointer.DpiMinimum, config.Pointer.DpiMaximum,
                config.Pointer.DpiStep, config.Pointer.StageCount, rates);
        }

        internal DeviceConfig Config => config;
        public override string Id => config.Id; // Persisted device key; changing it would orphan battery history.
        public override string DisplayName => config.DisplayName;
        public override string Manufacturer => config.Manufacturer;
        public override PeripheralCategory Category => config.Category;
        public override bool IsPlugin => false;
        public override bool UseCategoryGlyph => false;
        public override PeripheralCapabilities Capabilities => config.Capabilities;
        public override PeripheralSettings Settings => settings;
        public override IReadOnlyList<PeripheralTransportIdentity> SupportedTransports => identities;
        public override bool SupportsSettingsWrites(PointerTransport transport, string firmware) => Protocol.SupportsSettingsWrites(transport, firmware);
        public override bool SupportsDpiNotifications(PointerTransport transport) =>
            transport == PointerTransport.WirelessReceiver || transport == PointerTransport.UsbCable;

        internal override bool TryMatchInput(PeripheralInputIdentity input, out PointerTransport transport)
        {
            transport = PointerTransport.Unknown;
            if (input == null || !input.IsMouse || String.IsNullOrEmpty(input.PhysicalId)) return false;
            foreach (InputMatch match in config.InputMatches)
            {
                if (input.Bus != match.Bus || input.VendorId != match.VendorId || input.ProductId != match.ProductId) continue;
                if (match.Bus == HidBus.Usb && input.InterfaceNumber != match.InterfaceNumber) continue;
                if (match.RelativeX && !input.HasRelativeX) continue;
                if (match.RelativeY && !input.HasRelativeY) continue;
                if (match.Left && !input.HasLeft) continue;
                if (match.Right && !input.HasRight) continue;
                if (match.Middle && !input.HasMiddle) continue;
                if (match.Bus == HidBus.Bluetooth) { transport = PointerTransport.Bluetooth; return true; }
                foreach (DeviceMatch control in config.Matches)
                    if (control.VendorId == input.VendorId && control.ProductId == input.ProductId)
                    { transport = control.Transport; return true; }
                return false;
            }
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
