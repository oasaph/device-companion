// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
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
        private readonly PeripheralHost host;
        private readonly IReadOnlyList<PeripheralView> views;
        private readonly Dictionary<string, PeripheralView> viewsByProfile = new Dictionary<string, PeripheralView>(StringComparer.Ordinal);
        private readonly Dictionary<IPeripheralSession, PeripheralView> viewsBySession = new Dictionary<IPeripheralSession, PeripheralView>();
        private readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, DateTime> lastObserved = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        private readonly Dictionary<string, bool> lastConnected = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly HashSet<string> lowNotified = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> recorded = new HashSet<string>(StringComparer.Ordinal);
        private string selectedSessionId = "";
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
        private readonly bool closeToTray, startInTray;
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
        private readonly Button refresh;
        private readonly TextBlock profileStatus = Ui.Text(""), profileFeedback = Ui.Text(L.Get("Shell.ProfilesLoaded"));
        private readonly CheckBox live = new CheckBox { Content = Ui.Text(L.Get("Shell.LiveUpdates")) };
        private readonly NumericUpDown interval = Ui.Number(5, 300, 5, 30);
        private readonly NumericUpDown threshold = Ui.Number(1, 100, 1, 20);
        private readonly CheckBox mappings = new CheckBox { Content = Ui.Text(L.Get("Shell.EnableMappings")) }, feedback = new CheckBox { Content = Ui.Text(L.Get("Shell.ProfileOverlay")) };
        private readonly Button saveProfiles, toggleMappings;
        private WrapPanel deviceSwitcher;
        private StackPanel deviceCards, settingsPanels;
        private Control noDevices, settingsEmpty, historyEmpty, deviceAccessCard, addPointerCard;
        private StackPanel deviceAccessRows;
        private readonly Control[] pages;
        private bool profileDirty, savingLive, busy, confirming, exiting, closing, testing, started;
        private (int Stage, ModePalette.BatteryGauge? First, ModePalette.BatteryGauge? Second)? trayState;
        private string traySeenSignature = "";
        private string lastInputError, lastHistoryError;
        private MouseObservationStatus lastObservationStatus = MouseObservationStatus.Stopped;
        private readonly Queue<DeviceCandidate> addQueue = new Queue<DeviceCandidate>();
        private bool addPromptOpen, addToastShown;

        public MainWindow(CompanionSettings initial, bool startInTray)
            : this(initial, startInTray, null, new BatteryHistoryStore(), new InputTester(),
                PlatformServices.Current.CreateMappingController(), PlatformServices.Current.CloseToTray, null) { }

        internal MainWindow(CompanionSettings initial, bool startInTray, DiagnosticsState diagnostics)
            : this(initial, startInTray, null, new BatteryHistoryStore(), new InputTester(),
                PlatformServices.Current.CreateMappingController(), PlatformServices.Current.CloseToTray, null,
                null, null, null, diagnostics) { }

        internal MainWindow(CompanionSettings initial, bool startInTray, PeripheralHost host,
            BatteryHistoryStore history, InputTester tester, IInputMappingController input, bool closeToTray, Action shutdown,
            string settingsPath = null, IStartupRegistration startupRegistration = null, ViewDialogs dialogs = null,
            DiagnosticsState diagnosticsState = null)
        {
            settings = initial;
            Ui.ApplyTheme(settings.Theme);
            this.history = history; this.tester = tester; this.input = input;
            this.closeToTray = closeToTray; this.startInTray = startInTray; this.shutdown = shutdown;
            this.settingsPath = settingsPath;
            this.startupRegistration = startupRegistration ?? PlatformServices.Current.Startup;
            this.dialogs = dialogs ?? new ViewDialogs();
            this.diagnostics = diagnosticsState ?? new DiagnosticsState();
            admission = new DeviceAdmission(settings.AddedDevices, settings.DeclinedDevices);
            this.host = host ?? CreateDefaultHost();
            if (host != null) this.host.SetAdmission(admission);
            ReportPluginIssues();
            admission.CandidateDetected += candidate => Post(() => OnDeviceCandidate(candidate));

            foreach (IPeripheralProfile profile in this.host.Profiles)
            {
                IPeripheralSession session = this.host.Sessions.First(item => String.Equals(item.Profile.Id, profile.Id, StringComparison.Ordinal));
                PeripheralView view = CreateView(session);
                viewsByProfile[profile.Id] = view;
                viewsBySession[session] = view;
            }
            views = this.host.Profiles.Select(profile => viewsByProfile[profile.Id]).ToArray();
            foreach (IPeripheralSession session in this.host.Sessions) WireSession(session);

            tray = closeToTray ? new TrayIcon() : null;
            pauseMenu = closeToTray ? new NativeMenuItem() : null;
            profileMenu = closeToTray ? new NativeMenuItem { IsEnabled = false } : null;
            Title = AppIdentity.Name; Width = 1060; Height = 800; MinWidth = 360; MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; Ui.Style(this);
            using (var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("DeviceCompanion.Icon")) Icon = new WindowIcon(stream);
            live.IsChecked = settings.LiveUpdates; interval.Value = settings.ReconciliationSeconds;
            mappings.IsChecked = settings.Enabled; feedback.IsChecked = settings.ProfileFeedback; threshold.Value = settings.LowBatteryThreshold;
            profiles = new ProfileEditor(settings.Profiles);
            historyView = new BatteryHistoryView(history, Selected?.Profile.Id, this.dialogs, this.diagnostics);
            historyView.ShowModelLabel = false;
            // Selection needs the history view it updates; stored history makes a
            // profile seen before the first session event arrives.
            SeedSeenDevices();
            NormalizeDeviceSelection();
            diagnosticsView = new DiagnosticsView(this.diagnostics, CreateSupportJson, () => Refresh(false),
                null, null, () => IssuePrefill.Create(PrimaryPointer?.Transport ?? PointerTransport.Unknown, DeviceSummary()));
            refresh = Ui.Button(L.Get("Shell.Refresh"), async () => await Refresh(false));
            saveProfiles = Ui.Button(L.Get("Shell.SaveProfiles"), async () => await SaveMappings()); Ui.Primary(saveProfiles);
            toggleMappings = Ui.Button("", async () => { if (!PlatformServices.Current.SupportsMappings) return; try { settings.Enabled = !settings.Enabled; ConfigureInput(); if (!profileDirty) { mappings.IsChecked = settings.Enabled; MarkProfilesDirty(); } } catch (Exception error) { await this.dialogs.Message(this, L.Get("Shell.MappingsError"), error.Message); } });
            pages = new Control[] { Overview(), SettingsPage(), Mappings(), new Grid { Children = { historyView, HistoryEmptyCard() } }, InputTesterPage(), diagnosticsView, Preferences(), About() };
            BuildShell();
            AutomationProperties.SetName(live, L.Get("Shell.LiveUpdates"));
            AutomationProperties.SetName(mappings, L.Get("Shell.EnableMappings"));
            AutomationProperties.SetName(feedback, L.Get("Shell.ProfileOverlay"));
            mappings.IsCheckedChanged += delegate { MarkProfilesDirty(); }; feedback.IsCheckedChanged += delegate { MarkProfilesDirty(); };
            threshold.ValueChanged += delegate { MarkProfilesDirty(); }; profiles.Changed += delegate { MarkProfilesDirty(); };
            live.IsCheckedChanged += async delegate { if (!savingLive) await SaveLive(); };
            tester.TestingChanged += active => { testing = active; ConfigureInput(); diagnostics.Write(DiagnosticLevel.Info, "tester", active ? "started" : "stopped", active ? "observation started" : "observation stopped", L.Get(PlatformServices.Current.SupportsMappings ? active ? "Shell.TestStarted" : "Shell.TestStopped" : active ? "Desktop.TestStarted" : "Desktop.TestStopped")); };
#if DEVICE_WINDOWS
            if (input != null) input.ProfileChanged += value => { if (profileMenu != null) profileMenu.Header = L.Get("Shell.Profile", ProfileName(value)); diagnostics.Write(DiagnosticLevel.Info, "profile", "changed", "active profile changed", L.Get("Shell.ProfileChanged")); if (started && settings.ProfileFeedback && settings.Enabled && !testing) profileToast.ShowProfile(value, true); };
#endif
            SetupTray(); ConfigureInput(); UpdateDeviceChrome();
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
                SelectedPointer?.UpdateFreshness();
            };
            Opened += async delegate
            {
                if (started) return;
                started = true;
                timer.Start();
                diagnostics.Write(DiagnosticLevel.Info, "lifecycle", "window-shown", "window shown", L.Get("Shell.ApplicationStarted"));
                this.host.Configure(settings.LiveUpdates, settings.ReconciliationSeconds);
                this.host.AttachDiagnostics(diagnostics);
                // Hide first: a tray launch must already be hidden when the
                // first candidate is recognized, so it takes the toast path.
                if (startInTray && closeToTray) HideWindow();
                this.host.Start();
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

        internal PeripheralHost Host => host;
        internal IReadOnlyList<PeripheralView> Views => views;
        internal PeripheralView Selected => viewsByProfile.TryGetValue(selectedSessionId, out PeripheralView view) ? view : null;
        internal PointerView SelectedPointer => Selected is PointerView pointer ? pointer : null;
        internal PointerView PrimaryPointer => views.OfType<PointerView>().FirstOrDefault(item => Seen(item.Session));
        internal string SelectedSessionId => selectedSessionId;
        internal StackPanel DeviceCards => deviceCards;
        internal StackPanel SettingsPanels => settingsPanels;
        internal WrapPanel DeviceSwitcher => deviceSwitcher;
        // Read-only summary for headless tray assertions.
        internal (int Stage, int? FirstPercent, int? SecondPercent)? TraySummary =>
            trayState.HasValue ? (trayState.Value.Stage, trayState.Value.First?.Percent, trayState.Value.Second?.Percent) : null;

        private PeripheralHost CreateDefaultHost()
        {
            var (plugins, issues) = PeripheralPluginLoader.Load(AppPaths.PluginDirectory);
            return new PeripheralHost(PlatformServices.Current.Hid, diagnostics, admission, plugins, issues);
        }

        // A rejected file keeps its base name and reason code; the friendly text
        // never leaks raw JSON into the timeline.
        private void ReportPluginIssues()
        {
            foreach (PluginIssue issue in host.PluginIssues)
            {
                string display = issue.ReasonCode == "file-too-large" ? L.Get("Shell.PluginErrorTooLarge")
                    : issue.ReasonCode == "too-many-files" ? L.Get("Shell.PluginErrorTooMany")
                    : L.Get("Shell.PluginInvalid");
                diagnostics.Write(DiagnosticLevel.Warning, "plugin", issue.ReasonCode, "file=" + issue.FileName, display);
            }
        }

        private PeripheralView CreateView(IPeripheralSession session)
        {
            if (session.Pointer != null)
                return new PointerView(session, tester, diagnostics, () => settings, dialogs, this,
                    () => OpenSettings(session.Profile.Id), UpdateDeviceChrome, () => exiting, Exit, SelectView);
            if (session.Audio != null)
                return new AudioView(session, () => OpenSettings(session.Profile.Id), SelectView);
            return new DescriptorView(session, () => OpenSettings(session.Profile.Id), _ => OpenDevicesFolder(), SelectView);
        }

        private void WireSession(IPeripheralSession session)
        {
            session.Changed += () => Post(() => OnSessionChanged(session));
            viewsBySession.TryGetValue(session, out PeripheralView view);
            if (session.Pointer != null && view is PointerView pointer)
            {
                session.Pointer.SnapshotReceived += value => Post(() =>
                {
                    pointer.AcceptSnapshot(value);
                    if (Selected == pointer) tester.SetDevice(value.PhysicalId);
                });
                session.Pointer.StageChanged += value => Post(() => pointer.AcceptStage(value));
                session.Pointer.BatteryChanged += value => Post(() => pointer.AcceptBattery(value));
                session.Pointer.ConnectionChanged += value => Post(() => pointer.AcceptConnection(value));
                session.Pointer.Unavailable += error => Post(() => pointer.AcceptUnavailable(error));
            }
            if (session.Audio != null && view is AudioView audio)
            {
                session.Audio.ReadingReceived += value => Post(() => { audio.AcceptReading(value); UpdateDeviceChrome(); });
                session.Audio.ConnectionChanged += value => Post(() => { audio.AcceptConnection(value); NormalizeDeviceSelection(); UpdateDeviceChrome(); });
            }
        }

        private void OnSessionChanged(IPeripheralSession session)
        {
            PeripheralSessionState state = session.State;
            string id = session.Profile.Id;
            bool added = settings.AddedDevices != null && settings.AddedDevices.Contains(id);
            if (state.EverConnected && added) seen.Add(id);
            if (lastConnected.TryGetValue(id, out bool wasConnected) && wasConnected != state.Connected)
                history.MarkGap(L.Get("Views.History.DeviceConnection", DiagnosticsState.TransportLabel(state.Transport),
                    state.Connected ? "online" : "offline"), id);
            lastConnected[id] = state.Connected;
            if (state.BatteryPercent >= 0 && (!lastObserved.TryGetValue(id, out DateTime observed) || state.ObservedAt > observed))
            {
                lastObserved[id] = state.ObservedAt;
                recorded.Add(id);
                history.Observe(new BatteryReading { ModelId = id, Percent = state.BatteryPercent, Charging = state.Charging, ObservedAt = state.ObservedAt, IsNotification = false });
            }
            TrackLowBattery(session);
            if (viewsBySession.TryGetValue(session, out PeripheralView view) && view is PointerView pointer && pointer.Connected)
                tester.SetDevice(Selected == pointer ? pointer.Snapshot?.PhysicalId : null);
            NormalizeDeviceSelection();
            UpdateDeviceChrome();
        }

        private void TrackLowBattery(IPeripheralSession session)
        {
            PeripheralSessionState state = session.State;
            if ((session.Profile.Capabilities & PeripheralCapabilities.Battery) == 0) return;
            string id = session.Profile.Id;
            if (state.BatteryPercent >= 0 && state.BatteryPercent <= settings.LowBatteryThreshold && !state.Charging)
            {
                if (!lowNotified.Add(id)) return;
                try { batteryNotification.ShowNotification(L.Get("Shell.BatteryLowTitle", session.Profile.DisplayName), L.Get("Shell.BatteryLowBody", state.BatteryPercent)); }
                catch (Exception error) { diagnostics.Write(DiagnosticLevel.Warning, "notification", "failed", DiagnosticFault.Detail(error), L.Get("Views.Diagnostics.NotificationFailed", DiagnosticFault.Reason(error))); }
            }
            else if (state.Charging || state.BatteryPercent > settings.LowBatteryThreshold + 5) lowNotified.Remove(id);
        }

        // A device surfaces only after it was added and has connected in this
        // session or left history behind; recognition alone is never enough.
        private void SeedSeenDevices()
        {
            BatteryHistorySnapshot stored = history.Snapshot();
            foreach (BatteryHistorySample sample in stored.Samples) recorded.Add(sample.ModelId);
            foreach (var item in stored.Sessions) recorded.Add(item.ModelId);
            foreach (IPeripheralSession session in host.Sessions)
                if (settings.AddedDevices != null && settings.AddedDevices.Contains(session.Profile.Id) && recorded.Contains(session.Profile.Id))
                    seen.Add(session.Profile.Id);
        }

        internal bool Seen(IPeripheralSession session) => seen.Contains(session.Profile.Id);
        private bool AnySeen => seen.Count != 0;
        private bool HasSeenPointer => views.OfType<PointerView>().Any(item => Seen(item.Session));

        internal void SelectView(PeripheralView view)
        {
            if (view == null || !Seen(view.Session)) return;
            SelectSession(view.Profile.Id);
        }

        private void SelectSession(string id)
        {
            if (!viewsByProfile.TryGetValue(id, out PeripheralView view) || !Seen(view.Session)) return;
            selectedSessionId = id;
            foreach (PeripheralView item in views) item.Selected = ReferenceEquals(item, view);
            historyView.SetModel(id);
            tester.SetDevice(view is PointerView pointer ? pointer.Snapshot?.PhysicalId : null);
            UpdateDeviceChrome();
        }

        private void OpenSettings(string id)
        {
            SelectSession(id);
            SelectPage(1);
        }

        // Prefer the connected device when the current one drops, then the
        // first seen profile in host order; a seen selection is otherwise left alone.
        private void NormalizeDeviceSelection()
        {
            PeripheralView current = Selected;
            if (current != null && Seen(current.Session))
            {
                if (current.Session.State.Connected) return;
                PeripheralView connected = views.FirstOrDefault(item => Seen(item.Session) && item.Session.State.Connected);
                if (connected != null) SelectSession(connected.Profile.Id);
                return;
            }
            PeripheralView first = views.FirstOrDefault(item => Seen(item.Session));
            if (first != null) SelectSession(first.Profile.Id);
        }

        private void UpdateDeviceChrome()
        {
            if (deviceSwitcher == null) return;
            bool any = AnySeen;
            deviceSwitcher.IsVisible = any && (pageIndex == 1 || pageIndex == 3);
            foreach (PeripheralView view in views)
            {
                bool isSeen = Seen(view.Session);
                view.Chip.IsVisible = isSeen;
                view.Card.IsVisible = isSeen;
                view.Selected = view.Profile.Id == selectedSessionId;
                view.SettingsPanel.IsVisible = isSeen && view.Selected;
                view.Update();
            }
            if (noDevices != null)
            {
                noDevices.IsVisible = !any;
                settingsEmpty.IsVisible = !any;
                historyView.IsVisible = any;
                historyEmpty.IsVisible = !any;
            }
            if (addPointerCard != null)
            {
                bool pointer = HasSeenPointer;
                addPointerCard.IsVisible = !pointer;
                if (!pointer) tester.IsEnabled = false;
            }
            if (diagnosticsView != null)
                diagnosticsView.SetDevices(views.Where(item => Seen(item.Session))
                    .Select(item => (PeripheralView.CategoryLabel(item.Profile.Category), DeviceLine(item))));
            RefreshDeviceAccess();
            RebuildTrayIfSeenChanged();
            UpdateTray(TrayStage());
            UpdateTrayText();
        }

        private string DeviceLine(PeripheralView view)
        {
            PeripheralSessionState state = view.Session.State;
            string text = L.Get("Shell.DeviceLine", view.Profile.DisplayName,
                L.Get(state.Connected ? "Shell.DeviceOnline" : "Shell.DeviceOffline"));
            return state.Connected && state.BatteryPercent >= 0 ? L.Get("Shell.DeviceLine", text, L.Get("Shell.Percent", state.BatteryPercent)) : text;
        }

        private int TrayStage()
        {
            PointerView selected = SelectedPointer;
            if (selected != null && selected.Connected) return selected.DisplayedStage;
            PointerView first = views.OfType<PointerView>().FirstOrDefault(item => Seen(item.Session) && item.Connected);
            return first == null ? 0 : first.DisplayedStage;
        }

        private string DeviceSummary()
        {
            PeripheralView view = Selected;
            return view == null ? IssuePrefill.NoDevice : view.Profile.DisplayName + " (" + view.Profile.Id + ")";
        }

        private string CreateSupportJson()
        {
            PointerView pointer = SelectedPointer ?? PrimaryPointer;
            var devices = views.Where(item => Seen(item.Session)).Select(item => new SupportDevice
            {
                Id = item.Profile.Id,
                Category = item.Profile.Category.ToString(),
                Connected = item.Session.State.Connected,
                BatteryPercent = item.Session.State.BatteryPercent,
                Charging = item.Session.State.Charging,
                Transport = item.Session.State.Transport
            }).ToList();
            return diagnostics.CreateSupportJson(settings, pointer?.Snapshot, pointer?.Battery ?? new BatteryReading { Percent = -1 },
                pointer?.DisplayedStage ?? 0, pointer?.Current ?? false, pointer?.Transport ?? PointerTransport.Unknown,
                startInTray, closeToTray, ReportEnvironment.Create(AppPaths.DataDirectory), devices);
        }

        private void RebuildTrayIfSeenChanged()
        {
            string signature = String.Join("|", views.Where(item => Seen(item.Session)).Select(item => item.Profile.Id));
            if (signature == traySeenSignature) return;
            traySeenSignature = signature;
            BuildTrayMenu();
        }

        private static string ProfileName(string name) => name == "*" ? L.Get("Shell.DefaultProfile") : name;

        private async Task Refresh(bool fill)
        {
            if (busy || confirming || exiting) return;
            if (fill && SelectedPointer != null) { await SelectedPointer.Refresh(true); return; }
            busy = true; UpdateActions();
            try { await host.RefreshAllAsync(); }
            catch (Exception error) { if (SelectedPointer != null) SelectedPointer.AcceptUnavailable(error.Message); }
            finally { busy = false; UpdateActions(); if (exiting) await Exit(); }
        }

        private void UpdateActions()
        {
            if (refresh != null) refresh.IsEnabled = !busy && !confirming;
            SelectedPointer?.UpdateActions();
            saveProfiles.IsEnabled = PlatformServices.Current.SupportsMappings && profileDirty;
            toggleMappings.IsEnabled = PlatformServices.Current.SupportsMappings;
        }

        private void MarkProfilesDirty() { if (!PlatformServices.Current.SupportsMappings) return; profileDirty = true; saveProfiles.IsEnabled = true; profileFeedback.Text = L.Get("Shell.ProfilesUnsaved"); }

        private CompanionSettings SettingsCopy()
        {
            return new CompanionSettings
            {
                Language = settings.Language,
                Theme = settings.Theme,
                Enabled = settings.Enabled,
                LowBatteryThreshold = settings.LowBatteryThreshold,
                ReconciliationSeconds = settings.ReconciliationSeconds,
                LiveUpdates = settings.LiveUpdates,
                ProfileFeedback = settings.ProfileFeedback,
                Profiles = new List<AppProfile>(settings.Profiles),
                AddedDevices = new List<string>(settings.AddedDevices),
                DeclinedDevices = new List<string>(settings.DeclinedDevices)
            };
        }

        private async Task Exit()
        {
            if (closing || busy || confirming) return;
            tester.StopTesting();
            if (input != null && !input.BeginShutdown()) { ActivateExisting(); await Task.Delay(200); await Exit(); return; }
            try { tester.Dispose(); }
            catch (InvalidOperationException error) { exiting = false; ActivateExisting(); await Ui.Message(this, L.Get("Shell.CleanupTitle"), L.Get("Shell.CleanupBody", error.Message)); return; }
            closing = true; await host.StopAsync(); history.MarkGap("Application closed"); history.Flush(); timer.Stop();
            foreach (PeripheralView view in views) view.Dispose();
            historyView.Dispose(); diagnosticsView.Dispose(); input?.Dispose(); batteryNotification.Dispose(); history.Dispose();
#if DEVICE_WINDOWS
            profileToast.Dispose();
#endif
            if (tray != null) { TrayIcon.SetIcons(Application.Current, null); tray.Dispose(); }
            diagnostics.Write(DiagnosticLevel.Info, "lifecycle", "exit", "exiting", L.Get("Views.Diagnostics.SessionExit"));
            diagnostics.MarkCleanExit();
            if (shutdown != null) shutdown();
            else if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
        }
    }
}
