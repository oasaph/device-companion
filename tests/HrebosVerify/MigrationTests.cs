using System;
using System.IO;

namespace Hrebos
{
    public static class MigrationTests
    {
        public static void Run()
        {
            CopyPreservesExistingAndLegacy();
            PartialMigrationRetries();
            FreshInstallDoesNotResurrectLegacyData();
            UnsupportedStoredLanguagePreservesProfiles();
#if HREBOS_WINDOWS
            StartupCommandOwnership();
#endif
            LanguageValidation();
        }

        private static void Check(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException("Migration regression: " + description);
        }

        private static string TemporaryRoot() => Path.Combine(Path.GetTempPath(), "hrebos-migration-" + Guid.NewGuid().ToString("N"));

        private static void CopyPreservesExistingAndLegacy()
        {
            string root = TemporaryRoot();
            try
            {
                string legacy = Path.Combine(root, "Osiris");
                string target = Path.Combine(root, "HrebosCompanion");
                Directory.CreateDirectory(Path.Combine(legacy, "backups"));
                Directory.CreateDirectory(target);
                File.WriteAllText(Path.Combine(legacy, "settings.json"), "legacy settings");
                File.WriteAllText(Path.Combine(legacy, "battery-history.json"), "legacy history");
                File.WriteAllText(Path.Combine(legacy, "backups", "device.json"), "backup");
                File.WriteAllText(Path.Combine(legacy, "settings.json.recovery.json"), "recovery");
                File.WriteAllText(Path.Combine(target, "settings.json"), "current settings");
                Check(AppPaths.InitializeDataDirectory(root) == target, "new data directory returned");
                Check(File.ReadAllText(Path.Combine(target, "settings.json")) == "current settings", "destination is never overwritten");
                Check(File.ReadAllText(Path.Combine(target, "battery-history.json")) == "legacy history", "history copied");
                Check(File.ReadAllText(Path.Combine(target, "backups", "device.json")) == "backup", "nested backups copied");
                Check(File.ReadAllText(Path.Combine(target, "settings.json.recovery.json")) == "recovery", "recovery files copied");
                Check(File.ReadAllText(Path.Combine(legacy, "settings.json")) == "legacy settings", "legacy settings preserved");
                Check(File.ReadAllText(Path.Combine(legacy, "backups", "device.json")) == "backup", "legacy backups preserved");
                File.Delete(Path.Combine(target, "battery-history.json"));
                AppPaths.InitializeDataDirectory(root);
                Check(!File.Exists(Path.Combine(target, "battery-history.json")), "completed migration does not resurrect deleted history");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        private static void PartialMigrationRetries()
        {
            string root = TemporaryRoot();
            try
            {
                string legacy = Path.Combine(root, "Osiris");
                string target = Path.Combine(root, "HrebosCompanion");
                Directory.CreateDirectory(legacy);
                Directory.CreateDirectory(target);
                File.WriteAllText(Path.Combine(legacy, "settings.json"), "legacy");
                File.WriteAllText(Path.Combine(target, "settings.json"), "already copied and edited");
                File.WriteAllText(Path.Combine(legacy, "battery-history.json"), "history");
                Directory.CreateDirectory(Path.Combine(target, "battery-history.json"));
                bool failed = false;
                try { AppPaths.InitializeDataDirectory(root); }
                catch (IOException) { failed = true; }
                Check(failed, "file/directory collision is reported");
                Check(!File.Exists(Path.Combine(target, ".legacy-migration-complete")), "failed migration is not marked complete");
                Check(File.ReadAllText(Path.Combine(legacy, "battery-history.json")) == "history", "failure preserves original history");
                Check(Directory.GetFiles(target, ".migration-*.tmp").Length == 0, "failed copy leaves no partial target file");
                Directory.Delete(Path.Combine(target, "battery-history.json"));
                AppPaths.InitializeDataDirectory(root);
                Check(File.ReadAllText(Path.Combine(target, "battery-history.json")) == "history", "restart resumes incomplete migration");
                Check(File.ReadAllText(Path.Combine(target, "settings.json")) == "already copied and edited", "retry preserves existing settings");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        private static void FreshInstallDoesNotResurrectLegacyData()
        {
            string root = TemporaryRoot();
            try
            {
                string target = AppPaths.InitializeDataDirectory(root);
                Check(Directory.Exists(target), "fresh installation creates data directory");
                string legacy = Path.Combine(root, "Osiris");
                Directory.CreateDirectory(legacy);
                File.WriteAllText(Path.Combine(legacy, "settings.json"), "late legacy settings");
                AppPaths.InitializeDataDirectory(root);
                Check(!File.Exists(Path.Combine(target, "settings.json")), "subsequent legacy writes cannot replace a fresh installation");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

#if HREBOS_WINDOWS
        private static void StartupCommandOwnership()
        {
            string folder = Path.Combine(Path.GetTempPath(), "Hrebos owned app");
            string executable = Path.Combine(folder, "HrebosCompanion.exe");
            string command = "\"" + Path.Combine(folder, "OsirisCompanion.exe") + "\" --tray";
            Check(WindowsStartupRegistration.BuildCommand(executable) == "\"" + executable + "\" --tray", "startup command quotes path and preserves tray opt-in");
            Check(WindowsStartupRegistration.IsOwnedLegacyCommand(command, executable), "same-location legacy registration is owned");
            Check(!WindowsStartupRegistration.IsOwnedLegacyCommand(null, executable), "missing registration never enables startup");
            Check(!WindowsStartupRegistration.IsOwnedLegacyCommand(command + " --other", executable), "extra arguments are not migrated");
            Check(!WindowsStartupRegistration.IsOwnedLegacyCommand(command, Path.Combine(folder, "other", "HrebosCompanion.exe")), "another installation is not migrated");
            Check(!WindowsStartupRegistration.IsOwnedLegacyCommand(command, Path.Combine(folder, "unrelated.exe")), "unrelated executable cannot claim registration");
            Check(!WindowsStartupRegistration.IsOwnedLegacyCommand(command, "HrebosCompanion.exe"), "relative executable cannot claim registration");
            Check(InstanceActivation.LegacyMutexName == "Local\\OsirisCompanion.IF603" &&
                InstanceActivation.EventName == "Local\\OsirisCompanion.IF603.Activate", "legacy exclusion and activation remain compatible");
            Check(InstanceActivation.MutexName == "Local\\HrebosCompanion", "new instance identity is product-wide");
        }
#endif

        private static void LanguageValidation()
        {
            foreach (string language in new[] { "system", "en", "pt-BR" })
                new CompanionSettings { Language = language }.Validate();
            foreach (string language in new[] { null, "", "unsupported", "en-US" })
            {
                bool rejected = false;
                try { new CompanionSettings { Language = language }.Validate(); }
                catch (InvalidDataException) { rejected = true; }
                Check(rejected, "unsupported language cannot be saved");

            }
        }
        private static void UnsupportedStoredLanguagePreservesProfiles()
        {
            string root = TemporaryRoot();
            try
            {
                Directory.CreateDirectory(root);
                string path = Path.Combine(root, "settings.json");
                const string original = "{\"Enabled\":true,\"Language\":\"invalid-code\",\"Profiles\":[{\"Executable\":\"*\"},{\"Executable\":\"editor.exe\",\"SideBack\":3}]}";
                File.WriteAllText(path, original);
                var settings = CompanionSettings.Load(path);
                Check(settings.Language == "system" && settings.Enabled && settings.Profiles.Count == 2 &&
                    settings.Profiles[1].SideBack == MouseAction.Copy, "invalid language falls back without disabling or losing mappings");
                Check(File.ReadAllText(path) == original, "fallback does not rewrite stored preferences");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
    }
}
