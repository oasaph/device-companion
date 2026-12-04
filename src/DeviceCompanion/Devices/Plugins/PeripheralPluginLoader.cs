// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;

namespace DeviceCompanion
{
    // Reads user descriptor files from one data directory. Every accepted
    // profile came through the shared config validator; every rejected file
    // becomes a base-name plus reason-code row, never a startup failure.
    internal static class PeripheralPluginLoader
    {
        internal static (IReadOnlyList<DescriptorDefinition> Profiles, IReadOnlyList<PluginIssue> Issues) Load(string directory)
        {
            var profiles = new List<DescriptorDefinition>();
            var issues = new List<PluginIssue>();
            if (String.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                return (profiles.AsReadOnly(), issues.AsReadOnly());
            try
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                {
                    issues.Add(new PluginIssue(BaseName(directory), "reparse-point"));
                    return (profiles.AsReadOnly(), issues.AsReadOnly());
                }
            }
            catch (Exception error) when (IsFileError(error))
            {
                issues.Add(new PluginIssue(BaseName(directory), "unreadable"));
                return (profiles.AsReadOnly(), issues.AsReadOnly());
            }

            var files = new List<string>();
            try
            {
                foreach (string file in Directory.GetFiles(directory, "*", SearchOption.TopDirectoryOnly))
                    if (String.Equals(Path.GetExtension(file), ".json", StringComparison.OrdinalIgnoreCase)) files.Add(file);
            }
            catch (Exception error) when (IsFileError(error))
            {
                issues.Add(new PluginIssue(BaseName(directory), "unreadable"));
                return (profiles.AsReadOnly(), issues.AsReadOnly());
            }
            files.Sort(StringComparer.Ordinal);

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in BuiltInIds()) ids.Add(id);
            for (int i = 0; i < files.Count; i++)
            {
                string file = files[i];
                string name = BaseName(file);
                if (i >= DeviceConfigLoader.MaxDescriptorFiles)
                {
                    issues.Add(new PluginIssue(name, "too-many-files"));
                    continue;
                }
                try
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    {
                        issues.Add(new PluginIssue(name, "reparse-point"));
                        continue;
                    }
                    var info = new FileInfo(file);
                    if (info.Length > DeviceConfigLoader.MaxFileBytes)
                    {
                        // Never read a partial or oversized file.
                        issues.Add(new PluginIssue(name, "file-too-large"));
                        continue;
                    }
                    byte[] bytes;
                    using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (stream.Length > DeviceConfigLoader.MaxFileBytes)
                        {
                            issues.Add(new PluginIssue(name, "file-too-large"));
                            continue;
                        }
                        bytes = new byte[stream.Length];
                        int read = 0;
                        while (read < bytes.Length)
                        {
                            int count = stream.Read(bytes, read, bytes.Length - read);
                            if (count == 0) break;
                            read += count;
                        }
                        if (read != bytes.Length)
                        {
                            issues.Add(new PluginIssue(name, "invalid-json"));
                            continue;
                        }
                    }
                    DeviceConfig config = DeviceConfigLoader.Parse(bytes, name, false);
                    if (ids.Contains(config.Id) || ids.Contains("plugin." + config.Id))
                    {
                        issues.Add(new PluginIssue(name, "duplicate-id"));
                        continue;
                    }
                    ids.Add(config.Id);
                    profiles.Add(new DescriptorDefinition(config));
                }
                catch (DeviceConfigException error) { issues.Add(new PluginIssue(name, error.ReasonCode)); }
                catch (Exception error) when (IsFileError(error)) { issues.Add(new PluginIssue(name, "unreadable")); }
            }
            return (profiles.AsReadOnly(), issues.AsReadOnly());
        }

        private static IEnumerable<string> BuiltInIds()
        {
            foreach (IPeripheralProfile profile in DeviceConfigCatalog.Profiles) yield return profile.Id;
        }

        private static string BaseName(string path)
        {
            try { return Path.GetFileName(path); }
            catch (ArgumentException) { return ""; }
        }

        private static bool IsFileError(Exception error) =>
            error is IOException || error is UnauthorizedAccessException ||
            error is System.Security.SecurityException || error is NotSupportedException ||
            error is ArgumentException;
    }
}
