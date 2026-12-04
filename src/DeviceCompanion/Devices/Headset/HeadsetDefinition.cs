// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace DeviceCompanion
{
    // Logitech G535 LIGHTSPEED receiver. The dongle exposes one HID++ 1.0
    // charge register and write-only settings; identity and ranges come from
    // devices/g535.json, the query/voltage curve stay in this codec.
    internal sealed class HeadsetDefinition : IPeripheralProfile
    {
        internal const byte QueryReportId = 0x11; // HID++ long output report.
        internal const int ReadTimeoutMilliseconds = 1000;

        private readonly DeviceConfig config;

        internal HeadsetDefinition(DeviceConfig config)
        {
            this.config = config ?? throw new ArgumentNullException(nameof(config));
            if (config.Protocol != DeviceProtocols.G535)
                throw new ArgumentException("the config is not a " + DeviceProtocols.G535 + " config", nameof(config));
        }

        internal DeviceConfig Config => config;
        public string Id => config.Id;
        public string DisplayName => config.DisplayName;
        public string Manufacturer => config.Manufacturer;
        public PeripheralCategory Category => config.Category;
        public PeripheralCapabilities Capabilities => config.Capabilities;
        public bool IsPlugin => false;
        public bool UseCategoryGlyph => false;
        internal AudioOptions Audio => config.Audio;
        internal ushort VendorId => config.Matches[0].VendorId;
        internal ushort ProductId => config.Matches[0].ProductId;

        // Both collections are candidates; the vendor collection answers the
        // charge register on hardware, so it is probed first (priority 0).
        internal bool TryMatch(HidEndpoint endpoint, out int rank)
        {
            rank = 0;
            if (endpoint == null || endpoint.Bus != HidBus.Usb || endpoint.ReportId == 0) return false;
            foreach (DeviceMatch match in config.Matches)
            {
                if (endpoint.VendorId != match.VendorId || endpoint.ProductId != match.ProductId) continue;
                if (endpoint.InputPayloadBytes < match.InputBytes || endpoint.OutputPayloadBytes < match.OutputBytes) continue;
                if (endpoint.UsagePage != match.UsagePage || endpoint.Usage != match.Usage) continue;
                rank = match.Priority;
                return true;
            }
            return false;
        }

        internal IReadOnlyList<HidEndpoint> Candidates(IHidBackend backend)
        {
            var matched = new List<KeyValuePair<int, HidEndpoint>>();
            foreach (HidEndpoint endpoint in backend.Enumerate())
                if (TryMatch(endpoint, out int rank)) matched.Add(new KeyValuePair<int, HidEndpoint>(rank, endpoint));
            matched.Sort((left, right) =>
            {
                int order = left.Key.CompareTo(right.Key);
                return order != 0 ? order : String.CompareOrdinal(left.Value.NativePath, right.Value.NativePath);
            });
            var result = new HidEndpoint[matched.Count];
            for (int i = 0; i < matched.Count; i++) result[i] = matched[i].Value;
            return result;
        }
    }

    // Voltage-to-percentage knots for the G535, matching HeadsetControl's
    // calibration. Values below the lowest knot are not a usable reading.
    internal static class HeadsetBatteryCurve
    {
        private static readonly int[] Percentages = { 100, 50, 30, 20, 5, 0 };
        private static readonly int[] Voltages = { 4175, 3817, 3766, 3730, 3664, 3310 };

        internal static int Percent(int millivolts)
        {
            if (millivolts <= 0) return -1;
            for (int i = 0; i < Voltages.Length; i++)
            {
                if (millivolts >= Voltages[i]) return Percentages[i];
                if (i < Voltages.Length - 1 && millivolts >= Voltages[i + 1])
                {
                    int span = Voltages[i] - Voltages[i + 1];
                    if (span == 0) return Percentages[i + 1];
                    double fraction = (double)(millivolts - Voltages[i + 1]) / span;
                    return Percentages[i + 1] + (int)(fraction * (Percentages[i] - Percentages[i + 1]));
                }
            }
            return -1;
        }
    }
}
