// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;

namespace DeviceCompanion
{
    // Values the issue form marks required that the app already knows. The form
    // accepts `input` prefill by query parameter but ignores dropdowns (checked
    // against the live template), so platform and connection head the timeline
    // instead of being sent as parameters GitHub would discard.
    internal sealed class IssuePrefill
    {
        internal const string Windows = "Windows x64";
        internal const string Linux = "Linux x64";
        internal const string UsbCable = "USB cable";
        internal const string WirelessReceiver = "Wireless receiver";
        internal const string Bluetooth = "Bluetooth (input observation only)";
        internal const string NoDevice = "No device connected";

        internal string Version { get; private set; } = "";
        internal string Platform { get; private set; } = "";
        internal string Connection { get; private set; } = "";
        internal string Device { get; private set; } = "";

        internal static IssuePrefill Create(PointerTransport transport, string device = null) => new IssuePrefill
        {
            Version = String.Join(" · ", NonEmpty(AppInfo.Version, AppInfo.Commit, AppInfo.Runtime)),
            Platform = PlatformName(),
            Connection = transport switch
            {
                PointerTransport.UsbCable => UsbCable,
                PointerTransport.WirelessReceiver => WirelessReceiver,
                PointerTransport.Bluetooth => Bluetooth,
                _ => NoDevice
            },
            Device = String.IsNullOrEmpty(device) ? NoDevice : device
        };

        // Parameter ids match .github/ISSUE_TEMPLATE/bug_report.yml field ids; only the
        // `input` field is honoured by GitHub's form prefill.
        internal string Parameters() =>
            String.IsNullOrEmpty(Version) ? String.Empty
                : "&version=" + Uri.EscapeDataString(Version) + (String.IsNullOrEmpty(Device) ? String.Empty : "&device=" + Uri.EscapeDataString(Device));

        // Shown at the head of the prefilled timeline so the reporter can pick the values.
        internal string Facts()
        {
            var parts = new List<string>(3);
            if (!String.IsNullOrEmpty(Platform)) parts.Add("Platform: " + Platform);
            if (!String.IsNullOrEmpty(Connection)) parts.Add("Connection: " + Connection);
            if (!String.IsNullOrEmpty(Device)) parts.Add("Device: " + Device);
            return String.Join(" · ", parts);
        }

        private static IEnumerable<string> NonEmpty(params string[] values)
        {
            foreach (string value in values)
                if (!String.IsNullOrEmpty(value)) yield return value;
        }

        private static string PlatformName()
        {
            if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return "";
            if (OperatingSystem.IsWindows()) return Windows;
            return OperatingSystem.IsLinux() ? Linux : "";
        }
    }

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
        internal static readonly string Runtime = RuntimeInformation.RuntimeIdentifier;

        // Field ids from .github/ISSUE_TEMPLATE/bug_report.yml are the query parameter names.
        // The prefill parameters are paid for out of the same timeline budget, and the
        // prefix survives truncation: only the timeline tail is dropped.
        internal static string IssueUrl(IssuePrefill prefill, string prefix, string timeline)
        {
            string fields = prefill == null ? string.Empty : prefill.Parameters();
            if (String.IsNullOrEmpty(timeline)) return NewIssueUrl + fields;
            string facts = prefill == null ? string.Empty : prefill.Facts();
            string headText = String.IsNullOrEmpty(facts) ? prefix
                : String.IsNullOrEmpty(prefix) ? facts : facts + "\n\n" + prefix;
            string head = String.IsNullOrEmpty(headText) ? String.Empty : headText + "\n\n";
            int budget = TimelineUrlLimit - Uri.EscapeDataString(fields).Length;
            if (budget < 0) budget = 0;
            if (Uri.EscapeDataString(head + timeline).Length > budget)
            {
                string note = L.Get("Views.Diagnostics.TimelineTrimmed") + "\n";
                int low = 0, high = timeline.Length;
                while (low < high)
                {
                    int mid = (low + high + 1) / 2;
                    if (Uri.EscapeDataString(head + note + timeline.Substring(timeline.Length - mid)).Length <= budget) low = mid;
                    else high = mid - 1;
                }
                timeline = note + timeline.Substring(timeline.Length - low);
            }
            return NewIssueUrl + fields + "&timeline=" + Uri.EscapeDataString(head + timeline);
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
