// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using static DeviceCompanion.ViewTestSupport;

namespace DeviceCompanion
{
    internal static class BatteryHistoryViewTests
    {
        internal static void Run()
        {
            ObservationLifecycleTests.EnsureHeadless();
            TestCases.Run("history-view.filters-model-pause-sessions", FiltersAndSessions);
            TestCases.Run("history-view.export-frozen-range-errors", Export);
            TestCases.Run("history-view.clear-confirmation-persistence", Clear);
            TestCases.Run("history-view.localized-session-reasons", SessionReasons);
            TestCases.Run("history-view.storage-errors-visible", StorageErrors);
            TestCases.Run("history-view.exact-reading-inspection", Chart);
        }
        private static void Observe(BatteryHistoryStore store, DateTime at, int percent, bool charging = false, string model = null) =>
            store.Observe(new BatteryReading { ObservedAt = at, Percent = percent, Charging = charging, ModelId = model ?? DeviceConfigCatalog.If603.Id });
        internal static void CaptureVisualEvidence()
        {
            string output = Environment.GetEnvironmentVariable("DEVICE_CHART_SCREENSHOTS");
            if (String.IsNullOrEmpty(output)) return;
            Directory.CreateDirectory(output);
            string language = L.Language;
            string root = TempDirectory();
            DateTime now = DateTime.UtcNow.AddMinutes(-1);
            using var store = new BatteryHistoryStore(root, () => now);
            try
            {
                for (int minute = 0; minute <= 480; minute++)
                {
                    if (minute > 190 && minute < 260) continue;
                    if (minute == 260) store.MarkGap("Observation interrupted");
                    bool charging = minute >= 120 && minute <= 180;
                    int percent = minute < 120 ? 80 - minute / 6 : minute <= 180 ? 60 + (minute - 120) / 2 : 90 - (minute - 180) / 15;
                    Observe(store, now.AddMinutes(minute - 480), percent, charging);
                }
                foreach (string locale in new[] { "en", "pt-BR" })
                foreach (int width in new[] { 1000, 360 })
                {
                    L.Configure(locale);
                    using var view = new BatteryHistoryView(store) { Background = Ui.Background };
                    var window = new Window { Content = view, Width = width, Height = 1100 };
                    Ui.Style(window);
                    try
                    {
                        window.Show(); window.UpdateLayout(); Drain();
                        using var image = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(width, 1100), new Vector(96, 96));
                        image.Render(view);
                        using var stream = File.Create(Path.Combine(output, $"history-{locale}-{width}.png"));
                        image.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                    }
                    finally { window.Close(); }
                }
            }
            finally { L.Configure(language); store.Dispose(); Directory.Delete(root, true); }
        }
        private static void FiltersAndSessions()
        {
            string root = TempDirectory();
            DateTime now = DateTime.UtcNow.AddMinutes(-10);
            using var store = new BatteryHistoryStore(root, () => now);
            try
            {
                Observe(store, now.AddDays(-20), 10, true);
                Observe(store, now.AddDays(-3), 30, true);
                Observe(store, now.AddMinutes(-2), 50, true);
                Observe(store, now.AddMinutes(-1), 60, false);
                using var view = new BatteryHistoryView(store);
                var window = new Window { Content = view, Width = 900, Height = 800 };
                try
                {
                    window.Show(); Drain();
                    var sessions = Field<ListBox>(view, "sessions");
                    Check(sessions.Items.Count == 1 && sessions.IsVisible, "day should show only recent charging session");
                    var row = sessions.ItemTemplate.Build(sessions.Items[0]);
                    string[] text = row.GetLogicalDescendants().OfType<TextBlock>().Select(block => block.Text).ToArray();
                    Check(text.Contains(L.Get("Views.History.LevelChange", 50, 60)), "session row omits observed level change");
                    Check(text.Any(value => value.Contains(L.Get("Views.History.State.Incomplete"))), "unknown charge start must remain incomplete");
                    var range = Field<ComboBox>(view, "range");
                    range.SelectedIndex = 1;
                    Check(sessions.Items.Count == 2, "week filter should include three-day session");
                    range.SelectedIndex = 2;
                    Check(sessions.Items.Count == 3, "month filter should include twenty-day session");
                    var pause = Field<CheckBox>(view, "pause");
                    pause.IsChecked = true;
                    string frozen = Field<TextBlock>(view, "chartSummary").Text;
                    Observe(store, now, 70, false);
                    Check(Field<TextBlock>(view, "chartSummary").Text == frozen, "paused history changed");
                    pause.IsChecked = false;
                    Check(Field<TextBlock>(view, "chartSummary").Text != frozen, "resume did not show latest reading");
                    pause.IsChecked = true;
                    Observe(store, now.AddSeconds(1), 88, true, "other-model");
                    view.SetModel("other-model");
                    Check(sessions.Items.Count == 1 && ((BatteryChargeSession)sessions.Items[0]).ModelId == "other-model", "model switch leaked previous model sessions");
                    Check(Field<TextBlock>(view, "modelLabel").Text == L.Get("Views.History.Model", "other-model"), "unknown model label not preserved");
                    view.SetModel("absent-model");
                    Check(!sessions.IsVisible && Field<TextBlock>(view, "emptySessions").IsVisible, "empty model did not clear sessions");
                    Check(Field<TextBlock>(view, "chartSummary").Text == L.Get("Views.History.NoReadings"), "empty model retained readings");
                    view.Dispose(); view.SetModel(DeviceConfigCatalog.If603.Id);
                    Check(Field<TextBlock>(view, "chartSummary").Text == L.Get("Views.History.NoReadings"), "disposed view accepted model change");
                }
                finally { window.Close(); }
            }
            finally { store.Dispose(); Directory.Delete(root, true); }
        }
        private static void Export()
        {
            string root = TempDirectory();
            DateTime now = DateTime.UtcNow.AddMinutes(-1);
            using var store = new BatteryHistoryStore(root, () => now);
            var dialogs = new Dialogs();
            using var view = new BatteryHistoryView(store, DeviceConfigCatalog.If603.Id, dialogs);
            var window = new Window { Content = view };
            try
            {
                Observe(store, now.AddDays(-2), 12);
                Observe(store, now, 37);
                window.Show();
                var pending = new TaskCompletionSource<IViewFile>();
                dialogs.SaveFile = () => pending.Task;
                Click(view, "Views.History.Export");
                Observe(store, now.AddSeconds(1), 99);
                view.SetModel("other-model");
                Field<ComboBox>(view, "range").SelectedIndex = 2;
                string path = Path.Combine(root, "export.csv");
                File.WriteAllText(path, new string('x', 20000));
                var file = new StorageFile(path);
                pending.SetResult(file);
                Until(() => dialogs.Messages.Count == 1);
                string csv = File.ReadAllText(path);
                Check(csv.Contains("\"37\"") && !csv.Contains("\"99\"") && !csv.Contains("\"12\""), "export did not freeze model/range/snapshot before picker");
                Check(!csv.EndsWith("xxxx", StringComparison.Ordinal) && file.Disposed, "export did not truncate/close picked file");
                Check(dialogs.SaveOptions.DefaultExtension == "csv" && dialogs.SaveOptions.ShowOverwritePrompt == true, "CSV picker contract changed");
                Check(dialogs.Messages[0].Title == L.Get("Views.History.ExportComplete"), "successful export not acknowledged");
                dialogs.SaveFile = () => Task.FromResult<IViewFile>(null);
                Click(view, "Views.History.Export");
                Check(dialogs.Messages.Count == 1, "cancel should not claim export complete");
                dialogs.SaveAvailable = false;
                Click(view, "Views.History.Export");
                Check(dialogs.Messages.Last().Title == L.Get("Views.Picker.Unavailable"), "unavailable picker not reported");
                dialogs.SaveAvailable = true;
                dialogs.SaveFile = () => Task.FromException<IViewFile>(new IOException("denied-test"));
                Click(view, "Views.History.Export");
                Check(dialogs.Messages.Last().Body.Contains("denied-test"), "export failure not reported");
            }
            finally { window.Close(); store.Dispose(); Directory.Delete(root, true); }
        }
        private static void SessionReasons()
        {
            string root = TempDirectory();
            using var store = new BatteryHistoryStore(root);
            using var view = new BatteryHistoryView(store);
            try
            {
                var list = Field<ListBox>(view, "sessions");
                var reasons = new[] {
                    ("Application stopped; subsequent observation is a new session", "Restarted"),
                    ("Application started; unobserved interval", "Started"),
                    ("Unknown battery reading", "UnknownReading"),
                    ("Battery observation timestamp moved backwards", "ClockChanged"),
                    ("More than five minutes without a battery observation", "TimedOut"),
                    ("Charging start not observed", "UnknownChargeStart"),
                    ("Charging stopped (observed)", "Stopped"),
                    ("Charging stopped; start not observed", "UnknownStartStopped"),
                    ("Observation interrupted", "Interrupted"),
                    ("Application shutdown", "Shutdown"), ("Application closed", "Closed"),
                    ("Live updates paused", "Paused"), ("Peripheral model changed", "ModelChanged") };
                foreach (var (reason, key) in reasons)
                {
                    var row = list.ItemTemplate.Build(new BatteryChargeSession { FirstObservedAt = DateTime.UtcNow,
                        LastObservedAt = DateTime.UtcNow, StartPercent = 10, EndPercent = 25,
                        ObservedSeconds = 3661, State = "Incomplete", Reason = reason });
                    Check(row.GetLogicalDescendants().OfType<TextBlock>().Any(text => text.Text ==
                        L.Get("Views.History.SessionStateReason", L.Get("Views.History.State.Incomplete"), L.Get("Views.History.Reason." + key))),
                        "persisted reason not localized: " + reason);
                }
                foreach (string state in new[] { "Active", "Completed", "unexpected" })
                {
                    var row = list.ItemTemplate.Build(new BatteryChargeSession { StartAt = DateTime.UtcNow,
                        EndAt = DateTime.UtcNow, State = state, Reason = "" });
                    Check(row.GetLogicalDescendants().OfType<TextBlock>().Any(text => text.Text ==
                        L.Get("Views.History.State." + (state == "unexpected" ? "Unknown" : state))), "session state label incorrect");
                }
                foreach (string reason in new[] { "Mouse connection: PointerOffline / WirelessReceiver", "Mouse connection: no separator", "custom reason" })
                {
                    var row = list.ItemTemplate.Build(new BatteryChargeSession { FirstObservedAt = DateTime.UtcNow,
                        LastObservedAt = DateTime.UtcNow, State = "Incomplete", Reason = reason });
                    string expected = reason.Contains(" / ") ? L.Get("Views.History.ConnectionReason",
                        DiagnosticsState.ConnectionLabel("PointerOffline"), DiagnosticsState.TransportLabel("WirelessReceiver")) : reason;
                    Check(row.GetLogicalDescendants().OfType<TextBlock>().Any(text => text.Text ==
                        L.Get("Views.History.SessionStateReason", L.Get("Views.History.State.Incomplete"), expected)), "connection/custom reason presentation incorrect");
                }
            }
            finally { store.Dispose(); Directory.Delete(root, true); }
        }
        private static void StorageErrors()
        {
            string root = TempDirectory();
            string blocked = Path.Combine(root, "not-a-directory");
            File.WriteAllText(blocked, "owned test sentinel");
            using var store = new BatteryHistoryStore(blocked);
            var dialogs = new Dialogs { Confirmation = () => Task.FromResult(true) };
            using var view = new BatteryHistoryView(store, null, dialogs);
            var window = new Window { Content = view };
            try
            {
                window.Show();
                Observe(store, DateTime.UtcNow.AddSeconds(-1), 20, true);
                Check(Field<TextBlock>(view, "error").IsVisible && Field<TextBlock>(view, "error").Text.Contains(store.LastError), "history persistence error hidden");
                Click(view, "Views.History.Clear");
                Check(dialogs.Messages.Last().Title == L.Get("Views.History.Attention") && File.ReadAllText(blocked) == "owned test sentinel", "clear failure not reported or clobbered path");
            }
            finally { window.Close(); store.Dispose(); Directory.Delete(root, true); }
        }

