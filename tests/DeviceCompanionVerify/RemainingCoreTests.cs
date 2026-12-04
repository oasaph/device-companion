// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;

namespace DeviceCompanion
{
    internal static class RemainingCoreTests
    {
        private static readonly DateTime Epoch = new DateTime(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
        internal static void Run()
        {
            TestCases.Run("core.history.backward-time-boundary", BackwardTime);
            TestCases.Run("core.history.storage-failure-recovery", StorageRecovery);
#if DEVICE_WINDOWS
            TestCases.Run("core.history.clear-preservation-failure-retry", PreservationRetry);
#endif
            InvalidHistoryCases();
            TestCases.Run("core.protocol.settings-shape-guards", SettingsShapeGuards);
            TestCases.Run("core.descriptor.long-items-nesting-reserved", DescriptorBoundaries);
            TestCases.Run("core.capture.fixed-query-allowlist", CaptureQueries);
            TestCases.Run("core.capture.arguments-pending-and-disposal", CaptureArguments);
            TestCases.Run("core.capture.write-read-fault-invalidation", CaptureFaults);
            InvalidProfileCases();
        }
        private static void Check(bool condition, string message)
        { if (!condition) throw new InvalidOperationException("Remaining core: " + message); }
        private static T Throws<T>(Action body) where T : Exception
        {
            try { body(); } catch (T error) { return error; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }
        private static void Isolated(Action<string> body)
        {
            string root = Path.Combine(Path.GetTempPath(), "device-companion-core-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try { body(root); } finally { Directory.Delete(root, true); }
        }
        private static BatteryReading Reading(DateTime at, int percent, bool charging) =>
            new BatteryReading { ObservedAt = at, Percent = percent, Charging = charging, IsNotification = true };
        private static void BackwardTime() => Isolated(root =>
        {
            DateTime now = Epoch;
            using var store = new BatteryHistoryStore(root, () => now);
            store.Observe(Reading(now, 30, false)); now = now.AddSeconds(10);
            store.Observe(Reading(now, 30, true)); now = now.AddSeconds(60);
            store.Observe(Reading(now, 32, true));
            store.Observe(Reading(now.AddSeconds(-1), 99, false));
            var interrupted = store.Snapshot();
            Check(interrupted.Samples.Count == 3 && interrupted.Samples[^1].Percent == 32,
                "out-of-order observation cannot overwrite battery value or append a false charging stop");
            Check(interrupted.Sessions.Single().State == "Incomplete" && interrupted.Sessions[0].EndAt == null &&
                interrupted.Sessions[0].ObservedSeconds == 60 && interrupted.Gaps.Single().Reason == "Battery observation timestamp moved backwards",
                "backward timestamp ends continuity without inventing elapsed time or stop time");
            now = now.AddSeconds(10); store.Observe(Reading(now, 33, true));
            Check(store.Snapshot().Sessions.Count == 2 && store.Snapshot().Sessions[1].StartAt == null,
                "next fresh sample starts a new unknown-start charge session");
        });
        private static void StorageRecovery() => Isolated(root =>
        {
            string blocked = Path.Combine(root, "blocked"); File.WriteAllText(blocked, "owned test obstacle");
            DateTime now = Epoch;
            using var store = new BatteryHistoryStore(blocked, () => now);
            int changes = 0; store.Changed += (_, _) => changes++;
            store.Observe(Reading(now, 40, false));
            Check(store.LastError.Length != 0 && store.Snapshot().Samples.Single().Percent == 40 && changes >= 1,
                "save failure is notified without losing in-memory samples");
            string firstError = store.LastError;
            File.Delete(blocked); Directory.CreateDirectory(blocked);
            now = now.AddSeconds(1); store.Observe(Reading(now, 41, false));
            Check(!File.Exists(Path.Combine(blocked, "battery-history.json")) && store.LastError == firstError,
                "failed write throttles automatic retry while observations continue");
            store.Flush();
            Check(store.LastError == "" && Directory.GetFiles(blocked, "*.tmp").Length == 0,
                "explicit flush recovers and cleans temporary files");
            using var restored = new BatteryHistoryStore(blocked, () => now);
            Check(restored.LastError == "" && restored.Snapshot().Samples.Select(s => s.Percent).SequenceEqual(new[] { 40, 41 }),
                "all observations collected during storage failure become durable on recovery");
        });
#if DEVICE_WINDOWS
        private static void PreservationRetry() => Isolated(root =>
        {
            string path = Path.Combine(root, "battery-history.json");
            byte[] original = System.Text.Encoding.UTF8.GetBytes("{invalid history evidence"); File.WriteAllBytes(path, original);
            using var store = new BatteryHistoryStore(root, () => Epoch);
            int changes = 0; store.Changed += (_, _) => changes++;
            using (var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                store.Clear();
                Check(store.LastError.Length != 0 && changes == 1 && File.ReadAllBytes(path).SequenceEqual(original) &&
                    Directory.GetFiles(root, "*.preserved.*").Length == 0,
                    "failed rename during explicit clear keeps original evidence and reports failure");
                store.Observe(Reading(Epoch, 75, false)); store.Flush();
                Check(File.ReadAllBytes(path).SequenceEqual(original), "preservation failure never enables overwriting corrupt original");
            }
            store.Clear();
            Check(store.LastError == "" && store.Snapshot().Samples.Count == 0,
                "clear retry succeeds after file becomes movable");
            string preserved = Directory.GetFiles(root, "*.preserved.*").Single();
            Check(File.ReadAllBytes(preserved).SequenceEqual(original), "successful retry archives exact original bytes");
        });
#endif
        private static BatteryHistorySnapshot History() => new BatteryHistorySnapshot { StartedAt = Epoch };
        private static BatteryHistorySample Sample() => new BatteryHistorySample
            { ObservedAt = Epoch, Percent = 50, Source = "Query" };
        private static BatteryChargeSession Session() => new BatteryChargeSession
        {
            StartAt = Epoch, FirstObservedAt = Epoch, LastObservedAt = Epoch.AddSeconds(60),
            EndAt = Epoch.AddSeconds(60), StartPercent = 40, EndPercent = 42, ObservedSeconds = 60,
            State = "Completed", Reason = "Charging stopped (observed)"
        };
        private static void InvalidHistoryCases()
        {
            var cases = new List<(string Name, Action<BatteryHistorySnapshot> Change, string Error)>
            {
                ("version", h => h.Version = 2, "Core.HistoryHeaderInvalid"),
                ("started", h => h.StartedAt = DateTime.MinValue, "Core.HistoryHeaderInvalid"),
                ("samples-null", h => h.Samples = null, "Core.HistoryHeaderInvalid"),
                ("sessions-null", h => h.Sessions = null, "Core.HistoryHeaderInvalid"),
                ("gaps-null", h => h.Gaps = null, "Core.HistoryHeaderInvalid"),
                ("sample-retention", h => h.Samples = Enumerable.Repeat(Sample(), BatteryHistoryStore.MaximumEntries + 1).ToList(), "Core.HistoryRetentionInvalid"),
                ("session-retention", h => h.Sessions = Enumerable.Repeat(Session(), BatteryHistoryStore.MaximumEntries + 1).ToList(), "Core.HistoryRetentionInvalid"),
                ("gap-retention", h => h.Gaps = Enumerable.Repeat(new BatteryHistoryGap { ObservedAt = Epoch, Reason = "gap" }, BatteryHistoryStore.MaximumEntries + 1).ToList(), "Core.HistoryRetentionInvalid"),
                ("sample-null", h => h.Samples.Add(null), "Core.HistorySampleInvalid"),
                ("session-null", h => h.Sessions.Add(null), "Core.HistorySessionInvalid"),
                ("gap-null", h => h.Gaps.Add(null), "Core.HistoryGapInvalid"),
                ("multiple-active", h => { var a = Session(); a.State = "Active"; a.EndAt = null; h.Sessions.Add(a); h.Sessions.Add(a); }, "Core.HistoryMultipleActive")
            };
            foreach (var item in new (string, Action<BatteryHistorySample>)[] {
                ("model", s => s.ModelId = " "), ("date", s => s.ObservedAt = DateTime.MinValue),
                ("low", s => s.Percent = -1), ("high", s => s.Percent = 101), ("source", s => s.Source = "inferred") })
            {
                var change = item.Item2;
                cases.Add(("sample-" + item.Item1, h => { var s = Sample(); change(s); h.Samples.Add(s); }, "Core.HistorySampleInvalid"));
            }
            foreach (var item in new (string, Action<BatteryChargeSession>)[] {
                ("model", s => s.ModelId = ""), ("date", s => s.FirstObservedAt = DateTime.MinValue),
                ("ordering", s => s.LastObservedAt = Epoch.AddSeconds(-1)),
                ("start-low", s => s.StartPercent = -1), ("start-high", s => s.StartPercent = 101),
                ("end-low", s => s.EndPercent = -1), ("end-high", s => s.EndPercent = 101),
                ("negative-duration", s => s.ObservedSeconds = -1), ("excess-duration", s => s.ObservedSeconds = 60.002),
                ("start-mismatch", s => s.StartAt = Epoch.AddSeconds(-1)),
                ("end-before-observed", s => s.EndAt = Epoch.AddSeconds(59)),
                ("unknown-state", s => s.State = "Estimated"),
                ("completed-no-start", s => s.StartAt = null), ("completed-no-end", s => s.EndAt = null),
                ("active-with-end", s => s.State = "Active"),
                ("null-reason", s => s.Reason = null), ("long-reason", s => s.Reason = new string('x', 513)) })
            {
                var change = item.Item2;
                cases.Add(("session-" + item.Item1, h => { var s = Session(); change(s); h.Sessions.Add(s); }, "Core.HistorySessionInvalid"));
            }
            foreach (var item in new (string, Action<BatteryHistoryGap>)[] {
                ("date", g => g.ObservedAt = DateTime.MinValue), ("reason-empty", g => g.Reason = " "),
                ("reason-long", g => g.Reason = new string('x', 513)) })
            {
                var change = item.Item2;
                cases.Add(("gap-" + item.Item1, h => { var g = new BatteryHistoryGap { ObservedAt = Epoch, Reason = "gap" }; change(g); h.Gaps.Add(g); }, "Core.HistoryGapInvalid"));
            }
            foreach (var item in cases)
                TestCases.Run("core.history.reject-" + item.Name, () => Isolated(root =>
                {
                    var history = History(); item.Change(history);
                    string path = Path.Combine(root, "battery-history.json");
                    using (var file = File.Create(path)) new DataContractJsonSerializer(typeof(BatteryHistorySnapshot)).WriteObject(file, history);
                    byte[] original = File.ReadAllBytes(path);
                    using var store = new BatteryHistoryStore(root, () => Epoch);
                    Check(store.LastError.Contains(L.Get(item.Error), StringComparison.Ordinal), "invalid persisted " + item.Name + " has a specific diagnostic");
                    var snapshot = store.Snapshot();
                    Check(snapshot.Samples.Count == 0 && snapshot.Sessions.Count == 0 && snapshot.Gaps.Count == 0,
                        "invalid document is not partially trusted");
                    store.Observe(Reading(Epoch, 55, false)); store.Flush();
                    Check(File.ReadAllBytes(path).SequenceEqual(original), "recording cannot overwrite rejected evidence");
                }));
        }
        private static void SettingsShapeGuards()
        {
            byte[] zeroDpi = ScriptedHidTransport.Settings(); zeroDpi[13] = zeroDpi[14] = 0;
            Check(Throws<InvalidDataException>(() => Protocol.DecodeSettings(zeroDpi)).Message == L.Get("Device.ZeroDpi"),
                "active table with zero DPI is rejected before snapshot acceptance");
            byte[] fewer = ScriptedHidTransport.Settings(); fewer[11] = 2; fewer[12] = 2; fewer[17] = fewer[18] = 0;
            var decoded = Protocol.DecodeSettings(fewer);
            Check(decoded.ActiveStage == 2 && decoded.Dpi[2] == 0, "inactive zero slot is legal for read-only short table");
            Check(Throws<InvalidOperationException>(() => Protocol.BuildSettingsWrite(fewer, new[] { 800, 1200, 1600, 2400, 4000, 8000 }, 1, 3,
                PointerTransport.UsbCable)).Message == L.Get("Device.WriteStageCount"), "short stage table must not be rewritten as six-stage schema");
            foreach (int[] dpi in new[] { null, Array.Empty<int>(), new[] { 800 }, new int[7] })
                Check(Throws<ArgumentException>(() => Protocol.BuildSettingsWrite(ScriptedHidTransport.Settings(), dpi, 1, 3,
                    PointerTransport.WirelessReceiver)).ParamName == "dpi", "DPI shape is checked before indexing caller array");
        }
        private static void DescriptorBoundaries()
        {
            // Synthesized strict-schema descriptors, not claimed hardware captures.
            var expected = new HidReportSchema(0xff01, 0x10, 0, 64, 64, 0);
            foreach (string descriptor in new[] {
                "FE03AA1122330601FF0910A1017508954081029102C0", // Well-formed long item is skipped.
                "0601FF0910A101A1007508954081029102C0C0", // Nested non-application collection.
                "0B100001FFA1017508954081029102C0" }) // Four-byte usage carries explicit page.
                Check(HidReportDescriptor.Parse(Convert.FromHexString(descriptor)) == expected,
                    "non-schema metadata does not change control report framing");
            foreach (string descriptor in new[] {
                "0601FF0910A101A1017508954081029102C0C0", // Nested application is ambiguous.
                "0601FF0910A10100C0", // Unknown main item.
                "0601FF0910A1010CC0", // Reserved item type.
                "0601FF0910A101A901C0", // Local delimiter alternatives.
                "0601FF0910A101A501C0", // Malformed push with data.
                "0601FF0910A101B501C0", // Malformed pop with data.
                "0601FF09100911A1017508954081029102C0", // Multiple top-level usages.
                "0601FF0910A1007508954081029102C0", // Top-level is not application.
                "07000001000910A1017508954081029102C0", // Usage page exceeds 16 bits.
                "0601FF0910A10175089540810281029102C0" }) // Combined input exceeds one report.
                Throws<InvalidDataException>(() => HidReportDescriptor.Parse(Convert.FromHexString(descriptor)));
            Throws<InvalidDataException>(() => HidReportDescriptor.Parse(new byte[4097]));
            Throws<InvalidDataException>(() => HidReportDescriptor.Parse(Enumerable.Repeat((byte)0xa4, 33).ToArray()));
            byte[] deep = Convert.FromHexString("0601FF0910A101").Concat(Enumerable.Repeat(new byte[] { 0xa1, 0 }, 32).SelectMany(x => x)).ToArray();
            Throws<InvalidDataException>(() => HidReportDescriptor.Parse(deep));
        }
        private static byte[] P(string hex) => ScriptedHidTransport.Payload(hex);
        private static void CaptureQueries()
        {
            var cases = new (If603ReadQuery Query, byte[] Request, byte[] Reply)[] {
                (If603ReadQuery.Firmware, P("55 03"), ScriptedHidTransport.Firmware(false)),
                (If603ReadQuery.Settings, P("55 0e"), ScriptedHidTransport.Settings()),
                (If603ReadQuery.Battery, P("55 30 a5 0b 2e 01 01 00 00 00"), ScriptedHidTransport.Battery(false)),
                (If603ReadQuery.Online, P("55 ed 00 01 2e 00 00 00"), ScriptedHidTransport.Online()),
                // Identifier/button replies synthesized to test facade framing, not decoded as known firmware data.
                (If603ReadQuery.Identifier, P("55 04"), P("aa 04 12 34")),
                (If603ReadQuery.ButtonTable, P("55 08 a5 0b 2c 00 00 00 00 00"), P("aa 08 56 78")) };
            var transport = new ScriptedHidTransport(false);
            foreach (var item in cases) transport.Expect(item.Request, item.Reply);
            using var capture = new If603CaptureSession(transport.Candidate, transport);
            Check(capture.Transport == PointerTransport.WirelessReceiver, "facade exposes matched transport");
            foreach (var item in cases)
                Check(capture.Query(item.Query, 2000).SequenceEqual(item.Reply), "fixed query returns exact matching payload: " + item.Query);
            Check(transport.Writes.Count == cases.Length && transport.WriteTimeouts.All(t => t > 0 && t <= 2000),
                "allowlisted requests are sent once with remaining exchange budget");
            transport.Complete();
        }
        private static void CaptureArguments()
        {
            var transport = new ScriptedHidTransport();
            using var capture = new If603CaptureSession(transport.Candidate, transport);
            Check(capture.Transport == PointerTransport.UsbCable, "cable identity retained");
            foreach (int timeout in new[] { -1, 0, 2001 })
            {
                Throws<ArgumentOutOfRangeException>(() => capture.SendQuery(If603ReadQuery.Firmware, timeout));
                Throws<ArgumentOutOfRangeException>(() => capture.TryReadReport(new byte[64], timeout));
            }
            foreach (byte[] buffer in new[] { null, new byte[63], new byte[65] })
                Throws<ArgumentException>(() => capture.TryReadReport(buffer, 100));
            Throws<ArgumentOutOfRangeException>(() => capture.SendQuery((If603ReadQuery)999, 100));
            Throws<InvalidOperationException>(() => capture.SendQuery(If603ReadQuery.Online, 100));
            Check(transport.Writes.Count == 0 && !transport.Disposed, "invalid caller arguments do not perform I/O or invalidate healthy session");
            transport.Expect(P("55 03")).Idle().Receive(ScriptedHidTransport.Battery(true)).Receive(ScriptedHidTransport.Firmware(true));
            capture.SendQuery(If603ReadQuery.Firmware, 2000);
            Throws<InvalidOperationException>(() => capture.SendQuery(If603ReadQuery.Settings, 100));
            byte[] buffer64 = new byte[64];
            Check(!capture.TryReadReport(buffer64, 100), "temporary idle does not finish pending query");
            Check(capture.TryReadReport(buffer64, 100) && buffer64.SequenceEqual(ScriptedHidTransport.Battery(true)),
                "asynchronous capture exposes intermediate report bytes");
            Throws<InvalidOperationException>(() => capture.SendQuery(If603ReadQuery.Settings, 100));
            Check(capture.TryReadReport(buffer64, 100) && buffer64.SequenceEqual(ScriptedHidTransport.Firmware(true)),
                "matching response clears pending state");
            transport.Expect(P("55 0e"), ScriptedHidTransport.Settings());
            Check(capture.Query(If603ReadQuery.Settings, 2000).SequenceEqual(ScriptedHidTransport.Settings()),
                "next query becomes legal after pending reply");
            transport.Receive(ScriptedHidTransport.Battery(true));
            Check(capture.TryReadReport(buffer64, 100), "passive report reads work without outstanding query");
            transport.Complete(); capture.Dispose(); capture.Dispose();
            Check(transport.DisposeCalls == 1, "capture disposal owns exactly one transport release");
            Throws<ObjectDisposedException>(() => capture.SendQuery(If603ReadQuery.Settings, 100));
            Throws<ObjectDisposedException>(() => capture.TryReadReport(buffer64, 100));
        }
        private static void CaptureFaults()
        {
            var failure = new IOException("synthesized output failure");
            var writer = new ScriptedHidTransport().WriteFailure(P("55 08 a5 0b 2c"), failure);
            using (var capture = new If603CaptureSession(writer.Candidate, writer))
            {
                Check(ReferenceEquals(Throws<IOException>(() => capture.SendQuery(If603ReadQuery.ButtonTable, 2000)), failure),
                    "output failure is preserved without retry");
                Check(writer.Disposed && writer.Writes.Count == 1, "uncertain output invalidates session immediately");
                writer.Complete();
            }
            var reader = new ScriptedHidTransport().Receive(P("55 03"));
            using (var capture = new If603CaptureSession(reader.Candidate, reader))
            {
                Check(Throws<InvalidDataException>(() => capture.TryReadReport(new byte[64], 100)).Message == L.Get("Device.ReportMarker"),
                    "invalid report marker is rejected rather than exposed to capture consumer");
                Check(reader.Disposed, "malformed input invalidates session"); reader.Complete();
            }
            var passive = new ScriptedHidTransport().ReadFailure(new IOException("synthesized disconnect"));
            using (var capture = new If603CaptureSession(passive.Candidate, passive))
            {
                Throws<IOException>(() => capture.TryReadReport(new byte[64], 100));
                Check(passive.Disposed && passive.ReadAttempts == 1, "passive read failure disposes with no retry"); passive.Complete();
            }
        }
        private static void InvalidProfileCases()
        {
            var cases = new (string Name, Action<CompanionSettings> Change, string Error)[] {
                ("language", s => s.Language = "xx", "Core.LanguageInvalid"),
                ("threshold-low", s => s.LowBatteryThreshold = 0, "Core.ThresholdInvalid"),
                ("threshold-high", s => s.LowBatteryThreshold = 101, "Core.ThresholdInvalid"),
                ("reconciliation-low", s => s.ReconciliationSeconds = 4, "Core.ReconciliationInvalid"),
                ("reconciliation-high", s => s.ReconciliationSeconds = 301, "Core.ReconciliationInvalid"),
                ("profiles-null", s => s.Profiles = null, "Core.FallbackRequired"),
                ("profiles-empty", s => s.Profiles.Clear(), "Core.FallbackRequired"),
                ("profile-null", s => s.Profiles.Add(null), "Core.ExecutableInvalid"),
                ("invalid-path", s => s.Profiles.Add(new AppProfile { Executable = "../app.exe" }), "Core.ExecutableInvalid"),
                ("fallback-missing", s => s.Profiles[0].Executable = "app.exe", "Core.FallbackRequired"),
                ("shift-low", s => s.Profiles[0].ShiftButton = 0, "Core.ShiftButtonInvalid"),
                ("shift-high", s => s.Profiles[0].ShiftButton = 3, "Core.ShiftButtonInvalid"),
                ("back-action", s => s.Profiles[0].SideBack = (MouseAction)(-1), "Core.ActionInvalid"),
                ("forward-action", s => s.Profiles[0].SideForward = (MouseAction)99, "Core.ActionInvalid"),
                ("middle-action", s => s.Profiles[0].Middle = (MouseAction)99, "Core.ActionInvalid"),
                ("wheel-up-action", s => s.Profiles[0].ShiftWheelUp = (MouseAction)99, "Core.ActionInvalid"),
                ("wheel-down-action", s => s.Profiles[0].ShiftWheelDown = (MouseAction)99, "Core.ActionInvalid"),
                ("left-action", s => s.Profiles[0].ShiftLeft = (MouseAction)99, "Core.ActionInvalid"),
                ("right-action", s => s.Profiles[0].ShiftRight = (MouseAction)99, "Core.ActionInvalid") };
            foreach (var item in cases)
                TestCases.Run("core.settings.reject-" + item.Name, () => Isolated(root =>
                {
                    string path = Path.Combine(root, "settings.json");
                    new CompanionSettings().Save(path); byte[] original = File.ReadAllBytes(path);
                    var invalid = new CompanionSettings(); item.Change(invalid);
                    Check(Throws<InvalidDataException>(() => invalid.Save(path)).Message == L.Get(item.Error),
                        "invalid settings receive specific validation diagnostic");
                    Check(File.ReadAllBytes(path).SequenceEqual(original) && Directory.GetFiles(root).Length == 1,
                        "rejected configuration leaves prior settings byte-for-byte intact without temporary files");
                }));
        }
    }
}
