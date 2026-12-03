// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DeviceCompanion
{
    internal static class LocalizationTests
    {
        internal static void Run()
        {
            Check(L.ResolveLanguage("system", CultureInfo.GetCultureInfo("pt-BR")) == "pt-BR", "Brazilian system locale");
            Check(L.ResolveLanguage("system", CultureInfo.GetCultureInfo("pt-PT")) == "pt-BR", "Portuguese parent fallback");
            Check(L.ResolveLanguage("system", CultureInfo.GetCultureInfo("ja-JP")) == "en", "Unsupported system locale falls back to English");
            Check(L.ResolveLanguage("en", CultureInfo.GetCultureInfo("pt-BR")) == "en", "Explicit language overrides system");
            Check(L.ResolveLanguage("pt-BR", CultureInfo.GetCultureInfo("en-US")) == "pt-BR", "Explicit Portuguese override");
            var english = L.Resources("en");
            var portuguese = L.Resources("pt-BR");
            Check(english.Count != 0 && english.Keys.OrderBy(x => x).SequenceEqual(portuguese.Keys.OrderBy(x => x)), "Complete translation key parity");
            foreach (var item in english)
            {
                var en = System.Text.CompositeFormat.Parse(item.Value);
                var pt = System.Text.CompositeFormat.Parse(portuguese[item.Key]);
                Check(en.MinimumArgumentCount == pt.MinimumArgumentCount, "Translation placeholder count: " + item.Key);
                Check(PlaceholderIndices(item.Value).SequenceEqual(PlaceholderIndices(portuguese[item.Key])), "Translation argument identity: " + item.Key);
            }
            CultureInfo culture = CultureInfo.CurrentCulture, ui = CultureInfo.CurrentUICulture;
            CultureInfo defaultCulture = CultureInfo.DefaultThreadCurrentCulture, defaultUi = CultureInfo.DefaultThreadCurrentUICulture;
            try
            {
                L.Configure("pt-BR");
                Check(L.Culture.Name == "pt-BR" && (1.5).ToString("N1", L.Culture) == "1,5", "Localized numeric formatting");
                foreach (var item in portuguese) Check(L.Get(item.Key) == item.Value, "Portuguese lookup: " + item.Key);
                L.Configure("en");
                foreach (var item in english) Check(L.Get(item.Key) == item.Value, "English lookup: " + item.Key);
            }
            finally
            {
                L.Configure("system");
                CultureInfo.DefaultThreadCurrentCulture = defaultCulture; CultureInfo.DefaultThreadCurrentUICulture = defaultUi;
                CultureInfo.CurrentCulture = culture; CultureInfo.CurrentUICulture = ui;
            }
            Console.WriteLine("PASS: system language selection, locale fallback, complete resources and formatting contracts");
        }

        private static int[] PlaceholderIndices(string value)
        {
            var indices = new System.Collections.Generic.SortedSet<int>();
            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] != '{') continue;
                if (i + 1 < value.Length && value[i + 1] == '{') { i++; continue; }
                int start = ++i;
                while (i < value.Length && char.IsAsciiDigit(value[i])) i++;
                indices.Add(int.Parse(value.AsSpan(start, i - start), CultureInfo.InvariantCulture));
            }
            return indices.ToArray();
        }
        private static void Check(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException("Localization regression: " + description);
        }
    }
}
