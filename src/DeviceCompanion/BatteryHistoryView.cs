// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static DeviceCompanion.BatteryHistoryCsv;

namespace DeviceCompanion
{
    public sealed class BatteryHistoryView : UserControl, IDisposable
    {
        private readonly BatteryHistoryStore store;
        private readonly ViewDialogs dialogs;
        private readonly IDiagnosticSink diagnostics;
        private string modelId;
        private readonly TextBlock modelLabel = Ui.Text("", foreground: Ui.Muted);
        private readonly ComboBox range = new ComboBox { ItemsSource = new[] { L.Get("Views.History.Day"), L.Get("Views.History.Week"), L.Get("Views.History.Month") }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly TextBlock status = Ui.Text("", 13, Ui.Muted);
        private readonly TextBlock error = Ui.Text("", foreground: Ui.Warning);
        private readonly TextBlock chartSummary = Ui.Text("", 13, Ui.Muted);
        private readonly TextBlock chartRange = Ui.Text("", 13, Ui.Muted);
        private readonly TextBlock latestLevel = Ui.Text("—", 36);
        private readonly TextBlock selectedReading = Ui.Text("", 14);
        private readonly ListBox sessions = new ListBox { MaxHeight = 480, HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly BatteryHistoryChart chart = new BatteryHistoryChart { Height = 260 };
        private readonly Button previousReading, nextReading, latestReading, clearSelection;
        private readonly CheckBox pause = new CheckBox { Content = Ui.Text(L.Get("Views.History.Pause")) };
        private readonly TextBlock emptySessions = Ui.Text(L.Get("Views.History.EmptySessions"), foreground: Ui.Muted);
        private bool disposed;
        // Embedded in the shell the device switcher already names the model.
        internal bool ShowModelLabel { get; set; } = true;

        public BatteryHistoryView(BatteryHistoryStore store, string modelId = null)
            : this(store, modelId, ViewDialogs.Default) { }

        internal BatteryHistoryView(BatteryHistoryStore store, string modelId, ViewDialogs dialogs, IDiagnosticSink diagnostics = null)
        {
            this.store = store ?? throw new ArgumentNullException(nameof(store));
            this.diagnostics = diagnostics;
            this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
            this.modelId = modelId ?? PeripheralRegistry.Default.Models[0].Id;
            AutomationProperties.SetName(chart, L.Get("Views.History.ChartName"));
            AutomationProperties.SetName(sessions, L.Get("Views.History.SessionsName"));
            AutomationProperties.SetName(pause, L.Get("Views.History.PauseName"));
            AutomationProperties.SetHelpText(pause, L.Get("Views.History.PauseHelp"));
            sessions.ItemTemplate = new FuncDataTemplate<BatteryChargeSession>((session, _) => session == null ? null : SessionRow(session));
            sessions.ContainerPrepared += (_, e) => {
                if (sessions.ItemsSource is IList<BatteryChargeSession> items && e.Index >= 0 && e.Index < items.Count)
                    AutomationProperties.SetName(e.Container, L.Get("Views.History.SessionStateReason", SessionState(items[e.Index].State), SessionReason(items[e.Index].Reason)));
            };
            var export = Ui.Button(L.Get("Views.History.Export"), async () => await ExportCsv());
            var clear = Ui.Button(L.Get("Views.History.Clear"), async () => await ClearHistory());
            range.MinWidth = 144;
            var toolbar = Ui.Row(Ui.Field(L.Get("Views.History.Range"), range), export);
            export.VerticalAlignment = VerticalAlignment.Bottom;
            previousReading = Ui.Button(L.Get("Views.History.PreviousReading"), () => chart.SelectRelative(-1));
            nextReading = Ui.Button(L.Get("Views.History.NextReading"), () => chart.SelectRelative(1));
            latestReading = Ui.Button(L.Get("Views.History.SelectLatest"), chart.SelectLatest);
            clearSelection = Ui.Button(L.Get("Views.History.ClearSelection"), chart.ClearSelection);
            chart.ReadingSelected += PresentSelectedReading;
            AutomationProperties.SetLiveSetting(selectedReading, AutomationLiveSetting.Polite);
            var stats = new WrapPanel();
            stats.Children.Add(Ui.Stat(latestLevel, L.Get("Views.History.LastObserved")));
            var level = new StackPanel { Spacing = 2, Margin = new Thickness(40, 0, 0, 8) };
            level.Children.Add(Ui.Eyebrow(L.Get("Views.History.Level")));
            level.Children.Add(chartSummary);
            stats.Children.Add(level);
            var legend = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = {
                Ui.Text(L.Get("Views.History.Charging"), 13, Ui.BatteryCharging),
                Ui.Text(L.Get("Views.History.Discharging"), 13, Ui.Accent) } };
            Content = Ui.Scroll(Ui.Stack(
                modelLabel,
                Ui.Card(Ui.Stack(toolbar, Ui.Rule(), stats, chart, legend,
                    Ui.Text(L.Get("Views.History.ChartLegend"), 13, Ui.Muted),
                    selectedReading, Ui.Row(previousReading, nextReading, latestReading, clearSelection), pause, error)),
                Ui.Disclosure(L.Get("Views.History.About"), Ui.Stack(
                    chartRange, status, Ui.Text(L.Get("Views.History.AboutHelp"), 13, Ui.Muted), clear)),
                Ui.Heading(L.Get("Views.History.Sessions")), emptySessions, sessions));
            range.SelectionChanged += (_, _) => RefreshHistory();
            pause.IsCheckedChanged += (_, _) => { if (pause.IsChecked != true) RefreshHistory(); };
            store.Changed += StoreChanged;
            RefreshHistory();
        }

        public void SetModel(string value)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            if (disposed || String.Equals(modelId, value, StringComparison.Ordinal)) return;
            modelId = value;
            // A model switch must not leave the previous model's paused chart visible.
            RefreshHistory();
        }

