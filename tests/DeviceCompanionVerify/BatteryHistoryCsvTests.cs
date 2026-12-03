// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DeviceCompanion
{
    internal static class BatteryHistoryCsvTests
    {
        private static readonly DateTime From = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime Through = From.AddDays(1);
        private const string Model = "selected-model";

        internal static void Run()
        {
            TestCases.Run("history.csv.escaping-culture-utc", EscapingCultureUtc);
            TestCases.Run("history.csv.range-model-boundaries", RangeAndModel);
            TestCases.Run("history.csv.captured-snapshot", CapturedSnapshot);
        }

        private static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("History CSV: " + message);
        }

        private static string Export(BatteryHistorySnapshot snapshot, string model = Model)
        {
            using var writer = new StringWriter();
            writer.NewLine = "\r\n";
            BatteryHistoryCsv.Write(writer, snapshot, model, From, Through);
            return writer.ToString();
        }

        private static BatteryHistorySample Sample(DateTime at, string source, string model = Model) =>
            new BatteryHistorySample { ObservedAt = at, Percent = 37, Charging = true, Source = source, ModelId = model };

        private static BatteryChargeSession Session(DateTime first, DateTime last, DateTime? end, string reason, string model = Model) =>
            new BatteryChargeSession { FirstObservedAt = first, LastObservedAt = last, EndAt = end,
                StartAt = first, StartPercent = 25, EndPercent = 37, ObservedSeconds = 12.5,
                State = "Incomplete", Reason = reason, ModelId = model };

        private static void EscapingCultureUtc()
        {
            string text = "source, \"quoted\"\r\nsecond line\núltima linha";
            var snapshot = new BatteryHistorySnapshot();
            snapshot.Samples.Add(Sample(From, text));
            var session = Session(From.AddMinutes(-1), Through, null, text);
            session.StartAt = From.ToLocalTime();
            snapshot.Sessions.Add(session);
            snapshot.Gaps.Add(new BatteryHistoryGap { ObservedAt = Through, Reason = text });
            CultureInfo original = CultureInfo.CurrentCulture;
            CultureInfo originalUi = CultureInfo.CurrentUICulture;
            string csv;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pt-BR");
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("pt-BR");
                csv = Export(snapshot);
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
                Check(csv == Export(snapshot), "export depends on display culture");
            }
            finally
            {
                CultureInfo.CurrentCulture = original;
                CultureInfo.CurrentUICulture = originalUi;
            }
            List<string[]> rows = Parse(csv);
            Check(rows.Count == 4 && rows.All(row => row.Length == 15), "escaped text split records or columns");
            Check(rows[2][0] == "session" && rows[2][5] == "2026-11-01T12:00:00.0000000Z" && rows[2][8] == "" && rows[2][9] == "12.5" && rows[2][10] == "25" && rows[2][11] == "37" && rows[2][12] == "12" && rows[2][13] == "Incomplete" && rows[2][14] == text, "session UTC boundary, decimal, state or escaped reason changed");
            Check(rows[1][0] == "sample" && rows[1][1] == "2026-11-01T12:00:00.0000000Z" && rows[1][2] == "37" && rows[1][3] == "true" && rows[1][4] == text, "sample value or UTC/escaping lost");
            Check(String.Join(",", rows[0]) == "record_type,observed_at_utc,percent,charging,source,start_at_utc,first_observed_at_utc,last_observed_at_utc,end_at_utc,observed_seconds,start_percent,end_percent,change_percentage_points,state,reason", "CSV schema changed");
            Check(rows[3][0] == "gap" && rows[3][1] == "2026-11-02T12:00:00.0000000Z" && rows[3][14] == text, "gap escaping or timestamp lost");
            Check(csv.Contains("\"source, \"\"quoted\"\"\r\n", StringComparison.Ordinal), "embedded quotes are not doubled");
        }

        private static void RangeAndModel()
        {
            var snapshot = new BatteryHistorySnapshot();
            snapshot.Samples.AddRange(new[] {
                Sample(From.AddTicks(-1), "before"), Sample(From, "at-start"),
                Sample(Through, "at-end"), Sample(Through.AddTicks(1), "after"),
                Sample(From, "other-model", "other"), Sample(From, "wrong-case", "SELECTED-MODEL") });
            snapshot.Sessions.AddRange(new[] {
                Session(From.AddHours(-2), From.AddHours(-1), From.AddTicks(-1), "before"),
                Session(From.AddHours(-1), From, From, "ends-at-start"),
                Session(Through, Through.AddHours(1), null, "starts-at-end"),
                Session(From.AddHours(-1), From.AddMinutes(1), null, "open-overlap"),
                Session(Through.AddTicks(1), Through.AddHours(1), null, "after"),
                Session(From, Through, Through, "other-model", "other"),
                Session(From, Through, Through, "wrong-case", "SELECTED-MODEL") });
            snapshot.Sessions[3].StartAt = null;
            snapshot.Gaps.AddRange(new[] {
                new BatteryHistoryGap { ObservedAt = From.AddTicks(-1), Reason = "before" },
                new BatteryHistoryGap { ObservedAt = From, Reason = "global-start" },
                new BatteryHistoryGap { ObservedAt = Through, Reason = "global-end" },
                new BatteryHistoryGap { ObservedAt = Through.AddTicks(1), Reason = "after" } });
            List<string[]> rows = Parse(Export(snapshot));
            Check(rows.Where(row => row[0] == "sample").Select(row => row[4]).SequenceEqual(new[] { "at-start", "at-end" }), "sample range is not inclusive/exact-model");
            Check(rows.Where(row => row[0] == "session").Select(row => row[14]).SequenceEqual(new[] { "ends-at-start", "starts-at-end", "open-overlap" }), "overlapping sessions lost or unrelated sessions included");
            Check(rows.Single(row => row[0] == "session" && row[14] == "open-overlap")[5] == "", "unknown charging start was fabricated");
            Check(rows.Where(row => row[0] == "gap").Select(row => row[14]).SequenceEqual(new[] { "global-start", "global-end" }), "collection-wide gaps or range boundaries changed");
            Check(snapshot.Samples.Count == 6 && snapshot.Sessions.Count == 7 && snapshot.Gaps.Count == 4 && snapshot.Samples[0].Source == "before", "writer mutated its snapshot");
            Check(Parse(Export(snapshot, "absent")).Select(row => row[0]).SequenceEqual(new[] { "record_type", "gap", "gap" }), "model filtering removed global gaps or leaked records");
            Check(Parse(Export(new BatteryHistorySnapshot())).Count == 1, "empty export lost the schema header");
        }

        private static void CapturedSnapshot()
        {
            string directory = Path.Combine(Path.GetTempPath(), "device-companion-csv-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            DateTime now = From;
            try
            {
                using var store = new BatteryHistoryStore(directory, () => now);
                store.Observe(new BatteryReading { ModelId = Model, ObservedAt = now, Percent = 25, Charging = true });
                BatteryHistorySnapshot captured = store.Snapshot();
                string before = Export(captured);
                now = From.AddSeconds(60);
                store.Observe(new BatteryReading { ModelId = Model, ObservedAt = now, Percent = 27, Charging = true });
                now = now.AddSeconds(60);
                store.Observe(new BatteryReading { ModelId = "other", ObservedAt = now, Percent = 91 });
                Check(Export(captured) == before, "incoming samples/session mutation changed an export captured before the picker");
                Check(Export(store.Snapshot()) != before, "fixture did not exercise a changed live history");
                store.Clear();
                Check(Export(captured) == before && Parse(Export(store.Snapshot())).Count == 1, "clearing live history changed an already captured export");
            }
            finally { Directory.Delete(directory, true); }
        }

        // Read as a CSV consumer, including embedded CR/LF, rather than counting lines.
        private static List<string[]> Parse(string csv)
        {
            var rows = new List<string[]>();
            var cells = new List<string>();
            var cell = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < csv.Length; i++)
            {
                char c = csv[i];
                if (c == '"')
                {
                    if (quoted && i + 1 < csv.Length && csv[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = !quoted;
                }
                else if (!quoted && (c == ',' || c == '\r' || c == '\n'))
                {
                    cells.Add(cell.ToString()); cell.Clear();
                    if (c != ',')
                    {
                        if (c == '\r' && i + 1 < csv.Length && csv[i + 1] == '\n') i++;
                        rows.Add(cells.ToArray()); cells.Clear();
                    }
                }
                else cell.Append(c);
            }
            Check(!quoted && cell.Length == 0 && cells.Count == 0, "incomplete quoted record");
            return rows;
        }
    }
}
