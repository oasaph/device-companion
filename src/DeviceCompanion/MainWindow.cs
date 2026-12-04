// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace DeviceCompanion
{
    public sealed partial class MainWindow : Window
    {
        private CompanionSettings settings;
        private readonly PointerMonitor monitor;
        private readonly IHeadsetMonitor headset;
        private readonly DeviceAdmission admission;
        private readonly BatteryHistoryStore history;
        private readonly DiagnosticsState diagnostics;
        private readonly IInputMappingController input;
        private readonly InputTester tester;
#if DEVICE_WINDOWS
        private readonly ProfileToast profileToast = new ProfileToast();
#endif
        private readonly BatteryNotification batteryNotification = new BatteryNotification();
        private readonly ProfileEditor profiles;
        private readonly BatteryHistoryView historyView;
        private readonly DiagnosticsView diagnosticsView;
        private readonly bool closeToTray;
        private readonly Action shutdown;
        private readonly string settingsPath;
        private readonly IStartupRegistration startupRegistration;
        private readonly ViewDialogs dialogs;
        private readonly TrayIcon tray;
        private readonly NativeMenuItem pauseMenu;
        private readonly NativeMenuItem profileMenu;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly string[] PageNames = { L.Get("Shell.Overview"), L.Get("Shell.Settings"), L.Get("Shell.Profiles"), L.Get("Shell.BatteryHistory"), L.Get("Shell.InputTester"), L.Get("Shell.Diagnostics"), L.Get("Shell.Preferences"), L.Get("Shell.About") };
        private int pageIndex;
        private Border sidebar;
        private TextBlock brandText;
        private Button[] navButtons = Array.Empty<Button>();
        private TextBlock[] navLabels = Array.Empty<TextBlock>();
        private bool collapsed, manualCollapsed;
        private readonly ContentControl pageHost = new ContentControl();
        private TextBlock pageTitle;
        private StackPanel pageHeaderHost;
        private Control topBarHost;
        private readonly TextBlock status = Ui.Text(L.Get("Shell.Connecting"), 13, Ui.Muted), freshness = Ui.Text(L.Get("Shell.WaitingRead"), 13, Ui.Muted);
        private readonly TextBlock batteryValue = Ui.Text("—", 28), dpiValue = Ui.Text("—", 28), rateValue = Ui.Text("—", 28);
        private readonly TextBlock headsetModel = Ui.Text(HeadsetDefinition.Instance.DisplayName, 18), headsetValue = Ui.Text("—", 28),
            headsetStatus = Ui.Text(L.Get("Shell.HeadsetNotConnected"), 13, Ui.Muted);
        private readonly Slider micPassthrough = new Slider { Minimum = 0, Maximum = 100, Value = 0, TickFrequency = 5, IsSnapToTickEnabled = true, Width = 220 };
        private readonly TextBlock micPassthroughValue = Ui.Text("0", 12, Ui.Muted);
        private readonly ComboBox autoOff = new ComboBox { MinWidth = 140 };
        private readonly Button applyHeadset;
        private readonly TextBlock headsetApplyStatus = Ui.Text("", 12, Ui.Muted);
        private bool headsetConnected;
        private readonly TextBlock details = Ui.Text(""), profileStatus = Ui.Text(""), hardwareStatus = Ui.Text(L.Get("Shell.ReadingSettings")), profileFeedback = Ui.Text(L.Get("Shell.ProfilesLoaded"));
        private readonly TextBlock lowBattery = Ui.Text("", 14, Ui.Warning);
        private readonly CheckBox live = new CheckBox { Content = Ui.Text(L.Get("Shell.LiveUpdates")) };
        private readonly NumericUpDown interval = Number(5, 300, 5, 30);
        private readonly NumericUpDown threshold = Number(1, 100, 1, 20);
        private PeripheralDefinition editorModel = PeripheralRegistry.Default.Models[0];
        private NumericUpDown[] dpi = Array.Empty<NumericUpDown>();
        private readonly NumericUpDown stage = Number(1, 1, 1, 1);
        private readonly ComboBox rate = new ComboBox { MinWidth = 150 };
        private readonly CheckBox experimental = new CheckBox { Content = Ui.Text(L.Get("Shell.AcceptRisk")) };
        private readonly CheckBox mappings = new CheckBox { Content = Ui.Text(L.Get("Shell.EnableMappings")) }, feedback = new CheckBox { Content = Ui.Text(L.Get("Shell.ProfileOverlay")) };
        private readonly Button refresh, reload, apply, saveProfiles, toggleMappings;
        private TextBlock[] stageLabels = Array.Empty<TextBlock>();
        private Border[] stageCards = Array.Empty<Border>();
        private readonly WrapPanel dpiFields = new WrapPanel(), stageTiles = new WrapPanel();
        private readonly TextBlock dpiRange = Ui.Text("", 13, Ui.Muted);
        private readonly TextBlock modelName = Ui.Text("", 28, Ui.Ink);
        private Control batteryMetric, dpiMetric, pollingMetric, stagesCard, customizeButton;
        private readonly Control[] pages;
        private PointerSnapshot snapshot, editorSnapshot;
        private BatteryReading battery = new BatteryReading { Percent = -1 };
        private PointerConnectionState connection = PointerConnectionState.Unknown;
        private PointerTransport transport = PointerTransport.Unknown;
        private string connectionModelId;
        private string connectionPhysicalId;
        private bool current, stale = true, hardwareDirty, profileDirty, filling, savingLive, busy, confirming, writing, reloadEditor;
        private bool exiting, closing, testing, started, lowNotified;
        private int displayedStage;
        private (int Stage, ModePalette.BatteryGauge? Mouse, ModePalette.BatteryGauge? Headset)? trayState;
        private DateTime lastRead;
        private string lastInputError, lastHistoryError;
        private MouseObservationStatus lastObservationStatus = MouseObservationStatus.Stopped;

        public MainWindow(CompanionSettings initial, bool startInTray)
            : this(initial, startInTray, new PointerMonitor(), new BatteryHistoryStore(), new InputTester(),
                PlatformServices.Current.CreateMappingController(), PlatformServices.Current.CloseToTray, null) { }

        internal MainWindow(CompanionSettings initial, bool startInTray, DiagnosticsState diagnostics)
            : this(initial, startInTray, new PointerMonitor(), new BatteryHistoryStore(), new InputTester(),
                PlatformServices.Current.CreateMappingController(), PlatformServices.Current.CloseToTray, null,
                null, null, null, diagnostics) { }

        internal MainWindow(CompanionSettings initial, bool startInTray, PointerMonitor monitor,
            BatteryHistoryStore history, InputTester tester, IInputMappingController input, bool closeToTray, Action shutdown,
            string settingsPath = null, IStartupRegistration startupRegistration = null, ViewDialogs dialogs = null,
            DiagnosticsState diagnosticsState = null, IHeadsetMonitor headsetMonitor = null)
        {
            settings = initial;
            Ui.ApplyTheme(settings.Theme);
            this.monitor = monitor; this.history = history; this.tester = tester; this.input = input;
            this.closeToTray = closeToTray; this.shutdown = shutdown;
            this.settingsPath = settingsPath;
            this.startupRegistration = startupRegistration ?? PlatformServices.Current.Startup;
            this.dialogs = dialogs ?? new ViewDialogs();
            this.diagnostics = diagnosticsState ?? new DiagnosticsState();
            admission = new DeviceAdmission(settings.AddedDevices, settings.DeclinedDevices);
            SeedSeenDevices();
            headset = headsetMonitor ?? new HeadsetMonitor(PlatformServices.Current.Hid, this.diagnostics);
            headset.SetAdmission(admission);
            monitor.SetAdmission(admission);
            admission.CandidateDetected += candidate => Post(() => OnDeviceCandidate(candidate));
            headset.ReadingReceived += reading => Post(() => ApplyHeadset(reading));
            headset.ConnectionChanged += reading => Post(() => ApplyHeadsetConnection(reading));
            tray = closeToTray ? new TrayIcon() : null;
            pauseMenu = closeToTray ? new NativeMenuItem() : null;
            profileMenu = closeToTray ? new NativeMenuItem { IsEnabled = false } : null;
            Title = AppIdentity.Name; Width = 1060; Height = 800; MinWidth = 360; MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; Ui.Style(this);
            using (var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("DeviceCompanion.Icon")) Icon = new WindowIcon(stream);
            live.IsChecked = settings.LiveUpdates; interval.Value = settings.ReconciliationSeconds;
            mappings.IsChecked = settings.Enabled; feedback.IsChecked = settings.ProfileFeedback; threshold.Value = settings.LowBatteryThreshold;
            profiles = new ProfileEditor(settings.Profiles); historyView = new BatteryHistoryView(history, null, this.dialogs, this.diagnostics);
            historyView.ShowModelLabel = false;
            diagnosticsView = new DiagnosticsView(this.diagnostics, () => this.diagnostics.CreateSupportJson(settings, current ? snapshot : null, battery,
                displayedStage, current, transport, startInTray, closeToTray, ReportEnvironment.Create(AppPaths.DataDirectory)), () => Refresh(false),
                null, null, () => IssuePrefill.Create(transport));
            autoOff.ItemsSource = AutoOffChoices();
            autoOff.SelectedIndex = HeadsetSettings.AutoOffMinutes.Length - 1;
            micPassthrough.ValueChanged += delegate
            {
                micPassthroughValue.Text = ((int)micPassthrough.Value).ToString(L.Culture);
                MarkHeadsetDirty();
            };
            autoOff.SelectionChanged += delegate { MarkHeadsetDirty(); };
            applyHeadset = Ui.Button(L.Get("Shell.ApplyHeadset"), async () => await ApplyHeadsetSettings());
            applyHeadset.IsEnabled = false; micPassthrough.IsEnabled = false; autoOff.IsEnabled = false;
            headsetApplyStatus.Text = L.Get("Shell.HeadsetDisconnected");
            refresh = Ui.Button(L.Get("Shell.Refresh"), async () => await Refresh(false));
            reload = Ui.Button(L.Get("Shell.Reload"), async () => { if (!hardwareDirty || await this.dialogs.Confirm(this, L.Get("Shell.DiscardTitle"), L.Get("Shell.DiscardBody"), L.Get("Shell.DiscardReload"))) await Refresh(true); });
            apply = Ui.Button(L.Get("Shell.Apply"), async () => await ApplyHardware()); Ui.Primary(apply);
            saveProfiles = Ui.Button(L.Get("Shell.SaveProfiles"), async () => await SaveMappings()); Ui.Primary(saveProfiles);
            toggleMappings = Ui.Button("", async () => { if (!PlatformServices.Current.SupportsMappings) return; try { settings.Enabled = !settings.Enabled; ConfigureInput(); if (!profileDirty) { mappings.IsChecked = settings.Enabled; MarkProfilesDirty(); } } catch (Exception e) { await this.dialogs.Message(this, L.Get("Shell.MappingsError"), e.Message); } });
            pages = new Control[] { Overview(), SettingsPage(), Mappings(), new Grid { Children = { historyView, HistoryEmptyCard() } }, tester, diagnosticsView, Preferences(), About() };
            BuildShell();
            ConfigureHardwareFields(editorModel);
            AutomationProperties.SetName(experimental, L.Get("Shell.AcceptRisk"));
            AutomationProperties.SetName(live, L.Get("Shell.LiveUpdates"));
            AutomationProperties.SetName(mappings, L.Get("Shell.EnableMappings"));
            AutomationProperties.SetName(feedback, L.Get("Shell.ProfileOverlay"));
            stage.ValueChanged += delegate { HardwareEdited(); }; rate.SelectionChanged += delegate { HardwareEdited(); };
            experimental.IsCheckedChanged += delegate { UpdateActions(); };
            mappings.IsCheckedChanged += delegate { MarkProfilesDirty(); }; feedback.IsCheckedChanged += delegate { MarkProfilesDirty(); };
            threshold.ValueChanged += delegate { MarkProfilesDirty(); }; profiles.Changed += delegate { MarkProfilesDirty(); };
            live.IsCheckedChanged += async delegate { if (!savingLive) await SaveLive(); };
            monitor.SnapshotReceived += value => Post(() => AcceptSnapshot(value));
            monitor.StageChanged += value => Post(() => AcceptStage(value));
            monitor.BatteryChanged += value => Post(() => AcceptBattery(value));
            monitor.ConnectionChanged += value => Post(() => AcceptConnection(value));
            monitor.Unavailable += error => Post(() => { diagnostics.NoteUnavailable(); details.Text = L.Get("Shell.RetryLive", error); UpdateActions(); UpdateDeviceChrome(); });
            tester.TestingChanged += active => { testing = active; ConfigureInput(); diagnostics.Write(DiagnosticLevel.Info, "tester", active ? "started" : "stopped", active ? "observation started" : "observation stopped", L.Get(PlatformServices.Current.SupportsMappings ? active ? "Shell.TestStarted" : "Shell.TestStopped" : active ? "Desktop.TestStarted" : "Desktop.TestStopped")); };
#if DEVICE_WINDOWS
            if (input != null) input.ProfileChanged += value => { if (profileMenu != null) profileMenu.Header = L.Get("Shell.Profile", ProfileName(value)); diagnostics.Write(DiagnosticLevel.Info, "profile", "changed", "active profile changed", L.Get("Shell.ProfileChanged")); if (started && settings.ProfileFeedback && settings.Enabled && !testing) profileToast.ShowProfile(value, true); };
#endif
            SetupTray(); ConfigureInput(); UpdateActions();
            timer.Tick += delegate {
                if (input != null)
                {
                    profileStatus.Text = L.Get(string.IsNullOrEmpty(input.LastError) ? "Shell.ProfileStatus" : "Shell.ProfileStatusError", L.Get(testing ? "Shell.MappingsTesting" : input.IsEnabled ? "Shell.MappingsEnabled" : "Shell.MappingsPaused"), ProfileName(input.ActiveProfile), input.LastError);
                    if (lastInputError != input.LastError) { lastInputError = input.LastError; if (!string.IsNullOrEmpty(lastInputError)) diagnostics.Write(DiagnosticLevel.Warning, "input", input.LastErrorReason, "input warning", L.Get("Views.Diagnostics.InputProblem", L.Get("Shell.InputWarning"))); }
                }
                if (lastHistoryError != history.LastError) { lastHistoryError = history.LastError; if (!string.IsNullOrEmpty(lastHistoryError)) diagnostics.Write(DiagnosticLevel.Warning, "history", string.IsNullOrEmpty(history.LastErrorReason) ? "failure" : history.LastErrorReason, "history warning", L.Get("Views.Diagnostics.HistoryProblem", L.Get("Shell.HistoryWarning"))); }
                MouseObservationStatus observation = tester.ObservationStatus;
                if (lastObservationStatus != observation)
                {
                    lastObservationStatus = observation;
                    if (observation != MouseObservationStatus.Stopped && observation != MouseObservationStatus.Ready)
                        diagnostics.Write(DiagnosticLevel.Warning, "tester", "source-" + observation, "source=" + observation,
                            L.Get("Views.Diagnostics.TesterSource", L.Get("InputPlatform." + observation)));
                }
                UpdateFreshness();
            };
            Opened += async delegate
            {
                if (started) return;
                started = true;
                timer.Start();
                diagnostics.Write(DiagnosticLevel.Info, "lifecycle", "window-shown", "window shown", L.Get("Shell.ApplicationStarted"));
                monitor.Configure(settings.LiveUpdates, settings.ReconciliationSeconds);
                monitor.AttachDiagnostics(diagnostics);
                headset.Configure(settings.LiveUpdates, settings.ReconciliationSeconds);
                headset.AttachDiagnostics(diagnostics);
                // Hide first: a tray launch must already be hidden when the
                // first candidate is recognized, so it takes the toast path.
                if (startInTray && closeToTray) HideWindow();
                monitor.Start();
                headset.Start();
                if (!settings.LiveUpdates) await Refresh(true);
            };
            Closing += async (_, e) => { if (closing) return; e.Cancel = true; if (!closeToTray) exiting = true; if (exiting) await Exit(); else HideWindow(); };
            PropertyChanged += (_, e) =>
            {
                if (e.Property != WindowStateProperty || !started || closing) return;
                if (WindowState == WindowState.Minimized) tester.StopTesting();
                else if (IsVisible && pageIndex == 4) tester.EnsureObserving();
            };
        }
        private void ApplyHeadset(HeadsetReading reading)
        {
            headsetReading = reading;
            if (reading.Percent >= 0)
                history.Observe(new BatteryReading
                {
                    ModelId = reading.ModelId, Percent = reading.Percent, Charging = reading.Charging,
                    ObservedAt = reading.ObservedAt, IsNotification = false
                });
            headsetModel.Text = HeadsetDefinition.Instance.DisplayName;
            headsetValue.Text = reading.Percent < 0 ? "—" : L.Get("Shell.Percent", reading.Percent);
            headsetStatus.Text = L.Get(reading.Charging ? "Shell.HeadsetCharging" : "Shell.HeadsetOnBattery");
            headsetSettingsValue.Text = headsetValue.Text;
            headsetSettingsStatus.Text = headsetStatus.Text;
            UpdateTray(displayedStage);
            UpdateDeviceChrome();
        }
        private void ApplyHeadsetConnection(HeadsetConnection reading)
        {
            headsetConnected = reading.Connected;
            bool firstSeen = reading.Connected && !headsetSeen;
            if (reading.Connected) headsetSeen = true;
            if (firstSeen) BuildTrayMenu();
            micPassthrough.IsEnabled = headsetConnected;
            autoOff.IsEnabled = headsetConnected;
            applyHeadset.IsEnabled = headsetConnected;
            headsetApplyStatus.Text = L.Get(headsetConnected ? "Shell.HeadsetApplied" : "Shell.HeadsetDisconnected");
            if (headsetConnected) headsetApplyStatus.Text = "";
            if (!reading.Connected)
            {
                history.MarkGap("Headset disconnected", HeadsetDefinition.Instance.Id);
                headsetModel.Text = HeadsetDefinition.Instance.DisplayName;
                headsetValue.Text = "—";
                headsetStatus.Text = L.Get("Shell.HeadsetNotConnected");
                headsetSettingsValue.Text = "—";
                headsetSettingsStatus.Text = L.Get("Shell.HeadsetNotConnected");
            }
            else
            {
                headsetStatus.Text = L.Get("Shell.HeadsetConnected");
                headsetSettingsStatus.Text = L.Get("Shell.HeadsetConnected");
            }
            NormalizeDeviceSelection();
            UpdateTray(displayedStage);
            UpdateDeviceChrome();
        }
        private void MarkHeadsetDirty()
        {
            if (headsetConnected) headsetApplyStatus.Text = "";
        }
        private static string[] AutoOffChoices()
        {
            var choices = new string[HeadsetSettings.AutoOffMinutes.Length];
            for (int i = 0; i < choices.Length; i++)
            {
                int minutes = HeadsetSettings.AutoOffMinutes[i];
                choices[i] = minutes == 0 ? L.Get("Shell.HeadsetAutoOffNever") : L.Get("Shell.HeadsetMinutes", minutes);
            }
            return choices;
        }
        private async Task ApplyHeadsetSettings()
        {
            applyHeadset.IsEnabled = false;
            headsetApplyStatus.Text = L.Get("Shell.HeadsetApplying");
            try
            {
                int minutes = HeadsetSettings.AutoOffMinutes[Math.Max(0, autoOff.SelectedIndex)];
                await headset.ApplyAsync((int)micPassthrough.Value, minutes);
                headsetApplyStatus.Text = L.Get("Shell.HeadsetApplied");
            }
            catch (Exception error) { headsetApplyStatus.Text = L.Get("Shell.HeadsetApplyFailed", error.Message); }
            finally { applyHeadset.IsEnabled = headsetConnected; }
        }
        private static NumericUpDown Number(decimal min, decimal max, decimal step, decimal value) => new NumericUpDown { Minimum = min, Maximum = max, Increment = step, Value = value, MinWidth = 110, FormatString = "0", NumberFormat = L.Culture.NumberFormat };
        private static string ProfileName(string name) => name == "*" ? L.Get("Shell.DefaultProfile") : name;
        private async Task Refresh(bool fill)
        {
            if (busy || confirming || exiting) return; busy = true; reloadEditor = fill; UpdateActions();
            try { await monitor.RefreshAsync(); }
            catch (Exception e) { reloadEditor = false; details.Text = L.Get("Shell.RefreshError", e.Message); }
            finally { busy = false; UpdateActions(); if (exiting) await Exit(); }
        }
    }
}
