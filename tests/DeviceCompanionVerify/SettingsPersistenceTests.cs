// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace DeviceCompanion
{
    internal static class SettingsPersistenceTests
    {
        internal static void Run()
        {
            TestCases.Run("settings.save.first-and-replace", () => Isolated(FirstAndReplace));
            TestCases.Run("settings.save.serialization-failure", () => Isolated(SerializationFailure));
            TestCases.Run("settings.save.commit-failure", () => Isolated(CommitFailure));
            TestCases.Run("settings.save.validation-failure", () => Isolated(ValidationFailure));
            TestCases.Run("settings.preferences.language", () => Isolated(Language));
            TestCases.Run("settings.preferences.theme", () => Isolated(Theme));
            TestCases.Run("settings.preferences.live", () => Isolated(Live));
            TestCases.Run("settings.preferences.alert", () => Isolated(Alert));
            TestCases.Run("settings.preferences.rejected-update", () => Isolated(RejectedPreference));
        }

        private static void Isolated(Action<string> test)
        {
            string directory = Path.Combine(Path.GetTempPath(), "device-companion-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try { test(Path.Combine(directory, "settings.json")); }
            finally { Directory.Delete(directory, true); }
        }

        private static CompanionSettings Fixture() => new CompanionSettings {
            Enabled = true, LowBatteryThreshold = 37, ReconciliationSeconds = 55,
            LiveUpdates = false, ProfileFeedback = false, Language = "pt-BR",
            Profiles = new() {
                new AppProfile { Executable = "*", Middle = MouseAction.Mute, ScrollMultiplier = 2 },
                new AppProfile { Executable = "private-editor.exe", SideBack = MouseAction.Copy,
                    SideForward = MouseAction.Paste, Middle = MouseAction.CloseTab,
                    ShiftWheelUp = MouseAction.ZoomIn, ShiftWheelDown = MouseAction.ZoomOut,
                    ShiftLeft = MouseAction.DesktopLeft, ShiftRight = MouseAction.DesktopRight,
                    ShiftEnabled = true, ShiftButton = 2, ReverseScroll = true,
                    ScrollMultiplier = 5, ShiftHorizontalScroll = true }
            }
        };

        private static string Serialize(CompanionSettings settings)
        {
            using var stream = new MemoryStream();
            new DataContractJsonSerializer(typeof(CompanionSettings)).WriteObject(stream, settings);
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("Settings persistence: " + message);
        }

        private static void NoTemporaryFiles(string path) =>
            Check(Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp").Length == 0, "temporary settings file survived");

        private static void Same(CompanionSettings expected, CompanionSettings actual) =>
            Check(Serialize(expected) == Serialize(actual), "persisted fields differ from the intended update");

        private static void FirstAndReplace(string path)
        {
            var settings = Fixture();
            settings.Save(path);
            Same(settings, CompanionSettings.Load(path));
            NoTemporaryFiles(path);
            settings.Profiles[1].SideBack = MouseAction.Undo;
            settings.Language = "en";
            settings.Save(path);
            Same(settings, CompanionSettings.Load(path));
            NoTemporaryFiles(path);
        }

        [DataContract]
        // An unsupported runtime type fails inside the real serializer, after temp creation.
        private sealed class UnsupportedProfile : AppProfile { }

        private static void SerializationFailure(string path)
        {
            var settings = Fixture();
            settings.Save(path);
            byte[] original = File.ReadAllBytes(path);
            settings.Profiles.Add(new UnsupportedProfile { Executable = "unsupported.exe" });
            bool failed = false;
            try { settings.Save(path); }
            catch (SerializationException) { failed = true; }
            Check(failed, "unsupported runtime profile was silently saved");
            Check(Convert.ToHexString(File.ReadAllBytes(path)) == Convert.ToHexString(original), "failed serialization replaced the original");
            Same(Fixture(), CompanionSettings.Load(path));
            NoTemporaryFiles(path);
        }

        private static void CommitFailure(string path)
        {
            // A directory at the destination fails File.Move on both supported OSes,
            // without relying on permissions, root status, or platform sharing semantics.
            Directory.CreateDirectory(path);
            string sentinel = Path.Combine(path, "owned.txt");
            File.WriteAllText(sentinel, "retain this original");
            bool failed = false;
            try { Fixture().Save(path); }
            catch (IOException) { failed = true; }
            catch (UnauthorizedAccessException) { failed = true; }
            Check(failed && File.ReadAllText(sentinel) == "retain this original", "failed commit changed the destination");
            NoTemporaryFiles(path);
        }

        private static void ValidationFailure(string path)
        {
            var settings = Fixture();
            settings.Save(path);
            string original = File.ReadAllText(path);
            settings.LowBatteryThreshold = 0;
            bool failed = false;
            try { settings.Save(path); }
            catch (InvalidDataException) { failed = true; }
            Check(failed && File.ReadAllText(path) == original, "invalid settings changed the original");
            NoTemporaryFiles(path);
        }

        private static void Language(string path)
        {
            var expected = Fixture();
            expected.Save(path);
            expected.Language = "en";
            Same(expected, CompanionPreferences.SaveLanguage("en", path));
            Same(expected, CompanionSettings.Load(path));
            NoTemporaryFiles(path);
        }

        private static void Theme(string path)
        {
            var expected = Fixture();
            expected.Save(path);
            expected.Theme = "dark";
            Same(expected, CompanionPreferences.SaveTheme("dark", path));
            Same(expected, CompanionSettings.Load(path));
            NoTemporaryFiles(path);
        }

        private static void Live(string path)
        {
            var expected = Fixture();
            expected.Save(path);
            expected.LiveUpdates = true;
            expected.ReconciliationSeconds = 90;
            Same(expected, CompanionPreferences.SaveLive(true, 90, path));
            Same(expected, CompanionSettings.Load(path));
            NoTemporaryFiles(path);
        }

        private static void Alert(string path)
        {
            var expected = Fixture();
            expected.Save(path);
            expected.LowBatteryThreshold = 12;
            Same(expected, CompanionPreferences.SaveAlert(12, path));
            Same(expected, CompanionSettings.Load(path));
            NoTemporaryFiles(path);
        }

        private static void RejectedPreference(string path)
        {
            Fixture().Save(path);
            string original = File.ReadAllText(path);
            foreach (Action update in new Action[] {
                () => CompanionPreferences.SaveLanguage("unsupported", path),
                () => CompanionPreferences.SaveTheme("sepia", path),
                () => CompanionPreferences.SaveLive(true, 0, path),
                () => CompanionPreferences.SaveAlert(101, path) })
            {
                bool failed = false;
                try { update(); }
                catch (InvalidDataException) { failed = true; }
                Check(failed && File.ReadAllText(path) == original, "rejected preference altered profiles or persisted preferences");
                NoTemporaryFiles(path);
            }
        }
    }
}
