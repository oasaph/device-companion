// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Globalization;
using System.IO;

namespace DeviceCompanion
{
    // Takes the caller's captured snapshot and range; no clock, UI or storage access.
    internal static class BatteryHistoryCsv
    {
        internal static bool InRange(DateTime at, DateTime cutoff, DateTime through) => at >= cutoff && at <= through;
        internal static bool SessionInRange(BatteryChargeSession session, DateTime cutoff, DateTime through) =>
            (session.EndAt ?? session.LastObservedAt) >= cutoff && session.FirstObservedAt <= through;

        internal static void Write(TextWriter writer, BatteryHistorySnapshot snapshot, string modelId, DateTime cutoff, DateTime through)
        {
            WriteRow(writer, "record_type", "observed_at_utc", "percent", "charging", "source", "start_at_utc", "first_observed_at_utc", "last_observed_at_utc", "end_at_utc", "observed_seconds", "start_percent", "end_percent", "change_percentage_points", "state", "reason");
            foreach (BatteryHistorySample sample in snapshot.Samples)
                if (String.Equals(sample.ModelId, modelId, StringComparison.Ordinal) && InRange(sample.ObservedAt, cutoff, through))
                    WriteRow(writer, "sample", Iso(sample.ObservedAt), Number(sample.Percent), sample.Charging ? "true" : "false", sample.Source, "", "", "", "", "", "", "", "", "", "");
            foreach (BatteryChargeSession session in snapshot.Sessions)
                if (String.Equals(session.ModelId, modelId, StringComparison.Ordinal) && SessionInRange(session, cutoff, through))
                    WriteRow(writer, "session", "", "", "", "", session.StartAt.HasValue ? Iso(session.StartAt.Value) : "", Iso(session.FirstObservedAt), Iso(session.LastObservedAt), session.EndAt.HasValue ? Iso(session.EndAt.Value) : "", session.ObservedSeconds.ToString("R", CultureInfo.InvariantCulture), Number(session.StartPercent), Number(session.EndPercent), Number(session.PercentagePoints), session.State, session.Reason);
            foreach (BatteryHistoryGap gap in snapshot.Gaps)
                if (InRange(gap.ObservedAt, cutoff, through))
                    WriteRow(writer, "gap", Iso(gap.ObservedAt), "", "", "", "", "", "", "", "", "", "", "", "", gap.Reason);
        }

        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
        private static string Iso(DateTime value) => value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
        private static void WriteRow(TextWriter writer, params string[] cells)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (i != 0) writer.Write(',');
                writer.Write('"');
                writer.Write(cells[i].Replace("\"", "\"\""));
                writer.Write('"');
            }
            writer.WriteLine();
        }
    }
}
