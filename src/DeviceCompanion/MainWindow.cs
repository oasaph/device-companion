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
        private readonly MouseMonitor monitor;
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
        private readonly ComboBox navigation = new ComboBox { ItemsSource = new[] { L.Get("Shell.Overview"), L.Get("Shell.MouseSettings"), L.Get("Shell.Profiles"), L.Get("Shell.BatteryHistory"), L.Get("Shell.InputTester"), L.Get("Shell.Diagnostics"), L.Get("Shell.Preferences"), L.Get("Shell.About") }, SelectedIndex = 0, MinWidth = 190 };
        private readonly ContentControl pageHost = new ContentControl();
        private readonly TextBlock status = Ui.Text(L.Get("Shell.Connecting")), freshness = Ui.Text(L.Get("Shell.WaitingRead"), 13, Ui.Muted);
        private readonly TextBlock batteryValue = Ui.Text("—", 32), dpiValue = Ui.Text("—", 32), rateValue = Ui.Text("—", 32);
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
        private readonly TextBlock modelName = Ui.Text("", 28, Ui.SidebarText);
        private readonly TextBlock modelDescription = Ui.Text("", 14, Ui.SidebarMuted);
        private Control batteryMetric, dpiMetric, pollingMetric, stagesCard, customizeButton;
        private readonly Control[] pages;
        private MouseSnapshot snapshot, editorSnapshot;
        private BatteryReading battery = new BatteryReading { Percent = -1 };
        private MouseConnectionState connection = MouseConnectionState.Unknown;
        private MouseTransport transport = MouseTransport.Unknown;
        private string connectionModelId;
        private string connectionPhysicalId;
        private bool current, stale = true, hardwareDirty, profileDirty, filling, savingLive, busy, confirming, writing, reloadEditor;
        private bool exiting, closing, testing, started, lowNotified;
        private int displayedStage, trayStage = -1, trayPercent = -2;
        private bool trayCharging;
        private DateTime lastRead;
        private string lastInputError, lastHistoryError;
        private MouseObservationStatus lastObservationStatus = MouseObservationStatus.Stopped;

        public MainWindow(CompanionSettings initial, bool startInTray)
            : this(initial, startInTray, new MouseMonitor(), new BatteryHistoryStore(), new InputTester(),
                PlatformServices.Current.CreateMappingController(), PlatformServices.Current.CloseToTray, null) { }

        internal MainWindow(CompanionSettings initial, bool startInTray, DiagnosticsState diagnostics)
            : this(initial, startInTray, new MouseMonitor(), new BatteryHistoryStore(), new InputTester(),
                PlatformServices.Current.CreateMappingController(), PlatformServices.Current.CloseToTray, null,
                null, null, null, diagnostics) { }

        internal MainWindow(CompanionSettings initial, bool startInTray, MouseMonitor monitor,
            BatteryHistoryStore history, InputTester tester, IInputMappingController input, bool closeToTray, Action shutdown,
            string settingsPath = null, IStartupRegistration startupRegistration = null, ViewDialogs dialogs = null,
            DiagnosticsState diagnosticsState = null)
        {
            settings = initial;
            Ui.ApplyTheme(settings.Theme);
            this.monitor = monitor; this.history = history; this.tester = tester; this.input = input;
            this.closeToTray = closeToTray; this.shutdown = shutdown;
            this.settingsPath = settingsPath;
            this.startupRegistration = startupRegistration ?? PlatformServices.Current.Startup;
            this.dialogs = dialogs ?? new ViewDialogs();
            this.diagnostics = diagnosticsState ?? new DiagnosticsState();
            tray = closeToTray ? new TrayIcon() : null;
            pauseMenu = closeToTray ? new NativeMenuItem() : null;
            profileMenu = closeToTray ? new NativeMenuItem { IsEnabled = false } : null;
            Title = AppIdentity.Name; Width = 1060; Height = 800; MinWidth = 360; MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; Ui.Style(this);
            using (var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("DeviceCompanion.Icon")) Icon = new WindowIcon(stream);
            live.IsChecked = settings.LiveUpdates; interval.Value = settings.ReconciliationSeconds;
            mappings.IsChecked = settings.Enabled; feedback.IsChecked = settings.ProfileFeedback; threshold.Value = settings.LowBatteryThreshold;
            profiles = new ProfileEditor(settings.Profiles); historyView = new BatteryHistoryView(history, null, this.dialogs, this.diagnostics);
            diagnosticsView = new DiagnosticsView(this.diagnostics, () => this.diagnostics.CreateSupportJson(settings, current ? snapshot : null, battery,
                displayedStage, current, transport, startInTray, closeToTray, ReportEnvironment.Create(AppPaths.DataDirectory)), () => Refresh(false),
                null, null, () => IssuePrefill.Create(transport));
            refresh = Ui.Button(L.Get("Shell.Refresh"), async () => await Refresh(false));
            reload = Ui.Button(L.Get("Shell.Reload"), async () => { if (!hardwareDirty || await this.dialogs.Confirm(this, L.Get("Shell.DiscardTitle"), L.Get("Shell.DiscardBody"), L.Get("Shell.DiscardReload"))) await Refresh(true); });
            apply = Ui.Button(L.Get("Shell.Apply"), async () => await ApplyHardware()); Ui.Primary(apply);
            saveProfiles = Ui.Button(L.Get("Shell.SaveProfiles"), async () => await SaveMappings()); Ui.Primary(saveProfiles);
            toggleMappings = Ui.Button("", async () => { if (!PlatformServices.Current.SupportsMappings) return; try { settings.Enabled = !settings.Enabled; ConfigureInput(); if (!profileDirty) { mappings.IsChecked = settings.Enabled; MarkProfilesDirty(); } } catch (Exception e) { await this.dialogs.Message(this, L.Get("Shell.MappingsError"), e.Message); } });
            pages = new Control[] { Overview(), Hardware(), Mappings(), historyView, tester, diagnosticsView, Preferences(), About() };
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
            monitor.Unavailable += error => Post(() => { diagnostics.NoteUnavailable(); diagnostics.Write(DiagnosticLevel.Warning, "device", "unavailable", "unavailable", L.Get("Shell.RetryLive", error)); details.Text = L.Get("Shell.RetryLive", error); UpdateActions(); });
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
                monitor.Start();
                if (startInTray && closeToTray) HideWindow();
                if (!settings.LiveUpdates) await Refresh(true);
            };
            Closing += async (_, e) => { if (closing) return; e.Cancel = true; if (!closeToTray) exiting = true; if (exiting) await Exit(); else HideWindow(); };
            PropertyChanged += (_, e) =>
            {
                if (e.Property != WindowStateProperty || !started || closing) return;
                if (WindowState == WindowState.Minimized) tester.StopTesting();
                else if (IsVisible && navigation.SelectedIndex == 4) tester.EnsureObserving();
            };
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
