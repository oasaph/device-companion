using System;
using System.IO;

namespace Hrebos
{
    internal static class AppPaths
    {
        private static readonly Lazy<string> dataDirectory = new(() =>
#if HREBOS_WINDOWS
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HrebosCompanion")
#else
            CreateLinuxDataDirectory()
#endif
        );
        internal static string DataDirectory => dataDirectory.Value;

        internal static string ResolveLinuxDataRoot(string xdg, string home) => Path.Combine(
            !string.IsNullOrEmpty(xdg) && Path.IsPathFullyQualified(xdg) ? xdg : Path.Combine(home, ".local", "share"), "HrebosCompanion");
        internal static string ResolveLinuxConfigRoot(string xdg, string home) =>
            !string.IsNullOrEmpty(xdg) && Path.IsPathFullyQualified(xdg) ? xdg : Path.Combine(home, ".config");

        internal static void Initialize()
        {
#if HREBOS_WINDOWS
            InitializeDataDirectory(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
#else
            _ = DataDirectory;
#endif
        }

#if HREBOS_LINUX
        private static string CreateLinuxDataDirectory() => CreateLinuxDataDirectory(
            Environment.GetEnvironmentVariable("XDG_DATA_HOME"), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        internal static string CreateLinuxDataDirectory(string xdg, string home)
        {
            string path = ResolveLinuxDataRoot(xdg, home);
            try { LinuxRuntimeDirectory.EnsurePrivateDirectory(path); return path; }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            { throw new IOException(L.Get("Desktop.DataDirectoryFailed", path, error.Message), error); }
        }
#endif

        // Copy, never move: legacy data remains available for recovery or rollback. A marker
        // is committed only after every copy succeeds, so interrupted migration is retryable.
        internal static string InitializeDataDirectory(string localApplicationData)
        {
            string source = Path.Combine(localApplicationData, "Osiris");
            string destination = Path.Combine(localApplicationData, "HrebosCompanion");
            string marker = Path.Combine(destination, ".legacy-migration-complete");
            try
            {
                Directory.CreateDirectory(destination);
                RejectLink(destination);
                if (File.Exists(marker)) { RejectLink(marker); return destination; }
                if (Directory.Exists(source)) CopyMissing(source, destination);
                using (var completed = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    completed.Flush(true);
                return destination;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is System.Security.SecurityException)
            {
                throw new IOException(L.Get("Core.MigrationFailed", source, destination, error.Message), error);
            }
        }

        private static void CopyMissing(string source, string destination)
        {
            RejectLink(source);
            RejectLink(destination);
            foreach (string entry in Directory.EnumerateFileSystemEntries(source))
            {
                // This destination-owned completion marker is never imported from legacy data.
                if (String.Equals(Path.GetFileName(entry), ".legacy-migration-complete", StringComparison.OrdinalIgnoreCase)) continue;
                RejectLink(entry);
                string target = Path.Combine(destination, Path.GetFileName(entry));
                if (Directory.Exists(entry))
                {
                    Directory.CreateDirectory(target);
                    CopyMissing(entry, target);
                    continue;
                }
                if (File.Exists(target)) { RejectLink(target); continue; }
                string temporary = Path.Combine(destination, ".migration-" + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (var input = new FileStream(entry, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        input.CopyTo(output);
                        output.Flush(true);
                    }
                    File.Move(temporary, target); // Never replace an existing destination.
                }
                finally
                {
                    try { if (File.Exists(temporary)) File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        private static void RejectLink(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException(L.Get("Core.MigrationLink", path));
        }
    }
}
