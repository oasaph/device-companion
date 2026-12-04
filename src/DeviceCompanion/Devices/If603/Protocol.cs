// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace DeviceCompanion
{
    public static class Protocol
    {
        private static readonly byte[] WiredFirmwarePrefix = {
            0x59, 0x4a, 0x58, 0x2e, 0x63, 0x6f, 0x2e, 0x6d, 0x6f, 0x75, 0x73, 0x65,
            0xaa, 0x02, 0x03, 0x32, 0x32, 0x30 };


        internal static bool SupportsSettingsWrites(PointerTransport transport, string firmware)
        {
            if (firmware == null) return false;
            return transport == PointerTransport.WirelessReceiver ? firmware.StartsWith("YJX.co.mouse271220", StringComparison.Ordinal) :
                transport == PointerTransport.UsbCable && firmware == @"YJX.co.mouse\xAA\x02\x03220Nov  4 202510:53:55May  6 202415:15:45";
        }
        internal static string DecodeFirmware(byte[] payload, PointerTransport transport)
        {
            ValidateReply(payload, 0x03);
            if (transport == PointerTransport.UsbCable)
            {
                for (int i = 0; i < WiredFirmwarePrefix.Length; i++)
                    if (payload[8 + i] != WiredFirmwarePrefix[i])
                        throw new InvalidDataException(L.Get("Device.FirmwareFamily"));
                // Only the captured binary family marker is accepted. The rest
                // of this fixed-width body consists of printable version dates.
                for (int i = 8 + WiredFirmwarePrefix.Length; i < payload.Length; i++)
                    if (payload[i] < 32 || payload[i] > 126)
                        throw new InvalidDataException(L.Get("Device.FirmwareBody"));
                StringBuilder text = new StringBuilder(65);
                for (int i = 8; i < payload.Length; i++)
                {
                    byte value = payload[i];
                    if (value >= 32 && value <= 126 && value != (byte)'\\') text.Append((char)value);
                    else text.Append("\\x").Append(value.ToString("X2", CultureInfo.InvariantCulture));
                }
                return text.ToString();
            }
            if (transport != PointerTransport.WirelessReceiver)
                throw new InvalidDataException(L.Get("Device.FirmwareTransport"));
            int end = 8;
            while (end < payload.Length && payload[end] != 0)
            {
                if (payload[end] < 32 || payload[end] > 126)
                    throw new InvalidDataException(L.Get("Device.FirmwareNonAscii"));
                end++;
            }
            if (end == 8) throw new InvalidDataException(L.Get("Device.FirmwareEmpty"));
            return Encoding.ASCII.GetString(payload, 8, end - 8);
        }

        internal static void ValidateWiredBatteryReply(byte[] payload)
        {
            // Accept only the captured cable envelope (P3=71), not the
            // receiver envelope (P3=0B). Other cable variants remain unknown.
            if (payload == null || payload.Length != 64 || payload[0] != 0xaa || payload[1] != 0x30 ||
                payload[2] != 0xa5 || payload[3] != 0x71 || payload[4] != 0x0a || payload[5] != 1 || payload[6] != 1 ||
                payload[7] != 0 || payload[8] > 100 || payload[9] > 1)
                throw new InvalidDataException(L.Get("Device.CableBatteryResponse"));
        }
        public static bool TryDecodeConnectionReply(byte[] payload, out PointerConnectionState state)
        {
            return TryDecodeConnection(payload, 0, false, out state);
        }

        public static bool TryDecodeConnectionNotification(byte[] payload, out PointerConnectionState state)
        {
            return TryDecodeConnection(payload, 0, true, out state);
        }

        internal static bool TryDecodeConnection(byte[] report, int offset, bool notification, out PointerConnectionState state)
        {
            state = PointerConnectionState.Unknown;
            byte envelope = notification ? (byte)0xae : (byte)0;
            byte flag = notification ? (byte)1 : (byte)0;
            if (report == null || offset < 0 || report.Length - offset != 64 ||
                report[offset] != 0xaa || report[offset + 1] != 0xed || report[offset + 2] != envelope ||
                report[offset + 4] != 1 || report[offset + 5] != flag ||
                report[offset + 6] != flag || report[offset + 7] != flag) return false;
            // P3 is checksum-like, not a universal checksum contract. Unknown
            // state codes retain their well-formed envelope but are never online.
            if (report[offset + 8] == 2) state = PointerConnectionState.PointerOnline;
            else if (report[offset + 8] == 1) state = PointerConnectionState.PointerOffline;
            return true;
        }

        public static bool TryDecodeBatteryNotification(byte[] payload, out int percent, out bool charging)
        {
            return TryDecodeBatteryNotification(payload, 0, out percent, out charging);
        }

        internal static bool TryDecodeBatteryNotification(byte[] report, int offset, out int percent, out bool charging)
        {
            percent = -1; charging = false;
            if (report == null || offset < 0 || report.Length - offset != 64 ||
                report[offset] != 0xaa || report[offset + 1] != 0xfa || report[offset + 2] != 0xa5 ||
                report[offset + 4] != 0x38 || report[offset + 5] != 1 || report[offset + 6] != 1 ||
                report[offset + 7] != 0 || report[offset + 8] != 0xd0 ||
                report[offset + 9] > 100 || report[offset + 10] > 1) return false;
            percent = report[offset + 9]; charging = report[offset + 10] == 1;
            return true;
        }

        public static bool TryDecodeStageNotification(byte[] payload, out int stage)
        {
            return TryDecodeStageNotification(payload, 0, out stage);
        }

        internal static bool TryDecodeStageNotification(byte[] report, int offset, out int stage)
        {
            return TryDecodeStageNotification(report, offset, PointerTransport.WirelessReceiver, out stage);
        }

        internal static bool TryDecodeStageNotification(byte[] report, int offset, PointerTransport transport, out int stage)
        {
            stage = 0;
            // Captured receiver AE/10 and cable 00/10 envelopes are distinct.
            // D0 and unknown transports never establish a DPI stage.
            if (transport != PointerTransport.WirelessReceiver && transport != PointerTransport.UsbCable) return false;
            byte envelope = transport == PointerTransport.UsbCable ? (byte)0 : (byte)0xae;
            byte flag = transport == PointerTransport.UsbCable ? (byte)0 : (byte)1;
            if (report == null || offset < 0 || report.Length - offset != 64 ||
                report[offset] != 0xaa || report[offset + 1] != 0xfa ||
                report[offset + 2] != envelope || report[offset + 4] != 0x0a ||
                report[offset + 5] != 1 || report[offset + 6] != 1 || report[offset + 7] != flag ||
                report[offset + 8] != 0x10 || report[offset + 9] < 1 || report[offset + 9] > 6) return false;
            stage = report[offset + 9];
            return true;
        }

        public static PointerSnapshot DecodeSettings(byte[] payload)
        {
            ValidateReply(payload, 0x0e);
            int count = payload[11];
            if (count < 1 || count > 6 || payload[12] < 1 || payload[12] > count ||
                payload[10] < 1 || payload[10] > 4)
                throw new InvalidDataException(L.Get("Device.SettingsFields"));
            int[] dpi = new int[6];
            for (int i = 0; i < dpi.Length; i++)
            {
                dpi[i] = payload[13 + 2 * i] | (payload[14 + 2 * i] << 8);
                if (i < count && dpi[i] == 0)
                    throw new InvalidDataException(L.Get("Device.ZeroDpi"));
            }
            return new PointerSnapshot
            {
                Model = DeviceConfigCatalog.If603,
                RawSettings = (byte[])payload.Clone(), Dpi = dpi,
                ActiveStage = payload[12], PollingCode = payload[10], ObservedAt = DateTime.UtcNow
            };
        }

        public static byte[] BuildSettingsWrite(byte[] current, int[] dpi, int activeStage, int pollingCode, PointerTransport transport)
        {
            DeviceIdentity.RequireSettingsWrite(transport, transport);
            DecodeSettings(current);
            if (current[11] != 6)
                throw new InvalidOperationException(L.Get("Device.WriteStageCount"));
            ValidateRequested(dpi, activeStage, pollingCode);
            byte[] result = (byte[])current.Clone();
            // Receiver byte7=01 is locally verified; cable byte7=00 follows the
            // shipped X11 setMouseConfigData writer. Never derive it from events.
            // Preserve opaque body bytes rather than serializing vendor defaults.
            result[0] = 0x55; result[1] = 0x0f; result[2] = 0xae; result[3] = 0x0a;
            result[4] = 0x2f; result[5] = 1; result[6] = 1;
            result[7] = transport == PointerTransport.UsbCable ? (byte)0 : (byte)1;
            result[10] = (byte)pollingCode;
            result[12] = (byte)activeStage;
            for (int i = 0; i < 6; i++)
            {
                result[13 + i * 2] = (byte)(dpi[i] & 255);
                result[14 + i * 2] = (byte)(dpi[i] >> 8);
            }
            return result;
        }

        internal static void ValidateRequested(int[] dpi, int activeStage, int pollingCode)
        {
            PeripheralSettings settings = DeviceConfigCatalog.If603.Settings;
            if (dpi == null || dpi.Length != settings.StageCount)
                throw new ArgumentException(L.Get("Device.DpiCount"), "dpi");
            for (int i = 0; i < settings.StageCount; i++)
                if (dpi[i] < settings.DpiMinimum || dpi[i] > settings.DpiMaximum || dpi[i] % settings.DpiStep != 0)
                    throw new ArgumentOutOfRangeException("dpi", L.Get("Device.DpiRange"));
            if (activeStage < 1 || activeStage > settings.StageCount)
                throw new ArgumentOutOfRangeException("activeStage", L.Get("Device.StageRange"));
            if (pollingCode < 1 || pollingCode > settings.PollingRates.Count)
                throw new ArgumentOutOfRangeException("pollingCode", L.Get("Device.PollingRange"));
        }

        internal static void ValidateReply(byte[] payload, byte command)
        {
            if (payload == null || payload.Length != 64 || payload[0] != 0xaa || payload[1] != command)
                throw new InvalidDataException(L.Get("Device.ResponseEcho"));
            // Version/settings carry a 56-byte body. Byte 3 is opaque and is not
            // assumed to stay constant as settings change.
            if ((command == 0x03 || command == 0x0e) &&
                (payload[2] != 0 || payload[4] != 56 || payload[5] != 0 || payload[6] != 0 || payload[7] != 0))
                throw new InvalidDataException(L.Get("Device.SettingsFraming"));
            if (command == 0x30 && (payload[2] != 0xa5 || payload[3] != 0x0b ||
                payload[4] != 0x0a || payload[5] != 1 || payload[6] != 1 || payload[7] != 0))
                throw new InvalidDataException(L.Get("Device.BatteryFraming"));
            PointerConnectionState state;
            if (command == 0xed && !TryDecodeConnectionReply(payload, out state))
                throw new InvalidDataException(L.Get("Device.OnlineFraming"));
        }
    }
}
