// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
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
            try
            {
                services.InitializeData();
                CompanionSettings settings;
                try { settings = services.Load(); }
                catch (InvalidDataException error)
                {
                    recovery = new Window { Title = L.Get("Core.SettingsRecoveryTitle"), Width = 540, Height = 240,
                        Content = Ui.Text(L.Get("Core.SettingsRecoveryIntro")) };
                    Ui.Style(recovery); recovery.Show();
                    if (!await services.Dialogs.Confirm(recovery, L.Get("Core.SettingsRecoveryQuestion"),
                        L.Get("Core.SettingsRecoveryBody", error.Message), L.Get("Core.SettingsRecoveryAction")))
                    { recovery.Close(); shutdown(0); return; }
                    services.PreserveInvalidSettings();
                    settings = new CompanionSettings();
                }
                L.Configure(settings.Language);
                FrameworkLocalization.Install();
                services.MigrateStartup();
                var window = services.CreateWindow(settings, Array.IndexOf(args ?? Array.Empty<string>(), "--tray") >= 0);
                setMainWindow(window);
                recovery?.Close();
                services.RegisterActivation(window);
                window.Show();
            }
            catch (Exception error)
            {
                var owner = recovery ?? new Window { Title = L.Get("Core.StartFailedTitle"), Width = 520, Height = 200 };
                owner.Show();
                await services.Dialogs.Message(owner, L.Get("Core.StartFailedTitle"), L.Get("Core.StartFailedBody", error.Message));
                shutdown(1);
            }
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
            internal virtual Window CreateWindow(CompanionSettings settings, bool tray) => new MainWindow(settings, tray);
            internal virtual void RegisterActivation(Window window)
            {
                if (Program.Instance != null)
                    Program.Instance.ActivationRequested += () => Dispatcher.UIThread.Post(() => ((MainWindow)window).ActivateExisting());
            }
        }
    }
}
