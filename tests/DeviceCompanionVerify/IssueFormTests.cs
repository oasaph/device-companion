// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DeviceCompanion
{
    // GitHub issue forms are YAML. This reads the subset the templates use
    // (indentation maps/lists, inline arrays, block scalars) so a malformed
    // form or a missing field fails the suite instead of the issue page.
    internal static class IssueFormTests
    {
        internal static void Run()
        {
            TestCases.Run("issues.forms", Forms);
            TestCases.Run("issues.prefill", Prefill);
            TestCases.Run("community.conduct-links", ConductLinks);
        }

        private static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("Issue forms: " + message);
        }

        private static string Root()
        {
            string devices = DeviceConfigValidation.RepositoryDirectory();
            Check(devices != null, "repository root was not found");
            return Directory.GetParent(devices).FullName;
        }

        private static string Read(string relative) => File.ReadAllText(Path.Combine(Root(), relative));

        private static void Forms()
        {
            var bug = Map(ParseYaml(Read(".github/ISSUE_TEMPLATE/bug_report.yml")));
            Check(Text(Get(bug, "name")) == "Bug report", "bug form name");
            var fields = Fields(bug);
            Check(fields.ContainsKey("device") && Required(fields["device"]), "bug form asks for the device and requires it");
            Check(Text(Attribute(fields["device"], "placeholder")).Contains("plugin.", StringComparison.Ordinal), "device placeholder shows a descriptor id");
            Check(Scalars(Attribute(fields["device-category"], "options")).Contains("Keyboard"), "device category choices");
            Check(Scalars(Attribute(fields["connection"], "options")).Contains("USB (other peripheral)"),
                "connection choices cover other peripherals");
            Check(Scalars(Attribute(fields["connection"], "options")).Contains("Bluetooth (input observation only)"),
                "Bluetooth stays input-only");
            Check(PrivacyRequired(fields["privacy"]), "privacy acknowledgement is required");

            var support = Map(ParseYaml(Read(".github/ISSUE_TEMPLATE/device-support.yml")));
            Check(Text(Get(support, "name")) == "Device support request", "device support form name");
            Check(Scalars(Get(support, "labels")).Contains("enhancement"), "device support label");
            var supportFields = Fields(support);
            foreach (string id in new[] { "device", "manufacturer", "ids", "category", "transport", "scope", "descriptor", "testing", "platform", "privacy" })
                Check(supportFields.ContainsKey(id), "device support form is missing `" + id + "`");
            Check(Scalars(Attribute(supportFields["scope"], "options")).Contains("Battery and charging only (read-only descriptor)"),
                "descriptor scope is explicit");
            Check(PrivacyRequired(supportFields["privacy"]), "device support privacy acknowledgement");

            var config = Map(ParseYaml(Read(".github/ISSUE_TEMPLATE/config.yml")));
            var links = AsList(Get(config, "contact_links")).Select(Map).ToList();
            Check(links.Count == 1 && Text(Get(links[0], "name")) == "Code of conduct" &&
                Text(Get(links[0], "url")).EndsWith("CODE_OF_CONDUCT.md", StringComparison.Ordinal),
                "the chooser links the code of conduct");

            string pr = Read(".github/pull_request_template.md");
            foreach (string required in new[] { "-ValidateConfigs", "--validate-configs", "no writes, no input observation",
                "matching compiled codec", "Code of Conduct" })
                Check(pr.Contains(required, StringComparison.Ordinal), "PR template is missing `" + required + "`");
        }

        private static void Prefill()
        {
            var prefill = IssuePrefill.Create(PointerTransport.UsbCable, "HREBOS Osiris IF-603 (hrebos.osiris-if603)");
            Check(prefill.Device == "HREBOS Osiris IF-603 (hrebos.osiris-if603)" &&
                prefill.Parameters().Contains("&device=" + Uri.EscapeDataString(prefill.Device), StringComparison.Ordinal),
                "the device becomes a prefill parameter");
            Check(prefill.Facts().Contains("Device: HREBOS Osiris IF-603", StringComparison.Ordinal),
                "the timeline head names the device");
            Check(IssuePrefill.Create(PointerTransport.Unknown, null).Device == IssuePrefill.NoDevice,
                "no selection reports no device");

            string timeline = String.Join("\n", Enumerable.Repeat("timeline row with some detail", 2000));
            string url = AppInfo.IssueUrl(prefill, "Session preview", timeline);
            Check(url.Contains("&device=" + Uri.EscapeDataString(prefill.Device), StringComparison.Ordinal),
                "the URL keeps the device field");
            Check(url.Contains(Uri.EscapeDataString(L.Get("Views.Diagnostics.TimelineTrimmed")), StringComparison.Ordinal),
                "the timeline is trimmed inside the budget");
            Check(url.Length < AppInfo.TimelineUrlLimit + 400, "the URL stays inside the request budget");
            Check(Uri.UnescapeDataString(url).Contains("Device: HREBOS Osiris IF-603"), "the trimmed URL keeps the facts head");
        }

        private static void ConductLinks()
        {
            string code = Read("CODE_OF_CONDUCT.md");
            Check(code.Contains("Contributor Covenant", StringComparison.Ordinal) &&
                code.Contains("version 2.1", StringComparison.Ordinal) &&
                code.Contains("contato@asaph.dev.br", StringComparison.Ordinal) &&
                !code.Contains("[INSERT CONTACT METHOD]", StringComparison.Ordinal),
                "the code of conduct is Contributor Covenant 2.1 with the enforcement contact");
            foreach (string file in new[] { "CONTRIBUTING.md", "README.md", "docs/README.md" })
                Check(Read(file).Contains("CODE_OF_CONDUCT.md", StringComparison.Ordinal), file + " links the code of conduct");
            Check(Read("CONTRIBUTING.md").Contains("## Community conduct", StringComparison.Ordinal),
                "contributing states the conduct expectation");
        }

        // ---- YAML subset reader -------------------------------------------------

        private sealed class Line
        {
            internal Line(int indent, string text) { Indent = indent; Text = text; }
            internal int Indent { get; }
            internal string Text { get; }
        }

        internal static object ParseYaml(string text)
        {
            var lines = new List<Line>();
            foreach (string raw in text.TrimStart('\uFEFF').Replace("\r\n", "\n").Split('\n'))
            {
                if (String.IsNullOrWhiteSpace(raw)) continue;
                string trimmed = raw.TrimStart(' ');
                if (trimmed.StartsWith("#", StringComparison.Ordinal)) continue;
                lines.Add(new Line(raw.Length - trimmed.Length, trimmed.TrimEnd()));
            }
            if (lines.Count == 0) return null;
            int index = 0;
            return ParseBlock(lines, ref index, lines[0].Indent);
        }

        private static object ParseBlock(List<Line> lines, ref int index, int indent)
        {
            if (index < lines.Count && lines[index].Text.StartsWith("- ", StringComparison.Ordinal))
                return ParseList(lines, ref index, indent);
            if (index < lines.Count && lines[index].Text.IndexOf(':') < 0)
            {
                string scalar = lines[index].Text;
                index++;
                return Scalar(scalar);
            }
            var map = new Dictionary<string, object>(StringComparer.Ordinal);
            while (index < lines.Count && lines[index].Indent == indent &&
                !lines[index].Text.StartsWith("- ", StringComparison.Ordinal))
            {
                Line line = lines[index++];
                int colon = line.Text.IndexOf(':');
                if (colon <= 0) throw new InvalidDataException("yaml: expected `key: value` but found " + line.Text);
                string key = line.Text.Substring(0, colon).Trim();
                string rest = line.Text.Substring(colon + 1).Trim();
                if (rest == "|" || rest == ">")
                {
                    var block = new List<string>();
                    int blockIndent = index < lines.Count && lines[index].Indent > indent ? lines[index].Indent : indent + 1;
                    while (index < lines.Count && lines[index].Indent >= blockIndent)
                    {
                        block.Add(lines[index].Text);
                        index++;
                    }
                    map[key] = String.Join("\n", block);
                }
                else if (rest.Length == 0)
                {
                    map[key] = index < lines.Count && lines[index].Indent > indent
                        ? ParseBlock(lines, ref index, lines[index].Indent) : null;
                }
                else map[key] = Scalar(rest);
            }
            return map;
        }

        private static object ParseList(List<Line> lines, ref int index, int indent)
        {
            var list = new List<object>();
            while (index < lines.Count && lines[index].Indent == indent &&
                lines[index].Text.StartsWith("- ", StringComparison.Ordinal))
            {
                int itemIndent = indent + 2;
                var block = new List<Line> { new Line(itemIndent, lines[index].Text.Substring(2).Trim()) };
                index++;
                while (index < lines.Count && lines[index].Indent > indent)
                {
                    block.Add(lines[index]);
                    index++;
                }
                int blockIndex = 0;
                list.Add(ParseBlock(block, ref blockIndex, itemIndent));
            }
            return list;
        }

        private static object Scalar(string value)
        {
            if (value == "null" || value == "~") return null;
            if (value == "true") return true;
            if (value == "false") return false;
            if (Int32.TryParse(value, out int number)) return number;
            if (value.StartsWith("[", StringComparison.Ordinal) && value.EndsWith("]", StringComparison.Ordinal))
            {
                string inner = value.Substring(1, value.Length - 2).Trim();
                if (inner.Length == 0) return new List<object>();
                return inner.Split(',').Select(item => Scalar(item.Trim())).ToList();
            }
            if (value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[value.Length - 1] == value[0])
                return value.Substring(1, value.Length - 2);
            return value;
        }

        private static Dictionary<string, object> Map(object value) => (Dictionary<string, object>)value;
        private static List<object> AsList(object value) => (List<object>)value;
        private static string Text(object value) => value as string;
        private static object Get(Dictionary<string, object> map, string key) => map.TryGetValue(key, out object value) ? value : null;
        private static object Attribute(object field, string key) => Get(Map(Get(Map(field), "attributes")), key);
        private static bool PrivacyRequired(object field) =>
            AsList(Attribute(field, "options")).Select(Map).Any(option =>
                option.TryGetValue("required", out object value) && value is bool flag && flag);
        private static bool Required(object field) => Get(Map(field), "validations") is Dictionary<string, object> validations &&
            validations.TryGetValue("required", out object value) && value is bool flag && flag;
        private static IEnumerable<string> Scalars(object value) => AsList(value).Select(Text);

        private static Dictionary<string, Dictionary<string, object>> Fields(Dictionary<string, object> form)
        {
            var result = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
            foreach (object item in AsList(Get(form, "body")))
            {
                var entry = Map(item);
                string id = Text(Get(entry, "id"));
                if (!String.IsNullOrEmpty(id)) result[id] = entry;
            }
            return result;
        }
    }
}