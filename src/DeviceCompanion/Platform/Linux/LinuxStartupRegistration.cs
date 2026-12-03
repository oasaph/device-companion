// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text;

namespace DeviceCompanion
{
    internal sealed class LinuxStartupRegistration : IStartupRegistration
    {
        private const string Owner = "X-DeviceCompanion-Owned=true";
        private const string LegacyOwner = "X-HrebosCompanion-Owned=true";
        private readonly string configuredRoot, configuredExecutable;
        internal LinuxStartupRegistration() { }
        internal LinuxStartupRegistration(string configRoot, string executable) { configuredRoot = configRoot; configuredExecutable = executable; }
        private string Root => configuredRoot ?? AppPaths.ResolveLinuxConfigRoot(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        private string Executable => configuredExecutable ?? Environment.ProcessPath;
        private string EntryPath => Path.Combine(Root, "autostart", "device-companion.desktop");
        private string LegacyEntryPath => Path.Combine(Root, "autostart", "hrebos-companion.desktop");
        public bool Enabled => ReadOwned(false) is string text && text == BuildEntry(Executable);

        // Adopt the previous generation's owned autostart entry: create and verify the new
        // entry first, then remove only that legacy file. Foreign or linked entries stay.
        internal void MigrateLegacy()
        {
            string legacy = LegacyEntryPath;
            if (!File.Exists(legacy) && new FileInfo(legacy).LinkTarget == null) return;
            if ((File.GetAttributes(legacy) & FileAttributes.ReparsePoint) != 0) return;
            if (!Array.Exists(File.ReadAllText(legacy).Split('\n'), line => line.TrimEnd('\r') == LegacyOwner)) return;
            string current = EntryPath;
            if (File.Exists(current) || new FileInfo(current).LinkTarget != null)
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return;
                if (ReadOwned(false) == null) return; // Never overwrite an entry this app does not own.
            }
            SetEnabled(true);
            if (Enabled) File.Delete(legacy);
        }

        internal static string BuildEntry(string executable)
        {
            if (string.IsNullOrEmpty(executable) || !Path.IsPathFullyQualified(executable) || executable.IndexOfAny(new[] { '\n', '\r', '\t', '\0', '=' }) >= 0)
                throw new IOException(L.Get("Core.ExecutableUnavailable"));
            // Exec quoting is parsed after desktop-entry string escaping. Percent fields must be literal.
            string argument = Path.GetFullPath(executable).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("`", "\\`").Replace("$", "\\$").Replace("%", "%%");
            argument = argument.Replace("\\", "\\\\");
            return "[Desktop Entry]\nType=Application\nName=Device Companion\nExec=\"" + argument + "\"\nTerminal=false\n" + Owner + "\n";
        }

        private string ReadOwned(bool requireOwnership)
        {
            string path = EntryPath;
            if (!File.Exists(path) && new FileInfo(path).LinkTarget == null) return null;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException(L.Get("Desktop.StartupUnowned"));
            string text = File.ReadAllText(path);
            bool owned = Array.Exists(text.Split('\n'), line => line.TrimEnd('\r') == Owner);
            if (!owned && requireOwnership) throw new IOException(L.Get("Desktop.StartupUnowned"));
            return owned ? text : null;
        }

        public void SetEnabled(bool enabled)
        {
            string directory = Path.GetDirectoryName(EntryPath);
            // Autostart is shared with other applications: reject links, do not change its mode.
            LinuxRuntimeDirectory.EnsureDirectoryAncestors(directory);
            ReadOwned(true);
            if (!enabled) { if (File.Exists(EntryPath)) File.Delete(EntryPath); return; }
            string temporary = Path.Combine(directory, ".device-companion-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var output = new FileStream(temporary, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite }))
                {
                    byte[] content = Encoding.UTF8.GetBytes(BuildEntry(Executable));
                    output.Write(content); output.Flush(true);
                }
                bool replacing = ReadOwned(true) != null;
                File.Move(temporary, EntryPath, replacing);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            if (!Enabled) throw new IOException(L.Get("Core.StartupMismatch"));
        }
    }
}
