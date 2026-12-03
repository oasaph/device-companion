// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;

namespace DeviceCompanion
{
    internal sealed record TestResult(string Name, bool Passed, double DurationSeconds, string Error);

    internal sealed class TestRun
    {
        private readonly List<TestResult> results = new();
        private readonly TextWriter output, errors;
        internal TestRun(TextWriter output = null, TextWriter errors = null)
        { this.output = output ?? Console.Out; this.errors = errors ?? Console.Error; }
        internal IReadOnlyList<TestResult> Results => results;
        internal int Failed => results.Count(result => !result.Passed);

        internal void Run(string name, Action body)
        {
            if (results.Any(result => result.Name == name)) throw new InvalidOperationException("Duplicate test name: " + name);
            var clock = Stopwatch.StartNew();
            string error = null;
            try { body(); }
            catch (Exception exception) { error = exception.ToString(); }
            Record(name, clock.Elapsed.TotalSeconds, error);
        }

        internal void Record(string name, double seconds, string error)
        {
            results.Add(new TestResult(name, error == null, seconds, error));
            output.WriteLine("{0}: {1} ({2:F3}s)", error == null ? "PASS" : "FAIL", name, seconds);
            if (error != null) errors.WriteLine(error);
        }

        internal void WriteReports(string directory)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "results.json"), JsonSerializer.Serialize(new
            {
                Platform = OperatingSystem.IsWindows() ? "Windows" : "Linux",
                Total = results.Count,
                Failed,
                Tests = results
            }, new JsonSerializerOptions { WriteIndented = true }));
            var suite = new XElement("testsuite", new XAttribute("name", "DeviceCompanionVerify"),
                new XAttribute("tests", results.Count), new XAttribute("failures", Failed),
                new XAttribute("time", results.Sum(result => result.DurationSeconds).ToString("R", CultureInfo.InvariantCulture)));
            foreach (var result in results)
            {
                var test = new XElement("testcase", new XAttribute("classname", "DeviceCompanionVerify"),
                    new XAttribute("name", result.Name),
                    new XAttribute("time", result.DurationSeconds.ToString("R", CultureInfo.InvariantCulture)));
                if (!result.Passed) test.Add(new XElement("failure", new XAttribute("message", "Regression failed"), result.Error));
                suite.Add(test);
            }
            new XDocument(suite).Save(Path.Combine(directory, "results.junit.xml"));
        }
    }

    internal static class TestCases
    {
        private static readonly TestRun run = new();
        internal static int Failed => run.Failed;
        internal static int Count => run.Results.Count;
        internal static void Run(string name, Action body) => run.Run(name, body);
        internal static void Suite(string name, Action body)
        {
            int before = Count;
            var clock = Stopwatch.StartNew();
            try { body(); }
            catch (Exception error) { run.Record(name + ".suite", clock.Elapsed.TotalSeconds, error.ToString()); return; }
            // Legacy suites remain one result until their individual scenarios are named.
            if (Count == before) run.Record(name, clock.Elapsed.TotalSeconds, null);
        }
        internal static void WriteReports(string directory) => run.WriteReports(directory);
    }
}
