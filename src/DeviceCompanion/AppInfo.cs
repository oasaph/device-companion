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
        internal static readonly string Version;
        internal static readonly string Commit;
        internal static readonly string Runtime = System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;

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