        private string ModelName()
        {
            if (String.Equals(modelId, HeadsetDefinition.Instance.Id, StringComparison.Ordinal))
                return HeadsetDefinition.Instance.DisplayName;
            foreach (PeripheralDefinition model in PeripheralRegistry.Default.Models)
                if (String.Equals(model.Id, modelId, StringComparison.Ordinal)) return model.DisplayName;
            return modelId;
        }

        private BatteryHistorySnapshot ModelSnapshot()
        {
            BatteryHistorySnapshot snapshot = store.Snapshot();
            snapshot.Samples.RemoveAll(sample => !String.Equals(sample.ModelId, modelId, StringComparison.Ordinal));
            snapshot.Sessions.RemoveAll(session => !String.Equals(session.ModelId, modelId, StringComparison.Ordinal));
            // Legacy and application-wide gaps carry no model id and bound every device.
            snapshot.Gaps.RemoveAll(gap => !String.IsNullOrEmpty(gap.ModelId) && !String.Equals(gap.ModelId, modelId, StringComparison.Ordinal));
            return snapshot;
        }

        private static Control SessionRow(BatteryChargeSession session)
        {
            string start = session.StartAt.HasValue ? LocalTime(session.StartAt.Value) : L.Get("Views.History.UnknownStart", LocalTime(session.FirstObservedAt));
            string end = session.EndAt.HasValue ? LocalTime(session.EndAt.Value) : L.Get("Views.History.LastSeen", LocalTime(session.LastObservedAt));
            string state = session.Reason.Length == 0 ? SessionState(session.State) : L.Get("Views.History.SessionStateReason", SessionState(session.State), SessionReason(session.Reason));
            var level = Ui.Text(L.Get("Views.History.LevelChange", session.StartPercent, session.EndPercent), 20, Ui.Accent);
            level.FontWeight = FontWeight.SemiBold;
            var heading = Ui.Text(state, 14);
            heading.FontWeight = FontWeight.SemiBold;
            var content = Ui.Stack(
                level, heading,
                Ui.Text(L.Get("Views.History.ObservedDuration", Duration(session.ObservedSeconds), session.PercentagePoints), 13, Ui.Muted),
                Ui.Text(L.Get("Views.History.SessionTimes", start, end), 13, Ui.Muted));
            content.Spacing = 4;
            return new Border
            {
                Child = content,
                Padding = new Thickness(12, 10),
                Background = Brushes.Transparent,
                BorderBrush = Ui.Stroke,
                BorderThickness = new Thickness(0, 0, 0, 1),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
        }

        private void StoreChanged(object sender, EventArgs args)
        {
            if (disposed) return;
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() => { if (!disposed && pause.IsChecked != true) RefreshHistory(); });
                return;
            }
            if (pause.IsChecked != true) RefreshHistory();
        }

