// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace DeviceCompanion
{
    // A validated read-only descriptor profile. It has no codec: the session
    // only sends the declared query and decodes the declared reply.
    internal sealed class DescriptorDefinition : IPeripheralProfile
    {
        private readonly DeviceConfig config;

        internal DescriptorDefinition(DeviceConfig config)
        {
            this.config = config ?? throw new ArgumentNullException(nameof(config));
            if (config.Protocol != DeviceProtocols.Descriptor)
                throw new ArgumentException("the config is not a " + DeviceProtocols.Descriptor + " config", nameof(config));
        }

        internal DeviceConfig Config => config;
        internal DescriptorBattery Battery => config.Battery;
        public string Id => config.Id;
        public string DisplayName => config.DisplayName;
        public string Manufacturer => config.Manufacturer;
        public PeripheralCategory Category => config.Category;
        public PeripheralCapabilities Capabilities => config.Capabilities;
        public bool IsPlugin => true;
        public bool UseCategoryGlyph => true;
        // Persisted decision key; a descriptor id can never collide with a built-in.
        internal string PersistedId => "plugin." + config.Id;
        // Base file name only: a full path is never stored or shown.
        internal string SourceFile => config.SourceFile;

        // v1: USB and exactly one declared rule, matched field for field.
        internal bool Matches(HidEndpoint endpoint)
        {
            if (endpoint == null || endpoint.Bus != HidBus.Usb) return false;
            int count = 0;
            foreach (DeviceMatch match in config.Matches)
            {
                if (match.Bus != HidBus.Usb) continue;
                if (endpoint.VendorId != match.VendorId || endpoint.ProductId != match.ProductId ||
                    endpoint.InterfaceNumber != match.InterfaceNumber || endpoint.UsagePage != match.UsagePage ||
                    endpoint.Usage != match.Usage || endpoint.ReportId != match.ReportId ||
                    endpoint.InputPayloadBytes != match.InputBytes || endpoint.OutputPayloadBytes != match.OutputBytes ||
                    endpoint.FeaturePayloadBytes != match.FeatureBytes) continue;
                count++;
            }
            return count == 1;
        }
    }
}
