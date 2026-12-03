// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace DeviceCompanion
{
    internal static class DiagnosticsTests
    {
        private static readonly string[] ReportProperties = {
            "Schema", "Application", "Runtime", "Platform", "ExportedUtc", "FullReads", "DpiEvents",
            "BatteryEvents", "UnavailableEvents", "Connection", "LiveUpdates", "MappingsEnabled",
            "ReconciliationSeconds", "ProfileCount", "BatteryPercent", "ActiveStage", "PollingCode",
            "Charging", "TelemetryCurrent", "Transport", "Dpi", "Timeline", "Exclusions"
        };

        internal static void Run()
        {
            TestCases.Run("diagnostics.schema-privacy-measurements", SchemaPrivacyMeasurements);
            TestCases.Run("diagnostics.timeline-retains-newest", Retention);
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
            Check(root.GetProperty("Schema").GetInt32() == 1, "schema version changed");
            foreach (JsonElement item in root.GetProperty("Timeline").EnumerateArray())
                Properties(item, "Utc", "Kind", "Detail");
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
            diagnostics.Battery(true); diagnostics.Battery(false); diagnostics.Failed();
            diagnostics.SetConnection(MouseConnectionState.MouseOnline);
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
            var snapshot = new MouseSnapshot {
                Model = If603Definition.Instance, DevicePath = path, PhysicalId = physical,
                SessionIdentity = session, Firmware = firmware,
                RawFirmware = Encoding.UTF8.GetBytes(rawFirmware), RawSettings = Encoding.UTF8.GetBytes(rawSettings),
                Dpi = new[] { 800, 1200, 1600, 2400, 4000, 8000 }, PollingCode = 2,
                Transport = MouseTransport.UsbCable, ActiveStage = 1, BatteryPercent = 99
            };
            diagnostics.Record("profile", "Profile configuration changed", display);
            using JsonDocument document = JsonDocument.Parse(diagnostics.CreateSupportJson(settings, snapshot,
                new BatteryReading { Percent = 70, Charging = true }, 4, true));
            JsonElement root = document.RootElement;
            Schema(root);
            string[] values = Strings(root).ToArray();
            foreach (string secret in new[] { path, physical, session, firmware, rawFirmware, rawSettings, profile, display,
                Convert.ToBase64String(snapshot.RawFirmware), Convert.ToBase64String(snapshot.RawSettings) })
                Check(!values.Any(value => value.Contains(secret, StringComparison.Ordinal)), "private input leaked: " + secret);
            Check(root.GetProperty("Application").GetString() == AppIdentity.Name &&
                root.GetProperty("Runtime").GetString() == Environment.Version.ToString() &&
                root.GetProperty("Platform").GetString() == Environment.OSVersion.VersionString, "application context omitted");
            Check(root.GetProperty("FullReads").GetInt64() == 2 && root.GetProperty("DpiEvents").GetInt64() == 1 &&
                root.GetProperty("BatteryEvents").GetInt64() == 1 && root.GetProperty("UnavailableEvents").GetInt64() == 1, "counters changed or ordinary battery query counted as notification");
            Check(root.GetProperty("MappingsEnabled").GetBoolean() && !root.GetProperty("LiveUpdates").GetBoolean() &&
                root.GetProperty("ReconciliationSeconds").GetInt32() == 45 && root.GetProperty("ProfileCount").GetInt32() == 2, "safe preference summary lost");
            Check(root.GetProperty("BatteryPercent").GetInt32() == 70 && root.GetProperty("Charging").GetBoolean() &&
                root.GetProperty("ActiveStage").GetInt32() == 4 && root.GetProperty("PollingCode").GetInt32() == 2 &&
                root.GetProperty("TelemetryCurrent").GetBoolean() && root.GetProperty("Transport").GetString() == "UsbCable" &&
                root.GetProperty("Connection").GetString() == "MouseOnline", "current telemetry was replaced with stale snapshot fields");
            Check(root.GetProperty("Dpi").EnumerateArray().Select(value => value.GetInt32()).SequenceEqual(snapshot.Dpi), "DPI summary changed");
            JsonElement last = root.GetProperty("Timeline")[root.GetProperty("Timeline").GetArrayLength() - 1];
            Check(last.GetProperty("Kind").GetString() == "profile" && last.GetProperty("Detail").GetString() == "Profile configuration changed", "safe timeline detail replaced by display text");
            snapshot.Dpi[0] = 9999;
            Check(root.GetProperty("Dpi")[0].GetInt32() == 800, "previous export changed with live snapshot");
        }

        private static void Retention()
        {
            var diagnostics = new DiagnosticsState();
            for (int i = 0; i < 205; i++)
                diagnostics.Record("test", "entry-" + i.ToString("D3", CultureInfo.InvariantCulture), "display-only-" + i);
            using JsonDocument document = JsonDocument.Parse(diagnostics.CreateSupportJson(new CompanionSettings(), null, new BatteryReading { Percent = -1 }, 0));
            JsonElement root = document.RootElement;
            Schema(root);
            JsonElement timeline = root.GetProperty("Timeline");
            Check(timeline.GetArrayLength() == 200, "retention count is not 200");
            Check(timeline[0].GetProperty("Detail").GetString() == "entry-005" && timeline[199].GetProperty("Detail").GetString() == "entry-204", "retention discarded newest entries instead of oldest");
            for (int i = 0; i < 200; i++)
                Check(timeline[i].GetProperty("Kind").GetString() == "test" &&
                    timeline[i].GetProperty("Detail").GetString() == "entry-" + (i + 5).ToString("D3", CultureInfo.InvariantCulture), "timeline is reordered, duplicated or missing entries");
            Check(!Strings(root).Any(value => value.Contains("display-only-", StringComparison.Ordinal)), "display-only timeline text leaked");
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
                new CompanionSettings(), null, new BatteryReading { Percent = -1 }, 0, false, MouseTransport.Bluetooth));
            Check(bluetooth.RootElement.GetProperty("Transport").GetString() == "Bluetooth",
                "Bluetooth input-only transport is retained without a snapshot");
        }
    }
}
