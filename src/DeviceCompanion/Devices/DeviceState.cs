// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;

namespace DeviceCompanion
{
    public enum PointerConnectionState { Unknown, ReceiverMissing, ReceiverUnavailable, PointerOffline, PointerOnline }
    public enum PointerTransport { Unknown, WirelessReceiver, UsbCable, Bluetooth }
    public struct ConnectionReading
    {
        public string ModelId;
        public PointerConnectionState State;
        public PointerTransport Transport;
        public string PhysicalId;
        public DateTime ObservedAt;
    }

    public sealed class ReceiverNotFoundException : IOException
    {
        public ReceiverNotFoundException(string message) : base(message) { }
    }

    // Worker-owned epoch: even offline -> online within one exchange invalidates
    // every earlier snapshot and battery value. A wake needs a new full read.
    internal sealed class DeviceConnectionState
    {
        internal PointerConnectionState State { get; private set; }
        internal long Generation { get; private set; }
        private long snapshotGeneration = -1;
        internal readonly BatteryState Battery = new BatteryState();
        internal bool TelemetryCurrent { get { return IsOnlineGeneration(snapshotGeneration); } }

        internal bool Observe(PointerConnectionState state)
        {
            if (State == state) return false;
            State = state;
            Generation++;
            snapshotGeneration = -1;
            Battery.Invalidate();
            return true;
        }

        internal bool IsOnlineGeneration(long generation)
        {
            return State == PointerConnectionState.PointerOnline && Generation == generation;
        }

        internal bool EstablishSnapshot(long generation)
        {
            if (!IsOnlineGeneration(generation)) return false;
            snapshotGeneration = generation;
            return true;
        }
    }

    public class PointerSnapshot
    {
        public PeripheralDefinition Model;
        public string DevicePath;
        public string PhysicalId;
        internal object SessionIdentity;
        public string Firmware;
        public PointerTransport Transport;
        public bool SupportsDpiNotifications { get { return Model != null && Model.SupportsDpiNotifications(Transport); } }
        public byte[] RawFirmware;
        // The 64-byte protocol payload, without Windows' zero report-ID byte.
        public byte[] RawSettings;
        public int BatteryPercent = -1;
        public bool Charging;
        public int[] Dpi;
        public int ActiveStage;
        public int PollingCode;
        public DateTime ObservedAt;
        // Notification revision at the settings reply, before battery/final ED queries.
        internal long NotificationRevision;
        internal DeviceConnectionState ConnectionIdentity;
        internal long ConnectionGeneration;
    }

    public struct BatteryReading
    {
        public string ModelId;
        public int Percent;
        public bool Charging;
        public bool IsNotification;
        public DateTime ObservedAt;
    }

    // One receive-ordered value: a query reply supersedes preceding events,
    // and a later notification supersedes the reply. Kept across profile-only reads.
    internal sealed class BatteryState
    {
        internal bool HasValue { get; private set; }
        internal BatteryReading Current { get; private set; }
        internal void Invalidate() { HasValue = false; Current = default(BatteryReading); }
        internal void Observe(int percent, bool charging, bool notification, string modelId = null)
        {
            Current = new BatteryReading { ModelId = modelId, Percent = percent, Charging = charging,
                IsNotification = notification, ObservedAt = DateTime.UtcNow };
            HasValue = true;
        }
    }
    // A full settings response supersedes earlier notifications. Notifications
    // received while querying battery are newer and must follow snapshot delivery.
    internal sealed class StageNotificationOrder
    {
        internal long Revision { get; private set; }
        private int latestStage;

        internal void Observe(int stage)
        {
            latestStage = stage;
            Revision++;
        }

        internal bool TryGetAfter(long snapshotRevision, out int stage)
        {
            stage = latestStage;
            return Revision > snapshotRevision;
        }
    }
}
