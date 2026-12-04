// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using DeviceCompanion;

internal static class Verify
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (DesktopPlatformTests.TryRunChild(args, out int childExit)) return childExit;
            if (DesktopLifecycleTests.TryRunChild(args, out childExit)) return childExit;
            if (TrayStripRenderer.TryRun(args, out int stripExit)) return stripExit;
            if (DeviceConfigValidation.TryRun(args, out int configExit)) return configExit;
            string resultsDirectory = ParseArguments(args);
            L.Configure("system");
            TestCases.Run("protocol", ProtocolChecks);
            TestCases.Suite("profiles", InputProfilesTests.Run);
            TestCases.Suite("notifications", NotificationTests.Run);
            TestCases.Suite("wired", WiredTransportTests.Run);
            TestCases.Suite("history", BatteryHistoryTests.Run);
            TestCases.Suite("diagnostics", DiagnosticsTests.Run);
            TestCases.Suite("input-state", InputTesterTests.Run);
            TestCases.Suite("localization", LocalizationTests.Run);
            TestCases.Suite("migration", MigrationTests.Run);
            TestCases.Suite("desktop", DesktopPlatformTests.Run);
            TestCases.Suite("evdev", EvdevTests.Run);
            TestCases.Suite("hid", HidNormalizationTests.Run);
            TestCases.Suite("runner", TestRunnerTests.Run);
            TestCases.Suite("settings-persistence", SettingsPersistenceTests.Run);
            TestCases.Suite("csv", BatteryHistoryCsvTests.Run);
            TestCases.Suite("monitor", PointerMonitorTests.Run);
            TestCases.Suite("headset", HeadsetTests.Run);
            TestCases.Suite("registry", RegistryTests.Run);
            TestCases.Suite("observation", ObservationLifecycleTests.Run);
            TestCases.Suite("window", WindowLifecycleTests.Run);
            TestCases.Suite("shell-behavior", ShellBehaviorTests.Run);
            TestCases.Suite("device-ui", DeviceUiTests.Run);
            TestCases.Suite("device-config", ConfigTests.Run);
            TestCases.Suite("device-plugins", PluginProtocolTests.Run);
            TestCases.Suite("issues", IssueFormTests.Run);
            TestCases.Suite("application-behavior", ApplicationBehaviorTests.Run);
            TestCases.Suite("desktop-lifecycle", DesktopLifecycleTests.Run);
            TestCases.Suite("history-view", BatteryHistoryViewTests.Run);
            TestCases.Suite("history-chart", BatteryHistoryChartTests.Run);
            BatteryHistoryViewTests.CaptureVisualEvidence();
            TestCases.Suite("diagnostics-view", DiagnosticsViewTests.Run);
            TestCases.Suite("profile-editor", ProfileEditorViewTests.Run);
            TestCases.Suite("remaining-core", RemainingCoreTests.Run);
#if DEVICE_WINDOWS
            TestCases.Suite("mapping-controller", MappingControllerTests.Run);
            TestCases.Suite("native-hid", WindowsHidNativeTests.Run);
