// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace DeviceCompanion
{
    // Logitech G535 LIGHTSPEED receiver. The dongle exposes one HID++ 1.0
    // charge register and no settings surface: battery and charging only.
    internal sealed class HeadsetDefinition
    {
        internal static readonly HeadsetDefinition Instance = new HeadsetDefinition();
        internal const ushort VendorId = 0x046d;
        internal const ushort ProductId = 0x0ac4;
        internal const byte QueryReportId = 0x11; // HID++ long output report.
        internal const int ReadTimeoutMilliseconds = 1000;

        private HeadsetDefinition() { }

        internal string Id => "logitech.g535";
        internal string DisplayName => "Logitech G535";
        internal string Manufacturer => "Logitech";

        // Both collections are candidates; the vendor collection answers the
        // charge register on hardware, so it is probed first.
        internal bool TryMatch(HidEndpoint endpoint, out int rank)
        {
            rank = 0;
            if (endpoint == null || endpoint.Bus != HidBus.Usb || endpoint.VendorId != VendorId ||
                endpoint.ProductId != ProductId || endpoint.ReportId == 0 ||
                endpoint.InputPayloadBytes < 6 || endpoint.OutputPayloadBytes < 3) return false;
            if (endpoint.UsagePage == 0xff43 && endpoint.Usage == 0x0202) { rank = 0; return true; }
            if (endpoint.UsagePage == 0x000c && endpoint.Usage == 0x0001) { rank = 1; return true; }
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

    // Write-only settings: the device never reports their current values.
    internal static class HeadsetSettings
    {
        internal const int MicPassthroughMinimum = 0;
        internal const int MicPassthroughMaximum = 100;
        internal static readonly int[] AutoOffMinutes = { 0, 1, 2, 5, 10, 15, 30 };

        internal static bool IsAutoOff(int minutes)
        {
            foreach (int allowed in AutoOffMinutes) if (allowed == minutes) return true;
            return false;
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