        private void RefreshHistory()
        {
            if (disposed) return;
            BatteryHistorySnapshot snapshot = ModelSnapshot();
            modelLabel.Text = L.Get("Views.History.Model", ModelName());
            modelLabel.IsVisible = ShowModelLabel;
            DateTime through = DateTime.UtcNow;
            DateTime cutoff = Cutoff(through);
            int count = 0, gaps = 0, lowest = 100, highest = 0;
            BatteryHistorySample latest = null;
            foreach (BatteryHistorySample sample in snapshot.Samples)
            {
                if (!InRange(sample.ObservedAt, cutoff, through)) continue;
                count++;
                lowest = Math.Min(lowest, sample.Percent);
                highest = Math.Max(highest, sample.Percent);
                if (latest == null || sample.ObservedAt >= latest.ObservedAt) latest = sample;
            }
            foreach (BatteryHistoryGap gap in snapshot.Gaps)
                if (InRange(gap.ObservedAt, cutoff, through)) gaps++;
            status.Text = L.Get("Views.History.Summary", count, gaps, snapshot.StartedAt.ToLocalTime());
            error.Text = String.IsNullOrEmpty(store.LastError) ? "" : L.Get("Views.History.StoreError", store.LastError);
            error.IsVisible = error.Text.Length != 0;
            var visibleSessions = new List<BatteryChargeSession>();
            for (int i = snapshot.Sessions.Count - 1; i >= 0; i--)
                if (SessionInRange(snapshot.Sessions[i], cutoff, through)) visibleSessions.Add(snapshot.Sessions[i]);
            sessions.ItemsSource = visibleSessions;
            sessions.IsVisible = visibleSessions.Count != 0;
            emptySessions.IsVisible = visibleSessions.Count == 0;
            latestLevel.Text = latest == null ? "—" : L.Get("Views.History.Percent", latest.Percent);
            previousReading.IsEnabled = nextReading.IsEnabled = latestReading.IsEnabled = count != 0;
            chartSummary.Text = latest == null
                ? L.Get("Views.History.NoReadings")
                : L.Get("Views.History.ObservedSummary", latest.Charging ? L.Get("Views.History.Charging") : L.Get("Views.History.OnBattery"), latest.ObservedAt.ToLocalTime(), lowest, highest);
            chartRange.Text = L.Get("Views.History.RangeSummary", cutoff.ToLocalTime(), through.ToLocalTime());
            AutomationProperties.SetHelpText(chart, L.Get("Views.History.ChartHelp", L.Get("Views.History.HeadlineSummary", latestLevel.Text, chartSummary.Text), chartRange.Text) + " " + L.Get("Views.History.ChartKeyboard"));
            chart.SetHistory(snapshot, cutoff, through);
            PresentSelectedReading(chart.SelectedReading);
        }

        private void PresentSelectedReading(BatteryHistorySample sample)
        {
            selectedReading.Text = sample == null ? L.Get("Views.History.InspectHint") :
                L.Get("Views.History.SelectedReading", sample.ObservedAt.ToLocalTime(), sample.Percent,
                    sample.Charging ? L.Get("Views.History.Charging") : L.Get("Views.History.OnBattery"));
            clearSelection.IsEnabled = sample != null;
        }

        private DateTime Cutoff(DateTime through) => through.AddDays(range.SelectedIndex == 0 ? -1 : range.SelectedIndex == 1 ? -7 : -30);
        private static string LocalTime(DateTime time) => time.ToLocalTime().ToString("G", L.Culture);
        private static string Duration(double seconds)
        {
            TimeSpan span = TimeSpan.FromSeconds(seconds);
            return L.Get("Views.History.Duration", Math.Floor(span.TotalHours), span.Minutes, span.Seconds);
        }

        private static string SessionState(string state) => state switch
        {
            "Active" => L.Get("Views.History.State.Active"),
            "Completed" => L.Get("Views.History.State.Completed"),
            "Incomplete" => L.Get("Views.History.State.Incomplete"),
            _ => L.Get("Views.History.State.Unknown")
        };

