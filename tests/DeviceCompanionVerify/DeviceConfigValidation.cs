// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;

namespace DeviceCompanion
{
    // The CI/local gate for built-in configs. It calls the same validator the
    // application uses at startup, so the schema cannot drift from docs or code.
    internal static class DeviceConfigValidation
    {
        internal static bool TryRun(string[] args, out int exit)
        {
            exit = 0;
            int index = Array.IndexOf(args, "--validate-device-configs");
            if (index < 0) return false;
            if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("--validate-device-configs needs a directory.");
                exit = 2;
                return true;
            }
            exit = Run(args[index + 1]) ? 0 : 1;
            return true;
        }

        internal static bool Run(string directory)
        {
            L.Configure("system");
            if (!TryValidate(directory, out List<string> errors, out int count))
            {
                foreach (string error in errors) Console.Error.WriteLine("FAIL " + error);
                return false;
            }
            Console.WriteLine("PASS: {0} built-in device configs validated in {1}", count, directory);
            return true;
        }

        // Silent core used by the gate and the repository regression test.
        internal static bool TryValidate(string directory, out List<string> errors, out int count)
        {
            errors = new List<string>();
            count = 0;
            if (String.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                errors.Add("(directory): missing-directory");
                return false;
            }
            var files = new List<string>();
            foreach (string file in Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly)) files.Add(file);
            files.Sort(StringComparer.Ordinal);
            if (files.Count == 0)
            {
                errors.Add("(directory): no-device-configs");
                return false;
            }
            foreach (string file in files)
            {
                string name = Path.GetFileName(file);
                try
                {
                    var info = new FileInfo(file);
                    if (info.Length > DeviceConfigLoader.MaxFileBytes)
                    {
                        errors.Add(name + ": file-too-large");
                        continue;
                    }
                    byte[] bytes = File.ReadAllBytes(file);
                    DeviceConfigLoader.Parse(bytes, name, true);
                    count++;
                }
                catch (DeviceConfigException error) { errors.Add(name + ": " + error.ReasonCode + " — " + error.Message); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    errors.Add(name + ": unreadable — " + error.Message);
                }
            }
            return errors.Count == 0;
        }

        // The repository copy keeps `verify.ps1` honest before CI runs.
        internal static string RepositoryDirectory()
        {
            DirectoryInfo current = new DirectoryInfo(AppContext.BaseDirectory);
            for (int depth = 0; depth < 10 && current != null; depth++, current = current.Parent)
            {
                string candidate = Path.Combine(current.FullName, "devices");
                if (File.Exists(Path.Combine(candidate, "if603.json"))) return candidate;
            }
            return null;
        }
    }
}
