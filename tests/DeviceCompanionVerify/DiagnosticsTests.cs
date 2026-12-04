// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace DeviceCompanion
{
    internal static class DiagnosticsTests
    {
        private static readonly string[] ReportProperties = {
            "Schema", "Application", "Runtime", "Platform", "ExportedUtc", "StartedUtc", "UptimeSeconds",
            "Language", "Theme", "Model", "Transport", "Connection", "FullReads", "DpiEvents", "BatteryEvents",
            "UnavailableEvents", "Warnings", "Errors", "ConnectAttempts", "ConnectFailures", "ReadAttempts",
            "ReadFailures", "ConsecutiveFailures", "ReconnectAttempts", "BluetoothFallbacks", "LastFailureReason",
            "LastFailureUtc", "LastReadLatencyMs", "SettingsWrites", "SettingsWriteFailures", "LiveUpdates",
            "MappingsEnabled", "ReconciliationSeconds", "ProfileCount", "BatteryPercent", "Charging",
            "TelemetryCurrent", "ActiveStage", "PollingCode", "Dpi", "Autostart", "CloseToTray", "TimelineCapacity",
            "TimelineDropped", "JournalFailures", "Files", "BackupCount", "PreviousSession", "Timeline", "Exclusions", "Devices"
        };
        private static readonly string[] DeviceProperties = { "Id", "Category", "Connected", "BatteryPercent", "Charging", "Transport" };
        private static readonly string[] TimelineProperties = { "Utc", "Level", "Kind", "Reason", "Detail" };
        private static readonly string[] PreviousProperties = { "StartedUtc", "EndedUtc", "CleanExit", "Timeline" };

        internal static void Run()
        {
            TestCases.Run("diagnostics.schema-privacy-measurements", SchemaPrivacyMeasurements);
            TestCases.Run("diagnostics.levels-filter-retention", LevelsFilterRetention);
            TestCases.Run("diagnostics.fault-codes", FaultCodes);
            TestCases.Run("diagnostics.journal-previous-session", JournalPreviousSession);
            TestCases.Run("diagnostics.journal-failure-survives", JournalFailureSurvives);
            TestCases.Run("diagnostics.missing-snapshot", MissingSnapshot);
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Support diagnostics: " + message);
        }

        private static void Properties(JsonElement value, params string[] allowed)
        {
            string[] actual = value.EnumerateObject().Select(property => property.Name).ToArray();
            Check(actual.Length == allowed.Length && new HashSet<string>(actual, StringComparer.Ordinal).SetEquals(allowed), "unexpected, missing or duplicated JSON properties");
        }

        private static void Schema(JsonElement root)
        {
            Properties(root, ReportProperties);
            Check(root.GetProperty("Schema").GetInt32() == 2, "schema version changed");
            Check(root.GetProperty("Devices").ValueKind == JsonValueKind.Array, "device list is not an array");
            foreach (JsonElement device in root.GetProperty("Devices").EnumerateArray()) Properties(device, DeviceProperties);
            foreach (JsonElement item in root.GetProperty("Timeline").EnumerateArray())
                Properties(item, TimelineProperties);
            JsonElement previous = root.GetProperty("PreviousSession");
            if (previous.ValueKind == JsonValueKind.Object)
            {
                Properties(previous, PreviousProperties);
                foreach (JsonElement item in previous.GetProperty("Timeline").EnumerateArray()) Properties(item, TimelineProperties);
            }
        }

        private static IEnumerable<string> Strings(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.String) yield return value.GetString();
            else if (value.ValueKind == JsonValueKind.Array)
                foreach (JsonElement child in value.EnumerateArray())
                    foreach (string text in Strings(child)) yield return text;
            else if (value.ValueKind == JsonValueKind.Object)
                foreach (JsonProperty property in value.EnumerateObject())
                    foreach (string text in Strings(property.Value)) yield return text;
        }

        private static void SchemaPrivacyMeasurements()
        {
            var diagnostics = new DiagnosticsState();
            diagnostics.ReadSucceeded(); diagnostics.ReadSucceeded(); diagnostics.Stage();
            diagnostics.Battery(true); diagnostics.Battery(false); diagnostics.NoteUnavailable();
            diagnostics.SetConnection(PointerConnectionState.PointerOnline);
            const string path = @"C:\Users\SecretPerson\serial-ABC";
            const string physical = "/sys/devices/private-usb-parent-SECRET";
            const string session = "session-token-SECRET";
            const string firmware = "firmware-identifier-SECRET";
            const string rawFirmware = "raw-firmware-SECRET";
            const string rawSettings = "raw-settings-SECRET";
            const string profile = "private-client-SECRET.exe";
            const string display = "localized-private-display-SECRET";
            var settings = new CompanionSettings { Enabled = true, LiveUpdates = false,
                ReconciliationSeconds = 45, Language = "pt-BR" };
            settings.Profiles.Add(new AppProfile { Executable = profile, Middle = MouseAction.Copy });
            var snapshot = new PointerSnapshot {
                Model = DeviceConfigCatalog.If603, DevicePath = path, PhysicalId = physical,
                SessionIdentity = session, Firmware = firmware,
                RawFirmware = Encoding.UTF8.GetBytes(rawFirmware), RawSettings = Encoding.UTF8.GetBytes(rawSettings),
                Dpi = new[] { 800, 1200, 1600, 2400, 4000, 8000 }, PollingCode = 2,
                Transport = PointerTransport.UsbCable, ActiveStage = 1, BatteryPercent = 99
            };
            diagnostics.Write(DiagnosticLevel.Info, "profile", "changed", "Profile configuration changed", display);
            diagnostics.Write(DiagnosticLevel.Info, "startup", "summary", App.StartupDetail(settings, true), display);
            diagnostics.Write(DiagnosticLevel.Warning, "device", "read-failed", DiagnosticFault.Detail(new IOException(path)), display);
            string root = ViewTestSupport.TempDirectory();
            try
            {
                File.WriteAllText(Path.Combine(root, "settings.json"), "{}");
                Directory.CreateDirectory(Path.Combine(root, "backups"));
                File.WriteAllText(Path.Combine(root, "backups", "a.txt"), profile);
                using JsonDocument document = JsonDocument.Parse(diagnostics.CreateSupportJson(settings, snapshot,
                    new BatteryReading { Percent = 70, Charging = true }, 4, true, PointerTransport.Unknown, true, true,
                    ReportEnvironment.Create(root)));
                JsonElement report = document.RootElement;
                Schema(report);
                string[] values = Strings(report).ToArray();
                foreach (string secret in new[] { path, physical, session, firmware, rawFirmware, rawSettings, profile, display,
                    Convert.ToBase64String(snapshot.RawFirmware), Convert.ToBase64String(snapshot.RawSettings) })
                    Check(!values.Any(value => value.Contains(secret, StringComparison.Ordinal)), "private input leaked: " + secret);
                Check(report.GetProperty("PreviousSession").ValueKind == JsonValueKind.Null, "session without a journal claims a previous run");
                Check(report.GetProperty("Files").EnumerateArray().Select(value => value.GetString()).SequenceEqual(new[] { "settings.json" }) &&
                    report.GetProperty("BackupCount").GetInt32() == 1, "environment inventory is wrong or leaks content");
                Check(report.GetProperty("Warnings").GetInt64() == 1 && report.GetProperty("Errors").GetInt64() == 0 &&
                    report.GetProperty("LastFailureReason").GetString() == "read-failed", "level counters or last failure lost");
                JsonElement summary = report.GetProperty("Timeline").EnumerateArray().Single(item => item.GetProperty("Kind").GetString() == "startup");
                string summaryDetail = summary.GetProperty("Detail").GetString();
                Check(summaryDetail.StartsWith("Device Companion ", StringComparison.Ordinal) &&
                    summaryDetail.Contains("; .NET ", StringComparison.Ordinal) &&
                    summaryDetail.Contains("; language=", StringComparison.Ordinal) &&
                    summaryDetail.Contains("; theme=", StringComparison.Ordinal) &&
                    summaryDetail.Contains("; autostart=on", StringComparison.Ordinal),
                    "startup summary is not exported as an invariant detail");
                Check(report.GetProperty("Application").GetString() == AppIdentity.Name &&
                    report.GetProperty("Runtime").GetString() == Environment.Version.ToString() &&
                    report.GetProperty("Platform").GetString() == Environment.OSVersion.VersionString, "application context omitted");
                Check(report.GetProperty("FullReads").GetInt64() == 2 && report.GetProperty("DpiEvents").GetInt64() == 1 &&
                    report.GetProperty("BatteryEvents").GetInt64() == 1 && report.GetProperty("UnavailableEvents").GetInt64() == 1, "counters changed or ordinary battery query counted as notification");
                Check(report.GetProperty("MappingsEnabled").GetBoolean() && !report.GetProperty("LiveUpdates").GetBoolean() &&
                    report.GetProperty("ReconciliationSeconds").GetInt32() == 45 && report.GetProperty("ProfileCount").GetInt32() == 2, "safe preference summary lost");
                Check(report.GetProperty("Language").GetString() == "pt-BR" && report.GetProperty("Model").GetString() == DeviceConfigCatalog.If603.Id &&
                    report.GetProperty("Autostart").GetBoolean() && report.GetProperty("CloseToTray").GetBoolean(), "startup context lost");
                Check(report.GetProperty("BatteryPercent").GetInt32() == 70 && report.GetProperty("Charging").GetBoolean() &&
                    report.GetProperty("ActiveStage").GetInt32() == 4 && report.GetProperty("PollingCode").GetInt32() == 2 &&
                    report.GetProperty("TelemetryCurrent").GetBoolean() && report.GetProperty("Transport").GetString() == "UsbCable" &&
                    report.GetProperty("Connection").GetString() == "PointerOnline", "current telemetry was replaced with stale snapshot fields");
                Check(report.GetProperty("Dpi").EnumerateArray().Select(value => value.GetInt32()).SequenceEqual(snapshot.Dpi), "DPI summary changed");
                JsonElement last = report.GetProperty("Timeline")[report.GetProperty("Timeline").GetArrayLength() - 1];
                Check(last.GetProperty("Level").GetString() == "warning" && last.GetProperty("Kind").GetString() == "device" &&
                    last.GetProperty("Reason").GetString() == "read-failed" && last.GetProperty("Detail").GetString().StartsWith("io (hresult=0x", StringComparison.Ordinal),
                    "failure row did not keep its mapped reason and message-free detail");
                Check(!values.Any(value => value.Contains("localized-private-display-SECRET", StringComparison.Ordinal)), "display text leaked");
                snapshot.Dpi[0] = 9999;
                Check(report.GetProperty("Dpi")[0].GetInt32() == 800, "previous export changed with live snapshot");
            }
            finally { Directory.Delete(root, true); }
        }

        private static void LevelsFilterRetention()
        {
            var diagnostics = new DiagnosticsState();
            diagnostics.Write(DiagnosticLevel.Info, "lifecycle", "window-shown", "info detail", "info display");
            diagnostics.Write(DiagnosticLevel.Warning, "settings", "save-failed", "warn detail", "warn display");
            diagnostics.Write(DiagnosticLevel.Error, "monitor", "unavailable", "error detail", "error display");
            diagnostics.Write(DiagnosticLevel.Info, "startup", "summary", "startup detail", "startup display");
            using (JsonDocument document = JsonDocument.Parse(diagnostics.CreateSupportJson(
                new CompanionSettings(), null, new BatteryReading { Percent = -1 }, 0)))
            {
                string[] levels = document.RootElement.GetProperty("Timeline").EnumerateArray()
                    .Select(item => item.GetProperty("Level").GetString()).ToArray();
                Check(levels.SequenceEqual(new[] { "info", "warning", "error", "info" }), "levels are not lowercase invariant strings");
            }
            string problems = diagnostics.DisplayProblems();
            Check(!problems.Contains("info display", StringComparison.Ordinal), "info rows reach the page");
            Check(problems.Contains("warn display", StringComparison.Ordinal) && problems.Contains("error display", StringComparison.Ordinal) &&
                problems.Contains("startup display", StringComparison.Ordinal), "problems or the startup summary are hidden");
            string all = diagnostics.Display();
            Check(all.Contains("info display", StringComparison.Ordinal) && all.Contains("error display", StringComparison.Ordinal), "export drops lower levels");
            Check(diagnostics.LastProblem != null && diagnostics.LastProblem.Detail == "error detail", "last problem is not the newest failure");
            Check(diagnostics.Warnings == 1 && diagnostics.Errors == 1, "level counters are wrong");

            var retained = new DiagnosticsState();
            for (int i = 0; i < 505; i++)
                retained.Write(DiagnosticLevel.Info, "test", "event", "entry-" + i.ToString("D3", CultureInfo.InvariantCulture), "display-only-" + i);
            Check(retained.Count == retained.CapacityLimit, "retention count is not the capacity");
            using (JsonDocument document = JsonDocument.Parse(retained.CreateSupportJson(new CompanionSettings(), null, new BatteryReading { Percent = -1 }, 0)))
            {
                JsonElement root = document.RootElement;
                Schema(root);
                JsonElement timeline = root.GetProperty("Timeline");
                Check(timeline.GetArrayLength() == 500, "exported timeline is not bounded");
                Check(root.GetProperty("TimelineCapacity").GetInt32() == 500 && root.GetProperty("TimelineDropped").GetInt32() == 5, "drop accounting is wrong");
                Check(timeline[0].GetProperty("Detail").GetString() == "entry-005" && timeline[499].GetProperty("Detail").GetString() == "entry-504",
                    "retention discarded newest entries instead of oldest");
                for (int i = 0; i < 500; i++)
                    Check(timeline[i].GetProperty("Kind").GetString() == "test" &&
                        timeline[i].GetProperty("Detail").GetString() == "entry-" + (i + 5).ToString("D3", CultureInfo.InvariantCulture), "timeline is reordered, duplicated or missing entries");
                Check(!Strings(root).Any(value => value.Contains("display-only-", StringComparison.Ordinal)), "display-only timeline text leaked");
            }
        }

        private static void FaultCodes()
        {
            Check(DiagnosticFault.Reason(new TimeoutException("secret-message")) == "timeout", "timeout reason");
            Check(DiagnosticFault.Reason(new InvalidDataException("secret-message")) == "invalid-data", "invalid-data reason");
            Check(DiagnosticFault.Reason(new UnauthorizedAccessException("secret-message")) == "access-denied", "access-denied reason");
            Check(DiagnosticFault.Reason(new Win32Exception(5, "secret-message")) == "win32", "win32 reason");
            Check(DiagnosticFault.Reason(new IOException("secret-message")) == "io", "io reason");
            Check(DiagnosticFault.Reason(new ObjectDisposedException("secret-message")) == "closed", "closed reason");
            Check(DiagnosticFault.Reason(new OperationCanceledException("secret-message")) == "cancelled", "cancelled reason");
            Check(DiagnosticFault.Reason(new InvalidOperationException("secret-message")) == "state", "state reason");
            Check(DiagnosticFault.Reason(new ReceiverNotFoundException("secret-message")) == "receiver-missing", "receiver-missing reason");
            Check(DiagnosticFault.Reason(null) == "event", "missing error reason");
            foreach (Exception error in new Exception[] { new TimeoutException("secret-message"), new IOException("secret-message"),
                new UnauthorizedAccessException("secret-message"), new InvalidOperationException("secret-message") })
            {
                string detail = DiagnosticFault.Detail(error);
                Check(detail.Contains("hresult=0x", StringComparison.Ordinal) && !detail.Contains("secret-message", StringComparison.Ordinal),
                    "detail leaks the exception message or drops the error code");
            }
            Check(DiagnosticFault.Detail(new Win32Exception(5, "secret-message")).Contains(" win32=5", StringComparison.Ordinal), "native error code missing");
            Check(DiagnosticFault.Detail(new TimeoutException()).StartsWith("timeout (hresult=0x", StringComparison.Ordinal), "reason does not lead the detail");
        }

        private static void JournalPreviousSession()
        {
            string root = ViewTestSupport.TempDirectory();
            try
            {
                using (var fresh = DiagnosticsJournal.Open(root))
                {
                    Check(fresh.PreviousSession == null && fresh.Failures == 0, "a fresh directory reports a previous session or a journal failure");
                    var state = new DiagnosticsState(fresh);
                    state.Write(DiagnosticLevel.Info, "test", "one", "first", "first display");
                    state.Write(DiagnosticLevel.Warning, "test", "two", "second", "second display");
                    state.MarkCleanExit();
                }
                using (var clean = DiagnosticsJournal.Open(root))
                {
                    var state = new DiagnosticsState(clean);
                    PreviousSessionReport previous = state.PreviousSession;
                    Check(previous != null && previous.CleanExit && previous.Timeline.Count == 2, "clean previous session was not retained");
                    Check(previous.Timeline[0].Detail == "first" && previous.Timeline[1].Level == "warning", "previous session events lost or reordered");
                    Check(!state.Display().Contains("first display", StringComparison.Ordinal), "previous display text leaked into this session");
                    state.MarkCleanExit();
                }
                using (var unclean = DiagnosticsJournal.Open(root))
                {
                    var state = new DiagnosticsState(unclean);
                    state.Write(DiagnosticLevel.Error, "test", "three", "third", "third display");
                }
                using (var afterCrash = DiagnosticsJournal.Open(root))
                {
                    var state = new DiagnosticsState(afterCrash);
                    PreviousSessionReport previous = state.PreviousSession;
                    Check(previous != null && !previous.CleanExit && previous.Timeline.Count == 1, "unclean exit was not detected");
                    Check(previous.Timeline[0].Detail == "third", "crash journal tail lost");
                    state.MarkCleanExit();
                }
            }
            finally { Directory.Delete(root, true); }
        }

        private static void JournalFailureSurvives()
        {
            string root = ViewTestSupport.TempDirectory();
            try
            {
                File.WriteAllText(Path.Combine(root, "diagnostics"), "not a directory");
                using var journal = DiagnosticsJournal.Open(root);
                var state = new DiagnosticsState(journal);
                state.Write(DiagnosticLevel.Info, "test", "event", "in memory", "in memory");
                Check(state.Count == 1 && state.JournalFailures > 0, "unwritable journal dropped the in-memory entry or hid the failure");
                state.MarkCleanExit();
            }
            finally { Directory.Delete(root, true); }
        }

        private static void MissingSnapshot()
        {
            using JsonDocument document = JsonDocument.Parse(new DiagnosticsState().CreateSupportJson(
                new CompanionSettings(), null, new BatteryReading { Percent = -1 }, 0));
            JsonElement root = document.RootElement;
            Schema(root);
            Check(root.GetProperty("Dpi").ValueKind == JsonValueKind.Null && root.GetProperty("PollingCode").GetInt32() == 0 &&
                root.GetProperty("Transport").GetString() == "Unknown" && root.GetProperty("BatteryPercent").GetInt32() == -1 &&
                !root.GetProperty("TelemetryCurrent").GetBoolean() && root.GetProperty("Timeline").GetArrayLength() == 0, "missing snapshot fabricated telemetry");
            using JsonDocument bluetooth = JsonDocument.Parse(new DiagnosticsState().CreateSupportJson(
                new CompanionSettings(), null, new BatteryReading { Percent = -1 }, 0, false, PointerTransport.Bluetooth));
            Check(bluetooth.RootElement.GetProperty("Transport").GetString() == "Bluetooth",
                "Bluetooth input-only transport is retained without a snapshot");
        }
    }
}
