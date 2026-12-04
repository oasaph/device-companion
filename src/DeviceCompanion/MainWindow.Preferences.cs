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
        private Control Preferences()
        {
            string startupLabel = L.Get(PlatformServices.Current.CloseToTray ? "Shell.StartWithApp" : "Desktop.LinuxStartWithSession", AppIdentity.Name);
            var startup = new CheckBox { Content = Ui.Text(startupLabel) };
            AutomationProperties.SetName(startup, startupLabel);
            var startupStatus = Ui.Text("", 14, Ui.Muted); bool restoring = false;
            try { startup.IsChecked = startupRegistration.Enabled; startupStatus.Text = L.Get(PlatformServices.Current.CloseToTray ? "Shell.StartupMoved" : "Desktop.LinuxStartupMoved"); }
            catch (Exception e) { startup.IsEnabled = false; startupStatus.Text = L.Get("Shell.StartupUnavailable", e.Message); }
            startup.IsCheckedChanged += async delegate { if (restoring) return; try { startupRegistration.SetEnabled(startup.IsChecked == true); startupStatus.Text = startup.IsChecked == true ? L.Get(PlatformServices.Current.CloseToTray ? "Shell.StartupEnabled" : "Desktop.LinuxStartupEnabled", AppIdentity.Name) : L.Get("Shell.StartupDisabled"); diagnostics.Write(DiagnosticLevel.Info, "signin", startup.IsChecked == true ? "enabled" : "disabled", startup.IsChecked == true ? "session launch enabled" : "session launch disabled", startupStatus.Text); } catch (Exception e) { restoring = true; startup.IsChecked = startup.IsChecked != true; restoring = false; diagnostics.Write(DiagnosticLevel.Warning, "settings", "save-failed", DiagnosticFault.Detail(e) + " field=signin", L.Get("Views.Diagnostics.SettingsSaveFailed", "signin")); await dialogs.Message(this, L.Get("Shell.StartupError"), e.Message); } };
            string[] languages = { "system", "en", "pt-BR" };
            var language = new ComboBox {
                ItemsSource = new[] { L.Get("Shell.LanguageSystem"), L.Get("Shell.LanguageEnglish"), L.Get("Shell.LanguagePortuguese") },
                SelectedIndex = Math.Max(0, Array.IndexOf(languages, settings.Language)),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetAutomationId(language, "preferences-language");
            var languageStatus = Ui.Text(L.Get("Shell.LanguageRestart"), 13, Ui.Muted);
            AutomationProperties.SetAutomationId(languageStatus, "preferences-language-status");
            bool restoringLanguage = false;
            language.SelectionChanged += async delegate {
                if (restoringLanguage || language.SelectedIndex < 0) return;
                try {
                    var persisted = CompanionPreferences.SaveLanguage(languages[language.SelectedIndex], settingsPath);
                    settings.Language = persisted.Language;
                    languageStatus.Text = L.Get("Shell.LanguageSaved", AppIdentity.Name);
                }
                catch (Exception e) {
                    restoringLanguage = true;
                    language.SelectedIndex = Math.Max(0, Array.IndexOf(languages, settings.Language));
                    restoringLanguage = false;
                    diagnostics.Write(DiagnosticLevel.Warning, "settings", "save-failed", DiagnosticFault.Detail(e) + " field=language", L.Get("Views.Diagnostics.SettingsSaveFailed", "language"));
                    await dialogs.Message(this, L.Get("Shell.LanguageError"), e.Message);
                }
            };
            string[] themes = { "system", "light", "dark" };
            var theme = new ComboBox {
                ItemsSource = new[] { L.Get("Shell.ThemeSystem"), L.Get("Shell.ThemeLight"), L.Get("Shell.ThemeDark") },
                SelectedIndex = Math.Max(0, Array.IndexOf(themes, settings.Theme)),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetAutomationId(theme, "preferences-theme");
            var themeStatus = Ui.Text("", 13, Ui.Muted);
            themeStatus.IsVisible = false;
            bool restoringTheme = false;
            theme.SelectionChanged += async delegate {
                if (restoringTheme || theme.SelectedIndex < 0) return;
                try {
                    var persisted = CompanionPreferences.SaveTheme(themes[theme.SelectedIndex], settingsPath);
                    settings.Theme = persisted.Theme;
                    Ui.ApplyTheme(settings.Theme);
                    themeStatus.Text = L.Get("Shell.ThemeSaved");
                    themeStatus.IsVisible = true;
                }
                catch (Exception e) {
                    restoringTheme = true;
                    theme.SelectedIndex = Math.Max(0, Array.IndexOf(themes, settings.Theme));
                    restoringTheme = false;
                    diagnostics.Write(DiagnosticLevel.Warning, "settings", "save-failed", DiagnosticFault.Detail(e) + " field=theme", L.Get("Views.Diagnostics.SettingsSaveFailed", "theme"));
                    await dialogs.Message(this, L.Get("Shell.ThemeError"), e.Message);
                }
            };
            startupStatus.FontSize = 13;
            var appearance = Ui.Card(Ui.Stack(
                Ui.CardHeader(L.Get("Shell.Appearance")),
                Ui.Field(L.Get("Shell.Theme"), theme), themeStatus,
                Ui.Rule(),
                Ui.Field(L.Get("Shell.Language"), language), languageStatus));
            var liveCard = Ui.Card(Ui.Stack(
                Ui.CardHeader(L.Get("Shell.LiveReadings")),
                live,
                Ui.Row(Ui.Field(L.Get("Shell.RefreshInterval"), interval), Ui.Button(L.Get("Shell.SaveInterval"), async () => await SaveLive())),
                Ui.Text(L.Get(PlatformServices.Current.CloseToTray ? "Shell.PauseOtherTools" : "Desktop.LinuxOtherTools"), 13, Ui.Muted)));
            var alerts = Ui.Card(Ui.Stack(
                Ui.CardHeader(L.Get("Shell.BatteryAlerts")),
                Ui.Field(L.Get("Shell.BatteryThreshold"), threshold),
                Ui.Button(L.Get("Shell.SaveThreshold"), async () => await SaveAlert())));
            var startupCard = Ui.Card(Ui.Stack(Ui.CardHeader(L.Get("Shell.Startup")), startup, startupStatus));
            return Page(appearance, liveCard, alerts, startupCard,
                Ui.Disclosure(L.Get("Shell.Privacy"), Ui.Text(L.Get("Shell.PrivacyBody"), 13, Ui.Muted)),
                Ui.Button(L.Get("Shell.ExitApp", AppIdentity.Name), async () => { exiting = true; await Exit(); }));
        }
        private async Task SaveAlert()
        {
            try { var persisted = CompanionPreferences.SaveAlert((int)(threshold.Value ?? settings.LowBatteryThreshold), settingsPath); settings.LowBatteryThreshold = persisted.LowBatteryThreshold; lowNotified.Clear(); await dialogs.Message(this, L.Get("Shell.AlertSaved"), L.Get("Shell.AlertSavedBody")); }
            catch (Exception e) { diagnostics.Write(DiagnosticLevel.Warning, "settings", "save-failed", DiagnosticFault.Detail(e) + " field=alert", L.Get("Views.Diagnostics.SettingsSaveFailed", "alert")); await dialogs.Message(this, L.Get("Shell.AlertError"), e.Message); }
        }
        private async Task SaveLive()
        {
            try
            {
                var persisted = CompanionPreferences.SaveLive(live.IsChecked == true, (int)(interval.Value ?? settings.ReconciliationSeconds), settingsPath);
                settings.ReconciliationSeconds = persisted.ReconciliationSeconds;
                settings.LiveUpdates = persisted.LiveUpdates;
                host.Configure(settings.LiveUpdates, settings.ReconciliationSeconds);
                if (!settings.LiveUpdates) { history.MarkGap("Live updates paused"); SelectedPointer?.MarkPaused(); }
                UpdateActions();
            }
            catch (Exception error)
            {
                savingLive = true; live.IsChecked = settings.LiveUpdates; interval.Value = settings.ReconciliationSeconds; savingLive = false;
                diagnostics.Write(DiagnosticLevel.Warning, "settings", "save-failed", DiagnosticFault.Detail(error) + " field=live", L.Get("Views.Diagnostics.SettingsSaveFailed", "live"));
                await dialogs.Message(this, L.Get("Shell.LiveError"), error.Message);
            }
        }
    }
}
