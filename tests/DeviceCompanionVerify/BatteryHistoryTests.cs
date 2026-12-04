// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace DeviceCompanion
{
    // Isolated storage tests only: no receiver, hooks, UI, timers or wall-clock waits.
    public static class BatteryHistoryTests
    {
        public static void Run()
        {
            string root = Path.Combine(Path.GetTempPath(), "device-companion-history-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                ChargeFinish(Path.Combine(root, "finish"));
                RestartDuringCharge(Path.Combine(root, "restart"));
                InterruptedSessions(Path.Combine(root, "gaps"));
                FractionalSessionReload(Path.Combine(root, "fractional"));
                CoalescingAndRetention(Path.Combine(root, "retention"));
                SnapshotIsolation(Path.Combine(root, "snapshot"));
                MalformedPreserved(Path.Combine(root, "malformed"));
                MalformedPreserved(Path.Combine(root, "invalid-contract"), "{\"Version\":1}");
                ModelSwitchStartsSeparateSession(Path.Combine(root, "models"));
            }
            finally { Directory.Delete(root, true); }
        }

        private sealed class TestClock
        {
            internal DateTime Value = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            internal DateTime Now() { return Value; }
            internal void Advance(int seconds) { Value = Value.AddSeconds(seconds); }
            internal BatteryReading Reading(int percent, bool charging, bool notification = true)
            {
                return new BatteryReading { Percent = percent, Charging = charging, IsNotification = notification, ObservedAt = Value };
            }
        }

        private static void Check(bool value, string description)
        {
            if (!value) throw new InvalidOperationException("Battery history regression: " + description);
        }

        private static void ModelSwitchStartsSeparateSession(string directory)
        {
            var clock = new TestClock();
            const string otherModel = "test.other-model";
            using (var store = new BatteryHistoryStore(directory, clock.Now))
            {
                store.Observe(clock.Reading(20, true));
                clock.Advance(60);
                store.Observe(clock.Reading(22, true));
                clock.Advance(60);
                var other = clock.Reading(80, true);
                other.ModelId = otherModel;
                store.Observe(other);
                clock.Advance(60);
                store.Observe(clock.Reading(23, true));
                var snapshot = store.Snapshot();
                Check(snapshot.Sessions.Count == 2, "each model owns its own charge session");
                Check(snapshot.Gaps.All(gap => gap.ModelId == null), "interleaved models are not an observation boundary");
                Check(snapshot.Sessions[0].ModelId == DeviceConfigCatalog.If603.Id &&
                    snapshot.Sessions[0].State == "Active" && snapshot.Sessions[0].ObservedSeconds == 180,
                    "mouse session keeps accumulating across headset observations");
                Check(snapshot.Sessions[1].ModelId == otherModel && snapshot.Sessions[1].State == "Active" &&
                    snapshot.Sessions[1].ObservedSeconds == 0 && !snapshot.Sessions[1].StartAt.HasValue,
                    "headset starts its own session with an unknown charge start");
                Check(snapshot.Samples.Count(sample => sample.ModelId == otherModel) == 1, "headset sample is recorded separately");
                store.MarkGap("Mouse connection: PointerOffline / UsbCable", DeviceConfigCatalog.If603.Id);
                BatteryHistorySnapshot scoped = store.Snapshot();
                Check(scoped.Sessions[0].State == "Incomplete" && scoped.Sessions[1].State == "Active",
                    "a mouse gap closes only the mouse session");
                Check(scoped.Gaps.Count(gap => gap.ModelId == DeviceConfigCatalog.If603.Id) == 1 &&
                    scoped.Gaps.All(gap => gap.ModelId != otherModel), "the gap carries the scoped model id");
            }
            using (var loaded = new BatteryHistoryStore(directory, clock.Now))
            {
                var snapshot = loaded.Snapshot();
                Check(snapshot.Sessions.Any(session => session.ModelId == otherModel), "model identity survives storage round trip");
                Check(snapshot.Gaps.Any(gap => gap.ModelId == DeviceConfigCatalog.If603.Id), "gap model identity survives storage round trip");
            }
        }

        private static void ChargeFinish(string directory)
        {
            var clock = new TestClock();
            using (var store = new BatteryHistoryStore(directory, clock.Now))
            {
                store.Observe(clock.Reading(40, false, false));
                clock.Advance(10);
                store.Observe(clock.Reading(40, true));
                clock.Advance(60);
                store.Observe(clock.Reading(42, true));
                clock.Advance(60);
                store.Observe(clock.Reading(41, true));
                clock.Advance(30);
                store.Observe(clock.Reading(39, false));
                BatteryHistorySnapshot history = store.Snapshot();
                Check(history.Sessions.Count == 1, "one charge interval");
                BatteryChargeSession session = history.Sessions[0];
                Check(session.State == "Completed" && session.StartAt.HasValue && session.EndAt == clock.Value, "observed start and stop");
                Check(session.ObservedSeconds == 120, "stop interval does not invent charging duration");
                Check(session.PercentagePoints == -1, "negative percentage point change retained");
                Check(history.Samples[0].Source == "Query" && history.Samples[1].Source == "Notification", "event source retained");
                store.Flush();
                Check(store.LastError == "", "valid history saved");
            }
            using (var loaded = new BatteryHistoryStore(directory, clock.Now))
                Check(loaded.Snapshot().Sessions[0].State == "Completed", "completed session survives reload");
        }

        private static void RestartDuringCharge(string directory)
        {
            var clock = new TestClock();
            byte[] crashImage;
            using (var store = new BatteryHistoryStore(directory, clock.Now))
            {
                store.Observe(clock.Reading(20, true));
                clock.Advance(60);
                store.Observe(clock.Reading(22, true));
                store.Flush();
                crashImage = File.ReadAllBytes(Path.Combine(directory, "battery-history.json"));
                Check(!store.Snapshot().Sessions[0].StartAt.HasValue, "already charging has unknown start");
            }
            // Recreate an abrupt process exit after the durable Active record.
            File.WriteAllBytes(Path.Combine(directory, "battery-history.json"), crashImage);
            clock.Advance(120);
            using (var restarted = new BatteryHistoryStore(directory, clock.Now))
            {
                restarted.Observe(clock.Reading(30, true));
                var history = restarted.Snapshot();
                Check(history.Sessions.Count == 2, "restart creates a new session");
                Check(history.Sessions[0].State == "Incomplete" && !history.Sessions[0].EndAt.HasValue, "crashed session not fabricated complete");
                Check(history.Sessions[0].ObservedSeconds == 60 && history.Sessions[1].ObservedSeconds == 0, "outage not charged to either duration");
                Check(!history.Sessions[1].StartAt.HasValue && history.Gaps.Count > 0, "restart start is unknown and gap recorded");
                clock.Advance(20);
                restarted.Observe(clock.Reading(31, false));
                Check(restarted.Snapshot().Sessions[1].State == "Incomplete", "unknown start stays incomplete after observed stop");
            }
            using (var loaded = new BatteryHistoryStore(directory, clock.Now))
                Check(loaded.Snapshot().Sessions.Count == 2 && loaded.LastError == "", "restart history remains valid");
        }

        private static void FractionalSessionReload(string directory)
        {
            var clock = new TestClock();
            using (var store = new BatteryHistoryStore(directory, clock.Now))
            {
                store.Observe(clock.Reading(90, true));
                clock.Value = clock.Value.AddTicks(301401749L);
                store.Observe(clock.Reading(91, true));
            }
            using (var reloaded = new BatteryHistoryStore(directory, clock.Now))
            {
                Check(reloaded.LastError == "" && reloaded.Snapshot().Sessions.Count == 1, "fractional charge duration survives millisecond JSON timestamps");
                Check(Math.Abs(reloaded.Snapshot().Sessions[0].ObservedSeconds - 30.1401749) < 0.0000001, "reload preserves observed duration");
            }
        }

        private static void InterruptedSessions(string directory)
        {
            var clock = new TestClock();
            using (var store = new BatteryHistoryStore(directory, clock.Now))
            {
                store.Observe(clock.Reading(30, false));
                clock.Advance(1);
                store.Observe(clock.Reading(30, true));
                clock.Advance(60);
                store.Observe(clock.Reading(32, true));
                clock.Advance(10);
                store.MarkGap("Receiver disconnected");
                store.MarkGap("Receiver disconnected");
                var history = store.Snapshot();
                Check(history.Gaps.Count == 1, "repeated disconnect coalesced");
                Check(history.Sessions[0].State == "Incomplete" && history.Sessions[0].ObservedSeconds == 60 && !history.Sessions[0].EndAt.HasValue, "disconnect retains only observed duration");
                clock.Advance(20);
                store.Observe(clock.Reading(33, true));
                clock.Advance(5);
                store.Observe(clock.Reading(-1, false));
                Check(store.Snapshot().Sessions[1].State == "Incomplete", "unknown reading interrupts session");
                store.Observe(clock.Reading(34, true));
                clock.Advance(301);
                store.Observe(clock.Reading(40, true));
                history = store.Snapshot();
                Check(history.Sessions.Count == 4 && history.Sessions[2].State == "Incomplete", "silent observation outage starts a new segment");
                Check(history.Sessions[3].ObservedSeconds == 0, "silent outage duration omitted");
            }
            using (var loaded = new BatteryHistoryStore(directory, clock.Now))
            {
                var session = loaded.Snapshot().Sessions[3];
                Check(session.State == "Incomplete" && !session.EndAt.HasValue && session.Reason == "Application shutdown", "shutdown is not charge completion");
            }
        }

        private static void CoalescingAndRetention(string directory)
        {
            var clock = new TestClock();
            using (var store = new BatteryHistoryStore(directory, clock.Now))
            {
                for (int i = 0; i < 181; i++)
                {
                    store.Observe(clock.Reading(70, false));
                    clock.Advance(1);
                }
                var history = store.Snapshot();
                Check(history.Samples.Count == 4, "identical values retained only each minute");
                Check((history.Samples[1].ObservedAt - history.Samples[0].ObservedAt).TotalSeconds == 60, "60-second heartbeat");
                for (int i = 0; i < BatteryHistoryStore.MaximumEntries + 5; i++)
                    store.Observe(clock.Reading(i % 2 == 0 ? 70 : 71, false));
                Check(store.Snapshot().Samples.Count == BatteryHistoryStore.MaximumEntries, "sample hard cap");
                clock.Value = clock.Value.AddDays(31);
                store.Observe(clock.Reading(60, false));
                history = store.Snapshot();
                Check(history.Samples.Count == 1 && history.Samples[0].Percent == 60, "30-day retention");
            }
        }

        private static void SnapshotIsolation(string directory)
        {
            var clock = new TestClock();
            using (var store = new BatteryHistoryStore(directory, clock.Now))
            {
                store.Observe(clock.Reading(30, true));
                store.MarkGap("Test gap");
                var copy = store.Snapshot();
                copy.Samples[0].Percent = 99;
                copy.Sessions[0].Reason = "changed";
                copy.Gaps[0].Reason = "changed";
                copy.Samples.Clear();
                var original = store.Snapshot();
                Check(original.Samples[0].Percent == 30 && original.Sessions[0].Reason == "Test gap" && original.Gaps[0].Reason == "Test gap", "snapshot deeply detached");
                store.Clear();
                Check(store.Snapshot().Samples.Count == 0 && store.Snapshot().Sessions.Count == 0 && store.Snapshot().Gaps.Count == 0, "clear resets records");
                store.Observe(clock.Reading(31, true));
                Check(!store.Snapshot().Sessions[0].StartAt.HasValue, "clear resets continuity");
            }
        }

        private static void MalformedPreserved(string directory, string text = "not valid JSON")
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "battery-history.json");
            byte[] original = Encoding.UTF8.GetBytes(text);
            File.WriteAllBytes(path, original);
            var clock = new TestClock();
            using (var store = new BatteryHistoryStore(directory, clock.Now))
            {
                Check(store.LastError.Length > 0, "invalid history surfaced");
                store.Observe(clock.Reading(50, true));
                store.Flush();
                Check(Convert.ToBase64String(File.ReadAllBytes(path)) == Convert.ToBase64String(original), "invalid original not overwritten by observation or flush");
            }
            Check(Convert.ToBase64String(File.ReadAllBytes(path)) == Convert.ToBase64String(original), "dispose preserves invalid original");
            using (var store = new BatteryHistoryStore(directory, clock.Now))
            {
                store.Clear();
                Check(store.LastError == "" && store.Snapshot().Samples.Count == 0, "explicit clear resumes durable recording");
                string[] preserved = Directory.GetFiles(directory, "battery-history.json.preserved.*.json");
                Check(preserved.Length == 1 && Convert.ToBase64String(File.ReadAllBytes(preserved[0])) == Convert.ToBase64String(original), "clear archives malformed original unchanged");
            }
        }
    }
}