        private static void Clear()
        {
            string root = TempDirectory();
            using var store = new BatteryHistoryStore(root);
            var dialogs = new Dialogs();
            using var view = new BatteryHistoryView(store, null, dialogs);
            var window = new Window { Content = view };
            try
            {
                Observe(store, DateTime.UtcNow.AddSeconds(-2), 42); store.Flush();
                window.Show();
                string path = Path.Combine(root, "battery-history.json");
                string before = File.ReadAllText(path);
                Click(view, "Views.History.Clear");
                Check(store.Snapshot().Samples.Count == 1 && File.ReadAllText(path) == before, "cancel changed persisted history");
                dialogs.Confirmation = () => Task.FromResult(true);
                Click(view, "Views.History.Clear");
                Check(store.Snapshot().Samples.Count == 0 && Field<TextBlock>(view, "emptySessions").IsVisible, "confirmed clear retained data");
                using (var reloaded = new BatteryHistoryStore(root)) Check(reloaded.Snapshot().Samples.Count == 0, "clear did not persist");
                Observe(store, DateTime.UtcNow.AddSeconds(-1), 43);
                var pending = new TaskCompletionSource<bool>(); dialogs.Confirmation = () => pending.Task;
                Click(view, "Views.History.Clear"); view.Dispose(); pending.SetResult(true); Drain();
                Check(store.Snapshot().Samples.Count == 1, "late confirmation cleared disposed view's data");
            }
            finally { window.Close(); store.Dispose(); Directory.Delete(root, true); }
        }
        private static void Chart()
        {
            string root = TempDirectory();
            DateTime now = DateTime.UtcNow.AddMinutes(-2);
            using var store = new BatteryHistoryStore(root, () => now);
            using var view = new BatteryHistoryView(store);
            try
            {
                Observe(store, now, 50);
                Observe(store, now.AddMinutes(1), 60, true);
                Click(view, "Views.History.SelectLatest");
                var detail = Field<TextBlock>(view, "selectedReading");
                Check(detail.Text == L.Get("Views.History.SelectedReading", now.AddMinutes(1).ToLocalTime(), 60, L.Get("Views.History.Charging")),
                    "Latest inspection must show exact stored time, percentage and charge state");
                Click(view, "Views.History.PreviousReading");
                Check(detail.Text == L.Get("Views.History.SelectedReading", now.ToLocalTime(), 50, L.Get("Views.History.OnBattery")),
                    "Previous inspection must show the actual previous reading");
                Click(view, "Views.History.ClearSelection");
                Check(!Field<Button>(view, "clearSelection").IsEnabled, "Clearing inspection releases selection");
                view.SetModel("no-data");
                Check(!Field<Button>(view, "latestReading").IsEnabled && Field<TextBlock>(view, "latestLevel").Text == "—",
                    "Empty model must not retain a selectable or headline reading");
                Check(!String.IsNullOrEmpty(AutomationProperties.GetHelpText(Field<Control>(view, "chart"))), "Chart retains text alternative");
            }
            finally { store.Dispose(); Directory.Delete(root, true); }
        }
    }
}
