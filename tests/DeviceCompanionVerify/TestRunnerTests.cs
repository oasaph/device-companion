// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;

namespace DeviceCompanion
{
    internal static class TestRunnerTests
    {
        internal static void Run()
        {
            TestCases.Run("runner.failure-report-and-continuation", () =>
            {
                string root = Path.Combine(Path.GetTempPath(), "device-companion-runner-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var run = new TestRun(TextWriter.Null, TextWriter.Null);
                    bool continued = false;
                    run.Run("failure<&", () => throw new IOException("preserve <error> & details"));
                    run.Run("next", () => continued = true);
                    if (!continued || run.Failed != 1 || run.Results.Count != 2) throw new Exception("A failed case hid remaining results");
                    run.WriteReports(root);
                    using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "results.json")));
                    var results = json.RootElement;
                    if (results.GetProperty("Failed").GetInt32() != 1 || results.GetProperty("Total").GetInt32() != 2 ||
                        results.GetProperty("Tests")[0].GetProperty("Error").GetString().IndexOf("preserve <error> & details", StringComparison.Ordinal) < 0 ||
                        !results.GetProperty("Tests")[1].GetProperty("Passed").GetBoolean()) throw new Exception("JSON lost failure or subsequent outcome");
                    var xml = XDocument.Load(Path.Combine(root, "results.junit.xml")).Root;
                    var cases = xml.Elements("testcase").ToArray();
                    if ((int)xml.Attribute("failures") != 1 || cases[0].Attribute("name").Value != "failure<&" ||
                        !cases[0].Element("failure").Value.Contains("preserve <error> & details", StringComparison.Ordinal) ||
                        cases[1].Element("failure") != null) throw new Exception("JUnit lost or misattributed results");
                }
                finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            });
        }
    }
}