#endif
            if (resultsDirectory != null) TestCases.WriteReports(resultsDirectory);
            Console.WriteLine("RESULT: {0} passed; {1} failed", TestCases.Count - TestCases.Failed, TestCases.Failed);
            if (TestCases.Failed != 0) return 1;
            if (Array.IndexOf(args, "--live-read") >= 0 || Array.IndexOf(args, "--hardware-roundtrip") >= 0)
            {
                using (var device = new MouseDevice())
                {
                    PointerSnapshot before = device.ReadSnapshot();
                    if (before == null) throw new InvalidOperationException("Receiver responded but mouse online state is not confirmed. No hardware writes attempted.");
                    Console.WriteLine("LIVE: transport={0}; firmware={1}; battery={2}; stage={3}; dpi={4}; poll-code={5}", before.Transport, before.Firmware, before.BatteryPercent, before.ActiveStage, before.Dpi[before.ActiveStage - 1], before.PollingCode);
                    if (Array.IndexOf(args, "--hardware-roundtrip") >= 0)
                    {
                        int temporaryStage = before.ActiveStage == 1 ? 2 : before.ActiveStage - 1;
                        Console.WriteLine("AUTHORIZED HARDWARE TEST: stage {0} -> {1}, then restore", before.ActiveStage, temporaryStage);
                        PointerSnapshot temporary = device.Apply(before, before.Dpi, temporaryStage, before.PollingCode);
                        Console.WriteLine("PASS: temporary stage readback = " + temporary.ActiveStage);
                        PointerSnapshot restored = device.Apply(temporary, before.Dpi, before.ActiveStage, before.PollingCode);
                        Require(restored.RawSettings.Skip(8).SequenceEqual(before.RawSettings.Skip(8)), "Original settings body was not restored");
                        Console.WriteLine("PASS: original settings body restored exactly; stage=" + restored.ActiveStage);
                    }
                }
            }
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.ToString());
            Console.Error.WriteLine("No blind hardware retry or restore will be attempted. If a write was uncertain, inspect the live profile and its saved backup.");
            return 1;
        }
    }
    private static void ProtocolChecks()
    {
            byte[] original = Hex("aa 0e 00 e4 38 00 00 00 00 01 02 06 04 20 03 b0 04 40 06 60 09 a0 0f 40 1f 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 02 01 0a ff ff 00 00 00 00 00 00 00 00 00 00");
            byte[] baseline = (byte[])original.Clone();
            PointerSnapshot decoded = Protocol.DecodeSettings(original);
            Require(decoded.Dpi.SequenceEqual(new[] {800,1200,1600,2400,4000,8000}) && decoded.ActiveStage == 4 && decoded.PollingCode == 2, "Recorded IF-603 decoding");
            byte[] write = Protocol.BuildSettingsWrite(original, decoded.Dpi, 3, 2, PointerTransport.WirelessReceiver);
            Require(original.SequenceEqual(baseline), "Write construction must not mutate the saved profile");
            Require(write.Take(8).SequenceEqual(Hex("55 0f ae 0a 2f 01 01 01")), "Family write envelope");
            for (int i = 8; i < 64; i++) Require(write[i] == (i == 12 ? 3 : original[i]), "Stage change corrupted preserved byte " + i);
            byte[] changed = Protocol.BuildSettingsWrite(original, new[] {200,500,1000,2000,4000,8000}, 6, 4, PointerTransport.WirelessReceiver);
            changed[0] = 0xaa; changed[1] = 0x0e; Array.Copy(original, 2, changed, 2, 6);
            var roundtrip = Protocol.DecodeSettings(changed);
            Require(roundtrip.Dpi.SequenceEqual(new[] {200,500,1000,2000,4000,8000}) && roundtrip.ActiveStage == 6 && roundtrip.PollingCode == 4, "DPI encoding round trip");
            Reject(delegate { Protocol.BuildSettingsWrite(original, new[] {0,1200,1600,2400,4000,8000}, 4, 2, PointerTransport.WirelessReceiver); });
            Reject(delegate { Protocol.BuildSettingsWrite(original, new[] {850,1200,1600,2400,4000,8000}, 4, 2, PointerTransport.WirelessReceiver); });
            Reject(delegate { Protocol.BuildSettingsWrite(original, decoded.Dpi, 0, 2, PointerTransport.WirelessReceiver); });
            Reject(delegate { Protocol.BuildSettingsWrite(original, decoded.Dpi, 4, 5, PointerTransport.WirelessReceiver); });
            Reject(delegate { Protocol.DecodeSettings(new byte[63]); });
            byte[] bad = (byte[])original.Clone(); bad[12] = 7;
            Reject(delegate { Protocol.DecodeSettings(bad); });
            Console.WriteLine("PASS: protocol decoding, endian encoding, preserved bytes, input validation");
    }
    private static byte[] Hex(string value) { return value.Split(' ').Select(x => Convert.ToByte(x, 16)).ToArray(); }
    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Reject(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        catch (InvalidDataException) { return; }
        throw new Exception("Unsafe input was accepted");
    }
    private static string ParseArguments(string[] args)
    {
        string results = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--live-read" || args[i] == "--hardware-roundtrip") continue;
            if (args[i] == "--results" && results == null && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                results = Path.GetFullPath(args[++i]);
            else throw new ArgumentException("Unknown, duplicate or incomplete verifier argument: " + args[i]);
        }
        return results;
    }
}
