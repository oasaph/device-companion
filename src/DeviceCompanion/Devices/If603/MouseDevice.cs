// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace DeviceCompanion
{
    public sealed class MouseDevice : IDisposable, IPeripheralDriver
    {
        private const int TimeoutMilliseconds = 2000;
        private readonly object gate = new object();
        private string devicePath;
        private readonly PointerTransport transport;
        private readonly PeripheralDefinition model;
        private readonly IHidReportTransport hid;
        private readonly Func<PointerSnapshot, string> saveBackup;
        private readonly Func<long> monotonicMilliseconds;
        private IDiagnosticSink diagnostics;
        public PeripheralDefinition Model => model;
        DeviceConnectionState IPeripheralDriver.Connection => Connection;
        BatteryState IPeripheralDriver.Battery => Battery;
        StageNotificationOrder IPeripheralDriver.Notifications => Notifications;
        private bool disposed;
        private readonly byte[] reportPayload = new byte[64];
        internal readonly StageNotificationOrder Notifications = new StageNotificationOrder();
        public event Action<int> StageChanged;
        public event Action<BatteryReading> BatteryChanged;
        public event Action<ConnectionReading> ConnectionChanged;
        internal readonly DeviceConnectionState Connection = new DeviceConnectionState();
        internal BatteryState Battery { get { return Connection.Battery; } }
        public PointerConnectionState ConnectionState { get { lock (gate) { return Connection.State; } } }
        public PointerTransport Transport { get { return transport; } }
        public bool IsConnected { get { lock (gate) { return !disposed; } } }
        void IPeripheralDriver.AttachDiagnostics(IDiagnosticSink sink) { diagnostics = sink; }

        // No request is sent. A quiet receiver is a normal idle timeout, not a
        // failed transaction. The owner must serialize this with commands.
        public bool ReadNotification(int timeoutMilliseconds)
        {
            if (timeoutMilliseconds < 1 || timeoutMilliseconds > 200)
                throw new ArgumentOutOfRangeException("timeoutMilliseconds");
            lock (gate)
            {
                ThrowIfDisposed();
                try
                {
                    if (!hid.TryReadPayload(reportPayload, timeoutMilliseconds)) return false;
                    ReadReport();
                    RouteNotification();
                    return true;
                }
                catch
                {
                    if (transport == PointerTransport.UsbCable) ObserveConnection(PointerConnectionState.PointerOffline);
                    Dispose();
                    throw;
                }
            }
        }

        private void ReadReport()
        {
            if (reportPayload[0] != 0xaa)
                throw new InvalidDataException(L.Get("Device.ReportMarker"));
        }

        private bool RouteNotification()
        {
            // Cable ED/battery events remain unvalidated; only DPI is routed.
            PointerConnectionState state;
            if (transport == PointerTransport.WirelessReceiver && Protocol.TryDecodeConnection(reportPayload, 0, true, out state))
            {
                ObserveConnection(state);
                return true;
            }
            int stage;
            if (Protocol.TryDecodeStageNotification(reportPayload, 0, transport, out stage))
            {
                if (Connection.State != PointerConnectionState.PointerOnline &&
                    !(transport == PointerTransport.UsbCable && Connection.State == PointerConnectionState.Unknown)) return true;
                Notifications.Observe(stage);
                Action<int> handler = StageChanged;
                if (handler != null && Connection.TelemetryCurrent) handler(stage);
                return true;
            }
            if (transport == PointerTransport.UsbCable)
                return reportPayload[1] == 0xed || reportPayload[1] == 0xfa;
            int percent; bool charging;
            if (!Protocol.TryDecodeBatteryNotification(reportPayload, 0, out percent, out charging)) return false;
            if (!Connection.TelemetryCurrent) return true;
            Battery.Observe(percent, charging, true, Model.Id);
            Action<BatteryReading> batteryHandler = BatteryChanged;
            if (batteryHandler != null) batteryHandler(Battery.Current);
            return true;
        }

        public MouseDevice() : this(PeripheralRegistry.Default.Discover(DeviceConfigCatalog.If603)) { }

        private MouseDevice(PeripheralCandidate candidate) : this(candidate, PeripheralRegistry.Default.OpenTransport(candidate)) { }

        internal MouseDevice(PeripheralCandidate candidate, IHidReportTransport reportTransport, Func<PointerSnapshot, string> backup = null,
            Func<long> monotonicMilliseconds = null)
        {
            try
            {
                model = candidate.Model;
                if (!model.TryMatch(reportTransport.Endpoint, out _) ||
                    candidate.Endpoint != reportTransport.Endpoint)
                    throw new InvalidOperationException(L.Get("Device.UnknownSnapshotModel"));
                devicePath = candidate.Endpoint.NativePath;
                transport = candidate.Identity.Transport;
                hid = reportTransport;
                saveBackup = backup ?? SaveBackup;
                this.monotonicMilliseconds = monotonicMilliseconds ?? (() => Environment.TickCount64);
            }
            catch { reportTransport.Dispose(); throw; }
        }

        private void ObserveConnection(PointerConnectionState state)
        {
            if (!Connection.Observe(state)) return;
            Action<ConnectionReading> handler = ConnectionChanged;
            if (handler != null) handler(new ConnectionReading { ModelId = Model.Id, State = state, Transport = transport, ObservedAt = DateTime.UtcNow });
        }

        private bool QueryOnline()
        {
            byte[] reply = Exchange(new byte[] { 0x55, 0xed, 0, 1, 0x2e, 0, 0, 0 });
            PointerConnectionState state;
            if (!Protocol.TryDecodeConnectionReply(reply, out state))
                throw new InvalidDataException(L.Get("Device.OnlineFraming"));
            ObserveConnection(state);
            return state == PointerConnectionState.PointerOnline;
        }

        // Returns null while ED reports offline/unknown, or if a connection
        // transition interrupts this read. No telemetry is usable in that case.
        public PointerSnapshot ReadSnapshot()
        {
            lock (gate)
            {
                ThrowIfDisposed();
                try { return ReadSnapshotCore(); }
                catch
                {
                    if (transport == PointerTransport.UsbCable) ObserveConnection(PointerConnectionState.PointerOffline);
                    Dispose();
                    throw;
                }
            }
        }

        private PointerSnapshot ReadSnapshotCore()
        {
            if (transport == PointerTransport.UsbCable) return ReadWiredSnapshot();
            if (!QueryOnline()) return null;
            long generation = Connection.Generation;
            byte[] rawFirmware;
            string firmware = ReadFirmware(out rawFirmware);
            if (!Connection.IsOnlineGeneration(generation)) return null;
            PointerSnapshot snapshot = ReadSettings();
            if (!Connection.IsOnlineGeneration(generation)) return null;
            snapshot.Firmware = firmware;
            snapshot.RawFirmware = rawFirmware;
            byte[] battery = Exchange(new byte[] { 0x55, 0x30, 0xa5, 0x0b, 0x2e, 1, 1, 0, 0, 0 });
            if (!Connection.IsOnlineGeneration(generation)) return null;
            if (battery[8] <= 100 && battery[9] <= 1)
                Battery.Observe(battery[8], battery[9] == 1, false, Model.Id);
            if (!QueryOnline() || !Connection.EstablishSnapshot(generation)) return null;
            snapshot.ConnectionIdentity = Connection;
            snapshot.ConnectionGeneration = generation;
            if (Battery.HasValue)
            {
                snapshot.BatteryPercent = Battery.Current.Percent;
                snapshot.Charging = Battery.Current.Charging;
            }
            snapshot.ObservedAt = DateTime.UtcNow;
            return snapshot;
        }

        private PointerSnapshot ReadWiredSnapshot()
        {
            byte[] rawFirmware;
            string firmware = ReadFirmware(out rawFirmware);
            PointerSnapshot snapshot = ReadSettings();
            byte[] battery = Exchange(new byte[] { 0x55, 0x30, 0xa5, 0x0b, 0x2e, 1, 1, 0, 0, 0 });
            // No ED query: a validated direct handle plus the complete successful
            // read sequence proves cable availability, not radio mouse presence.
            ObserveConnection(PointerConnectionState.PointerOnline);
            Battery.Observe(battery[8], battery[9] == 1, false, Model.Id);
            Connection.EstablishSnapshot(Connection.Generation);
            snapshot.ConnectionIdentity = Connection;
            snapshot.ConnectionGeneration = Connection.Generation;
            snapshot.Firmware = firmware;
            snapshot.RawFirmware = rawFirmware;
            snapshot.BatteryPercent = Battery.Current.Percent;
            snapshot.Charging = Battery.Current.Charging;
            snapshot.ObservedAt = DateTime.UtcNow;
            return snapshot;
        }

        private string ReadFirmware(out byte[] rawFirmware)
        {
            rawFirmware = Exchange(new byte[] { 0x55, 0x03 });
            return Protocol.DecodeFirmware(rawFirmware, transport);
        }

        private PointerSnapshot ReadSettings()
        {
            PointerSnapshot snapshot = Protocol.DecodeSettings(Exchange(new byte[] { 0x55, 0x0e }));
            snapshot.Model = Model;
            snapshot.DevicePath = devicePath;
            snapshot.PhysicalId = hid.Endpoint.PhysicalId;
            snapshot.SessionIdentity = hid.SessionIdentity;
            snapshot.Transport = transport;
            snapshot.NotificationRevision = Notifications.Revision;
            if (Battery.HasValue)
            {
                snapshot.BatteryPercent = Battery.Current.Percent;
                snapshot.Charging = Battery.Current.Charging;
            }
            return snapshot;
        }

        public PointerSnapshot Apply(PointerSnapshot expected, int[] dpi, int activeStage, int pollingCode)
        {
            lock (gate)
            {
                ThrowIfDisposed();
                DeviceIdentity.RequireSettingsWrite(transport, expected == null ? PointerTransport.Unknown : expected.Transport);
                if (expected?.Model == null || !ReferenceEquals(expected.Model, Model) || expected.SessionIdentity == null)
                    throw new InvalidOperationException(L.Get("Device.UnknownSnapshotModel"));
                if (hid.RequiresContinuousSessionForWrites && !ReferenceEquals(expected.SessionIdentity, hid.SessionIdentity))
                { Refuse("session-changed"); throw new InvalidOperationException(L.Get("Hid.SessionChanged")); }
                try
                {
                if (expected == null) throw new ArgumentNullException("expected");
                Protocol.ValidateRequested(dpi, activeStage, pollingCode);
                int[] requestedDpi = (int[])dpi.Clone();
                byte[] expectedRaw = expected.RawSettings == null ? null : (byte[])expected.RawSettings.Clone();
                Protocol.DecodeSettings(expectedRaw);
                string expectedFirmware = expected.Firmware;
                if (!String.Equals(devicePath, expected.DevicePath, StringComparison.OrdinalIgnoreCase) ||
                    String.IsNullOrEmpty(expected.PhysicalId) || !String.Equals(hid.Endpoint.PhysicalId, expected.PhysicalId, StringComparison.Ordinal))
                { Refuse("different-device"); throw new InvalidOperationException(L.Get("Device.DifferentDevice")); }
                PointerSnapshot cableBaseline = transport == PointerTransport.UsbCable ? ReadWiredSnapshot() : null;
                if (transport == PointerTransport.WirelessReceiver && !QueryOnline())
                { Refuse("not-online"); throw new InvalidOperationException(L.Get("Device.NotOnline")); }
                long generation = Connection.Generation;
                if (Object.ReferenceEquals(expected.ConnectionIdentity, Connection) && expected.ConnectionGeneration != generation)
                { Refuse("connection-changed"); throw new InvalidOperationException(L.Get("Device.ConnectionChangedSnapshot")); }
                byte[] rawFirmware = cableBaseline == null ? null : cableBaseline.RawFirmware;
                string firmware = cableBaseline == null ? ReadFirmware(out rawFirmware) : cableBaseline.Firmware;
                RequireOnlineGeneration(generation);
                if (!Protocol.SupportsSettingsWrites(transport, firmware) ||
                    !String.Equals(firmware, expectedFirmware, StringComparison.Ordinal))
                { Refuse("firmware"); throw new InvalidOperationException(L.Get("Device.WriteFirmware")); }
                PointerSnapshot fresh = cableBaseline ?? ReadSettings();
                RequireOnlineGeneration(generation);
                fresh.Firmware = firmware;
                fresh.RawFirmware = rawFirmware;
                if (!BytesEqual(expectedRaw, fresh.RawSettings, 0))
                { Refuse("settings-changed"); throw new InvalidOperationException(L.Get("Device.SettingsChanged")); }
                byte[] write = Protocol.BuildSettingsWrite(fresh.RawSettings, requestedDpi, activeStage, pollingCode, transport);
                if (BytesEqual(write, fresh.RawSettings, 8))
                {
                    PointerSnapshot unchanged = ReadSnapshotCore();
                    RequireOnlineGeneration(generation);
                    if (unchanged == null) { Refuse("readback-connection"); throw new InvalidOperationException(L.Get("Device.ReadbackConnection")); }
                    return unchanged;
                }
                string backup = SaveBackupLogging(fresh);
                // Reject queued DPI/connection changes. Wireless additionally checks
                // ED; cable re-reads settings on the same validated direct handle.
                DrainBeforeWrite(generation, fresh.NotificationRevision);
                if (transport == PointerTransport.WirelessReceiver)
                {
                    if (!QueryOnline())
                    { Refuse("no-longer-online"); throw new InvalidOperationException(L.Get("Device.NoLongerOnline")); }
                }
                else if (!BytesEqual(fresh.RawSettings, ReadSettings().RawSettings, 0))
                { Refuse("cable-changed"); throw new InvalidOperationException(L.Get("Device.CableSettingsChanged")); }
                DrainBeforeWrite(generation, fresh.NotificationRevision);
                // No replay and no rollback: even a failed write/ack can have changed
                // hardware. A complete readback is the only confirmation of success.
                long writeStarted = monotonicMilliseconds();
                try
                {
                    Exchange(write);
                    RequireOnlineGeneration(generation);
                    PointerSnapshot after = ReadSnapshotCore();
                    RequireOnlineGeneration(generation);
                    if (after == null || !BytesEqual(write, after.RawSettings, 8))
                        throw new InvalidDataException(L.Get("Device.ReadbackMismatch"));
                    return after;
                }
                catch (Exception ex)
                {
                    // The reason separates an unacknowledged write from a mismatched readback.
                    string reason = ex is TimeoutException ? "timeout" : "readback-mismatch";
                    Log(DiagnosticLevel.Warning, "settings", reason, DiagnosticFault.Detail(ex),
                        L.Get("Views.Diagnostics.WriteFailed", Math.Max(0, monotonicMilliseconds() - writeStarted)));
                    throw new IOException(L.Get("Device.WriteUnverified", backup), ex);
                }
                }
                catch (InvalidOperationException) { throw; }
                catch { Dispose(); throw; }
            }
        }

        // Refusals are facts about the write flow, not UI text: the slug is the reason.
        private void Refuse(string reason)
        {
            Log(DiagnosticLevel.Warning, "settings", reason, "guard=" + reason + " transport=" + transport,
                L.Get("Views.Diagnostics.WriteGuard", reason));
        }

        private string SaveBackupLogging(PointerSnapshot snapshot)
        {
            try
            {
                string path = saveBackup(snapshot);
                Log(DiagnosticLevel.Info, "settings", "backup-saved", "backup saved", L.Get("Views.Diagnostics.BackupSaved"));
                return path;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Log(DiagnosticLevel.Warning, "settings", "backup-failed", DiagnosticFault.Detail(error), L.Get("Views.Diagnostics.BackupFailed"));
                throw;
            }
        }

        private void Log(DiagnosticLevel level, string kind, string reason, string detail, string display)
        {
            IDiagnosticSink sink = diagnostics;
            if (sink != null) sink.Write(level, kind, reason, detail, display);
        }

        private void RequireOnlineGeneration(long generation)
        {
            if (!Connection.IsOnlineGeneration(generation))
                throw new InvalidOperationException(L.Get("Device.ConnectionChangedOperation"));
        }

        private void DrainBeforeWrite(long generation, long notificationRevision)
        {
            Stopwatch deadline = Stopwatch.StartNew();
            while (ReadNotification(1))
            {
                RequireOnlineGeneration(generation);
                if (Notifications.Revision != notificationRevision)
                    throw new InvalidOperationException(L.Get("Device.StageChanged"));
                if (deadline.ElapsedMilliseconds >= 200)
                    throw new IOException(L.Get("Device.InputNotQuiet"));
            }
            RequireOnlineGeneration(generation);
            if (Notifications.Revision != notificationRevision)
                throw new InvalidOperationException(L.Get("Device.StageChanged"));
        }

        private static string SaveBackup(PointerSnapshot snapshot) => SaveBackup(snapshot, Path.Combine(AppPaths.DataDirectory, "backups"));

        internal static string SaveBackup(PointerSnapshot snapshot, string directory)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N") + ".txt");
            // A durable, human-readable exact payload; not an automatic restore command.
            using (FileStream file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            {
                using (StreamWriter writer = new StreamWriter(file, Encoding.UTF8, 1024, true))
                {
                    writer.WriteLine("Device Companion pre-write settings backup (64-byte response payload)");
                    writer.WriteLine("Observed UTC: " + snapshot.ObservedAt.ToString("o", CultureInfo.InvariantCulture));
                    writer.WriteLine("Device: " + snapshot.DevicePath);
                    writer.WriteLine("Firmware: " + snapshot.Firmware);
                    writer.WriteLine("Payload: " + BitConverter.ToString(snapshot.RawSettings).Replace('-', ' '));
                    writer.Flush();
                }
                file.Flush(true);
            }
            return path;
        }

        private byte[] Exchange(byte[] request)
        {
            if (request == null || request.Length < 2 || request.Length > 64 || request[0] != 0x55)
                throw new ArgumentException(L.Get("Device.InvalidCommand"), "request");
            ThrowIfDisposed();
            try
            {
                byte command = request[1];
                long started = monotonicMilliseconds();
                Array.Clear(reportPayload, 0, reportPayload.Length);
                Buffer.BlockCopy(request, 0, reportPayload, 0, request.Length);
                hid.WritePayload(reportPayload, Remaining(started));
                while (true)
                {
                    if (!hid.TryReadPayload(reportPayload, Remaining(started)))
                        throw new TimeoutException(L.Get("Device.ResponseTimeout"));
                    Remaining(started);
                    ReadReport();
                    if (RouteNotification() || reportPayload[1] != command) continue;
                    byte[] payload = (byte[])reportPayload.Clone();
                    if (transport == PointerTransport.UsbCable && command == 0x30) Protocol.ValidateWiredBatteryReply(payload);
                    else Protocol.ValidateReply(payload, command);
                    return payload;
                }
            }
            catch
            {
                // The protocol has no transaction ID. After any failed exchange,
                // late replies must never be eligible for another command.
                Dispose();
                throw;
            }
        }

        private int Remaining(long started)
        {
            long remaining = TimeoutMilliseconds - (monotonicMilliseconds() - started);
            if (remaining <= 0) throw new TimeoutException(L.Get("Device.ResponseTimeout"));
            return (int)remaining;
        }


        private static bool BytesEqual(byte[] left, byte[] right, int start)
        {
            if (left == null || right == null || left.Length != right.Length) return false;
            for (int i = start; i < left.Length; i++) if (left[i] != right[i]) return false;
            return true;
        }




        private void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException("MouseDevice");
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                // gate excludes transfers; every pending transfer drains before returning.
                hid?.Dispose();
            }
        }

    }
}
