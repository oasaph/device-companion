// SPDX-License-Identifier: AGPL-3.0-only
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace DeviceCompanion
{
    public sealed partial class MainWindow
    {
        private static Control LinkRow(string address, Control action)
        {
            var text = Ui.Text(address, 13, Ui.Muted);
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(0, 0, 12, 8);
            var row = new WrapPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(text);
            row.Children.Add(action);
            return row;
        }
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
            Ui.Primary(issues);
            return Page(
                Ui.Card(Ui.Stack(Ui.Text(AppIdentity.Name, 22), version, buildText)),
                Ui.Card(Ui.Stack(Ui.CardHeader(L.Get("Shell.AboutContact")), Ui.Text(L.Get("Shell.AboutContactBody"), 14, Ui.Muted),
                    LinkRow(AppInfo.IssuesUrl, issues), LinkRow(AppInfo.ContactEmail, email))));
        }
    }
}
