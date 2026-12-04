// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using static DeviceCompanion.ViewTestSupport;

namespace DeviceCompanion
{
    internal static class DiagnosticsViewTests
    {
        internal static void Run()
        {
            ObservationLifecycleTests.EnsureHeadless();
            TestCases.Run("diagnostics-view.timeline-pause-retry", Timeline);
            TestCases.Run("diagnostics-view.filter-and-last-failure", FilteredPage);
            TestCases.Run("diagnostics-view.preview-redaction-frozen-export", Preview);
            TestCases.Run("diagnostics-view.preview-cancel-save-errors", Errors);
            TestCases.Run("diagnostics-view.report-issue-flow", ReportFlow);
            TestCases.Run("diagnostics-view.report-prefill-budget", PrefillBudget);
        }
        private static void Timeline()
        {
            var state = new DiagnosticsState();
            state.Write(DiagnosticLevel.Info, "lifecycle", "window-shown", "shown", "Started display");
            var pending = new TaskCompletionSource();
            Func<Task> retry = () => pending.Task;
            using var view = new DiagnosticsView(state, () => "{}", () => retry());
            var window = new Window { Content = view };
            try
            {
                window.Show(); Drain();
                var output = Field<TextBox>(view, "output");
                Check(output.IsReadOnly && Field<TextBlock>(view, "lastFailure").Text == L.Get("Views.Diagnostics.NoProblems"), "page shows no failure for an info-only session");
                Check(!output.Text.Contains("Started display"), "info rows are shown on the page");
                Click(view, "Views.Diagnostics.Pause");
                state.ReadSucceeded(); state.Stage(); state.Battery(true); state.NoteUnavailable();
                state.SetConnection(PointerConnectionState.PointerOffline);
                state.Write(DiagnosticLevel.Warning, "history", "save", "safe", "new display event");
                Click(view, "Views.Diagnostics.Retry");
                Check(!Field<Button>(view, "reconnect").IsEnabled && Field<TextBlock>(view, "feedback").Text == L.Get("Views.Diagnostics.Reading"), "retry not marked busy");
                pending.SetResult(); Drain();
                Check(Field<Button>(view, "reconnect").IsEnabled && Field<TextBlock>(view, "feedback").Text == L.Get("Views.Diagnostics.ReadFinished"), "retry completion not restored");
                Check(!output.Text.Contains("new display event") && Field<TextBlock>(view, "fullReads").Text == "0", "paused timeline refreshed on retry");
                Click(view, "Views.Diagnostics.Resume");
                Check(output.Text.Contains("new display event") && Field<TextBlock>(view, "fullReads").Text == "1" &&
                    Field<TextBlock>(view, "dpiEvents").Text == "1" && Field<TextBlock>(view, "batteryEvents").Text == "1" &&
                    Field<TextBlock>(view, "unavailableEvents").Text == "1", "resume did not update timeline and all counters");
                Check(Field<TextBlock>(view, "summary").Text == DiagnosticsState.ConnectionLabel("PointerOffline"), "connection summary stale");
                retry = () => Task.FromException(new IOException("retry-test-error"));
                Click(view, "Views.Diagnostics.Retry");
                Check(Field<Button>(view, "reconnect").IsEnabled && Field<TextBlock>(view, "feedback").Text.Contains("retry-test-error"), "failed retry did not restore control/show error");
                pending = new TaskCompletionSource(); retry = () => pending.Task;
                Click(view, "Views.Diagnostics.Retry"); view.Dispose(); pending.SetResult(); Drain();
                Check(!Field<Button>(view, "reconnect").IsEnabled, "late retry re-enabled disposed view");
            }
            finally { window.Close(); }
        }
        private static void FilteredPage()
        {
            var state = new DiagnosticsState();
            state.Write(DiagnosticLevel.Info, "startup", "summary", "startup detail", "Startup summary row");
            state.Write(DiagnosticLevel.Info, "lifecycle", "window-shown", "shown", "Ordinary info row");
            using var view = new DiagnosticsView(state, () => "{}", () => Task.CompletedTask);
            var window = new Window { Content = view };
            try
            {
                window.Show(); Drain();
                var output = Field<TextBox>(view, "output");
                Check(output.Text.Contains("Startup summary row") && !output.Text.Contains("Ordinary info row"), "page filter hides the startup row or shows info rows");
                Check(Field<TextBlock>(view, "filterNote").Text == L.Get("Views.Diagnostics.VisibleFilter", "2"), "visible-filter note does not state the exported total");
                Check(Field<TextBlock>(view, "lastFailure").Text == L.Get("Views.Diagnostics.NoProblems"), "healthy session reports a failure");
                Click(view, "Views.Diagnostics.Pause");
                state.Write(DiagnosticLevel.Warning, "history", "save", "history detail", "History warning row");
                state.Write(DiagnosticLevel.Error, "monitor", "unavailable", "device detail", "Device unavailable row");
                Click(view, "Views.Diagnostics.Resume");
                Check(output.Text.Contains("History warning row") && output.Text.Contains("Device unavailable row") && !output.Text.Contains("Ordinary info row"),
                    "warnings and errors are not the page filter");
                Check(Field<TextBlock>(view, "warnings").Text == "1" && Field<TextBlock>(view, "errors").Text == "1", "level counter cards stale");
                Check(Field<TextBlock>(view, "lastFailure").Text.Contains("Device unavailable row"), "last-failure line does not name the newest failure");
            }
            finally { window.Close(); }
        }
        private static void PrefillBudget()
        {
            var dialogs = new Dialogs();
            var state = new DiagnosticsState();
            string row = new string('x', 180);
            for (int i = 0; i < 400; i++)
                state.Write(DiagnosticLevel.Info, "test", "event", "detail", row + i.ToString(CultureInfo.InvariantCulture));
            using var view = new DiagnosticsView(state, () => "{}", () => Task.CompletedTask, dialogs, _ => Task.CompletedTask,
                () => IssuePrefill.Create(PointerTransport.Bluetooth));
            var window = new Window { Content = view };
            try
            {
                window.Show();
                Click(view, "Views.Diagnostics.Report");
                string body = dialogs.Messages.Single().Body;
                string uri = body.Substring(body.IndexOf("https://", StringComparison.Ordinal));
                Check(uri.Length <= 6300, "prefill exceeded the issue-form URL budget");
                IssuePrefill expected = IssuePrefill.Create(PointerTransport.Bluetooth);
                Check(uri.Contains("&version=" + Uri.EscapeDataString(expected.Version), StringComparison.Ordinal),
                    "version prefill lost its budget to the timeline");
                string timeline = Uri.UnescapeDataString(uri.Substring(uri.IndexOf("&timeline=", StringComparison.Ordinal) + "&timeline=".Length));
                Check(timeline.StartsWith(expected.Facts() + "\n\n" + L.Get("Views.Diagnostics.ClipboardNotice"), StringComparison.Ordinal),
                    "facts or the clipboard notice were trimmed away");
                Check(timeline.Contains(L.Get("Views.Diagnostics.TimelineTrimmed"), StringComparison.Ordinal), "oversized timeline was not trimmed");
                Check(timeline.Contains(row + "399", StringComparison.Ordinal), "newest event was dropped by the trim");
                Check(timeline.Length < state.Display().Length, "trimming did not shorten the timeline");
            }
            finally { window.Close(); }
        }
        private static void Preview()
        {
            string root = TempDirectory();
            var state = new DiagnosticsState();
            var settings = new CompanionSettings();
            settings.Profiles.Add(new AppProfile { Executable = "secret-profile.exe" });
            var snapshot = new PointerSnapshot { Firmware = "secret-firmware", DevicePath = "secret-path", PhysicalId = "secret-parent", Dpi = new[] { 800, 1200 }, Transport = PointerTransport.UsbCable };
            state.Write(DiagnosticLevel.Info, "profile", "changed", "Profile configuration changed", "secret-localized-display");
            state.Stage();
            var dialogs = new Dialogs();
            string exported = null;
            Func<string> export = () => exported = state.CreateSupportJson(settings, snapshot, new BatteryReading { Percent = 73 }, 1, true);
            using var view = new DiagnosticsView(state, export, () => Task.CompletedTask, dialogs);
            var window = new Window { Content = view };
            try
            {
                window.Show();
                Click(view, "Views.Diagnostics.Preview");
                Check(dialogs.Preview != null && dialogs.Preview.IsVisible, "preview not shown before save");
                var preview = dialogs.Preview;
                string json = preview.GetLogicalDescendants().OfType<TextBox>().Single().Text;
                Check(!json.Contains("secret-"), "preview leaked private fields/display text");
                Check(!json.Contains("secret-localized-display"), "preview leaked display text");
                using (var parsed = JsonDocument.Parse(json))
                    Check(parsed.RootElement.GetProperty("DpiEvents").GetInt32() == 1 && parsed.RootElement.GetProperty("BatteryPercent").GetInt32() == 73, "preview omitted live measurements");
                string path = Path.Combine(root, "support.json");
                File.WriteAllText(path, new string('x', 20000));
                var file = new StorageFile(path);
                var pending = new TaskCompletionSource<IViewFile>();
                dialogs.SaveFile = () => pending.Task;
                var save = Button(preview, "Views.Diagnostics.Save");
                Click(preview, "Views.Diagnostics.Save");
                Check(!save.IsEnabled, "save button should prevent concurrent saves");
                state.Stage(); snapshot.Dpi[0] = 9999;
                pending.SetResult(file);
                Until(() => !preview.IsVisible);
                Check(File.ReadAllText(path) == json && file.Disposed && save.IsEnabled, "saved report differs from reviewed report or leaked file handle");
                Check(dialogs.SaveOptions.DefaultExtension == "json" && dialogs.SaveOptions.FileTypeChoices.Single().Patterns.Single() == "*.json", "support picker filters wrong");
            }
            finally { dialogs.Preview?.Close(); window.Close(); Directory.Delete(root, true); }
        }
        private static void Errors()
        {
            string root = TempDirectory();
            var dialogs = new Dialogs();
            bool failExport = false;
            using var view = new DiagnosticsView(new DiagnosticsState(), () => failExport ? throw new IOException("preview-test-error") : "{\"Schema\":2}", () => Task.CompletedTask, dialogs);
            var window = new Window { Content = view };
            try
            {
                window.Show();
                Click(view, "Views.Diagnostics.Preview");
                var preview = dialogs.Preview;
                Click(preview, "Views.Diagnostics.Save");
                Check(preview.IsVisible && Button(preview, "Views.Diagnostics.Save").IsEnabled && dialogs.Messages.Count == 0, "save-picker cancel dismissed preview or claimed success");
                string path = Path.Combine(root, "denied.json");
                var file = new StorageFile(path) { WriteError = new UnauthorizedAccessException("save-test-error") };
                dialogs.SaveFile = () => Task.FromResult<IViewFile>(file);
                Click(preview, "Views.Diagnostics.Save");
                Check(dialogs.Messages.Last().Title == L.Get("Views.Diagnostics.SaveErrorTitle") && dialogs.Messages.Last().Body.Contains("save-test-error"), "save failure not shown");
                Check(preview.IsVisible && Button(preview, "Views.Diagnostics.Save").IsEnabled && file.Disposed && !File.Exists(path), "save failure left inaccessible preview or partial file");
                Click(preview, "Views.Diagnostics.Cancel"); Drain();
                Check(!preview.IsVisible && Directory.GetFiles(root).Length == 0, "preview cancel wrote a report");
                failExport = true;
                Click(view, "Views.Diagnostics.Preview");
                Check(dialogs.Messages.Last().Title == L.Get("Views.Diagnostics.PreviewErrorTitle") && dialogs.Messages.Last().Body.Contains("preview-test-error"), "report generation error not presented");
            }
            finally { dialogs.Preview?.Close(); window.Close(); Directory.Delete(root, true); }
        }
        private static void ReportFlow()
        {
            string root = TempDirectory();
            var dialogs = new Dialogs();
            var state = new DiagnosticsState();
            state.Write(DiagnosticLevel.Info, "lifecycle", "window-shown", "shown", "Started display");
            state.Write(DiagnosticLevel.Warning, "history", "save", "history detail", "History warning display");
            string copied = null;
            int copies = 0;
            using var view = new DiagnosticsView(state, () => "{\"Schema\":2,\"Timeline\":[]}", () => Task.CompletedTask, dialogs,
                json => { copies++; copied = json; return Task.CompletedTask; },
                () => IssuePrefill.Create(PointerTransport.WirelessReceiver));
            var window = new Window { Content = view };
            try
            {
                window.Show();
                Click(view, "Views.Diagnostics.Report");
                string opened = dialogs.Messages.Count == 1 ? dialogs.Messages[0].Body : string.Empty;
                Check(dialogs.Messages.Count == 1 && dialogs.Messages[0].Title == L.Get("Shell.LinkFailedTitle")
                    && opened.Contains(AppInfo.NewIssueUrl), "report action did not target the issue form");
                Check(copies == 1 && copied == "{\"Schema\":2,\"Timeline\":[]}", "report did not copy the complete exported JSON");
                string marker = "&timeline=";
                int start = opened.IndexOf(marker, StringComparison.Ordinal);
                string timeline = start < 0 ? string.Empty : Uri.UnescapeDataString(opened.Substring(start + marker.Length));
                IssuePrefill expected = IssuePrefill.Create(PointerTransport.WirelessReceiver);
                string hostPlatform = OperatingSystem.IsWindows() ? IssuePrefill.Windows
                    : OperatingSystem.IsLinux() ? IssuePrefill.Linux : "";
                Check(!string.IsNullOrEmpty(expected.Version) && expected.Platform == hostPlatform && expected.Connection == IssuePrefill.WirelessReceiver,
                    "prefill values are incomplete for the required form fields");
                Check(timeline.StartsWith(expected.Facts() + "\n\n" + L.Get("Views.Diagnostics.ClipboardNotice"), StringComparison.Ordinal),
                    "dropdown facts or clipboard notice missing from the prefilled form");
                Check(timeline.Contains("Started display", StringComparison.Ordinal) && timeline.Contains("History warning display", StringComparison.Ordinal),
                    "prefill did not carry every level");
                string uri = opened.Substring(opened.IndexOf("https://", StringComparison.Ordinal));
                Check(uri.Contains("&version=" + Uri.EscapeDataString(expected.Version), StringComparison.Ordinal),
                    "the version input is not prefilled from the session");
                Check(!uri.Contains("&platform=", StringComparison.Ordinal) && !uri.Contains("&connection=", StringComparison.Ordinal),
                    "dropdown parameters have no effect in GitHub forms and must not be sent");
                dialogs.Confirmation = () => Task.FromResult(true);
                Click(view, "Views.Diagnostics.Preview");
                var preview = dialogs.Preview;
                string path = Path.Combine(root, "support.json");
                dialogs.SaveFile = () => Task.FromResult<IViewFile>(new StorageFile(path));
                Click(preview, "Views.Diagnostics.Save");
                Until(() => dialogs.Confirmations == 1 && dialogs.Messages.Count == 2);
                Check(dialogs.Messages[1].Title == L.Get("Shell.LinkFailedTitle")
                    && dialogs.Messages[1].Body.Contains(AppInfo.NewIssueUrl), "saved report did not offer the issue form");
                Check(dialogs.Messages[1].Body.Contains("&version=" + Uri.EscapeDataString(expected.Version), StringComparison.Ordinal) &&
                    !dialogs.Messages[1].Body.Contains("&timeline=", StringComparison.Ordinal),
                    "saved-report path prefill is wrong: version lost or timeline duplicated");
            }
            finally { dialogs.Preview?.Close(); window.Close(); Directory.Delete(root, true); }

            // The real default delegate must degrade to the preview notice, never throw out of Report.
            var defaultDialogs = new Dialogs();
            using var fallback = new DiagnosticsView(new DiagnosticsState(), () => "{}", () => Task.CompletedTask, defaultDialogs);
            var third = new Window { Content = fallback };
            try
            {
                third.Show();
                Click(fallback, "Views.Diagnostics.Report");
                string body = defaultDialogs.Messages.Count == 1 ? defaultDialogs.Messages[0].Body : string.Empty;
                int offset = body.IndexOf("&timeline=", StringComparison.Ordinal);
                Check(offset >= 0 && (Uri.UnescapeDataString(body.Substring(offset + "&timeline=".Length)).StartsWith(L.Get("Views.Diagnostics.ClipboardNotice"), StringComparison.Ordinal) ||
                    Uri.UnescapeDataString(body.Substring(offset + "&timeline=".Length)).StartsWith(L.Get("Views.Diagnostics.ClipboardFailedNotice"), StringComparison.Ordinal)),
                    "default clipboard path did not open the form with one of the notices");
            }
            finally { third.Close(); }

            var failingDialogs = new Dialogs();
            using var unavailable = new DiagnosticsView(new DiagnosticsState(), () => "{}", () => Task.CompletedTask, failingDialogs,
                _ => Task.FromException(new InvalidOperationException("clipboard-test-error")));
            var second = new Window { Content = unavailable };
            try
            {
                second.Show();
                Click(unavailable, "Views.Diagnostics.Report");
                string opened = failingDialogs.Messages.Count == 1 ? failingDialogs.Messages[0].Body : string.Empty;
                int start = opened.IndexOf("&timeline=", StringComparison.Ordinal);
                Check(start >= 0 && Uri.UnescapeDataString(opened.Substring(start + "&timeline=".Length)).StartsWith(L.Get("Views.Diagnostics.ClipboardFailedNotice"), StringComparison.Ordinal),
                    "unavailable clipboard did not fall back to the preview notice");
            }
            finally { second.Close(); }
        }
    }
}
