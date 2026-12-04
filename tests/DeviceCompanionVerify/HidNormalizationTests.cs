// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;

namespace DeviceCompanion
{
    internal static class HidNormalizationTests
    {
        internal static void Run()
        {
            TestCases.Run("hid.fixture-contract", FixtureContract);
            TestCases.Run("hid.framing", Framing);
            TestCases.Run("hid.descriptors", Descriptors);
            TestCases.Run("hid.session-identity", SessionAndIdentity);
            TestCases.Run("hid.receive-order", ReceiveOrdering);
            foreach (string fault in new[] { "firmware", "settings", "backup", "queued-dpi", "short-output", "missing-ack", "transport-timeout", "readback" })
                TestCases.Run("hid.cable.apply." + fault, () => ApplySafeguards(fault));
            foreach (string fault in new[] { "offline", "unknown", "stale-generation", "firmware-generation", "settings-generation", "queued-dpi",
                "drain-generation", "final-ed-offline", "final-ed-unknown", "final-ed-generation", "final-ed-dpi", "postoutput-offline", "postoutput-generation", "readback-generation" })
                TestCases.Run("hid.receiver.apply." + fault, () => ReceiverApplyFault(fault));
            TestCases.Run("hid.successful-apply-backup-order", SuccessfulApply);
            TestCases.Run("hid.durable-backup", DurableBackup);
            TestCases.Run("hid.exchange-deadline", ExchangeDeadline);
            TestCases.Run("hid.capture-surface", CaptureSurface);
        }
        private static byte[] P(string hex) => ScriptedHidTransport.Payload(hex);
        private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException("HID regression: " + message); }
        private static T Reject<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (Exception error)
            {
                if (error.GetType() == typeof(T)) return (T)error;
                throw new InvalidOperationException("Expected exactly " + typeof(T).Name + ", got " + error.GetType().Name, error);
            }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }
        private static void FixtureContract()
        {
            foreach (string fault in new[] { "unexpected-write", "unexpected-read", "wrong-write", "read-before-write", "write-before-read", "disposed-read", "disposed-write" })
            {
                var script = new ScriptedHidTransport();
                byte[] request = P("55 03"), reply = ScriptedHidTransport.Firmware(true), buffer = new byte[64];
                if (fault == "wrong-write" || fault == "read-before-write") script.Expect(request);
                if (fault == "write-before-read") script.Receive(reply);
                if (fault.StartsWith("disposed-", StringComparison.Ordinal)) script.Dispose();
                bool reads = fault == "unexpected-read" || fault == "read-before-write" || fault == "disposed-read";
                // Deliberately swallow exactly as a failing consumer might. Complete must still fail.
                try
                {
                    if (reads) script.TryReadPayload(buffer, 1);
                    else script.WritePayload(P("55 0e"), 1);
                }
                catch (InvalidOperationException) { }
                Check(reads ? script.ReadAttempts == 1 : script.Writes.Count == 1 && script.Writes[0].SequenceEqual(P("55 0e")),
                    fault + " attempted I/O is recorded before validation");
                // A mismatch must not consume the expected step.
                if (fault == "wrong-write" || fault == "read-before-write") script.WritePayload(request, 1);
                if (fault == "write-before-read") Check(script.TryReadPayload(buffer, 1) && buffer.SequenceEqual(reply), "Mismatched output retains pending input");
                Reject<InvalidOperationException>(script.Complete);
            }
            var accepted = new ScriptedHidTransport().Expect(P("55 03"), ScriptedHidTransport.Firmware(true)).Idle();
            accepted.WritePayload(P("55 03"), 1);
            byte[] bytes = new byte[64];
            Check(accepted.TryReadPayload(bytes, 1) && !accepted.TryReadPayload(bytes, 1), "Expected payload and idle remain distinct");
            accepted.Complete();
            var failure = new ScriptedHidTransport().WriteFailure(P("55 03"), new IOException("Synthetic expected fault"));
            Reject<IOException>(() => failure.WritePayload(P("55 03"), 1));
            failure.Complete();
            Check(failure.Writes.Count == 1, "Expected failed output is still an attempt");
        }
        private static void Framing()
        {
            byte[] linux = ScriptedHidTransport.Settings(), windows = new byte[65], a = new byte[64], b = new byte[64];
            linux.CopyTo(windows, 1); HidReportFraming.DecodeWindows(windows, a); HidReportFraming.DecodeLinux(linux, b);
            Check(a.SequenceEqual(b), "Windows ID zero and Linux unnumbered bytes normalize identically");
            foreach (int size in new[] { 0, 63, 65, 66 }) Reject<InvalidDataException>(() => HidReportFraming.DecodeLinux(new byte[size], b));
            foreach (int size in new[] { 0, 64, 66 }) Reject<InvalidDataException>(() => HidReportFraming.DecodeWindows(new byte[size], b));
            windows[0] = 1; Reject<InvalidDataException>(() => HidReportFraming.DecodeWindows(windows, b));
        }
        private static void Descriptors()
        {
            // Synthesized descriptor fixtures, not claims of a Linux hardware capture.
            byte[] descriptor = Convert.FromHexString("0601FF0910A1017508954081029102C0");
            Check(HidReportDescriptor.Parse(descriptor) == new HidReportSchema(0xff01, 0x10, 0, 64, 64, 0), "512/512/0 unnumbered control");
            byte[] pushPop = Convert.FromHexString("0601FF0910A10175089540A475019501B481029102C0");
            Check(HidReportDescriptor.Parse(pushPop).InputPayloadBytes == 64, "Global push/pop restored");
            foreach (string invalid in new[] {
                "0602FF0910A1017508954081029102C0", // wrong usage page
                "0601FF0911A1017508954081029102C0", // wrong usage
                "0601FF0910A10185017508954081029102C0", // numbered
                "0601FF0910A1017508954081029102B102C0", // feature
                "0601FF0910A10177FFFFFFFF97FFFFFFFF81029102C0", // overflowing report
                "0601FF0910A1017508954081029102", // unclosed
                "B4", "C0", "FE04AA01", "0601", // underflow/truncated
                "0601FF0910A1017508954081029102C00910A101C0" })
                Reject<InvalidDataException>(() => HidReportDescriptor.Parse(Convert.FromHexString(invalid)));
            for (int i = 0; i < descriptor.Length; i++)
            {
                int length = i; Reject<InvalidDataException>(() => HidReportDescriptor.Parse(descriptor.AsSpan(0, length)));
            }
        }
        private static void SessionAndIdentity()
        {
            var original = new ScriptedHidTransport().Snapshot(true);
            using MouseDevice first = original.Device();
            PointerSnapshot snapshot = first.ReadSnapshot(); original.Complete();
            Check(ReferenceEquals(snapshot.SessionIdentity, original.SessionIdentity) && snapshot.PhysicalId == original.Endpoint.PhysicalId, "snapshot captures native session and physical group");
            var next = new ScriptedHidTransport();
            using MouseDevice reopened = next.Device();
            Reject<InvalidOperationException>(() => reopened.Apply(snapshot, snapshot.Dpi, 2, snapshot.PollingCode));
            Check(next.Writes.Count == 0 && !next.Disposed, "Linux old session rejects before output");
            next.Complete();
            next.RequiresContinuousSessionForWrites = false;
            next.Snapshot(true).Snapshot(true);
            reopened.Apply(snapshot, snapshot.Dpi, snapshot.ActiveStage, snapshot.PollingCode);
            next.Complete(); Check(next.Writes.All(x => x[1] != 0x0f), "Windows paused reacquisition accepts same physical device without writing unchanged settings");
            var swapped = new ScriptedHidTransport(true, "fixture-usb-B") { RequiresContinuousSessionForWrites = false };
            using MouseDevice other = swapped.Device();
            Reject<InvalidOperationException>(() => other.Apply(snapshot, snapshot.Dpi, 2, snapshot.PollingCode));
            Check(swapped.Writes.Count == 0, "same path different physical group never writes");
            swapped.Complete();
#if DEVICE_LINUX
            Reject<IOException>(() => LinuxHidReportTransport.RequireSameEndpoint(original.Endpoint, original.Endpoint with { PhysicalId = "fixture-usb-B" }));
            Reject<IOException>(() => LinuxHidReportTransport.RequireSameEndpoint(original.Endpoint, original.Endpoint with { InputPayloadBytes = 63 }));
#endif
        }
        private static void ReceiveOrdering()
        {
            var script = new ScriptedHidTransport(false).Snapshot(false, notification: P("AA FA AE 24 0A 01 01 01 10 05 02"));
            using MouseDevice device = script.Device();
            PointerSnapshot snapshot = device.ReadSnapshot();
            Check(snapshot.ActiveStage == 3 && device.Notifications.TryGetAfter(snapshot.NotificationRevision, out int latest) && latest == 5, "newer DPI follows complete settings snapshot");
            script.Complete();
            var interrupted = new ScriptedHidTransport(false);
            interrupted.Expect(P("55 ED 00 01 2E 00 00 00"), ScriptedHidTransport.Online());
            interrupted.Expect(P("55 03"), P("AA ED AE 05 01 01 01 01 01"), P("AA ED AE 06 01 01 01 01 02"), ScriptedHidTransport.Firmware(false));
            using MouseDevice interruptedDevice = interrupted.Device();
            Check(interruptedDevice.ReadSnapshot() == null, "offline-online within exchange invalidates complete-read generation"); interrupted.Complete();
            var cable = new ScriptedHidTransport().Snapshot(true, notification: P("aa fa 00 cf 0a 01 01 00 10 04 03"));
            using MouseDevice cableDevice = cable.Device();
            PointerSnapshot cableSnapshot = cableDevice.ReadSnapshot();
            Check(cableDevice.Notifications.TryGetAfter(cableSnapshot.NotificationRevision, out int cableStage) && cableStage == 4,
                "DPI during the first complete cable snapshot retains receive order");
            cable.Complete();
        }
        private static void ApplySafeguards(string fault)
        {
            var script = new ScriptedHidTransport().Snapshot(true);
            using MouseDevice device = new MouseDevice(script.Candidate, script, _ => {
                if (fault == "backup") throw new IOException("Synthesized durable backup failure");
                return "scripted-backup";
            });
            PointerSnapshot snapshot = device.ReadSnapshot();
            byte[] changedFirmware = ScriptedHidTransport.Firmware(true); changedFirmware[63] = (byte)'6';
            byte[] changedSettings = ScriptedHidTransport.Settings(); changedSettings[12] = 4;
            script.Snapshot(true, fault == "settings" ? changedSettings : null, fault == "firmware" ? changedFirmware : null);
            byte[] write = Protocol.BuildSettingsWrite(snapshot.RawSettings, snapshot.Dpi, 2, snapshot.PollingCode, PointerTransport.UsbCable);
            bool mayWrite = fault == "short-output" || fault == "missing-ack" || fault == "transport-timeout" || fault == "readback";
            if (fault == "queued-dpi") script.Receive(P("aa fa 00 cf 0a 01 01 00 10 04 03"));
            if (mayWrite)
            {
                script.Idle().Expect(P("55 0e"), ScriptedHidTransport.Settings()).Idle();
                if (fault == "short-output") script.WriteFailure(write, new IOException("Synthesized short output"));
                else if (fault == "transport-timeout") script.WriteFailure(write, new TimeoutException("Synthesized transport timeout; not native deadline proof"));
                else if (fault == "missing-ack") script.Expect(write).Idle();
                else script.Expect(write, P("aa 0f")).Snapshot(true);
            }
            Action apply = () => device.Apply(snapshot, snapshot.Dpi, 2, snapshot.PollingCode);
            if (mayWrite)
            {
                IOException error = Reject<IOException>(apply);
                Type cause = fault == "short-output" ? typeof(IOException) : fault == "readback" ? typeof(InvalidDataException) : typeof(TimeoutException);
                Check(error.InnerException?.GetType() == cause, fault + " retains the precise unverified-write cause");
            }
            else if (fault == "backup") Reject<IOException>(apply);
            else Reject<InvalidOperationException>(apply);
            Check(script.Writes.Count(x => x[1] == 0x0f) == (mayWrite ? 1 : 0), fault + " write count, no retry/rollback");
            Check(script.Disposed == (mayWrite || fault == "backup"), fault + " session lifetime");
            script.Complete();
        }
        private static void SuccessfulApply()
        {
            foreach (bool cable in new[] { true, false })
            {
                var script = new ScriptedHidTransport(cable).Snapshot(cable);
                PointerSnapshot backedUp = null;
                using MouseDevice device = new MouseDevice(script.Candidate, script, snapshot => {
                    backedUp = snapshot;
                    script.Trace.Add("backup");
                    return "scripted-durable-backup";
                });
                PointerSnapshot before = device.ReadSnapshot();
                script.Trace.Clear();
                byte[] write = Protocol.BuildSettingsWrite(before.RawSettings, before.Dpi, 2, before.PollingCode, before.Transport);
                if (cable) script.Snapshot(true);
                else script.Expect(P("55 ed 00 01 2e 00 00 00"), ScriptedHidTransport.Online())
                    .Expect(P("55 03"), ScriptedHidTransport.Firmware(false)).Expect(P("55 0e"), ScriptedHidTransport.Settings());
                script.Idle();
                if (cable) script.Expect(P("55 0e"), ScriptedHidTransport.Settings());
                else script.Expect(P("55 ed 00 01 2e 00 00 00"), ScriptedHidTransport.Online());
                script.Idle().Expect(write, P("aa 0f"));
                byte[] readback = ScriptedHidTransport.Settings(); write.AsSpan(8).CopyTo(readback.AsSpan(8));
                script.Snapshot(cable, readback);
                PointerSnapshot after = device.Apply(before, before.Dpi, 2, before.PollingCode);
                Check(backedUp != null && after.ActiveStage == 2 && script.Writes.Count(x => x[1] == 0x0f) == 1 && !script.Disposed,
                    "Successful guarded apply preserves one-write/readback contract on each transport");
                Check(cable ? script.Writes.All(x => x[1] != 0xed) : script.Writes.Any(x => x[1] == 0xed), "Transport-specific ED behavior");
                int backupIndex = script.Trace.IndexOf("backup");
                int outputIndex = script.Trace.IndexOf("write:" + Convert.ToHexString(write));
                Check(backupIndex == 6 && outputIndex == backupIndex + 5 &&
                    script.Trace[backupIndex + 1] == "read" && script.Trace[outputIndex - 1] == "read",
                    "Fresh reads precede durable backup, which precedes both final drains and settings output");
                Check(backedUp.RawSettings.SequenceEqual(before.RawSettings) && backedUp.RawFirmware.SequenceEqual(before.RawFirmware) &&
                    backedUp.DevicePath == before.DevicePath && backedUp.Firmware == before.Firmware && backedUp.Transport == before.Transport,
                    "Backup receives exact fresh pre-write payload and device provenance, never requested settings");
                script.Complete();
            }
        }
        private static void ReceiverApplyFault(string fault)
        {
            var script = new ScriptedHidTransport(false).Snapshot(false);
            int backups = 0;
            using var device = new MouseDevice(script.Candidate, script, snapshot => { backups++; return "isolated-test-backup"; });
            PointerSnapshot before = device.ReadSnapshot();
            byte[] ed = P("55 ed 00 01 2e 00 00 00");
            byte[] offline = P("aa ed 00 02 01 00 00 00 01"), unknown = P("aa ed 00 01 01 00 00 00 00");
            byte[] wentOffline = P("aa ed ae 05 01 01 01 01 01"), wentOnline = P("aa ed ae 06 01 01 01 01 02");
            byte[] dpi = P("aa fa ae 24 0a 01 01 01 10 05 02");
            byte[] write = Protocol.BuildSettingsWrite(before.RawSettings, before.Dpi, 2, before.PollingCode, before.Transport);
            bool postOutput = fault.StartsWith("postoutput-", StringComparison.Ordinal) || fault == "readback-generation";
            bool preflight = fault == "offline" || fault == "unknown" || fault == "stale-generation" ||
                fault == "firmware-generation" || fault == "settings-generation";
            if (fault == "stale-generation")
            {
                script.Receive(wentOffline).Receive(wentOnline);
                device.ReadNotification(1); device.ReadNotification(1);
            }
            script.Expect(ed, fault == "offline" ? offline : fault == "unknown" ? unknown : ScriptedHidTransport.Online());
            if (fault != "offline" && fault != "unknown" && fault != "stale-generation")
            {
                if (fault == "firmware-generation") script.Expect(P("55 03"), wentOffline, wentOnline, ScriptedHidTransport.Firmware(false));
                else
                {
                    script.Expect(P("55 03"), ScriptedHidTransport.Firmware(false));
                    if (fault == "settings-generation") script.Expect(P("55 0e"), wentOffline, wentOnline, ScriptedHidTransport.Settings());
                    else
                    {
                        script.Expect(P("55 0e"), ScriptedHidTransport.Settings());
                        if (fault == "queued-dpi") script.Receive(dpi);
                        else if (fault == "drain-generation") script.Receive(wentOffline);
                        else
                        {
                            script.Idle();
                            if (fault == "final-ed-offline") script.Expect(ed, offline);
                            else if (fault == "final-ed-unknown") script.Expect(ed, unknown);
                            else
                            {
                                if (fault == "final-ed-generation") script.Expect(ed, wentOffline, wentOnline, ScriptedHidTransport.Online());
                                else if (fault == "final-ed-dpi") script.Expect(ed, dpi, ScriptedHidTransport.Online());
                                else script.Expect(ed, ScriptedHidTransport.Online());
                                script.Idle();
                                if (fault == "postoutput-offline") script.Expect(write, wentOffline, P("aa 0f"));
                                else if (fault == "postoutput-generation") script.Expect(write, wentOffline, wentOnline, P("aa 0f"));
                                else if (fault == "readback-generation") script.Expect(write, P("aa 0f"))
                                    .Expect(ed, ScriptedHidTransport.Online())
                                    .Expect(P("55 03"), wentOffline, wentOnline, ScriptedHidTransport.Firmware(false));
                            }
                        }
                    }
                }
            }
            Action apply = () => device.Apply(before, before.Dpi, 2, before.PollingCode);
            if (postOutput)
            {
                IOException error = Reject<IOException>(apply);
                Check(error.InnerException?.GetType() == typeof(InvalidOperationException), fault + " is explicitly unverified after output");
            }
            else Reject<InvalidOperationException>(apply);
            script.Complete();
            Check(script.Writes.Count(x => x[1] == 0x0f) == (postOutput ? 1 : 0), fault + " never retries or rolls back");
            Check(backups == (preflight ? 0 : 1), fault + " durable backup occurs only after complete preflight");
            Check(script.Disposed == postOutput, fault + " uncertain output closes the session, preflight refusal does not");
        }

        private static void DurableBackup()
        {
            string root = Path.Combine(Path.GetTempPath(), "device-companion-hid-backup-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var script = new ScriptedHidTransport().Snapshot(true);
                string backupPath = null;
                PointerSnapshot saved = null;
                using var device = new MouseDevice(script.Candidate, script, snapshot => {
                    saved = snapshot;
                    backupPath = MouseDevice.SaveBackup(snapshot, Path.Combine(root, "backups"));
                    script.Trace.Add("durable-backup");
                    return backupPath;
                });
                PointerSnapshot before = device.ReadSnapshot();
                byte[] write = Protocol.BuildSettingsWrite(before.RawSettings, before.Dpi, 2, before.PollingCode, before.Transport);
                byte[] readback = ScriptedHidTransport.Settings(); write.AsSpan(8).CopyTo(readback.AsSpan(8));
                script.Snapshot(true).Idle().Expect(P("55 0e"), ScriptedHidTransport.Settings()).Idle().Expect(write, P("aa 0f")).Snapshot(true, readback);
                script.AfterWrite = () => {
                    if (script.Writes[^1][1] != 0x0f) return;
                    Check(backupPath != null && File.Exists(backupPath), "Real backup exists before settings output");
                    using var file = new FileStream(backupPath, FileMode.Open, FileAccess.Read, FileShare.None);
                    using var reader = new StreamReader(file);
                    string expected = String.Join(Environment.NewLine, new[] {
                        "Device Companion pre-write settings backup (64-byte response payload)",
                        "Observed UTC: " + saved.ObservedAt.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
                        "Device: " + before.DevicePath,
                        "Firmware: " + before.Firmware,
                        "Payload: " + BitConverter.ToString(before.RawSettings).Replace('-', ' '), "" });
                    Check(reader.ReadToEnd() == expected, "Closed, readable durable file contains exact original 64-byte payload and provenance");
                };
                Check(device.Apply(before, before.Dpi, 2, before.PollingCode).ActiveStage == 2, "Apply succeeds after real isolated backup");
                script.Complete();
                Check(Directory.GetFiles(Path.Combine(root, "backups")).Length == 1, "One settings output produces one backup");
                string second = MouseDevice.SaveBackup(saved, Path.Combine(root, "backups"));
                Check(second != backupPath && File.ReadAllBytes(second).SequenceEqual(File.ReadAllBytes(backupPath)), "Subsequent backup cannot overwrite the first");

                string blocked = Path.Combine(root, "not-a-directory"); File.WriteAllText(blocked, "owned fixture");
                var failed = new ScriptedHidTransport().Snapshot(true);
                using var failedDevice = new MouseDevice(failed.Candidate, failed, snapshot => MouseDevice.SaveBackup(snapshot, blocked));
                PointerSnapshot original = failedDevice.ReadSnapshot();
                failed.Snapshot(true);
                Reject<IOException>(() => failedDevice.Apply(original, original.Dpi, 2, original.PollingCode));
                failed.Complete();
                Check(failed.Disposed && failed.Writes.All(x => x[1] != 0x0f) && File.ReadAllText(blocked) == "owned fixture",
                    "Real filesystem backup failure preserves existing file and prevents output");
            }
            finally { Directory.Delete(root, true); }
        }

        private static void ExchangeDeadline()
        {
            // Virtual monotonic time exercises the driver's shared transaction deadline, not native syscall cancellation.
            foreach (string phase in new[] { "write", "read", "interleaved" })
            {
                long now = 0;
                var script = new ScriptedHidTransport().Expect(P("55 03"));
                if (phase == "read") script.Receive(ScriptedHidTransport.Firmware(true));
                if (phase == "interleaved") script.Receive(P("aa fa 00 cf 0a 01 01 00 10 04 03")).Receive(ScriptedHidTransport.Firmware(true));
                script.AfterWrite = () => now += phase == "write" ? 2000 : 1000;
                script.AfterRead = () => now += phase == "interleaved" ? 500 : 1000;
                using var device = new MouseDevice(script.Candidate, script, monotonicMilliseconds: () => now);
                Reject<TimeoutException>(() => device.ReadSnapshot());
                script.Complete();
                Check(script.Disposed && script.Writes.Count == 1 && script.ReadAttempts == (phase == "write" ? 0 : phase == "read" ? 1 : 2),
                    phase + " consumes one deadline across output, interleaved input and matching response; no retry");
                Check(script.WriteTimeouts.SequenceEqual(new[] { 2000 }) && script.ReadTimeouts.SequenceEqual(
                    phase == "write" ? Array.Empty<int>() : phase == "read" ? new[] { 1000 } : new[] { 1000, 500 }),
                    phase + " passes remaining budget rather than resetting timeout after I/O");
                Reject<ObjectDisposedException>(() => device.ReadSnapshot());
                script.Complete();
            }
            long clock = 0;
            var inside = new ScriptedHidTransport().Snapshot(true);
            inside.AfterWrite = () => clock += 999;
            inside.AfterRead = () => clock += 1000;
            using var successful = new MouseDevice(inside.Candidate, inside, monotonicMilliseconds: () => clock);
            Check(successful.ReadSnapshot().ActiveStage == 3, "1999ms exchanges succeed and each command gets its own deadline");
            inside.Complete();
            Check(inside.WriteTimeouts.All(x => x == 2000) && inside.ReadTimeouts.All(x => x == 1001),
                "Transport receives a fresh budget per exchange and only the remainder after output");
        }

        private static void CaptureSurface()
        {
            var cable = new ScriptedHidTransport();
            using var cableCapture = new If603CaptureSession(cable.Candidate, cable);
            Reject<InvalidOperationException>(() => cableCapture.Query(If603ReadQuery.Online, 100));
            Check(cable.Writes.Count == 0, "Cable ED rejected before output");
            cable.Complete();
            var receiver = new ScriptedHidTransport(false).Expect(P("55 ed 00 01 2e 00 00 00"),
                P("AA ED AE 06 01 01 01 01 02"), ScriptedHidTransport.Online());
            using var capture = new If603CaptureSession(receiver.Candidate, receiver);
            Check(capture.Query(If603ReadQuery.Online, 2000).SequenceEqual(ScriptedHidTransport.Online()), "same-opcode notification does not satisfy query"); receiver.Complete();
            var timeout = new ScriptedHidTransport().Expect(P("55 03")).ReadFailure(new TimeoutException("Synthesized timeout"));
            using var timed = new If603CaptureSession(timeout.Candidate, timeout);
            Reject<TimeoutException>(() => timed.Query(If603ReadQuery.Firmware, 2000));
            Check(timeout.Disposed, "capture timeout invalidates native session");
            Reject<ObjectDisposedException>(() => timed.SendQuery(If603ReadQuery.Settings, 2000));
            timeout.Complete();
        }
    }
}
