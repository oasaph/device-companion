// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace DeviceCompanion
{
    public sealed class App : Application
    {
        public override void Initialize()
        {
            L.Configure("system");
            var theme = new FluentTheme();
            theme.Palettes[ThemeVariant.Light] = new ColorPaletteResources { Accent = Ui.LightAccent };
            theme.Palettes[ThemeVariant.Dark] = new ColorPaletteResources { Accent = Ui.DarkAccent };
            Styles.Add(theme);
            FrameworkLocalization.Install();
            RequestedThemeVariant = ThemeVariant.Default;
            ActualThemeVariantChanged += (_, _) => Ui.SyncTheme(this);
            Ui.SyncTheme(this);
        }
        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Dispatcher.UIThread.Post(async () => await StartDesktop(desktop.Args, window => desktop.MainWindow = window,
                    code => desktop.Shutdown(code), new StartupBoundary()));
            }
            base.OnFrameworkInitializationCompleted();
        }

        internal static async System.Threading.Tasks.Task StartDesktop(string[] args, Action<Window> setMainWindow, Action<int> shutdown, StartupBoundary services)
        {
            Window recovery = null;
            DiagnosticsState diagnostics = null;
            try
            {
                services.InitializeData();
                diagnostics = services.CreateDiagnostics();
                diagnostics.Write(DiagnosticLevel.Info, "session", "data-ready", "data directory ready", L.Get("Views.Diagnostics.DataReady"));
                CompanionSettings settings;
                try { settings = services.Load(); }
                catch (InvalidDataException error)
                {
                    diagnostics.Write(DiagnosticLevel.Warning, "settings", "load-invalid", DiagnosticFault.Detail(error),
                        L.Get("Views.Diagnostics.SettingsInvalid", DiagnosticFault.Reason(error)));
                    recovery = new Window { Title = L.Get("Core.SettingsRecoveryTitle"), Width = 540, Height = 240,
                        Content = Ui.Text(L.Get("Core.SettingsRecoveryIntro")) };
                    Ui.Style(recovery); recovery.Show();
                    if (!await services.Dialogs.Confirm(recovery, L.Get("Core.SettingsRecoveryQuestion"),
                        L.Get("Core.SettingsRecoveryBody", error.Message), L.Get("Core.SettingsRecoveryAction")))
                    { recovery.Close(); shutdown(0); return; }
                    services.PreserveInvalidSettings();
                    diagnostics.Write(DiagnosticLevel.Info, "settings", "recovery-saved", "settings preserved", L.Get("Views.Diagnostics.RecoverySaved"));
                    settings = new CompanionSettings();
                }
                L.Configure(settings.Language);
                FrameworkLocalization.Install();
                bool trayLaunch = Array.IndexOf(args ?? Array.Empty<string>(), "--tray") >= 0;
                // One invariant startup line carries the environment and preference facts.
                diagnostics.Write(DiagnosticLevel.Info, "startup", "summary", StartupDetail(settings, trayLaunch), L.Get("Views.Diagnostics.StartupLine"));
                PreviousSessionReport previous = diagnostics.PreviousSession;
                if (previous != null && !previous.CleanExit)
                    diagnostics.Write(DiagnosticLevel.Warning, "session", "previous-unclean",
                        "previous-exit=unclean entries=" + previous.Timeline.Count, L.Get("Views.Diagnostics.PreviousUnclean"));
                try { services.MigrateStartup(); }
                catch (Exception error)
                {
                    diagnostics.Write(DiagnosticLevel.Warning, "settings", "autostart-failed", DiagnosticFault.Detail(error),
                        L.Get("Views.Diagnostics.AutostartFailed", DiagnosticFault.Reason(error)));
                    throw;
                }
                var window = services.CreateWindow(settings, trayLaunch, diagnostics);
                setMainWindow(window);
                recovery?.Close();
                services.RegisterActivation(window);
                window.Show();
            }
            catch (Exception error)
            {
                diagnostics?.Write(DiagnosticLevel.Error, "session", "start-failed", DiagnosticFault.Detail(error), L.Get("Core.StartFailedTitle"));
                var owner = recovery ?? new Window { Title = L.Get("Core.StartFailedTitle"), Width = 520, Height = 200 };
                owner.Show();
                await services.Dialogs.Message(owner, L.Get("Core.StartFailedTitle"), L.Get("Core.StartFailedBody", error.Message));
                shutdown(1);
            }
        }

        internal static string StartupDetail(CompanionSettings settings, bool trayLaunch)
        {
            string commit = string.IsNullOrEmpty(AppInfo.Commit) ? string.Empty : " (" + AppInfo.Commit + ")";
            return "Device Companion " + AppInfo.Version + commit + " " + AppInfo.Runtime +
                "; .NET " + Environment.Version + "; " + Environment.OSVersion.VersionString +
                "; arch=" + RuntimeInformation.ProcessArchitecture +
                "; language=" + L.Language + "; theme=" + settings.Theme +
                "; live=" + (settings.LiveUpdates ? "on" : "off") + " interval=" + settings.ReconciliationSeconds + "s" +
                "; mappings=" + (settings.Enabled ? "on" : "off") + "; profiles=" + settings.Profiles.Count +
                "; autostart=" + (trayLaunch ? "on" : "off") + "; tray=" + (PlatformServices.Current.CloseToTray ? "on" : "off");
        }

        internal class StartupBoundary
        {
            internal virtual ViewDialogs Dialogs => ViewDialogs.Default;
            internal virtual void InitializeData() => AppPaths.Initialize();
            internal virtual CompanionSettings Load() => CompanionSettings.Load();
            internal virtual void PreserveInvalidSettings() => File.Move(CompanionSettings.SettingsPath,
                CompanionSettings.SettingsPath + ".recovery-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + ".json");
            internal virtual void MigrateStartup()
            {
#if DEVICE_WINDOWS
                WindowsStartupRegistration.MigrateLegacy();
#endif
#if DEVICE_LINUX
                new LinuxStartupRegistration().MigrateLegacy();
#endif
            }
            internal virtual DiagnosticsState CreateDiagnostics() => new DiagnosticsState(DiagnosticsJournal.Open(AppPaths.DataDirectory));
            internal virtual Window CreateWindow(CompanionSettings settings, bool tray, DiagnosticsState diagnostics) => new MainWindow(settings, tray, diagnostics);
            internal virtual void RegisterActivation(Window window)
            {
                if (Program.Instance != null)
                    Program.Instance.ActivationRequested += () => Dispatcher.UIThread.Post(() => ((MainWindow)window).ActivateExisting());
            }
        }
    }
}
