// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;

namespace DeviceCompanion
{
    public enum If603ReadQuery { Firmware, Settings, Battery, Online, Identifier, ButtonTable }
    // An intentionally closed query surface: never accepts caller-authored output bytes.
    public sealed class If603CaptureSession : IDisposable
    {
        private readonly object gate = new object();
        private readonly IHidReportTransport hid;
        private readonly byte[] report = new byte[64];
        private bool disposed, pending;
        private byte pendingCommand;
        private long pendingStart;
        private int pendingTimeout;
        public PointerTransport Transport { get; }
        public If603CaptureSession() : this(PeripheralRegistry.Default.Discover(DeviceConfigCatalog.If603)) { }
        private If603CaptureSession(PeripheralCandidate candidate) : this(candidate, PeripheralRegistry.Default.OpenTransport(candidate)) { }
        internal If603CaptureSession(PeripheralCandidate candidate, IHidReportTransport transport)
        { hid = transport; Transport = candidate.Identity.Transport; }
        public static void ConfigureCulture(string preference) => L.Configure(preference);
        public void SendQuery(If603ReadQuery query, int timeoutMilliseconds)
        {
            lock (gate)
            {
                ThrowIfDisposed();
                if (pending) throw new InvalidOperationException(L.Get("Device.InvalidCommand"));
                if (timeoutMilliseconds < 1 || timeoutMilliseconds > 2000) throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));
                if (query == If603ReadQuery.Online && Transport != PointerTransport.WirelessReceiver)
                    throw new InvalidOperationException(L.Get("Hid.CableOnlineQuery"));
                report.AsSpan().Clear();
                ReadOnlySpan<byte> prefix = query switch {
                    If603ReadQuery.Firmware => [0x55, 0x03],
                    If603ReadQuery.Settings => [0x55, 0x0e],
                    If603ReadQuery.Battery => [0x55, 0x30, 0xa5, 0x0b, 0x2e, 1, 1, 0, 0, 0],
                    If603ReadQuery.Online => [0x55, 0xed, 0, 1, 0x2e, 0, 0, 0],
                    If603ReadQuery.Identifier => [0x55, 0x04],
                    If603ReadQuery.ButtonTable => [0x55, 0x08, 0xa5, 0x0b, 0x2c, 0, 0, 0, 0, 0],
                    _ => throw new ArgumentOutOfRangeException(nameof(query))
                };
                prefix.CopyTo(report);
                pendingStart = Stopwatch.GetTimestamp(); pendingTimeout = timeoutMilliseconds;
                pendingCommand = report[1]; pending = true;
                try { hid.WritePayload(report, Remaining()); Remaining(); }
                catch { Dispose(); throw; }
            }
        }
        public bool TryReadReport(byte[] payload, int timeoutMilliseconds)
        {
            if (payload == null || payload.Length != 64) throw new ArgumentException(nameof(payload));
            if (timeoutMilliseconds < 1 || timeoutMilliseconds > 2000) throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));
            lock (gate)
            {
                ThrowIfDisposed();
                try
                {
                    int timeout = pending ? Math.Min(timeoutMilliseconds, Remaining()) : timeoutMilliseconds;
                    bool read = hid.TryReadPayload(payload, timeout);
                    if (pending) Remaining();
                    if (!read) return false;
                    if (payload[0] != 0xaa) throw new InvalidDataException(L.Get("Device.ReportMarker"));
                    if (pending && Matches(payload, pendingCommand)) pending = false;
                    return true;
                }
                catch { Dispose(); throw; }
            }
        }
        public byte[] Query(If603ReadQuery query, int timeoutMilliseconds)
        {
            lock (gate)
            {
                SendQuery(query, timeoutMilliseconds);
                byte[] payload = new byte[64];
                while (pending) TryReadReport(payload, Remaining());
                return payload;
            }
        }
        private static bool Matches(byte[] payload, byte command) => payload[1] == command &&
            (command != 0xed || !Protocol.TryDecodeConnectionNotification(payload, out _));
        private int Remaining()
        {
            int remaining = pendingTimeout - (int)Math.Min(int.MaxValue, Stopwatch.GetElapsedTime(pendingStart).TotalMilliseconds);
            if (remaining <= 0) { Dispose(); throw new TimeoutException(L.Get("Device.ResponseTimeout")); }
            return remaining;
        }
        private void ThrowIfDisposed() { if (disposed) throw new ObjectDisposedException(nameof(If603CaptureSession)); }
        public void Dispose() { lock (gate) { if (disposed) return; disposed = true; hid.Dispose(); } }
    }
}
