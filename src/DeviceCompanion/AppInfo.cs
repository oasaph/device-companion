// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Reflection;

namespace DeviceCompanion
{
    // Assembly/runtime identity and the external addresses the shell exposes.
    internal static class AppInfo
    {
        internal const string IssuesUrl = "https://github.com/oasaph/device-companion/issues";
        internal const string NewIssueUrl = "https://github.com/oasaph/device-companion/issues/new?template=bug_report.yml";
        internal const string ContactEmail = "contato@asaph.dev.br";
        // The form's `timeline` textarea; keep the URL well inside GitHub's request limits.
        internal const int TimelineUrlLimit = 6000;
        internal static readonly string Version;
        internal static readonly string Commit;
        internal static readonly string Runtime = System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;

        // Field ids from .github/ISSUE_TEMPLATE/bug_report.yml are the query parameter names.
        internal static string IssueUrl(string timeline)
        {
            if (string.IsNullOrEmpty(timeline)) return NewIssueUrl;
            string encoded = Uri.EscapeDataString(timeline);
            if (encoded.Length > TimelineUrlLimit)
            {
                string note = L.Get("Views.Diagnostics.TimelineTrimmed") + "\n\n";
                int low = 0, high = timeline.Length;
                while (low < high)
                {
                    int mid = (low + high + 1) / 2;
                    if (Uri.EscapeDataString(note + timeline.Substring(timeline.Length - mid)).Length <= TimelineUrlLimit) low = mid;
                    else high = mid - 1;
                }
                encoded = Uri.EscapeDataString(note + timeline.Substring(timeline.Length - low));
            }
            return NewIssueUrl + "&timeline=" + encoded;
        }

        static AppInfo()
        {
            var assembly = typeof(AppInfo).Assembly;
            string text = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? assembly.GetName().Version?.ToString() ?? "0.0.0";
            int plus = text.IndexOf('+');
            Version = plus < 0 ? text : text.Substring(0, plus);
            Commit = plus < 0 ? string.Empty : text.Substring(plus + 1, Math.Min(7, text.Length - plus - 1));
        }
    }
}
