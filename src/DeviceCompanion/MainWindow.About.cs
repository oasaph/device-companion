// SPDX-License-Identifier: AGPL-3.0-only
using Avalonia.Automation;
using Avalonia.Controls;

namespace DeviceCompanion
{
    public sealed partial class MainWindow
    {
        private Control About()
        {
            string build = (AppInfo.Commit.Length == 0 ? L.Get("Shell.AboutBuildSource") : AppInfo.Commit)
                + (string.IsNullOrEmpty(AppInfo.Runtime) ? string.Empty : " · " + AppInfo.Runtime);
            var version = Ui.Text(L.Get("Shell.AboutVersion", AppInfo.Version));
            AutomationProperties.SetAutomationId(version, "about-version");
            var buildText = Ui.Text(L.Get("Shell.AboutBuild", build));
            AutomationProperties.SetAutomationId(buildText, "about-build");
            var issues = Ui.Button(L.Get("Shell.AboutProject"), () => { _ = ExternalLinks.Open(this, dialogs, AppInfo.NewIssueUrl); });
            AutomationProperties.SetAutomationId(issues, "about-issues");
            var email = Ui.Button(L.Get("Shell.AboutEmail"), () => { _ = ExternalLinks.Open(this, dialogs, "mailto:" + AppInfo.ContactEmail); });
            AutomationProperties.SetAutomationId(email, "about-email");
            return Page(L.Get("Shell.About"), null,
                Ui.Card(Ui.Stack(Ui.Text(AppIdentity.Name, 18), version, buildText)),
                Ui.Card(Ui.Stack(Ui.Text(L.Get("Shell.AboutContact"), 18), Ui.Text(L.Get("Shell.AboutContactBody")),
                    Ui.Text(AppInfo.IssuesUrl, 13, Ui.Muted), issues,
                    Ui.Text(AppInfo.ContactEmail, 13, Ui.Muted), email)));
        }
    }
}
