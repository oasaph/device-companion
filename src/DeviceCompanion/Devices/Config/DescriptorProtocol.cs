// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Text;

namespace DeviceCompanion
{
    // The descriptor.v1 read: one declared output report, one reply layout.
    // Nothing here writes, observes input or interprets a second frame shape.
    internal static class DescriptorProtocol
    {
        internal static bool TryDecode(DescriptorBattery battery, ReadOnlySpan<byte> payload, out int percent, out bool charging)
        {
            percent = -1;
            charging = false;
            if (battery == null || payload.Length <= battery.PercentByte || payload.Length <= battery.ChargingByte) return false;
            if (payload.Length < battery.Prefix.Length || !payload.Slice(0, battery.Prefix.Length).SequenceEqual(battery.Prefix)) return false;

            int value = (payload[battery.PercentByte] & battery.PercentMask) >> battery.PercentShift;
            if (value > 100) return false;
            foreach (int invalid in battery.InvalidPercent)
                if (value == invalid) return false;

            int raw = (payload[battery.ChargingByte] & battery.ChargingMask) >> battery.ChargingShift;
            bool? state = null;
            foreach (var pair in battery.ChargingValues)
                if (pair.Key == raw) { state = pair.Value; break; }
            if (!state.HasValue) return false;

            percent = value;
            charging = state.Value;
            return true;
        }

        internal static string Hex(byte[] bytes)
        {
            var text = new StringBuilder(bytes.Length * 2);
            foreach (byte value in bytes) text.Append(value.ToString("X2"));
            return text.ToString();
        }
    }
}
