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
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace DeviceCompanion
{
    [DataContract] internal sealed class DiagnosticEvent
    {
        [DataMember] public DateTime Utc;
        [DataMember] public string Kind;
        [DataMember] public string Detail;
        // Display text is session-only; exported event fields remain invariant.
        internal string DisplayDetail;
    }
    [DataContract] internal sealed class SupportReport
    {
        [DataMember] public int Schema=1;
        [DataMember] public string Application=AppIdentity.Name;
        [DataMember] public string Runtime;
        [DataMember] public string Platform;
        [DataMember] public DateTime ExportedUtc;
        [DataMember] public long FullReads,DpiEvents,BatteryEvents,UnavailableEvents;
        [DataMember] public string Connection;
        [DataMember] public bool LiveUpdates,MappingsEnabled;
        [DataMember] public int ReconciliationSeconds,ProfileCount,BatteryPercent,ActiveStage,PollingCode;
        [DataMember] public bool Charging;
        [DataMember] public bool TelemetryCurrent;
        [DataMember] public string Transport;
        [DataMember] public int[] Dpi;
        [DataMember] public List<DiagnosticEvent> Timeline;
        [DataMember] public string Exclusions="No device paths/identifiers, firmware string, process names, application profiles, keyboard/mouse activity, raw packets or history samples. No upload is performed.";
    }
    internal sealed class DiagnosticsState
    {
        private readonly Queue<DiagnosticEvent> timeline = new Queue<DiagnosticEvent>();
        internal long FullReads,DpiEvents,BatteryEvents,UnavailableEvents;
        internal string Connection="Starting";
        internal event EventHandler Changed;
        internal void Record(string kind,string safeDetail,string displayDetail)
        {
            timeline.Enqueue(new DiagnosticEvent{Utc=DateTime.UtcNow,Kind=kind,Detail=safeDetail,DisplayDetail=displayDetail});
            while(timeline.Count>200)timeline.Dequeue();
            if(Changed!=null)Changed(this,EventArgs.Empty);
        }
        internal void ReadSucceeded()
        {
            FullReads++;
            if(Changed!=null)Changed(this,EventArgs.Empty);
        }
        internal void Failed()
        {
            UnavailableEvents++;
            if(Connection!="Unavailable"){Connection="Unavailable";Record("connection","No usable device response; reconnect pending", L.Get("Views.Diagnostics.ReconnectPending"));
            }
            else if(Changed!=null)Changed(this,EventArgs.Empty);
        }
        internal void SetConnection(MouseConnectionState state)
        {
            string value = state.ToString();
            if(Connection == value)return;
            Connection=value;
            Record("connection", value, ConnectionLabel(value));
        }
        internal void Battery(bool notification){if(notification)BatteryEvents++;if(Changed!=null)Changed(this,EventArgs.Empty);}
        internal void Stage(){DpiEvents++;if(Changed!=null)Changed(this,EventArgs.Empty);}
        internal string Display()
        {
            var text=new StringBuilder();
            text.AppendLine(L.Get("Views.Diagnostics.TimelineHeading")).AppendLine();
            foreach(var item in timeline)
                text.AppendLine(L.Get("Views.Diagnostics.TimelineRow", item.Utc.ToLocalTime(), EventKind(item.Kind), item.DisplayDetail));
            return text.ToString();
        }

        internal static string ConnectionLabel(string connection) => connection switch
        {
            "MouseOnline" => L.Get("Views.Connection.MouseOnline"),
            "MouseOffline" => L.Get("Views.Connection.MouseOffline"),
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

        private static string EventKind(string kind) => kind switch
        {
            "connection" => L.Get("Views.Diagnostics.Kind.connection"),
            "transport" => L.Get("Views.Diagnostics.Kind.transport"),
            "tester" => L.Get("Views.Diagnostics.Kind.tester"),
            "profile" => L.Get("Views.Diagnostics.Kind.profile"),
            "input" => L.Get("Views.Diagnostics.Kind.input"),
            "history" => L.Get("Views.Diagnostics.Kind.history"),
            "lifecycle" => L.Get("Views.Diagnostics.Kind.lifecycle"),
            "startup" => L.Get("Views.Diagnostics.Kind.startup"),
            _ => L.Get("Views.Diagnostics.Kind.Other")
        };

        internal string CreateSupportJson(CompanionSettings settings,MouseSnapshot snapshot,BatteryReading battery,int activeStage,bool telemetryCurrent = false,MouseTransport transport = MouseTransport.Unknown)
        {
            var report=new SupportReport{Runtime=Environment.Version.ToString(),Platform=Environment.OSVersion.VersionString,ExportedUtc=DateTime.UtcNow,
                FullReads=FullReads,DpiEvents=DpiEvents,BatteryEvents=BatteryEvents,UnavailableEvents=UnavailableEvents,Connection=Connection,
                LiveUpdates=settings.LiveUpdates,MappingsEnabled=settings.Enabled,ReconciliationSeconds=settings.ReconciliationSeconds,ProfileCount=settings.Profiles.Count,
                BatteryPercent=battery.Percent,Charging=battery.Charging,TelemetryCurrent=telemetryCurrent,Transport=snapshot==null?transport.ToString():snapshot.Transport.ToString(),ActiveStage=activeStage,PollingCode=snapshot==null?0:snapshot.PollingCode,
                Dpi=snapshot==null?null:(int[])snapshot.Dpi.Clone(),Timeline=new List<DiagnosticEvent>(timeline)};
            using(var stream=new MemoryStream()){new DataContractJsonSerializer(typeof(SupportReport)).WriteObject(stream,report);return Encoding.UTF8.GetString(stream.ToArray());}
        }
    }

    internal sealed class DiagnosticsView : UserControl, IDisposable
    {
        private readonly TextBox output = new TextBox { AcceptsReturn = true, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 160, MaxHeight = 360 };
        private readonly TextBlock summary = Ui.Text("", 20);
        private readonly TextBlock fullReads = Ui.Text("0", 28, Ui.Accent);
        private readonly TextBlock dpiEvents = Ui.Text("0", 28, Ui.Accent);
        private readonly TextBlock batteryEvents = Ui.Text("0", 28, Ui.Accent);
        private readonly TextBlock unavailableEvents = Ui.Text("0", 28, Ui.Ink);
        private readonly TextBlock feedback = Ui.Text("", foreground: Ui.Muted);
        private string lastTimeline;
        private readonly DiagnosticsState state;
        private readonly Func<string> export;
        private readonly Func<Task> retry;
        private readonly ViewDialogs dialogs;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly Button reconnect;
        private readonly Button pause;
        private bool paused, disposed;

        internal DiagnosticsView(DiagnosticsState state, Func<string> export, Func<Task> retry, ViewDialogs dialogs = null)
        {
            this.state = state;
            this.export = export;
            this.retry = retry;
            this.dialogs = dialogs ?? ViewDialogs.Default;
            reconnect = Ui.Button(L.Get("Views.Diagnostics.Retry"), async () => await Retry());
            pause = Ui.Button(L.Get("Views.Diagnostics.Pause"), ToggleTimeline);
            AutomationProperties.SetName(output, L.Get("Views.Diagnostics.TimelineName"));
            summary.FontWeight = FontWeight.SemiBold;
            feedback.IsVisible = false;
            var counters = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 10, RowSpacing = 10 };
            counters.Children.Add(Counter(L.Get("Views.Diagnostics.FullReads"), fullReads));
            var dpiCard = Counter(L.Get("Views.Diagnostics.DpiEvents"), dpiEvents);
            Grid.SetColumn(dpiCard, 1);
            counters.Children.Add(dpiCard);
            var batteryCard = Counter(L.Get("Views.Diagnostics.BatteryEvents"), batteryEvents);
            Grid.SetRow(batteryCard, 1);
            counters.Children.Add(batteryCard);
            var unavailableCard = Counter(L.Get("Views.Diagnostics.Unavailable"), unavailableEvents);
            Grid.SetColumn(unavailableCard, 1);
            Grid.SetRow(unavailableCard, 1);
            counters.Children.Add(unavailableCard);
            Content = Ui.Scroll(Ui.Stack(
                Ui.Text(L.Get("Views.Diagnostics.Title"), 28),
                Ui.Row(Ui.Button(L.Get("Views.Diagnostics.Preview"), async () => await Export()), Ui.Button(L.Get("Views.Diagnostics.LocalData"), async () => await OpenLocalData()), Ui.Button(L.Get("Views.Diagnostics.Report"), async () => await Report())),
                Ui.Text(L.Get("Views.Diagnostics.Privacy"), 13, Ui.Muted),
                Ui.Card(Ui.Stack(Ui.Text(L.Get("Views.Diagnostics.Connection"), 13, Ui.Muted), summary,
                    Ui.Text(L.Get("Views.Diagnostics.ConnectionHelp"), foreground: Ui.Muted),
                    Ui.Row(reconnect), feedback)),
                counters,
                Ui.Text(L.Get("Views.Diagnostics.SessionHelp"), 13, Ui.Muted),
                Ui.Card(Ui.Stack(Ui.Row(Ui.Text(L.Get("Views.Diagnostics.Timeline"), 20), pause), output))));
            timer.Tick += RefreshTick;
            RefreshText();
        }

        private static Border Counter(string label, TextBlock value)
        {
            value.FontWeight = FontWeight.SemiBold;
            var content = Ui.Stack(value, Ui.Text(label, 13, Ui.Muted));
            content.Spacing = 2;
            var card = Ui.Card(content);
            card.Padding = new Thickness(14, 10);
            return card;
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
            string value = state.Display();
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
            await ExternalLinks.Open(owner, dialogs, AppInfo.IssueUrl(state.Display()));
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
                            await ExternalLinks.Open(owner, dialogs, AppInfo.NewIssueUrl);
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
