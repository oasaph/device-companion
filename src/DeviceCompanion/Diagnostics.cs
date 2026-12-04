// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace DeviceCompanion
{
    // Levels are carried as lowercase invariant strings in the exported report.
    internal enum DiagnosticLevel { Info, Warning, Error }

    // The only contract a peripheral driver needs to feed session diagnostics.
    internal interface IDiagnosticSink
    {
        void Write(DiagnosticLevel level, string kind, string reason, string detail, string display);
    }

    [DataContract] internal sealed class DiagnosticEvent
    {
        [DataMember] public DateTime Utc;
        [DataMember] public string Level;
        [DataMember] public string Kind;
        [DataMember] public string Reason;
        [DataMember] public string Detail;
        // Display text is session-only; exported event fields remain invariant.
        internal string DisplayDetail;
    }

    // The previous process's journal tail, with its clean-exit verdict.
    [DataContract] internal sealed class PreviousSessionReport
    {
        [DataMember] public DateTime StartedUtc;
        [DataMember] public DateTime EndedUtc;
        [DataMember] public bool CleanExit;
        [DataMember] public List<DiagnosticEvent> Timeline;
        [DataMember] public List<SupportDevice> Devices;
    }

    // Relative file names only; never content, paths or identifiers.
    [DataContract] internal sealed class ReportEnvironment
    {
        private static readonly string[] KnownFiles = {
            "settings.json", "battery-history.json", "diagnostics/session.jsonl", "diagnostics/previous.jsonl"
        };
        [DataMember] public string[] Files;
        [DataMember] public int BackupCount;

        internal static ReportEnvironment Create(string dataDirectory)
        {
            var result = new ReportEnvironment { Files = Array.Empty<string>(), BackupCount = 0 };
            try
            {
                if (string.IsNullOrEmpty(dataDirectory)) return result;
                var files = new List<string>();
                foreach (string name in KnownFiles)
                    if (File.Exists(Path.Combine(dataDirectory, name.Replace('/', Path.DirectorySeparatorChar)))) files.Add(name);
                result.Files = files.ToArray();
                string backups = Path.Combine(dataDirectory, "backups");
                if (Directory.Exists(backups)) result.BackupCount = Directory.GetFiles(backups).Length;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is System.Security.SecurityException || error is ArgumentException || error is NotSupportedException) { }
            return result;
        }
    }

    [DataContract] internal sealed class SupportDevice
    {
        [DataMember] public string Id;
        [DataMember] public string Category;
        [DataMember] public bool Connected;
        [DataMember] public int BatteryPercent;
        [DataMember] public bool Charging;
        [DataMember] public string Transport;
    }

    [DataContract] internal sealed class SupportReport
    {
        [DataMember] public int Schema=2;
        [DataMember] public string Application=AppIdentity.Name;
        [DataMember] public string Runtime;
        [DataMember] public string Platform;
        [DataMember] public DateTime ExportedUtc;
        [DataMember] public DateTime StartedUtc;
        [DataMember] public long UptimeSeconds;
        [DataMember] public string Language;
        [DataMember] public string Theme;
        [DataMember] public string Model;
        [DataMember] public string Transport;
        [DataMember] public string Connection;
        [DataMember] public long FullReads,DpiEvents,BatteryEvents,UnavailableEvents,Warnings,Errors;
        [DataMember] public long ConnectAttempts,ConnectFailures,ReadAttempts,ReadFailures;
        [DataMember] public int ConsecutiveFailures;
        [DataMember] public long ReconnectAttempts,BluetoothFallbacks;
        [DataMember] public string LastFailureReason;
        [DataMember] public string LastFailureUtc;
        [DataMember] public long LastReadLatencyMs;
        [DataMember] public long SettingsWrites,SettingsWriteFailures;
        [DataMember] public bool LiveUpdates,MappingsEnabled;
        [DataMember] public int ReconciliationSeconds,ProfileCount,BatteryPercent,ActiveStage,PollingCode;
        [DataMember] public bool Charging;
        [DataMember] public bool TelemetryCurrent;
        [DataMember] public int[] Dpi;
        [DataMember] public bool Autostart,CloseToTray;
        [DataMember] public int TimelineCapacity,TimelineDropped;
        [DataMember] public long JournalFailures;
        [DataMember] public string[] Files;
        [DataMember] public int BackupCount;
        [DataMember] public PreviousSessionReport PreviousSession;
        [DataMember] public List<DiagnosticEvent> Timeline;
        [DataMember] public List<SupportDevice> Devices;
        [DataMember] public string Exclusions="No device paths/identifiers, firmware string, process names, application profiles, keyboard/mouse activity, raw packets, history samples, exception messages or backup contents. Files are listed by name only. No upload is performed. Descriptor file contents are excluded.";
    }

    internal sealed class DiagnosticsState : IDiagnosticSink
    {
        private const int Capacity = 500;
        private readonly object gate = new object();
        private readonly Queue<DiagnosticEvent> timeline = new Queue<DiagnosticEvent>();
        private readonly DiagnosticsJournal journal;
        private readonly DateTime startedUtc = DateTime.UtcNow;
        private long fullReads, dpiEvents, batteryEvents, unavailableEvents, warnings, errors;
        private long connectAttempts, connectFailures, readAttempts, readFailures, reconnectAttempts, bluetoothFallbacks;
        private long settingsWrites, settingsWriteFailures, journalFailures, lastReadLatencyMs;
        private int consecutiveFailures, dropped;
        private string connection = "Starting", lastFailureReason = "", lastFailureUtc = "";
        private DiagnosticEvent lastProblem;

        internal DiagnosticsState(DiagnosticsJournal journal = null)
        {
            this.journal = journal;
            if (journal != null) journalFailures = journal.Failures;
        }

        internal int CapacityLimit => Capacity;
        internal long FullReads { get { lock (gate) return fullReads; } }
        internal long DpiEvents { get { lock (gate) return dpiEvents; } }
        internal long BatteryEvents { get { lock (gate) return batteryEvents; } }
        internal long UnavailableEvents { get { lock (gate) return unavailableEvents; } }
        internal long Warnings { get { lock (gate) return warnings; } }
        internal long Errors { get { lock (gate) return errors; } }
        internal long ReadAttempts { get { lock (gate) return readAttempts; } }
        internal long ReadFailures { get { lock (gate) return readFailures; } }
        internal int ConsecutiveFailures { get { lock (gate) return consecutiveFailures; } }
        internal long JournalFailures { get { lock (gate) return journalFailures; } }
        internal string Connection { get { lock (gate) return connection; } }
        internal int Count { get { lock (gate) return timeline.Count; } }
        internal int TimelineDropped { get { lock (gate) return dropped; } }
        internal PreviousSessionReport PreviousSession => journal?.PreviousSession;
        internal DiagnosticEvent LastProblem { get { lock (gate) return lastProblem; } }

        public void Write(DiagnosticLevel level, string kind, string reason, string detail, string display)
        {
            var item = new DiagnosticEvent {
                Utc = DateTime.UtcNow, Level = LevelName(level),
                Kind = string.IsNullOrEmpty(kind) ? "other" : kind,
                Reason = string.IsNullOrEmpty(reason) ? "event" : reason,
                Detail = detail ?? "", DisplayDetail = display ?? ""
            };
            lock (gate)
            {
                timeline.Enqueue(item);
                while (timeline.Count > Capacity) { timeline.Dequeue(); dropped++; }
                if (level == DiagnosticLevel.Warning) warnings++;
                else if (level == DiagnosticLevel.Error) errors++;
                if (level != DiagnosticLevel.Info)
                {
                    lastProblem = item;
                    lastFailureReason = item.Reason;
                    lastFailureUtc = item.Utc.ToString("o", CultureInfo.InvariantCulture);
                }
            }
            if (journal == null) return;
            journal.Append(item);
            long failures = journal.Failures;
            if (failures == 0) return;
            lock (gate) journalFailures = failures;
        }

        internal void ReadSucceeded(long elapsedMs = 0)
        {
            lock (gate)
            {
                fullReads++;
                consecutiveFailures = 0;
                if (elapsedMs > 0) lastReadLatencyMs = elapsedMs;
            }
        }
        internal void Stage() { lock (gate) dpiEvents++; }
        internal void Battery(bool notification) { if (notification) lock (gate) batteryEvents++; }
        internal void NoteUnavailable() { lock (gate) unavailableEvents++; }
        internal void NoteConnect(bool success)
        {
            lock (gate) { connectAttempts++; if (!success) connectFailures++; }
        }
        internal void NoteRead(bool success, long elapsedMs)
        {
            lock (gate)
            {
                readAttempts++;
                if (elapsedMs >= 0) lastReadLatencyMs = elapsedMs;
                if (success) consecutiveFailures = 0;
                else { readFailures++; consecutiveFailures++; }
            }
        }
        internal void NoteReconnect() { lock (gate) reconnectAttempts++; }
        internal void NoteBluetoothFallback() { lock (gate) bluetoothFallbacks++; }
        internal void NoteSettingsWrite(bool verified)
        {
            lock (gate) { settingsWrites++; if (!verified) settingsWriteFailures++; }
        }
        // A graceful exit removes the session marker so the next start is not flagged.
        internal void MarkCleanExit() { journal?.MarkCleanExit(); }

        internal void SetConnection(PointerConnectionState state)
        {
            string value = state.ToString();
            lock (gate)
            {
                if (connection == value) return;
                connection = value;
            }
            Write(DiagnosticLevel.Info, "connection", "state", value, ConnectionLabel(value));
        }

        internal DiagnosticEvent[] Snapshot() { lock (gate) return timeline.ToArray(); }

        internal string Display() => Format(null);
        internal string DisplayProblems() => Format(item => item.Level != "info" || item.Kind == "startup");

        private string Format(Func<DiagnosticEvent, bool> filter)
        {
            DiagnosticEvent[] items;
            lock (gate) items = timeline.ToArray();
            var text = new StringBuilder();
            text.AppendLine(L.Get("Views.Diagnostics.TimelineHeading")).AppendLine();
            foreach (var item in items)
            {
                if (filter != null && !filter(item)) continue;
                text.AppendLine(L.Get("Views.Diagnostics.TimelineRowLevel", item.Utc.ToLocalTime(), LevelLabel(item.Level), EventKind(item.Kind), item.DisplayDetail));
            }
            return text.ToString();
        }

        internal static string LevelName(DiagnosticLevel level) =>
            level == DiagnosticLevel.Warning ? "warning" : level == DiagnosticLevel.Error ? "error" : "info";

        internal static string ConnectionLabel(string connection) => connection switch
        {
            "PointerOnline" => L.Get("Views.Connection.PointerOnline"),
            "PointerOffline" => L.Get("Views.Connection.PointerOffline"),
            "ReceiverMissing" => L.Get("Views.Connection.ReceiverMissing"),
            "ReceiverUnavailable" => L.Get("Views.Connection.ReceiverUnavailable"),
            "Unknown" => L.Get("Views.Connection.Unknown"),
            "Starting" => L.Get("Views.Connection.Starting"),
            "Unavailable" => L.Get("Views.Connection.Unavailable"),
            _ => L.Get("Views.Connection.Unknown")
        };

        internal static string TransportLabel(string transport) => transport switch
        {
            "WirelessReceiver" => L.Get("Views.Transport.WirelessReceiver"),
            "UsbCable" => L.Get("Views.Transport.UsbCable"),
            "Bluetooth" => L.Get("Views.Transport.Bluetooth"),
            "Unknown" => L.Get("Views.Transport.Unknown"),
            _ => L.Get("Views.Transport.Unknown")
        };

        // Kinds and reasons are open vocabularies: unknown values fall back, never throw.
        private static string LevelLabel(string level) =>
            !string.IsNullOrEmpty(level) && L.TryGet("Views.Diagnostics.Level." + level, out string value) ? value : level;

        private static string EventKind(string kind) =>
            !string.IsNullOrEmpty(kind) && L.TryGet("Views.Diagnostics.Kind." + kind, out string value) ? value : L.Get("Views.Diagnostics.Kind.Other");

        internal string CreateSupportJson(CompanionSettings settings, PointerSnapshot snapshot, BatteryReading battery, int activeStage,
            bool telemetryCurrent = false, PointerTransport transport = PointerTransport.Unknown, bool autostart = false, bool closeToTray = false,
            ReportEnvironment environment = null, IReadOnlyList<SupportDevice> devices = null)
        {
            DiagnosticEvent[] items;
            long reads, dpi, batteryEvents, unavailable, warningCount, errorCount, connects, connectFailures, reads2, readFailures, reconnects, fallbacks, writes, writeFailures, journalErrors, latency;
            int consecutive, droppedCount;
            string current, failureReason, failureUtc;
            DateTime started;
            lock (gate)
            {
                items = timeline.ToArray();
                reads = fullReads; dpi = dpiEvents; batteryEvents = this.batteryEvents; unavailable = unavailableEvents;
                warningCount = warnings; errorCount = errors; connects = connectAttempts; connectFailures = this.connectFailures;
                reads2 = readAttempts; readFailures = this.readFailures; consecutive = consecutiveFailures;
                reconnects = reconnectAttempts; fallbacks = bluetoothFallbacks; writes = settingsWrites; writeFailures = settingsWriteFailures;
                journalErrors = journalFailures; latency = lastReadLatencyMs; droppedCount = dropped;
                current = connection; failureReason = lastFailureReason; failureUtc = lastFailureUtc; started = startedUtc;
            }
            var now = DateTime.UtcNow;
            var report = new SupportReport {
                Runtime = Environment.Version.ToString(), Platform = Environment.OSVersion.VersionString, ExportedUtc = now,
                StartedUtc = started, UptimeSeconds = (long)Math.Max(0, (now - started).TotalSeconds),
                Language = settings.Language, Theme = settings.Theme, Model = snapshot?.Model?.Id,
                Transport = snapshot == null ? transport.ToString() : snapshot.Transport.ToString(), Connection = current,
                FullReads = reads, DpiEvents = dpi, BatteryEvents = batteryEvents, UnavailableEvents = unavailable,
                Warnings = warningCount, Errors = errorCount,
                ConnectAttempts = connects, ConnectFailures = connectFailures, ReadAttempts = reads2, ReadFailures = readFailures,
                ConsecutiveFailures = consecutive, ReconnectAttempts = reconnects, BluetoothFallbacks = fallbacks,
                LastFailureReason = failureReason, LastFailureUtc = failureUtc, LastReadLatencyMs = latency,
                SettingsWrites = writes, SettingsWriteFailures = writeFailures,
                LiveUpdates = settings.LiveUpdates, MappingsEnabled = settings.Enabled,
                ReconciliationSeconds = settings.ReconciliationSeconds, ProfileCount = settings.Profiles.Count,
                BatteryPercent = battery.Percent, Charging = battery.Charging, TelemetryCurrent = telemetryCurrent,
                ActiveStage = activeStage, PollingCode = snapshot == null ? 0 : snapshot.PollingCode,
                Dpi = snapshot == null ? null : (int[])snapshot.Dpi.Clone(),
                Autostart = autostart, CloseToTray = closeToTray,
                TimelineCapacity = Capacity, TimelineDropped = droppedCount, JournalFailures = journalErrors,
                Files = environment?.Files ?? Array.Empty<string>(), BackupCount = environment?.BackupCount ?? 0,
                PreviousSession = journal?.PreviousSession, Timeline = new List<DiagnosticEvent>(items),
                Devices = devices == null ? new List<SupportDevice>() : new List<SupportDevice>(devices) };
            using(var stream=new MemoryStream()){new DataContractJsonSerializer(typeof(SupportReport)).WriteObject(stream,report);return Encoding.UTF8.GetString(stream.ToArray());}
        }
    }

    internal sealed class DiagnosticsView : UserControl, IDisposable
    {
        private readonly TextBox output = new TextBox { AcceptsReturn = true, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 160, MaxHeight = 360 };
        private readonly TextBlock summary = Ui.Text("", 20);
        private readonly TextBlock lastFailure = Ui.Text("", 13, Ui.Muted);
        private readonly TextBlock fullReads = Ui.Text("0", 28, Ui.Accent);
        private readonly TextBlock dpiEvents = Ui.Text("0", 28, Ui.Accent);
        private readonly TextBlock batteryEvents = Ui.Text("0", 28, Ui.Accent);
        private readonly TextBlock unavailableEvents = Ui.Text("0", 28, Ui.Ink);
        private readonly TextBlock warnings = Ui.Text("0", 28, Ui.Warning);
        private readonly TextBlock errors = Ui.Text("0", 28, Ui.Ink);
        private readonly TextBlock filterNote = Ui.Text("", 13, Ui.Muted);
        private readonly TextBlock feedback = Ui.Text("", foreground: Ui.Muted);
        private readonly StackPanel deviceRows = new StackPanel { Spacing = 4 };
        private Border deviceSummaryCard;
        private string lastTimeline;
        private readonly DiagnosticsState state;
        private readonly Func<string> export;
        private readonly Func<Task> retry;
        private readonly ViewDialogs dialogs;
        private readonly Func<string, Task> copy;
        private readonly Func<IssuePrefill> prefill;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly Button reconnect;
        private readonly Button pause;
        private bool paused, disposed;

        internal DiagnosticsView(DiagnosticsState state, Func<string> export, Func<Task> retry, ViewDialogs dialogs = null,
            Func<string, Task> copy = null, Func<IssuePrefill> prefill = null)
        {
            this.state = state;
            this.export = export;
            this.retry = retry;
            this.dialogs = dialogs ?? ViewDialogs.Default;
            this.copy = copy ?? CopyToClipboard;
            this.prefill = prefill;
            reconnect = Ui.Button(L.Get("Views.Diagnostics.Retry"), async () => await Retry());
            pause = Ui.Button(L.Get("Views.Diagnostics.Pause"), ToggleTimeline);
            AutomationProperties.SetName(output, L.Get("Views.Diagnostics.TimelineName"));
            summary.FontWeight = FontWeight.SemiBold;
            feedback.IsVisible = false;
            var counters = new WrapPanel();
            counters.Children.Add(Counter(L.Get("Views.Diagnostics.FullReads"), fullReads));
            counters.Children.Add(Counter(L.Get("Views.Diagnostics.DpiEvents"), dpiEvents));
            counters.Children.Add(Counter(L.Get("Views.Diagnostics.BatteryEvents"), batteryEvents));
            counters.Children.Add(Counter(L.Get("Views.Diagnostics.Unavailable"), unavailableEvents));
            counters.Children.Add(Counter(L.Get("Views.Diagnostics.Warnings"), warnings));
            counters.Children.Add(Counter(L.Get("Views.Diagnostics.Errors"), errors));
            deviceSummaryCard = Ui.Card(Ui.Stack(
                Ui.CardHeader(L.Get("Shell.DevicesCard")),
                deviceRows));
            deviceSummaryCard.IsVisible = false;
            Content = Ui.Scroll(Ui.Stack(
                Ui.Row(Ui.Button(L.Get("Views.Diagnostics.Preview"), async () => await Export()), Ui.Button(L.Get("Views.Diagnostics.LocalData"), async () => await OpenLocalData()), Ui.Button(L.Get("Views.Diagnostics.Report"), async () => await Report())),
                Ui.Text(L.Get("Views.Diagnostics.Privacy"), 13, Ui.Muted),
                Ui.Card(Ui.Stack(Ui.CardHeader(L.Get("Views.Diagnostics.Connection")), summary,
                    Ui.Text(L.Get("Views.Diagnostics.ConnectionHelp"), 13, Ui.Muted),
                    lastFailure,
                    Ui.Row(reconnect), feedback)),
                deviceSummaryCard,
                Ui.Card(counters),
                Ui.Text(L.Get("Views.Diagnostics.SessionHelp"), 13, Ui.Muted),
                Ui.Card(Ui.Stack(TimelineHeader(), filterNote, output))));
            timer.Tick += RefreshTick;
            RefreshText();
        }

        private Control TimelineHeader()
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(Ui.Heading(L.Get("Views.Diagnostics.Timeline")));
            Grid.SetColumn(pause, 1);
            row.Children.Add(pause);
            return row;
        }

        private static Control Counter(string label, TextBlock value)
        {
            value.FontWeight = FontWeight.SemiBold;
            Control block = Ui.Stat(value, label, size: 24);
            block.Margin = new Thickness(0, 0, 36, 12);
            return block;
        }

        private IssuePrefill CurrentPrefill() => prefill == null ? null : prefill();

        private Task CopyToClipboard(string json)
        {
            IClipboard clipboard = TopLevel.GetTopLevel(this)?.TryGetClipboard(ClipboardType.Default);
            if (clipboard == null) return Task.FromException(new InvalidOperationException("Clipboard unavailable"));
            return clipboard.SetTextAsync(json);
        }

        internal void SetDevices(IEnumerable<(string Category, string Line)> devices)
        {
            deviceRows.Children.Clear();
            bool any = false;
            foreach (var device in devices)
            {
                any = true;
                deviceRows.Children.Add(Ui.Eyebrow(device.Category));
                deviceRows.Children.Add(Ui.Text(device.Line, 14));
            }
            deviceSummaryCard.IsVisible = any;
        }

        private void RefreshTick(object sender, EventArgs e)
        {
            if (IsEffectivelyVisible && !paused) RefreshText();
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            if (disposed) return;
            if (!paused) RefreshText();
            timer.Start();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            timer.Stop();
            base.OnDetachedFromVisualTree(e);
        }

        private void ToggleTimeline()
        {
            paused = !paused;
            string label = paused ? L.Get("Views.Diagnostics.Resume") : L.Get("Views.Diagnostics.Pause");
            pause.Content = Ui.Text(label);
            AutomationProperties.SetName(pause, label);
            if (!paused) RefreshText();
        }

        private void RefreshText()
        {
            summary.Text = DiagnosticsState.ConnectionLabel(state.Connection);
            fullReads.Text = state.FullReads.ToString("N0", L.Culture);
            dpiEvents.Text = state.DpiEvents.ToString("N0", L.Culture);
            batteryEvents.Text = state.BatteryEvents.ToString("N0", L.Culture);
            unavailableEvents.Text = state.UnavailableEvents.ToString("N0", L.Culture);
            warnings.Text = state.Warnings.ToString("N0", L.Culture);
            errors.Text = state.Errors.ToString("N0", L.Culture);
            filterNote.Text = L.Get("Views.Diagnostics.VisibleFilter", state.Count.ToString("N0", L.Culture));
            var problem = state.LastProblem;
            lastFailure.Text = problem == null
                ? L.Get("Views.Diagnostics.NoProblems")
                : L.Get("Views.Diagnostics.LastFailure", problem.DisplayDetail, problem.Utc.ToLocalTime());
            string value = state.DisplayProblems();
            if (lastTimeline != value)
            {
                lastTimeline = value;
                output.Text = value;
            }
        }

        private async Task Retry()
        {
            reconnect.IsEnabled = false;
            feedback.Text = L.Get("Views.Diagnostics.Reading");
            feedback.IsVisible = true;
            try
            {
                await retry();
                feedback.Text = L.Get("Views.Diagnostics.ReadFinished");
                if (!paused) RefreshText();
            }
            catch (Exception error)
            {
                feedback.Text = L.Get("Views.Diagnostics.ReadError", error.Message);
            }
            finally { if (!disposed) reconnect.IsEnabled = true; }
        }

        private async Task OpenLocalData()
        {
            try
            {
                string path = AppPaths.DataDirectory;
                Directory.CreateDirectory(path);
                PlatformServices.Current.OpenFolder(path);
            }
            catch (Exception error)
            {
                if (TopLevel.GetTopLevel(this) is Window owner)
                    await dialogs.Message(owner, L.Get("Views.Diagnostics.OpenErrorTitle"), L.Get("Views.Diagnostics.OpenError", error.Message));
            }
        }

        private async Task Report()
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            string json = export();
            bool copied = false;
            try { await copy(json); copied = true; }
            catch (Exception) { }
            await ExternalLinks.Open(owner, dialogs, AppInfo.IssueUrl(CurrentPrefill(),
                L.Get(copied ? "Views.Diagnostics.ClipboardNotice" : "Views.Diagnostics.ClipboardFailedNotice"), state.Display()));
        }

        private async Task Export()
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            try
            {
                string json = export();
                var dialog = new Window
                {
                    Title = L.Get("Views.Diagnostics.ReviewTitle"),
                    Width = Math.Min(820, Math.Max(280, owner.Bounds.Width)),
                    Height = Math.Min(620, Math.Max(240, owner.Bounds.Height)),
                    WindowStartupLocation = WindowStartupLocation.CenterOwner
                };
                var text = new TextBox { Text = json, AcceptsReturn = true, IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
                AutomationProperties.SetName(text, L.Get("Views.Diagnostics.JsonName"));
                Button save = null;
                save = Ui.Button(L.Get("Views.Diagnostics.Save"), async () =>
                {
                    save.IsEnabled = false;
                    try
                    {
                        var file = await dialogs.Save(dialog, new FilePickerSaveOptions
                        {
                            Title = L.Get("Views.Diagnostics.SaveTitle"),
                            SuggestedFileName = "device-companion-support-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json",
                            DefaultExtension = "json",
                            FileTypeChoices = new[] { new FilePickerFileType(L.Get("Views.Diagnostics.JsonFile")) { Patterns = new[] { "*.json" } } }
                        });
                        if (file == null) return;
                        using (file)
                        await using (var stream = await file.OpenWriteAsync())
                        {
                            if (stream.CanSeek) stream.SetLength(0);
                            await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                            await writer.WriteAsync(json);
                        }
                        dialog.Close();
                        if (await dialogs.Confirm(owner, L.Get("Views.Diagnostics.ReportTitle"),
                            L.Get("Views.Diagnostics.ReportBody"), L.Get("Views.Diagnostics.ReportOpen")))
                            await ExternalLinks.Open(owner, dialogs, AppInfo.IssueUrl(CurrentPrefill(), null, null));
                    }
                    catch (Exception error)
                    {
                        await dialogs.Message(dialog, L.Get("Views.Diagnostics.SaveErrorTitle"), L.Get("Views.Diagnostics.SaveError", error.Message));
                    }
                    finally { save.IsEnabled = true; }
                });
                var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(20), RowSpacing = 12 };
                var introduction = Ui.Text(L.Get("Views.Diagnostics.ReviewHelp"), foreground: Ui.Muted);
                Grid.SetRow(text, 1);
                var commands = Ui.Row(save, Ui.Button(L.Get("Views.Diagnostics.Cancel"), dialog.Close));
                Grid.SetRow(commands, 2);
                panel.Children.Add(introduction);
                panel.Children.Add(text);
                panel.Children.Add(commands);
                dialog.Content = panel;
                dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) { dialog.Close(); e.Handled = true; } };
                await dialogs.ShowDialog(dialog, owner);
            }
            catch (Exception error)
            {
                await dialogs.Message(owner, L.Get("Views.Diagnostics.PreviewErrorTitle"), L.Get("Views.Diagnostics.PreviewError", error.Message));
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            timer.Stop();
            timer.Tick -= RefreshTick;
        }
    }
}
