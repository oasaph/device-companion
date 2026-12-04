// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Globalization;

namespace DeviceCompanion
{
    // Pure protocol/order tests: no device handle is opened and no command is sent.
    public static class NotificationTests
    {
        public static void Run()
        {
            CapturedStageSequence();
            RejectUnknownAndMalformed();
            SnapshotNotificationOrdering();
            PausedMonitorLifecycle();
            CapturedBatteryEvents();
            BatteryReceiveOrdering();
            CapturedConnectionFrames();
            ConnectionGenerationOrdering();
        }

        private static void Check(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException("Notification regression: " + description);
        }

        private static byte[] Payload(string header)
        {
            byte[] payload = new byte[64];
            string[] bytes = header.Split(' ');
            for (int i = 0; i < bytes.Length; i++)
                payload[i] = byte.Parse(bytes[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return payload;
        }

        private static void CapturedStageSequence()
        {
            // Exact payload prefixes from captures/passive-20261202-125303.tsv;
            // all remaining bytes in each captured report are zero. Report ID omitted.
            string[] captures = {
                "AA FA AE 24 0A 01 01 01 10 05 02",
                "AA FA AE 25 0A 01 01 01 10 06 02",
                "AA FA AE 20 0A 01 01 01 10 01 02",
                "AA FA AE 21 0A 01 01 01 10 02 02",
                "AA FA AE 22 0A 01 01 01 10 03 02",
                "AA FA AE 23 0A 01 01 01 10 04 02"
            };
            int[] expected = { 5, 6, 1, 2, 3, 4 };
            for (int i = 0; i < captures.Length; i++)
            {
                byte[] payload = Payload(captures[i]);
                byte[] original = (byte[])payload.Clone();
                int stage;
                Check(Protocol.TryDecodeStageNotification(payload, out stage) && stage == expected[i],
                    "captured DPI stage " + expected[i]);
                for (int j = 0; j < payload.Length; j++)
                    Check(payload[j] == original[j], "decoder leaves captured bytes immutable");
                byte[] report = new byte[65];
                Buffer.BlockCopy(payload, 0, report, 1, 64);
                Check(Protocol.TryDecodeStageNotification(report, 1, out stage) && stage == expected[i],
                    "Windows report offset");
            }
        }

        private static void RejectUnknownAndMalformed()
        {
            int stage;
            Check(!Protocol.TryDecodeStageNotification(Payload("AA FA AE 4F 38 01 01 01 D0 44"), out stage),
                "captured D0 is unknown, not a stage or battery message");
            Check(!Protocol.TryDecodeStageNotification(null, out stage) && stage == 0, "null payload");
            Check(!Protocol.TryDecodeStageNotification(new byte[63], out stage), "short payload");
            Check(!Protocol.TryDecodeStageNotification(new byte[65], out stage), "report ID is not a payload");
            byte[] valid = Payload("AA FA AE 24 0A 01 01 01 10 05 02");
            foreach (int index in new int[] { 0, 1, 2, 4, 5, 6, 7, 8 })
            {
                byte[] malformed = (byte[])valid.Clone();
                malformed[index] = 0;
                Check(!Protocol.TryDecodeStageNotification(malformed, out stage), "invalid marker/subtype " + index);
            }
            foreach (byte invalid in new byte[] { 0, 7, 255 })
            {
                valid[9] = invalid;
                Check(!Protocol.TryDecodeStageNotification(valid, out stage) && stage == 0, "invalid stage " + invalid);
            }
            valid[9] = 5;
            valid[10] = 4;
            Check(Protocol.TryDecodeStageNotification(valid, out stage) && stage == 5,
                "byte 10 is not interpreted as a rate-change notification");
            Check(!Protocol.TryDecodeStageNotification(valid, -1, out stage), "negative report offset");
        }

        private static void SnapshotNotificationOrdering()
        {
            StageNotificationOrder order = new StageNotificationOrder();
            int stage;
            Check(!order.TryGetAfter(0, out stage), "no fabricated initial event");
            order.Observe(5); // Notification queued before the settings response.
            long snapshotRevision = order.Revision;
            Check(!order.TryGetAfter(snapshotRevision, out stage), "full settings supersede earlier stage");
            order.Observe(6); // Settings read completed; battery query is pending.
            order.Observe(1);
            Check(order.TryGetAfter(snapshotRevision, out stage) && stage == 1,
                "last battery-query notification follows the snapshot");
            long nextSnapshotRevision = order.Revision;
            Check(!order.TryGetAfter(nextSnapshotRevision, out stage), "next settings do not replay stale event");
            order.Observe(1);
            Check(order.TryGetAfter(nextSnapshotRevision, out stage) && stage == 1,
                "same stage notification still invalidates an old snapshot");
        }

        private static void CapturedBatteryEvents()
        {
            int percent; bool charging; int stage;
            foreach (string hex in new[] { "AA FA A5 50 38 01 01 00 D0 46 00", "AA FA A5 51 38 01 01 00 D0 46 01" })
            {
                byte[] payload = Payload(hex);
                Check(Protocol.TryDecodeBatteryNotification(payload, out percent, out charging) && percent == payload[9] && charging == (payload[10] == 1), "captured A5/D0 battery fields");
                Check(!Protocol.TryDecodeStageNotification(payload, out stage), "battery is never a DPI stage");
                byte[] windows = new byte[65]; Buffer.BlockCopy(payload, 0, windows, 1, 64);
                Check(Protocol.TryDecodeBatteryNotification(windows, 1, out percent, out charging), "battery Windows report offset");
            }
            byte[] valid = Payload("AA FA A5 50 38 01 01 00 D0 46 00");
            foreach (int index in new[] { 0, 1, 2, 4, 5, 6, 7, 8 })
            {
                byte[] bad = (byte[])valid.Clone(); bad[index] ^= 1;
                Check(!Protocol.TryDecodeBatteryNotification(bad, out percent, out charging), "reject unknown battery framing " + index);
            }
            Check(!Protocol.TryDecodeBatteryNotification(Payload("AA FA AE 4F 38 01 01 01 D0 44 00"), out percent, out charging), "unconfirmed AE/D0 stays unknown");
            valid[9] = 101;
            Check(!Protocol.TryDecodeBatteryNotification(valid, out percent, out charging), "reject battery above 100");
            valid[9] = 100; valid[10] = 2;
            Check(!Protocol.TryDecodeBatteryNotification(valid, out percent, out charging), "reject unknown charging code");
            valid[10] = 1;
            Check(Protocol.TryDecodeBatteryNotification(valid, out percent, out charging) && percent == 100, "full battery remains valid");
            valid[9] = 0;
            Check(Protocol.TryDecodeBatteryNotification(valid, out percent, out charging) && percent == 0, "empty battery is not unknown");
            Check(!Protocol.TryDecodeBatteryNotification(new byte[63], out percent, out charging) && !Protocol.TryDecodeBatteryNotification(null, out percent, out charging), "reject missing battery data");
        }

        private static void BatteryReceiveOrdering()
        {
            var state = new BatteryState();
            Check(!state.HasValue, "no invented initial battery");
            state.Observe(70, true, true);
            state.Observe(76, false, false);
            Check(state.Current.Percent == 76 && !state.Current.Charging && !state.Current.IsNotification, "query supersedes older event");
            state.Observe(77, true, true);
            Check(state.Current.Percent == 77 && state.Current.Charging && state.Current.IsNotification, "later event supersedes query");
        }

        private static void CapturedConnectionFrames()
        {
            // Exact ED prefixes from online-20261202-140318.tsv, zero padded.
            string[] replies = { "AA ED 00 03 01 00 00 00 02", "AA ED 00 02 01 00 00 00 01" };
            string[] events = { "AA ED AE 06 01 01 01 01 02", "AA ED AE 05 01 01 01 01 01" };
            PointerConnectionState[] states = { PointerConnectionState.PointerOnline, PointerConnectionState.PointerOffline };
            PointerConnectionState state;
            for (int i = 0; i < states.Length; i++)
            {
                byte[] reply = Payload(replies[i]);
                byte[] notification = Payload(events[i]);
                Check(Protocol.TryDecodeConnectionReply(reply, out state) && state == states[i], "captured ED reply state");
                Check(Protocol.TryDecodeConnectionNotification(notification, out state) && state == states[i], "captured ED event state");
                Check(!Protocol.TryDecodeConnectionReply(notification, out state), "same-opcode event cannot satisfy query");
                Check(!Protocol.TryDecodeConnectionNotification(reply, out state), "query reply is not an event");
                bool rejected = false;
                try { Protocol.ValidateReply(notification, 0xed); }
                catch (System.IO.InvalidDataException) { rejected = true; }
                Check(rejected, "ED exchange rejects AE envelope as reply");
                Protocol.ValidateReply(reply, 0xed);
                byte[] windows = new byte[65];
                Buffer.BlockCopy(notification, 0, windows, 1, 64);
                Check(Protocol.TryDecodeConnection(windows, 1, true, out state) && state == states[i], "ED Windows report offset");
            }
            foreach (bool notification in new[] { false, true })
            {
                byte[] valid = Payload(notification ? events[0] : replies[0]);
                foreach (int index in new[] { 0, 1, 2, 4, 5, 6, 7 })
                {
                    byte[] malformed = (byte[])valid.Clone(); malformed[index] ^= 1;
                    Check(!Protocol.TryDecodeConnection(malformed, 0, notification, out state), "reject ED header field " + index);
                }
                foreach (byte unknown in new byte[] { 0, 3, 255 })
                {
                    valid[8] = unknown;
                    Check(Protocol.TryDecodeConnection(valid, 0, notification, out state) && state == PointerConnectionState.Unknown,
                        "well-formed unknown ED state never becomes offline or online");
                }
                valid[3] ^= 0xff;
                Check(Protocol.TryDecodeConnection(valid, 0, notification, out state), "no speculative ED checksum rule");
                Check(!Protocol.TryDecodeConnection(null, 0, notification, out state), "null ED frame rejected");
                Check(!Protocol.TryDecodeConnection(new byte[63], 0, notification, out state), "short ED frame rejected");
                Check(!Protocol.TryDecodeConnection(new byte[65], 0, notification, out state), "long ED payload rejected");
                Check(!Protocol.TryDecodeConnection(valid, -1, notification, out state), "negative ED offset rejected");
            }
        }

        private static void ConnectionGenerationOrdering()
        {
            var connection = new DeviceConnectionState();
            Check(connection.State == PointerConnectionState.Unknown && !connection.TelemetryCurrent && !connection.Battery.HasValue,
                "new receiver is unknown with no telemetry");
            Check(connection.Observe(PointerConnectionState.PointerOffline), "initial offline state is a real transition");
            long offline = connection.Generation;
            Check(!connection.EstablishSnapshot(offline), "offline cannot establish a snapshot");
            Check(connection.Observe(PointerConnectionState.PointerOnline), "wake transition observed");
            long online = connection.Generation;
            Check(!connection.TelemetryCurrent, "online event alone does not establish telemetry");
            Check(connection.EstablishSnapshot(online), "verified full snapshot establishes online generation");
            connection.Battery.Observe(68, false, false);
            Check(connection.TelemetryCurrent && connection.Battery.HasValue, "online verified battery available");
            Check(!connection.Observe(PointerConnectionState.PointerOnline) && connection.Generation == online && connection.TelemetryCurrent,
                "same-state reconciliation does not invalidate telemetry");
            connection.Observe(PointerConnectionState.PointerOffline);
            Check(!connection.TelemetryCurrent && !connection.Battery.HasValue, "offline invalidates battery and snapshot");
            connection.Observe(PointerConnectionState.PointerOnline);
            Check(!connection.IsOnlineGeneration(online) && !connection.EstablishSnapshot(online),
                "offline-online pair during a command invalidates earlier generation");
            Check(!connection.TelemetryCurrent && !connection.Battery.HasValue, "wake cannot resurrect cached battery");
            Check(connection.EstablishSnapshot(connection.Generation), "fresh wake snapshot can establish telemetry");
            connection.Battery.Observe(67, false, true);
            connection.Observe(PointerConnectionState.Unknown);
            Check(!connection.TelemetryCurrent && !connection.Battery.HasValue, "unknown ED state invalidates cached telemetry");
            Check(!connection.EstablishSnapshot(connection.Generation), "unknown state cannot authorize telemetry");
            Check(new ReceiverNotFoundException("missing") is System.IO.IOException, "typed missing receiver retains I/O exception compatibility");
        }

        private static void PausedMonitorLifecycle()
        {
            PointerMonitor monitor = new PointerMonitor();
            bool rejected = false;
            try { monitor.Configure(false, 4); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "minimum reconciliation interval");
            rejected = false;
            try { monitor.Configure(false, 301); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "maximum reconciliation interval");
            monitor.Configure(false, 30);
            monitor.Start();
            Check(monitor.StopAsync().Wait(3000), "paused worker stops without device access");
            Check(monitor.StopAsync().IsCompleted, "stop is idempotent");
            rejected = false;
            try { monitor.RefreshAsync(); }
            catch (ObjectDisposedException) { rejected = true; }
            Check(rejected, "stopped monitor rejects new work");
            PointerMonitor neverStarted = new PointerMonitor();
            Check(neverStarted.StopAsync().IsCompleted, "stop before start completes");
        }
    }
}
