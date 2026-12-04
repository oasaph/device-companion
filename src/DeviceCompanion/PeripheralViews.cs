// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace DeviceCompanion
{
    // One rendered device: a switcher chip, an Overview card and a Settings
    // panel. The shell creates one per host profile and never branches on kind.
    internal abstract class PeripheralView
    {
        private readonly Button chip;
        private readonly TextBlock type;
        private readonly TextBlock name;
        private readonly Ellipse dot;

        protected PeripheralView(IPeripheralSession session, Action<PeripheralView> select)
        {
            Session = session ?? throw new ArgumentNullException(nameof(session));
            type = Ui.Text(CategoryLabel(session.Profile.Category), 11, Ui.Muted);
            name = Ui.Text(session.Profile.DisplayName, 14);
            name.FontWeight = FontWeight.SemiBold;
            dot = new Ellipse { Width = 8, Height = 8, Fill = Ui.Muted, VerticalAlignment = VerticalAlignment.Center };
            var text = new StackPanel { Spacing = 2 };
            text.Children.Add(type);
            text.Children.Add(name);
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            content.Children.Add(dot);
            content.Children.Add(text);
            var button = new Button { Content = content, MinHeight = 44 };
            button.Classes.Add("chip");
            AutomationProperties.SetAutomationId(button, "device-chip-" + session.Profile.Id);
            button.Click += delegate { select(this); };
            chip = button;
        }

        internal IPeripheralSession Session { get; }
        internal IPeripheralProfile Profile => Session.Profile;
        internal Button Chip => chip;
        internal bool Selected { get; set; }
        internal abstract Control Card { get; }
        internal abstract Control SettingsPanel { get; }

        internal virtual void Update()
        {
            type.Text = CategoryLabel(Profile.Category);
            name.Text = Profile.DisplayName;
            bool online = Session.State.Connected;
            dot.Fill = online ? Ui.Accent : Ui.Muted;
            AutomationProperties.SetName(chip, L.Get("Shell.DeviceChoice", Profile.DisplayName,
                L.Get(online ? "Shell.DeviceOnline" : "Shell.DeviceOffline")));
            chip.Classes.Set("selected", Selected);
            name.Foreground = Selected ? Brushes.White : Ui.Ink;
            type.Foreground = Selected ? Ui.SidebarMuted : Ui.Muted;
        }

        internal virtual void Dispose() { }

        internal static string CategoryLabel(PeripheralCategory category) => L.Get("Shell.Category" + category);
    }

    // Built-ins keep brand artwork; a descriptor uses a drawn category glyph.
    internal static class PeripheralArtwork
    {
        internal static Control Create(IPeripheralProfile profile)
        {
            Control artwork = profile.UseCategoryGlyph ? new CategoryGlyph(profile.Category)
                : profile.Category == PeripheralCategory.Audio ? new HeadsetArtwork() : (Control)new DeviceArtwork();
            artwork.Width = 78;
            artwork.Height = 128;
            artwork.VerticalAlignment = VerticalAlignment.Center;
            return artwork;
        }
    }

    // A small static drawing: no assets, no animation, themed strokes only.
    internal sealed class CategoryGlyph : Control
    {
        private static readonly Pen Edge = new Pen(Ui.Muted, 2);
        private static readonly Pen Accent = new Pen(Ui.Accent, 2);
        private readonly PeripheralCategory category;

        internal CategoryGlyph(PeripheralCategory category) { this.category = category; }

        public override void Render(DrawingContext context)
        {
            double width = Bounds.Width, height = Bounds.Height;
            var body = new Rect(width * 0.28, height * 0.3, width * 0.44, height * 0.4);
            context.DrawRectangle(Ui.ArtworkShell, Edge, body, 8, 8);
            switch (category)
            {
                case PeripheralCategory.Pointer:
                    context.DrawRectangle(Ui.Muted, null, new Rect(width * 0.47, height * 0.34, width * 0.06, height * 0.2), 3, 3);
                    context.DrawLine(Accent, new Point(width * 0.5, height * 0.35), new Point(width * 0.5, height * 0.42));
                    break;
                case PeripheralCategory.Keyboard:
                    for (int row = 0; row < 2; row++)
                        for (int column = 0; column < 4; column++)
                            context.DrawRectangle(Ui.Muted, null,
                                new Rect(width * 0.33 + column * width * 0.09, height * 0.4 + row * height * 0.1, width * 0.06, height * 0.05));
                    break;
                case PeripheralCategory.Controller:
                    context.DrawEllipse(Ui.Muted, null, new Point(width * 0.38, height * 0.55), width * 0.05, width * 0.05);
                    context.DrawEllipse(Ui.Muted, null, new Point(width * 0.62, height * 0.55), width * 0.05, width * 0.05);
                    context.DrawLine(Accent, new Point(width * 0.48, height * 0.47), new Point(width * 0.52, height * 0.47));
                    break;
                case PeripheralCategory.Audio:
                    context.DrawEllipse(Ui.Muted, null, new Point(width * 0.42, height * 0.28), width * 0.06, width * 0.06);
                    context.DrawEllipse(Ui.Muted, null, new Point(width * 0.58, height * 0.28), width * 0.06, width * 0.06);
                    context.DrawLine(Accent, new Point(width * 0.42, height * 0.28), new Point(width * 0.58, height * 0.28));
                    break;
                default:
                    context.DrawEllipse(null, Accent, new Point(width * 0.5, height * 0.5), width * 0.08, width * 0.08);
                    break;
            }
        }
    }

    // Pointer-only session surface: the verified IF-603 settings editor and the
    // input-test context. History and low-battery notifications stay in the shell.
    internal sealed class PointerView : PeripheralView
    {
        private readonly IPointerSession pointer;
        private readonly PeripheralDefinition profile;
        private readonly InputTester tester;
        private readonly DiagnosticsState diagnostics;
        private readonly Func<CompanionSettings> settings;
        private readonly ViewDialogs dialogs;
        private readonly Window owner;
        private readonly Action openSettings;
        private readonly Action changed;
        private readonly Func<bool> exiting;
        private readonly Func<Task> exit;

        private readonly TextBlock status = Ui.Text(L.Get("Shell.Connecting"), 13, Ui.Muted), freshness = Ui.Text(L.Get("Shell.WaitingRead"), 13, Ui.Muted);
        private readonly TextBlock batteryValue = Ui.Text("—", 28), dpiValue = Ui.Text("—", 28), rateValue = Ui.Text("—", 28);
        private readonly TextBlock details = Ui.Text(""), hardwareStatus = Ui.Text(L.Get("Shell.ReadingSettings"));
        private readonly TextBlock lowBattery = Ui.Text("", 14, Ui.Warning);
        private readonly TextBlock modelName = Ui.Text("", 28, Ui.Ink);
        private readonly CheckBox experimental = new CheckBox { Content = Ui.Text(L.Get("Shell.AcceptRisk")) };
        private NumericUpDown[] dpi = Array.Empty<NumericUpDown>();
        private readonly NumericUpDown stage = Ui.Number(1, 1, 1, 1);
        private readonly ComboBox rate = new ComboBox { MinWidth = 150 };
        private readonly Button refresh, reload, apply;
        private TextBlock[] stageLabels = Array.Empty<TextBlock>();
        private Border[] stageCards = Array.Empty<Border>();
        private readonly WrapPanel dpiFields = new WrapPanel(), stageTiles = new WrapPanel();
        private readonly TextBlock dpiRange = Ui.Text("", 13, Ui.Muted);
        private Control batteryMetric, dpiMetric, pollingMetric, stagesCard, customizeButton;
        private PointerSnapshot snapshot, editorSnapshot;
        private BatteryReading battery = new BatteryReading { Percent = -1 };
        private PointerConnectionState connection = PointerConnectionState.Unknown;
        private PointerTransport transport = PointerTransport.Unknown;
        private PeripheralDefinition editorModel;
        private bool current, stale = true, hardwareDirty, filling, writing, reloadEditor, busy, confirming;
        private int displayedStage, tileStage = -1;
        private DateTime lastRead;

        internal PointerView(IPeripheralSession session, InputTester tester, DiagnosticsState diagnostics,
            Func<CompanionSettings> settings, ViewDialogs dialogs, Window owner, Action openSettings, Action changed,
            Func<bool> exiting, Func<Task> exit, Action<PeripheralView> select)
            : base(session, select)
        {
            pointer = session.Pointer ?? throw new ArgumentException("the session has no pointer surface", nameof(session));
            profile = (PeripheralDefinition)session.Profile;
            this.tester = tester; this.diagnostics = diagnostics; this.settings = settings; this.dialogs = dialogs;
            this.owner = owner; this.openSettings = openSettings; this.changed = changed;
            this.exiting = exiting; this.exit = exit;
            editorModel = profile;
            stage.ValueChanged += delegate { HardwareEdited(); };
            rate.SelectionChanged += delegate { HardwareEdited(); };
            experimental.IsCheckedChanged += delegate { UpdateActions(); };
            refresh = Ui.Button(L.Get("Shell.Refresh"), async () => await Refresh(false));
            reload = Ui.Button(L.Get("Shell.Reload"), async () =>
            {
                if (!hardwareDirty || await this.dialogs.Confirm(owner, L.Get("Shell.DiscardTitle"), L.Get("Shell.DiscardBody"), L.Get("Shell.DiscardReload")))
                    await Refresh(true);
            });
            apply = Ui.Button(L.Get("Shell.Apply"), async () => await ApplyHardware()); Ui.Primary(apply);
            Card = BuildCard();
            Footer = BuildFooter();
            SettingsPanel = BuildSettingsPanel();
            ConfigureHardwareFields(editorModel);
            AutomationProperties.SetName(experimental, L.Get("Shell.AcceptRisk"));
            UpdateActions();
        }

        internal IPointerSession Pointer => pointer;
        internal PointerSnapshot Snapshot => snapshot;
        internal bool Connected => connection == PointerConnectionState.PointerOnline;
        internal bool Current => current;
        internal int DisplayedStage => displayedStage;
        internal DateTime LastRead => lastRead;
        internal BatteryReading Battery => battery;
        internal PointerTransport Transport => transport;
        internal Control Footer { get; }
        internal override Control Card { get; }
        internal override Control SettingsPanel { get; }

        private static Control Metric(string label, TextBlock value, string caption) => Ui.Stat(value, label, caption);

        private string TransportName() => L.Get(transport == PointerTransport.UsbCable ? "Shell.TransportUsb"
            : transport == PointerTransport.WirelessReceiver ? "Shell.TransportWireless"
            : transport == PointerTransport.Bluetooth ? "Shell.TransportBluetooth" : "Shell.TransportUnknown");

        private static string FormatDpi(int[] values) => String.Join(" / ", values.Select(value => value.ToString(L.Culture)));
        private bool HasCapability(PeripheralCapabilities capability) => ((snapshot?.Model ?? Session.Pointer?.ActiveModel ?? editorModel).Capabilities & capability) != 0;

        private Control BuildCard()
        {
            var metrics = new WrapPanel();
            Control[] values =
            {
                batteryMetric = Metric(L.Get("Shell.Battery"), batteryValue, L.Get("Shell.BatteryCaption")),
                dpiMetric = Metric(L.Get("Shell.Sensitivity"), dpiValue, L.Get("Shell.SensitivityCaption")),
                pollingMetric = Metric(L.Get("Shell.Polling"), rateValue, L.Get("Shell.PollingCaption"))
            };
            foreach (Control value in values) metrics.Children.Add(value);
            metrics.SizeChanged += delegate
            {
                double width = metrics.Bounds.Width;
                int columns = width >= 500 ? 3 : width >= 340 ? 2 : 1;
                double tile = Math.Max(150, Math.Floor((width - 16 * (columns - 1)) / columns));
                for (int i = 0; i < values.Length; i++)
                    values[i].Margin = new Thickness(0, 0, i % columns == columns - 1 ? 0 : 16, 8);
                foreach (Control value in values) value.Width = tile;
            };
            lowBattery.IsVisible = false;
            modelName.FontSize = 22;
            var identity = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            identity.Children.Add(Ui.Eyebrow(CategoryLabel(PeripheralCategory.Pointer)));
            identity.Children.Add(modelName);
            identity.Children.Add(StatusRow(status, out Ellipse dot));
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 20 };
            header.Children.Add(PeripheralArtwork.Create(profile));
            Grid.SetColumn(identity, 1);
            header.Children.Add(identity);

            var customize = Ui.Button(L.Get("Shell.Customize"), openSettings);
            Ui.Primary(customize);
            customizeButton = customize;
            details.FontSize = 13;
            details.Foreground = Ui.Muted;
            var actions = new WrapPanel { Orientation = Orientation.Horizontal, Children = { customizeButton } };
            customizeButton.Margin = new Thickness(0, 0, 16, 0);

            var body = new StackPanel { Spacing = 20 };
            body.Children.Add(header);
            body.Children.Add(metrics);
            body.Children.Add(lowBattery);
            body.Children.Add(stagesCard = StagesSection(stageTiles));
            body.Children.Add(actions);
            body.Children.Add(Ui.Disclosure(L.Get("Shell.DeviceDetails"), details));
            return Ui.Card(body);
        }

        private Control BuildFooter()
        {
            var footer = new StackPanel { Spacing = 18 };
            footer.Children.Add(freshness);
            footer.Children.Add(Ui.Row(refresh));
            return footer;
        }

        private Control BuildSettingsPanel()
        {
            var backups = Ui.Button(L.Get("Shell.OpenBackups"), () => OpenBackups(owner));
            var warning = Ui.Text(L.Get("Shell.Experimental"), 14, Ui.Warning);
            warning.FontWeight = FontWeight.SemiBold;
            var warningCard = Ui.Card(Ui.Stack(warning, Ui.Text(L.Get("Shell.RiskSummary"), 13, Ui.Muted)));
            warningCard.Padding = new Thickness(20, 16);
            var dpiHeader = new StackPanel { Spacing = 4 };
            dpiHeader.Children.Add(Ui.CardHeader(L.Get("Shell.SensitivityStages")));
            dpiHeader.Children.Add(dpiRange);
            hardwareStatus.FontSize = 13;
            hardwareStatus.Foreground = Ui.Muted;
            var sensitivity = Ui.Card(Ui.Stack(
                dpiHeader,
                dpiFields,
                Ui.Rule(),
                Ui.Row(Ui.Field(L.Get("Shell.ActiveStage"), stage), Ui.Field(L.Get("Shell.PollingSetting"), rate)),
                Ui.Rule(),
                experimental,
                hardwareStatus,
                Ui.Row(apply, reload, backups)));
            return new StackPanel { Spacing = 18, Children = { warningCard, sensitivity } };
        }

        // Shared with the shell's data card; kept here so the panel stays self-contained.
        internal static void OpenBackups(Window owner)
        {
            try
            {
                string path = System.IO.Path.Combine(AppPaths.DataDirectory, "backups");
                System.IO.Directory.CreateDirectory(path);
                PlatformServices.Current.OpenFolder(path);
            }
            catch (Exception error) { _ = Ui.Message(owner, L.Get("Shell.BackupsError"), error.Message); }
        }

        private static Control StatusRow(TextBlock text, out Ellipse dot)
        {
            dot = new Ellipse { Width = 7, Height = 7, Fill = Ui.Muted, VerticalAlignment = VerticalAlignment.Center };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(dot);
            row.Children.Add(text);
            return row;
        }

        private Control StagesSection(Control tiles)
        {
            var title = Ui.Text(L.Get("Shell.DpiStages"), 14);
            title.FontWeight = FontWeight.SemiBold;
            var section = new StackPanel { Spacing = 12 };
            section.Children.Add(new Border { Height = 1, Background = Ui.Stroke });
            section.Children.Add(title);
            section.Children.Add(tiles);
            return section;
        }

        internal void ConfigureHardwareFields(PeripheralDefinition model)
        {
            filling = true;
            editorModel = model;
            PeripheralSettings limits = model.Settings;
            dpiFields.Children.Clear(); stageTiles.Children.Clear();
            dpi = new NumericUpDown[limits.StageCount];
            stageLabels = new TextBlock[limits.StageCount]; stageCards = new Border[limits.StageCount];
            for (int i = 0; i < limits.StageCount; i++)
            {
                dpi[i] = Ui.Number(limits.DpiMinimum, limits.DpiMaximum, limits.DpiStep, limits.DpiMinimum);
                dpi[i].ValueChanged += delegate { HardwareEdited(); };
                Control field = Ui.Field(L.Get("Shell.StageDpi", i + 1), dpi[i]);
                field.Margin = new Thickness(0, 0, 16, 16); dpiFields.Children.Add(field);
                stageLabels[i] = Ui.Text(L.Get("Shell.Stage", i + 1));
                stageCards[i] = new Border { Child = stageLabels[i], Padding = new Thickness(12, 8), Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(6), Background = Ui.Surface };
                stageTiles.Children.Add(stageCards[i]);
            }
            stage.Maximum = limits.StageCount;
            rate.ItemsSource = limits.PollingRates.Select(value => L.Get("Shell.Hertz", value)).ToArray();
            rate.SelectedIndex = 0;
            dpiRange.Text = L.Get("Shell.DpiRange", limits.DpiMinimum, limits.DpiMaximum, limits.DpiStep);
            tileStage = -1;
            filling = false;
        }

        private void FillEditor(PointerSnapshot value)
        {
            PeripheralSettings limits = value.Model.Settings;
            if (value.Dpi.Length != limits.StageCount || value.Dpi.Any(x => x < limits.DpiMinimum || x > limits.DpiMaximum || x % limits.DpiStep != 0))
            { editorSnapshot = null; hardwareStatus.Text = L.Get("Shell.UnsupportedDpi"); return; }
            if (editorModel.Id != value.Model.Id) ConfigureHardwareFields(value.Model);
            filling = true; for (int i = 0; i < dpi.Length; i++) dpi[i].Value = value.Dpi[i]; stage.Value = value.ActiveStage; rate.SelectedIndex = value.PollingCode - 1; editorSnapshot = value; hardwareDirty = false; filling = false;
        }

        private bool EditorMatches() => current && connection == PointerConnectionState.PointerOnline && !stale && snapshot != null && editorSnapshot != null && HasCapability(PeripheralCapabilities.Settings) && snapshot.Model.SupportsSettingsWrites(snapshot.Transport, snapshot.Firmware) && snapshot.Model.Id == editorModel.Id && snapshot.Transport == editorSnapshot.Transport && snapshot.PhysicalId == editorSnapshot.PhysicalId && snapshot.DevicePath == editorSnapshot.DevicePath && snapshot.Firmware == editorSnapshot.Firmware && snapshot.RawSettings.SequenceEqual(editorSnapshot.RawSettings) && (!PlatformServices.Current.RequiresContinuousSessionForWrites || (settings().LiveUpdates && snapshot.SessionIdentity != null && ReferenceEquals(snapshot.SessionIdentity, editorSnapshot.SessionIdentity)));

        private void HardwareEdited()
        {
            if (filling) return;
            hardwareDirty = editorSnapshot == null || stage.Value != displayedStage || rate.SelectedIndex + 1 != editorSnapshot.PollingCode;
            if (editorSnapshot != null) for (int i = 0; i < dpi.Length; i++) hardwareDirty |= dpi[i].Value != editorSnapshot.Dpi[i];
            UpdateActions();
        }

        internal void UpdateActions()
        {
            tester.UpdateDpiContext(settings().LiveUpdates && current && snapshot != null && snapshot.SupportsDpiNotifications && connection == PointerConnectionState.PointerOnline, displayedStage, transport == PointerTransport.UsbCable, transport == PointerTransport.Bluetooth);
            apply.IsEnabled = !busy && !confirming && experimental.IsChecked == true && hardwareDirty && EditorMatches();
            refresh.IsEnabled = !busy && !confirming;
            reload.IsEnabled = !busy && !confirming && transport != PointerTransport.Bluetooth;
            bool editable = !writing && transport != PointerTransport.Bluetooth && HasCapability(PeripheralCapabilities.Settings);
            foreach (NumericUpDown field in dpi) field.IsEnabled = editable && HasCapability(PeripheralCapabilities.Dpi);
            stage.IsEnabled = editable && HasCapability(PeripheralCapabilities.Dpi); rate.IsEnabled = editable && HasCapability(PeripheralCapabilities.Polling); experimental.IsEnabled = editable;
            batteryMetric.IsVisible = transport != PointerTransport.Bluetooth && HasCapability(PeripheralCapabilities.Battery);
            dpiMetric.IsVisible = stagesCard.IsVisible = transport != PointerTransport.Bluetooth && HasCapability(PeripheralCapabilities.Dpi);
            pollingMetric.IsVisible = transport != PointerTransport.Bluetooth && HasCapability(PeripheralCapabilities.Polling);
            customizeButton.IsEnabled = transport != PointerTransport.Bluetooth && HasCapability(PeripheralCapabilities.Settings);
            tester.IsEnabled = HasCapability(PeripheralCapabilities.InputTester);
            if (!writing) hardwareStatus.Text = transport == PointerTransport.Bluetooth && !current ? L.Get("Shell.BluetoothNoSettings") : PlatformServices.Current.RequiresContinuousSessionForWrites && !settings().LiveUpdates ? L.Get("Desktop.LinuxWriteNeedsLive") : !HasCapability(PeripheralCapabilities.Settings) ? L.Get("Shell.UnsupportedSettings") : !current ? L.Get("Shell.NeedFresh") : snapshot == null || !snapshot.Model.SupportsSettingsWrites(snapshot.Transport, snapshot.Firmware) ? L.Get("Shell.UnverifiedFirmware") : editorSnapshot == null ? L.Get("Shell.UnsupportedSettings") : stale ? L.Get("Shell.Reconciling") : hardwareDirty && !EditorMatches() ? L.Get("Shell.ChangedWhileEditing") : hardwareDirty ? L.Get("Shell.HardwareUnsaved") : L.Get("Shell.HardwareSynced");
            UpdateFreshness();
        }

        internal void AcceptSnapshot(PointerSnapshot value)
        {
            if (connection != PointerConnectionState.PointerOnline) return;
            current = true; snapshot = value; transport = value.Transport; diagnostics.ReadSucceeded(); displayedStage = value.ActiveStage;
            battery = new BatteryReading { ModelId = value.Model.Id, Percent = value.BatteryPercent, Charging = value.Charging, ObservedAt = value.ObservedAt };
            stale = false; lastRead = value.ObservedAt;
            if (reloadEditor || !hardwareDirty) FillEditor(value); reloadEditor = false; PresentSnapshot(); UpdateActions();
            tester.UpdateDpiContext(settings().LiveUpdates && current && value.SupportsDpiNotifications, displayedStage, transport == PointerTransport.UsbCable);
            changed();
        }

        internal void AcceptStage(int value)
        {
            if (!current || snapshot == null || connection != PointerConnectionState.PointerOnline) return;
            diagnostics.Stage(); displayedStage = value; stale = true; PresentSnapshot(); if (!hardwareDirty) { filling = true; stage.Value = value; filling = false; } UpdateActions();
            tester.ObserveDpiStage(value);
            changed();
        }

        internal void AcceptBattery(BatteryReading value)
        {
            if (!current || snapshot == null || connection != PointerConnectionState.PointerOnline || (!String.IsNullOrEmpty(value.ModelId) && value.ModelId != snapshot.Model.Id)) return;
            if (String.IsNullOrEmpty(value.ModelId)) value.ModelId = snapshot.Model.Id;
            battery = value; diagnostics.Battery(value.IsNotification); PresentSnapshot();
            changed();
        }

        internal void AcceptConnection(ConnectionReading reading)
        {
            transport = reading.Transport;
            bool changedState = connection != reading.State;
            connection = reading.State;
            if (!changedState && (connection != PointerConnectionState.PointerOnline || current)) { changed(); return; }
            current = false; stale = true;
            PresentConnection(); UpdateActions();
            changed();
        }

        internal void MarkPaused()
        {
            current = false; stale = true;
            PresentConnection();
            status.Text = L.Get("Shell.LivePausedStatus");
            UpdateActions();
        }

        internal void AcceptUnavailable(string error)
        {
            details.Text = L.Get("Shell.RetryLive", error); UpdateActions();
            changed();
        }

        private void PresentConnection()
        {
            if (transport == PointerTransport.Bluetooth)
            {
                status.Text = L.Get(connection == PointerConnectionState.PointerOnline ? "Shell.BluetoothOnline" : "Shell.BluetoothOffline");
                batteryValue.Text = "—"; dpiValue.Text = "—"; rateValue.Text = "—";
                lowBattery.IsVisible = false;
                details.Text = L.Get("Shell.BluetoothInputOnly");
                return;
            }
            status.Text = connection switch
            {
                PointerConnectionState.PointerOffline => transport == PointerTransport.UsbCable ? L.Get("Shell.CableOffline") : L.Get("Shell.ReceiverOffline"),
                PointerConnectionState.ReceiverMissing => L.Get("Shell.Missing"),
                PointerConnectionState.ReceiverUnavailable => L.Get("Shell.Unavailable"),
                PointerConnectionState.PointerOnline => L.Get("Shell.OnlineRefreshing"),
                _ => L.Get("Shell.CheckingConnection")
            };
            batteryValue.Text = battery.Percent < 0 ? "—" : L.Get("Shell.BatteryLastKnown", battery.Percent);
            dpiValue.Text = snapshot == null || displayedStage < 1 || displayedStage > snapshot.Dpi.Length ? "—" : L.Get("Shell.DpiLastKnown", snapshot.Dpi[displayedStage - 1]); rateValue.Text = "—";
            details.Text = L.Get("Shell.ConnectHelp");
        }

        private void PresentSnapshot()
        {
            PeripheralDefinition model = snapshot.Model;
            modelName.Text = model.DisplayName;
            status.Text = L.Get(battery.Charging ? "Shell.OnlineCharging" : "Shell.Online", TransportName());
            batteryValue.Text = battery.Percent < 0 ? "—" : L.Get("Shell.Percent", battery.Percent);
            dpiValue.Text = displayedStage < 1 || displayedStage > snapshot.Dpi.Length ? "—" : L.Get("Shell.Dpi", snapshot.Dpi[displayedStage - 1]);
            rateValue.Text = snapshot.PollingCode < 1 || snapshot.PollingCode > model.Settings.PollingRates.Count ? "—" : L.Get("Shell.Hertz", model.Settings.PollingRates[snapshot.PollingCode - 1]);
            details.Text = L.Get("Shell.DeviceReadings", TransportName(), displayedStage, model.Settings.StageCount, FormatDpi(snapshot.Dpi), snapshot.Firmware);
            bool low = HasCapability(PeripheralCapabilities.Battery) && battery.Percent >= 0 && battery.Percent <= settings().LowBatteryThreshold && !battery.Charging;
            lowBattery.Text = low ? L.Get("Shell.BatteryLowBody", battery.Percent) : "";
            lowBattery.IsVisible = low;
            UpdateStageTiles();
        }

        private void UpdateStageTiles()
        {
            if (tileStage == displayedStage) return;
            tileStage = displayedStage;
            for (int i = 0; i < stageLabels.Length; i++)
            {
                bool selected = displayedStage == i + 1;
                stageLabels[i].Text = L.Get(selected ? "Shell.StageActive" : "Shell.Stage", i + 1);
                stageLabels[i].Foreground = selected ? Brushes.White : Ui.Ink;
                stageCards[i].Background = selected ? Ui.Accent : Ui.Surface;
            }
        }

        internal void UpdateFreshness()
        {
            string reading = lastRead == default ? L.Get("Shell.NoRead") : L.Get("Shell.ReadAge", Math.Max(0, (int)(DateTime.UtcNow - lastRead).TotalSeconds));
            freshness.Text = L.Get(busy ? "Shell.FreshnessRefreshing" : "Shell.Freshness", reading, L.Get(settings().LiveUpdates ? "Shell.LiveOn" : "Shell.LivePaused"), L.Get(current ? "Shell.ReadingsCurrent" : "Shell.ReadingsLastKnown"));
        }

        internal async Task Refresh(bool fill)
        {
            if (busy || confirming || exiting()) return;
            busy = true; reloadEditor = fill; UpdateActions();
            try { await Session.RefreshAsync(); }
            catch (Exception error) { reloadEditor = false; details.Text = L.Get("Shell.RefreshError", error.Message); }
            finally { busy = false; UpdateActions(); if (exiting()) await exit(); }
        }

        private async Task ApplyHardware()
        {
            if (busy || confirming || !hardwareDirty || experimental.IsChecked != true || !EditorMatches()) return;
            PeripheralSettings limits = editorModel.Settings;
            if (dpi.Any(x => x.Value == null || x.Value < limits.DpiMinimum || x.Value > limits.DpiMaximum || x.Value % limits.DpiStep != 0) || stage.Value == null || stage.Value < 1 || stage.Value > limits.StageCount || stage.Value != Decimal.Truncate(stage.Value.Value))
            { await dialogs.Message(owner, L.Get("Shell.CheckValues"), L.Get("Shell.CheckValuesBody", limits.DpiMinimum, limits.DpiMaximum, limits.DpiStep, limits.StageCount)); return; }
            int[] requested = dpi.Select(x => (int)x.Value.Value).ToArray(); int selectedStage = (int)stage.Value.Value, selectedRate = rate.SelectedIndex + 1; PointerSnapshot expected = editorSnapshot;
            confirming = true; UpdateActions(); bool accepted;
            try { accepted = await dialogs.Confirm(owner, L.Get("Shell.ApplyTitle", editorModel.DisplayName), L.Get("Shell.ApplyBody", TransportName(), FormatDpi(requested), selectedStage, rate.SelectedItem), L.Get("Shell.WriteSettings")); }
            finally { confirming = false; UpdateActions(); }
            if (!accepted || exiting())
            {
                if (!accepted && !exiting()) diagnostics.Write(DiagnosticLevel.Info, "settings", "write-declined", "write declined", L.Get("Views.Diagnostics.WriteDeclined"));
                if (exiting()) await exit();
                return;
            }
            if (!EditorMatches() || !ReferenceEquals(expected, editorSnapshot)) { await dialogs.Message(owner, L.Get("Shell.SettingsChanged"), L.Get("Shell.ChangedDuringConfirmation")); return; }
            busy = writing = true; UpdateActions(); hardwareStatus.Text = L.Get("Shell.Writing");
            diagnostics.Write(DiagnosticLevel.Info, "settings", "write-started", "stage=" + selectedStage + " polling=" + selectedRate + " presets=" + requested.Length,
                L.Get("Views.Diagnostics.WriteStarted", selectedStage, selectedRate, requested.Length));
            long writeStarted = Environment.TickCount64;
            try
            {
                reloadEditor = true;
                await pointer.ApplyAsync(expected, requested, selectedStage, selectedRate);
                long elapsed = Math.Max(0, Environment.TickCount64 - writeStarted);
                diagnostics.NoteSettingsWrite(true);
                diagnostics.Write(DiagnosticLevel.Info, "settings", "write-verified", "elapsed=" + elapsed, L.Get("Views.Diagnostics.WriteVerified", elapsed));
                await dialogs.Message(owner, L.Get("Shell.WriteVerified"), L.Get("Shell.WriteVerifiedBody"));
            }
            catch (Exception error)
            {
                long elapsed = Math.Max(0, Environment.TickCount64 - writeStarted);
                diagnostics.NoteSettingsWrite(false);
                diagnostics.Write(DiagnosticLevel.Warning, "settings", "write-failed", DiagnosticFault.Detail(error) + " elapsed=" + elapsed, L.Get("Views.Diagnostics.WriteFailed", elapsed));
                snapshot = editorSnapshot = null; current = false; stale = true; reloadEditor = false; UpdateActions();
                await dialogs.Message(owner, L.Get("Shell.WriteUnconfirmed"), L.Get("Shell.WriteUnconfirmedBody", error.Message));
            }
            finally { busy = writing = false; UpdateActions(); if (exiting()) await exit(); }
        }
    }

    // G535 audio surface: battery, charging and the write-only settings.
    internal sealed class AudioView : PeripheralView
    {
        private readonly IAudioSession audio;
        private readonly HeadsetDefinition profile;
        private readonly TextBlock model = Ui.Text("", 18), value = Ui.Text("—", 28), status = Ui.Text(L.Get("Shell.HeadsetNotConnected"), 13, Ui.Muted);
        private readonly TextBlock settingsValue = Ui.Text("—", 28), settingsStatus = Ui.Text(L.Get("Shell.HeadsetNotConnected"), 13, Ui.Muted);
        private readonly Slider mic = new Slider { Minimum = 0, Maximum = 100, Value = 0, TickFrequency = 5, IsSnapToTickEnabled = true, Width = 220 };
        private readonly TextBlock micValue = Ui.Text("0", 12, Ui.Muted);
        private readonly ComboBox autoOff = new ComboBox { MinWidth = 140 };
        private readonly Button apply;
        private readonly TextBlock applyStatus = Ui.Text("", 12, Ui.Muted);
        private bool connected;

        internal AudioView(IPeripheralSession session, Action openSettings, Action<PeripheralView> select) : base(session, select)
        {
            audio = session.Audio ?? throw new ArgumentException("the session has no audio surface", nameof(session));
            profile = (HeadsetDefinition)session.Profile;
            model.Text = profile.DisplayName;
            model.FontSize = 22;
            foreach (int minutes in profile.Audio.AutoOffMinutes)
                autoOff.Items.Add(L.Get(minutes == 0 ? "Shell.HeadsetAutoOffNever" : "Shell.HeadsetMinutes", minutes));
            autoOff.SelectedIndex = profile.Audio.AutoOffMinutes.Count - 1;
            mic.Minimum = profile.Audio.MicPassthroughMinimum;
            mic.Maximum = profile.Audio.MicPassthroughMaximum;
            mic.ValueChanged += delegate
            {
                micValue.Text = ((int)mic.Value).ToString(L.Culture);
                if (connected) applyStatus.Text = "";
            };
            autoOff.SelectionChanged += delegate { if (connected) applyStatus.Text = ""; };
            apply = Ui.Button(L.Get("Shell.ApplyHeadset"), async () => await ApplySettings());
            apply.IsEnabled = false; mic.IsEnabled = false; autoOff.IsEnabled = false;
            applyStatus.Text = L.Get("Shell.HeadsetDisconnected");
            Card = BuildCard(openSettings);
            SettingsPanel = BuildSettingsPanel();
        }

        internal override Control Card { get; }
        internal override Control SettingsPanel { get; }
        internal bool Connected => connected;
        internal int Percent => Session.State.BatteryPercent;
        internal bool Charging => Session.State.Charging;

        private Control BuildCard(Action openSettings)
        {
            var identity = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            identity.Children.Add(Ui.Eyebrow(CategoryLabel(PeripheralCategory.Audio)));
            identity.Children.Add(model);
            var dot = new Ellipse { Width = 7, Height = 7, Fill = Ui.Muted, VerticalAlignment = VerticalAlignment.Center };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center, Children = { dot, status, Ui.Text("·", 13, Ui.Muted), Ui.Text(L.Get("Shell.HeadsetTransport"), 13, Ui.Muted) } };
            identity.Children.Add(row);
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 20 };
            header.Children.Add(PeripheralArtwork.Create(profile));
            Grid.SetColumn(identity, 1);
            header.Children.Add(identity);

            var metrics = new WrapPanel();
            Control battery = Ui.Stat(value, L.Get("Shell.Battery"), L.Get("Shell.BatteryCaption"));
            battery.Margin = new Thickness(0, 0, 40, 4);
            metrics.Children.Add(battery);
            var settings = Ui.Button(L.Get("Shell.OpenSettings"), openSettings);
            Ui.Primary(settings);
            var body = new StackPanel { Spacing = 20, Children = { header, metrics, new WrapPanel { Orientation = Orientation.Horizontal, Children = { settings } } } };
            return Ui.Card(body);
        }

        private Control BuildSettingsPanel()
        {
            var micLabel = Ui.Text(L.Get("Shell.MicPassthrough"), 13);
            micLabel.FontWeight = FontWeight.SemiBold;
            var micBlock = new StackPanel { Spacing = 6, Children = { micLabel, Ui.Row(mic, micValue),
                Ui.Text(L.Get("Shell.MicPassthroughCaption"), 12, Ui.Muted),
                Ui.Text(L.Get("Shell.MicPassthroughNote"), 12, Ui.Muted) } };
            var state = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7,
                Children = { settingsStatus, Ui.Text("·", 13, Ui.Muted), Ui.Text(L.Get("Shell.HeadsetTransport"), 13, Ui.Muted) } };
            return Ui.Card(Ui.Stack(
                Ui.CardHeader(L.Get("Shell.HeadsetSettings"), L.Get("Shell.HeadsetWriteOnly")),
                Ui.Stat(settingsValue, L.Get("Shell.Battery")),
                state,
                Ui.Rule(),
                micBlock,
                Ui.Field(L.Get("Shell.AutoOff"), autoOff),
                Ui.Row(apply, applyStatus)));
        }

        internal void AcceptReading(HeadsetReading reading)
        {
            connected = true;
            model.Text = profile.DisplayName;
            value.Text = reading.Percent < 0 ? "—" : L.Get("Shell.Percent", reading.Percent);
            status.Text = L.Get(reading.Charging ? "Shell.HeadsetCharging" : "Shell.HeadsetOnBattery");
            settingsValue.Text = value.Text;
            settingsStatus.Text = status.Text;
            mic.IsEnabled = autoOff.IsEnabled = apply.IsEnabled = true;
        }

        internal void AcceptConnection(HeadsetConnection reading)
        {
            connected = reading.Connected;
            if (connected)
            {
                status.Text = L.Get("Shell.HeadsetConnected");
                settingsStatus.Text = L.Get("Shell.HeadsetConnected");
                applyStatus.Text = "";
            }
            else
            {
                value.Text = "—"; settingsValue.Text = "—";
                status.Text = L.Get("Shell.HeadsetNotConnected");
                settingsStatus.Text = L.Get("Shell.HeadsetNotConnected");
                applyStatus.Text = L.Get("Shell.HeadsetDisconnected");
            }
            mic.IsEnabled = autoOff.IsEnabled = apply.IsEnabled = connected;
        }

        private async Task ApplySettings()
        {
            apply.IsEnabled = false;
            applyStatus.Text = L.Get("Shell.HeadsetApplying");
            try
            {
                int minutes = profile.Audio.AutoOffMinutes[Math.Max(0, autoOff.SelectedIndex)];
                await audio.ApplyAsync((int)mic.Value, minutes);
                applyStatus.Text = L.Get("Shell.HeadsetApplied");
            }
            catch (Exception error) { applyStatus.Text = L.Get("Shell.HeadsetApplyFailed", error.Message); }
            finally { apply.IsEnabled = connected; }
        }
    }

    // Descriptor surface: read-only battery and charging, no actions but settings.
    internal sealed class DescriptorView : PeripheralView
    {
        private readonly DescriptorDefinition definition;
        private readonly TextBlock name = Ui.Text("", 22), status = Ui.Text(L.Get("Shell.DeviceOffline"), 13, Ui.Muted), value = Ui.Text("—", 28);
        private readonly TextBlock panelStatus = Ui.Text(L.Get("Shell.DeviceOffline"), 13, Ui.Muted);

        internal DescriptorView(IPeripheralSession session, Action openSettings, Action<IPeripheralSession> openDevicesFolder, Action<PeripheralView> select)
            : base(session, select)
        {
            definition = (DescriptorDefinition)session.Profile;
            name.Text = definition.DisplayName;
            var identity = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            identity.Children.Add(Ui.Eyebrow(CategoryLabel(definition.Category)));
            identity.Children.Add(name);
            identity.Children.Add(status);
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 20 };
            header.Children.Add(PeripheralArtwork.Create(definition));
            Grid.SetColumn(identity, 1);
            header.Children.Add(identity);

            var metrics = new WrapPanel();
            Control battery = Ui.Stat(value, L.Get("Shell.Battery"), L.Get("Shell.BatteryCaption"));
            battery.Margin = new Thickness(0, 0, 40, 4);
            metrics.Children.Add(battery);
            var body = new StackPanel { Spacing = 20, Children = {
                header, metrics,
                Ui.Text(L.Get("Shell.PluginReadOnly"), 13, Ui.Muted),
                new WrapPanel { Orientation = Orientation.Horizontal, Children = { Ui.Button(L.Get("Shell.OpenSettings"), openSettings) } } } };
            Card = Ui.Card(body);
            SettingsPanel = Ui.Card(Ui.Stack(
                Ui.CardHeader(definition.DisplayName, L.Get("Shell.PluginReadOnly")),
                Ui.Text(CategoryLabel(definition.Category), 14),
                Ui.Text(L.Get("Shell.DescriptorFile", definition.SourceFile), 13, Ui.Muted),
                panelStatus,
                Ui.Text(L.Get("Shell.DescriptorReadOnlyNote"), 13, Ui.Muted),
                Ui.Text(L.Get("Shell.DescriptorPollNote"), 13, Ui.Muted),
                Ui.Button(L.Get("Shell.OpenDevicesFolder"), () => openDevicesFolder(Session))));
        }

        internal override Control Card { get; }
        internal override Control SettingsPanel { get; }

        internal override void Update()
        {
            base.Update();
            bool online = Session.State.Connected;
            status.Text = L.Get(online ? "Shell.DeviceOnline" : "Shell.DeviceOffline");
            panelStatus.Text = status.Text;
            value.Text = online && Session.State.BatteryPercent >= 0 ? L.Get("Shell.Percent", Session.State.BatteryPercent) : "—";
        }
    }
}
