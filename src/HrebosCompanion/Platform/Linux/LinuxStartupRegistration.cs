using System;
using System.IO;
using System.Text;

namespace Hrebos
{
    internal sealed class LinuxStartupRegistration : IStartupRegistration
    {
        private const string Owner = "X-HrebosCompanion-Owned=true";
        private readonly string configuredRoot, configuredExecutable;
        internal LinuxStartupRegistration() { }
        internal LinuxStartupRegistration(string configRoot, string executable) { configuredRoot = configRoot; configuredExecutable = executable; }
        private string Root => configuredRoot ?? AppPaths.ResolveLinuxConfigRoot(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        private string Executable => configuredExecutable ?? Environment.ProcessPath;
        private string EntryPath => Path.Combine(Root, "autostart", "hrebos-companion.desktop");
        public bool Enabled => ReadOwned(false) is string text && text == BuildEntry(Executable);

        internal static string BuildEntry(string executable)
        {
            if (string.IsNullOrEmpty(executable) || !Path.IsPathFullyQualified(executable) || executable.IndexOfAny(new[] { '\n', '\r', '\t', '\0', '=' }) >= 0)
                throw new IOException(L.Get("Core.ExecutableUnavailable"));
            // Exec quoting is parsed after desktop-entry string escaping. Percent fields must be literal.
            string argument = Path.GetFullPath(executable).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("`", "\\`").Replace("$", "\\$").Replace("%", "%%");
            argument = argument.Replace("\\", "\\\\");
            return "[Desktop Entry]\nType=Application\nName=Hrebos Companion\nExec=\"" + argument + "\"\nTerminal=false\n" + Owner + "\n";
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
            string temporary = Path.Combine(directory, ".hrebos-" + Guid.NewGuid().ToString("N") + ".tmp");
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
