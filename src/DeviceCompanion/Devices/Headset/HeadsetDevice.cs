// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;

namespace DeviceCompanion
{
    // The receiver answered, but the headset itself is powered off.
    internal sealed class HeadsetOfflineException : IOException
    {
        internal HeadsetOfflineException(string message) : base(message) { }
    }

    internal readonly struct HeadsetReading
    {
        internal string ModelId { get; init; }
        internal int Percent { get; init; }
        internal bool Charging { get; init; }
        internal int Millivolts { get; init; }
        internal DateTime ObservedAt { get; init; }
    }

    internal readonly struct HeadsetConnection
    {
        internal string ModelId { get; init; }
        internal bool Connected { get; init; }
        internal DateTime ObservedAt { get; init; }
    }

    // Owns one receiver handle and the G535 charge exchange. Reads are
    // synchronous on the monitor worker; nothing here touches the UI.
    internal sealed class HeadsetDevice : IDisposable
    {
        private const byte Charging = 0x03;
        private const byte Discharging = 0x01;
        private readonly IHidReportTransport transport;
        private readonly HeadsetDefinition definition;
        private readonly byte[] query;

        internal HeadsetDevice(IHidReportTransport transport, HeadsetDefinition definition)
        {
            this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
            this.definition = definition ?? throw new ArgumentNullException(nameof(definition));
            query = new byte[transport.Endpoint.OutputPayloadBytes];
            // HID++ 1.0 register 0x05, parameter 0x0d: charge level.
            query[0] = 0xff;
            query[1] = 0x05;
            query[2] = 0x0d;
        }

        internal HidEndpoint Endpoint => transport.Endpoint;

        internal HeadsetReading Read(int timeoutMilliseconds)
        {
            if (timeoutMilliseconds < 1) throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));
            long deadline = Stopwatch.GetTimestamp() + (long)(timeoutMilliseconds / 1000.0 * Stopwatch.Frequency);
            transport.WritePayload(query, timeoutMilliseconds);
            byte[] reply = new byte[transport.Endpoint.InputPayloadBytes];
            while (true)
            {
                int remaining = (int)Math.Min(int.MaxValue,
                    (deadline - Stopwatch.GetTimestamp()) * 1000.0 / Stopwatch.Frequency);
                if (remaining <= 0) throw new TimeoutException(L.Get("Headset.NoResponse"));
                if (!transport.TryReadPayload(reply, remaining)) continue;
                if (IsOfflineError(reply)) throw new HeadsetOfflineException(L.Get("Headset.Offline"));
                if (!TryReadBattery(reply, out int millivolts, out bool charging)) continue;
                return new HeadsetReading
                {
                    ModelId = definition.Id,
                    Percent = HeadsetBatteryCurve.Percent(millivolts),
                    Charging = charging,
                    Millivolts = millivolts,
                    ObservedAt = DateTime.UtcNow
                };
            }
        }

        // Mic passthrough (sidetone) and auto-off accept a value byte and echo
        // it back. They are write-only: no query exposes the current value.
        internal void SetMicPassthrough(int percent)
        {
            if (percent < definition.Audio.MicPassthroughMinimum || percent > definition.Audio.MicPassthroughMaximum)
                throw new ArgumentOutOfRangeException(nameof(percent));
            ApplySetting(0x04, 0x1d, (byte)percent);
        }

        internal void SetAutoOff(int minutes)
        {
            if (!definition.Audio.IsAutoOff(minutes)) throw new ArgumentOutOfRangeException(nameof(minutes));
            ApplySetting(0x05, 0x2d, (byte)minutes);
        }

        private void ApplySetting(byte register, byte parameter, byte value)
        {
            int timeout = HeadsetDefinition.ReadTimeoutMilliseconds;
            long deadline = Stopwatch.GetTimestamp() + (long)(timeout / 1000.0 * Stopwatch.Frequency);
            byte[] payload = new byte[transport.Endpoint.OutputPayloadBytes];
            payload[0] = 0xff; payload[1] = register; payload[2] = parameter; payload[3] = value;
            transport.WritePayload(payload, timeout);
            byte[] reply = new byte[transport.Endpoint.InputPayloadBytes];
            while (true)
            {
                int remaining = (int)Math.Min(int.MaxValue,
                    (deadline - Stopwatch.GetTimestamp()) * 1000.0 / Stopwatch.Frequency);
                if (remaining <= 0) throw new TimeoutException(L.Get("Headset.NoResponse"));
                if (!transport.TryReadPayload(reply, remaining)) continue;
                if (IsOfflineError(reply)) throw new HeadsetOfflineException(L.Get("Headset.Offline"));
                if (reply.Length >= 4 && reply[0] == 0xff && reply[1] == register && reply[2] == parameter && reply[3] == value)
                    return;
            }
        }

        // A powered-off headset is answered by the receiver with a HID++
        // error frame: FF FF <register> <parameter> <error>.
        internal static bool IsOfflineError(ReadOnlySpan<byte> reply) =>
            reply.Length >= 5 && reply[0] == 0xff && reply[1] == 0xff;

        // The receiver answers with a long report (ID 0x11) whose payload,
        // after the transport strips the report ID, is FF 05 0D <mV hi> <mV lo> <state>.
        internal static bool TryReadBattery(ReadOnlySpan<byte> reply, out int millivolts, out bool charging)
        {
            millivolts = 0;
            charging = false;
            if (reply.Length < 6 || reply[0] != 0xff || reply[1] != 0x05 || reply[2] != 0x0d) return false;
            millivolts = (reply[3] << 8) | reply[4];
            byte state = reply[5];
            if (state != Charging && state != Discharging) return false;
            charging = state == Charging;
            return true;
        }

        public void Dispose() => transport.Dispose();
    }
}
