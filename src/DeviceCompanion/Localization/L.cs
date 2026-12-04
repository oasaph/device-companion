// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace DeviceCompanion
{
    internal static class AppIdentity
    {
        internal const string Name = "Device Companion";
    }

    // UI resources are separate from device identities and persisted schema values.
    // A language change takes effect at startup, so worker/UI culture stays consistent.
    internal static class L
    {
        private static readonly CultureInfo SystemDisplayCulture = CultureInfo.CurrentUICulture;
        private static readonly CultureInfo SystemFormatCulture = CultureInfo.CurrentCulture;
        private static readonly Dictionary<string, string> English = Load("en");
        private static readonly Dictionary<string, string> Portuguese = Load("pt-BR");
        private static Dictionary<string, string> selected = English;
        internal static CultureInfo Culture { get; private set; } = CultureInfo.CurrentCulture;
        internal static string Language { get; private set; } = "en";

        internal static string ResolveLanguage(string preference, CultureInfo systemDisplayCulture)
        {
            if (preference == "en" || preference == "pt-BR") return preference;
            if (preference != "system" && !string.IsNullOrEmpty(preference))
                throw new ArgumentException("Unsupported language preference.", nameof(preference));
            return systemDisplayCulture.TwoLetterISOLanguageName == "pt" ? "pt-BR" : "en";
        }

        internal static void Configure(string preference)
        {
            Language = ResolveLanguage(preference, SystemDisplayCulture);
            selected = Language == "pt-BR" ? Portuguese : English;
            Culture = string.IsNullOrEmpty(preference) || preference == "system"
                ? SystemFormatCulture : CultureInfo.GetCultureInfo(preference);
            CultureInfo.DefaultThreadCurrentCulture = Culture;
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(Language);
            CultureInfo.CurrentCulture = Culture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(Language);
        }

        internal static string Get(string key)
        {
            if (selected.TryGetValue(key, out string value) || English.TryGetValue(key, out value)) return value;
            throw new KeyNotFoundException("Missing localization resource: " + key);
        }

        internal static string Get(string key, params object[] args) => string.Format(Culture, Get(key), args);

        // Open vocabularies (event kinds, reasons) probe before falling back.
        internal static bool TryGet(string key, out string value) =>
            selected.TryGetValue(key, out value) || English.TryGetValue(key, out value);

        internal static IReadOnlyDictionary<string, string> Resources(string language) => language switch
        {
            "en" => English,
            "pt-BR" => Portuguese,
            _ => throw new ArgumentException("Unsupported resource language.", nameof(language))
        };

        private static Dictionary<string, string> Load(string language)
        {
            Assembly assembly = typeof(L).Assembly;
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            string suffix = "." + language + ".json";
            foreach (string name in assembly.GetManifestResourceNames())
            {
                if (!name.Contains(".Localization.", StringComparison.Ordinal) || !name.EndsWith(suffix, StringComparison.Ordinal)) continue;
                using var stream = assembly.GetManifestResourceStream(name);
                using var document = JsonDocument.Parse(stream);
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    string value = property.Value.GetString();
                    if (string.IsNullOrEmpty(value) || !result.TryAdd(property.Name, value))
                        throw new InvalidOperationException("Empty or duplicate localization resource: " + property.Name);
                }
            }
            return result;
        }
    }
}