        // These are persisted schema values, not UI copy. Export keeps the originals.
        private static string SessionReason(string reason)
        {
            const string connectionPrefix = "Mouse connection: ";
            if (reason.StartsWith(connectionPrefix, StringComparison.Ordinal))
            {
                int separator = reason.IndexOf(" / ", connectionPrefix.Length, StringComparison.Ordinal);
                if (separator >= 0)
                    return L.Get("Views.History.ConnectionReason", DiagnosticsState.ConnectionLabel(reason.Substring(connectionPrefix.Length, separator - connectionPrefix.Length)), DiagnosticsState.TransportLabel(reason.Substring(separator + 3)));
            }
            return reason switch
            {
                "Application stopped; subsequent observation is a new session" => L.Get("Views.History.Reason.Restarted"),
                "Application started; unobserved interval" => L.Get("Views.History.Reason.Started"),
                "Unknown battery reading" => L.Get("Views.History.Reason.UnknownReading"),
                "Battery observation timestamp moved backwards" => L.Get("Views.History.Reason.ClockChanged"),
                "More than five minutes without a battery observation" => L.Get("Views.History.Reason.TimedOut"),
                "Charging start not observed" => L.Get("Views.History.Reason.UnknownChargeStart"),
                "Charging stopped (observed)" => L.Get("Views.History.Reason.Stopped"),
                "Charging stopped; start not observed" => L.Get("Views.History.Reason.UnknownStartStopped"),
                "Observation interrupted" => L.Get("Views.History.Reason.Interrupted"),
                "Application shutdown" => L.Get("Views.History.Reason.Shutdown"),
                "Application closed" => L.Get("Views.History.Reason.Closed"),
                "Live updates paused" => L.Get("Views.History.Reason.Paused"),
                "Peripheral model changed" => L.Get("Views.History.Reason.ModelChanged"),
                "Headset disconnected" => L.Get("Views.History.Reason.HeadsetDisconnected"),
                _ => reason
            };
        }


        private async Task ClearHistory()
        {
            if (disposed || TopLevel.GetTopLevel(this) is not Window owner) return;
            if (!await dialogs.Confirm(owner, L.Get("Views.History.ClearTitle"),
                L.Get("Views.History.ClearBody"), L.Get("Views.History.ClearAll"))) return;
            if (disposed) return;
            store.Clear();
            RefreshHistory();
            if (!String.IsNullOrEmpty(store.LastError))
                await dialogs.Message(owner, L.Get("Views.History.Attention"), L.Get("Views.History.ClearError", store.LastError));
        }

        private async Task ExportCsv()
        {
            if (disposed || TopLevel.GetTopLevel(this) is not Window owner) return;
            // Capture before awaiting the picker: incoming observations must not move this export's range.
            BatteryHistorySnapshot snapshot = store.Snapshot();
            string exportModelId = modelId;
            DateTime through = DateTime.UtcNow;
            DateTime cutoff = Cutoff(through);
            try
            {
                if (!dialogs.CanSave(owner))
                {
                    await dialogs.Message(owner, L.Get("Views.Picker.Unavailable"), L.Get("Views.History.PickerUnavailable", AppIdentity.Name));
                    return;
                }
                using var file = await dialogs.Save(owner, new FilePickerSaveOptions
                {
                    Title = L.Get("Views.History.ExportTitle"),
                    SuggestedFileName = "device-companion-battery-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv",
                    DefaultExtension = "csv",
                    ShowOverwritePrompt = true,
                    FileTypeChoices = new[] { new FilePickerFileType(L.Get("Views.History.CsvFiles")) { Patterns = new[] { "*.csv" } } }
                });
                if (file == null) return;
                await using (var stream = await file.OpenWriteAsync())
                {
                    if (stream.CanSeek) stream.SetLength(0);
                    await using var writer = new StreamWriter(stream, new UTF8Encoding(true));
                    BatteryHistoryCsv.Write(writer, snapshot, exportModelId, cutoff, through);
                }
                await dialogs.Message(owner, L.Get("Views.History.ExportComplete"), L.Get("Views.History.Exported"));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                diagnostics?.Write(DiagnosticLevel.Warning, "history", "export-failed", DiagnosticFault.Detail(ex), L.Get("Views.Diagnostics.HistoryExportFailed", DiagnosticFault.Reason(ex)));
                await dialogs.Message(owner, L.Get("Views.History.ExportFailed"), L.Get("Views.History.ExportError", ex.Message));
            }
        }


        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            store.Changed -= StoreChanged;
            chart.ReadingSelected -= PresentSelectedReading;
        }

    }
}
