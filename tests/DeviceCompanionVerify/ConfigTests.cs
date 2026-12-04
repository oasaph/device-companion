// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeviceCompanion
{
    // Built-in configs, the shared validator and the user descriptor loader.
    internal static class ConfigTests
    {
        internal static void Run()
        {
            TestCases.Run("device-config.repo", RepositoryConfigs);
            TestCases.Run("device-config.catalog", Catalog);
            TestCases.Run("device-config.rejections", Rejections);
            TestCases.Run("device-config.descriptor-rules", DescriptorRules);
            TestCases.Run("device-plugins.loader", Loader);
        }

        private static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("Device config: " + message);
        }

        private static string Descriptor(string id = "acme.keyboard", string category = "keyboard",
            string displayName = "Acme Keyboard", string capability = null, string extraMatch = null, string battery = null)
        {
            return "{\"schemaVersion\":1,\"protocol\":\"descriptor.v1\",\"id\":\"" + id + "\",\"displayName\":\"" + displayName +
                "\",\"manufacturer\":\"Acme\",\"category\":\"" + category + "\"" +
                (capability == null ? "" : ",\"capabilities\":[\"" + capability + "\"]") +
                ",\"matches\":[{\"vendorId\":4660,\"productId\":22136,\"interface\":0,\"usagePage\":65280,\"usage\":1," +
                "\"reportId\":0,\"inputBytes\":8,\"outputBytes\":8,\"featureBytes\":0" + (extraMatch ?? "") + "}]" +
                ",\"battery\":" + (battery ?? "{\"query\":\"00A1010000000000\",\"prefix\":\"00A1\",\"percentByte\":4,\"percentMask\":255," +
                "\"percentShift\":0,\"chargingByte\":5,\"chargingMask\":3,\"chargingShift\":0," +
                "\"chargingValues\":{\"1\":\"discharging\",\"3\":\"charging\"},\"invalidPercent\":[255]}") + "}";
        }

        private static DeviceConfig ParseDescriptor(string json) =>
            DeviceConfigLoader.Parse(Encoding.UTF8.GetBytes(json), "acme.json", false);

        private static T Throws<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T error) { return error; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }

        private static void RepositoryConfigs()
        {
            string directory = DeviceConfigValidation.RepositoryDirectory();
            Check(directory != null, "repository devices directory was not found");
            Check(DeviceConfigValidation.TryValidate(directory, out List<string> errors, out int count) && count == 2,
                "repository configs validate: " + String.Join("; ", errors));
            Check(DeviceConfigCatalog.If603Config.SourceFile == "DeviceCompanion.Devices.if603.json",
                "catalog reads the embedded resource");
            Check(Throws<InvalidDataException>(() => DeviceConfigCatalog.Parse(Encoding.UTF8.GetBytes("{}"), "broken.json"))
                .Message.Contains("broken.json", StringComparison.Ordinal), "catalog errors name the resource");
        }

        private static void Catalog()
        {
            DeviceConfig if603 = DeviceConfigCatalog.If603Config;
            Check(if603.Id == "hrebos.osiris-if603" && if603.Category == PeripheralCategory.Pointer &&
                if603.Protocol == DeviceProtocols.If603, "IF-603 identity");
            Check(if603.Capabilities == (PeripheralCapabilities.Battery | PeripheralCapabilities.Dpi |
                PeripheralCapabilities.Polling | PeripheralCapabilities.Settings | PeripheralCapabilities.InputTester),
                "IF-603 capabilities");
            Check(if603.Matches.Count == 2 && if603.Matches[0].Transport == PointerTransport.UsbCable &&
                if603.Matches[1].Transport == PointerTransport.WirelessReceiver, "IF-603 control transports");
            Check(if603.InputMatches.Count == 3 && if603.InputMatches.Count(match => match.Bus == HidBus.Bluetooth) == 1,
                "IF-603 input identities include Bluetooth");
            Check(if603.Pointer.DpiMinimum == 200 && if603.Pointer.DpiMaximum == 8000 && if603.Pointer.DpiStep == 100 &&
                if603.Pointer.StageCount == 6 && if603.Pointer.PollingRates.SequenceEqual(new[] { 125, 250, 500, 1000 }),
                "IF-603 editor ranges");

            DeviceConfig g535 = DeviceConfigCatalog.G535Config;
            Check(g535.Id == "logitech.g535" && g535.Category == PeripheralCategory.Audio &&
                g535.Protocol == DeviceProtocols.G535, "G535 identity");
            Check(g535.Capabilities == (PeripheralCapabilities.Battery | PeripheralCapabilities.Settings), "G535 capabilities");
            Check(g535.Matches.Count == 2 && g535.Matches[0].Priority == 0 && g535.Matches[1].Priority == 1, "G535 match ranking");
            Check(g535.Audio.MicPassthroughMinimum == 0 && g535.Audio.MicPassthroughMaximum == 100 &&
                g535.Audio.AutoOffMinutes.SequenceEqual(new[] { 0, 1, 2, 5, 10, 15, 30 }), "G535 audio ranges");
            Check(g535.Audio.IsAutoOff(10) && !g535.Audio.IsAutoOff(3), "G535 auto-off validation");

            Check(DeviceConfigCatalog.Profiles.Select(profile => profile.Id).SequenceEqual(new[] { "hrebos.osiris-if603", "logitech.g535" }),
                "catalog order is pointer then audio");
            Check(ReferenceEquals(PeripheralRegistry.Default.Models[0], DeviceConfigCatalog.If603),
                "registry default is built from the catalog");
            Check(!DeviceConfigCatalog.If603.IsPlugin && !DeviceConfigCatalog.If603.UseCategoryGlyph &&
                DeviceConfigCatalog.If603.Category == PeripheralCategory.Pointer, "built-in profile metadata");
            Check(DeviceConfigCatalog.FindProfile("logitech.g535")?.DisplayName == "Logitech G535" &&
                DeviceConfigCatalog.FindProfile("missing") == null, "profile lookup");
        }

        private static void Rejections()
        {
            void Reject(string json, string reason) =>
                Check(Throws<DeviceConfigException>(() => ParseDescriptor(json)).ReasonCode == reason, "expected " + reason + " for " + json);

            Reject("{", "invalid-json");
            Reject("[]", "invalid-root");
            Reject("{\"schemaVersion\":2}", "schema-version");
            Reject(Descriptor().Replace("\"schemaVersion\":1", "\"schemaVersion\":2"), "schema-version");
            Reject(Descriptor().Replace("\"id\":\"acme.keyboard\",", ""), "missing-field");
            Reject(Descriptor().Replace("\"displayName\":\"Acme Keyboard\",", "\"displayName\":\"Acme Keyboard\",\"unknown\":1,"), "unknown-field");
            Reject(Descriptor().Replace("\"protocol\":\"descriptor.v1\"", "\"protocol\":\"builtin.if603\""), "protocol");
            Reject(Descriptor().Replace("\"protocol\":\"descriptor.v1\"", "\"protocol\":\"builtin.g535\""), "protocol");
            Reject(Descriptor(capability: "battery"), "builtin-field");
            Reject(Descriptor().Replace("\"matches\":", "\"inputMatches\":[],\"matches\":"), "builtin-field");
            Reject(Descriptor().Replace("\"matches\":", "\"pointer\":{},\"matches\":"), "builtin-field");
            Reject(Descriptor(extraMatch: ",\"transport\":\"usbCable\""), "unknown-field");
            Reject(Descriptor(id: "Acme"), "id");
            Reject(Descriptor(id: "ab"), "id");
            Reject(Descriptor(displayName: new string('x', 81)), "invalid-field");
            Reject(Descriptor(category: "tablet"), "category");
            Reject(Descriptor(battery: "{\"query\":\"00A1\",\"prefix\":\"00A1\",\"percentByte\":4,\"percentMask\":255," +
                "\"chargingByte\":5,\"chargingMask\":3,\"chargingValues\":{\"1\":\"discharging\",\"3\":\"charging\"}}"), "battery");
            Reject(Descriptor(battery: "{\"query\":\"00A1010000000000\",\"prefix\":\"00A1\",\"percentByte\":8,\"percentMask\":255," +
                "\"chargingByte\":5,\"chargingMask\":3,\"chargingValues\":{\"1\":\"discharging\",\"3\":\"charging\"}}"), "battery");
            Reject(Descriptor(battery: "{\"query\":\"00A1010000000000\",\"prefix\":\"00A1\",\"percentByte\":4,\"percentMask\":0," +
                "\"chargingByte\":5,\"chargingMask\":3,\"chargingValues\":{\"1\":\"discharging\",\"3\":\"charging\"}}"), "battery");
            Reject(Descriptor(battery: "{\"query\":\"00A1010000000000\",\"prefix\":\"00A1\",\"percentByte\":4,\"percentMask\":255," +
                "\"chargingByte\":5,\"chargingMask\":3,\"chargingValues\":{\"1\":\"charging\",\"3\":\"charging\"}}"), "battery");
            Reject(Descriptor(battery: "{\"query\":\"00A1010000000000\",\"prefix\":\"00A1\",\"percentByte\":4,\"percentMask\":255," +
                "\"chargingByte\":5,\"chargingMask\":3,\"chargingValues\":{\"1\":\"discharging\"}}"), "battery");
            Reject(Descriptor().Replace("\"outputBytes\":8", "\"outputBytes\":9"), "battery");

            // Duplicate keys are file-level errors, not last-one-wins.
            Reject(Descriptor().Replace("\"id\":\"acme.keyboard\"", "\"id\":\"acme.keyboard\",\"id\":\"acme.keyboard\""), "duplicate-field");

            // Built-in context: no descriptor protocol, capabilities must match the codec.
            Check(Throws<DeviceConfigException>(() => DeviceConfigLoader.Parse(Encoding.UTF8.GetBytes(Descriptor()), "user.json", true))
                .ReasonCode == "protocol", "descriptor protocol rejected for built-ins");
            string if603 = File.ReadAllText(Path.Combine(DeviceConfigValidation.RepositoryDirectory(), "if603.json"));
            DeviceConfig parsed = DeviceConfigLoader.Parse(Encoding.UTF8.GetBytes(if603), "if603.json", true);
            Check(parsed.InputMatches.Count == 3 && parsed.IsBuiltIn && parsed.SourceFile == "if603.json", "built-in parse retains source");
            Check(Throws<DeviceConfigException>(() => DeviceConfigLoader.Parse(
                Encoding.UTF8.GetBytes(if603.Replace("\"dpi\", ", "")), "if603.json", true)).ReasonCode == "capabilities",
                "built-in capabilities must match the codec");
            Check(Throws<DeviceConfigException>(() => DeviceConfigLoader.Parse(
                Encoding.UTF8.GetBytes(if603.Replace("\"category\": \"pointer\"", "\"category\": \"audio\"")), "if603.json", true)).ReasonCode == "category",
                "built-in category must match the codec");
        }

        private static void DescriptorRules()
        {
            DeviceConfig config = ParseDescriptor(Descriptor());
            Check(config.Capabilities == PeripheralCapabilities.Battery && !config.IsBuiltIn, "descriptor derives battery only");
            Check(config.Battery.Query.SequenceEqual(new byte[] { 0x00, 0xA1, 0x01, 0, 0, 0, 0, 0 }), "query bytes");
            Check(config.Battery.Prefix.SequenceEqual(new byte[] { 0x00, 0xA1 }), "prefix bytes");
            Check(config.Battery.InvalidPercent.SequenceEqual(new[] { 255 }), "default invalid percent");

            var descriptor = new DescriptorDefinition(config);
            Check(descriptor.PersistedId == "plugin.acme.keyboard" && descriptor.IsPlugin && descriptor.UseCategoryGlyph, "plugin identity");
            Check(descriptor.SourceFile == "acme.json", "source file is a base name");
            HidEndpoint match = new HidEndpoint("native", "physical", HidBus.Usb, 4660, 22136, 0, 0, 65280, 1, 0, 8, 8, 0);
            Check(descriptor.Matches(match), "descriptor matches the declared endpoint");
            Check(!descriptor.Matches(match with { ProductId = 1 }), "product id is part of the identity");
            Check(!descriptor.Matches(match with { ReportId = 1 }), "report id is part of the identity");
            Check(!descriptor.Matches(match with { InterfaceNumber = 1 }), "interface is part of the identity");
            Check(descriptor.Matches(match with { PhysicalId = "other" }), "physical path is not part of the identity");
        }

        private static void Loader()
        {
            string root = ViewTestSupport.TempDirectory();
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "nested"));
                File.WriteAllText(Path.Combine(root, "a.json"), Descriptor("acme.alpha", displayName: "Alpha"));
                File.WriteAllText(Path.Combine(root, "b.json"), Descriptor("acme.beta", displayName: "Beta", category: "controller"));
                File.WriteAllText(Path.Combine(root, "c.json"), "{ broken");
                File.WriteAllText(Path.Combine(root, "nested", "ignored.json"), Descriptor("acme.nested"));
                File.WriteAllText(Path.Combine(root, "notes.txt"), Descriptor("acme.notes"));
                var (profiles, issues) = PeripheralPluginLoader.Load(root);
                Check(profiles.Count == 2 && profiles[0].Id == "acme.alpha" && profiles[1].Id == "acme.beta", "accepted descriptors in file order");
                Check(issues.Count == 1 && issues[0].FileName == "c.json" && issues[0].ReasonCode == "invalid-json", "rejected file keeps name and reason");

                // Duplicate ids: the later file is rejected; a built-in id is reserved.
                File.WriteAllText(Path.Combine(root, "d.json"), Descriptor("acme.alpha"));
                File.WriteAllText(Path.Combine(root, "e.json"), Descriptor("logitech.g535"));
                var duplicates = PeripheralPluginLoader.Load(root);
                Check(duplicates.Profiles.Count == 2, "duplicate ids are not accepted twice");
                Check(duplicates.Issues.Any(issue => issue.FileName == "d.json" && issue.ReasonCode == "duplicate-id"), "plugin duplicate rejected");
                Check(duplicates.Issues.Any(issue => issue.FileName == "e.json" && issue.ReasonCode == "duplicate-id"), "built-in id reserved");

                // Oversized files are rejected without parsing.
                string big = Path.Combine(root, "big.json");
                File.WriteAllText(big, new string(' ', DeviceConfigLoader.MaxFileBytes + 1));
                var oversized = PeripheralPluginLoader.Load(root);
                Check(oversized.Issues.Any(issue => issue.FileName == "big.json" && issue.ReasonCode == "file-too-large"), "oversized descriptor rejected");
                File.Delete(big);

                // Count limit: the 33rd file is rejected without being read.
                for (int i = 0; i < 33; i++)
                    File.WriteAllText(Path.Combine(root, "bulk-" + i.ToString("00") + ".json"), Descriptor("acme.bulk" + i.ToString("00")));
                var limited = PeripheralPluginLoader.Load(root);
                Check(limited.Issues.Count(issue => issue.ReasonCode == "too-many-files") >= 1, "file count limit enforced");
                Check(limited.Profiles.Count <= DeviceConfigLoader.MaxDescriptorFiles, "accepted count is capped");

                var missing = PeripheralPluginLoader.Load(Path.Combine(root, "missing"));
                Check(missing.Profiles.Count == 0 && missing.Issues.Count == 0, "a missing directory is not an error");
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
