// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeviceCompanion
{
    // One validator for built-in configs and user descriptors. Every caller
    // (catalog, plugin loader, verifier/CI gate) parses through this type, so
    // the shipped schema cannot drift from the documented one.
    internal sealed class DeviceConfigException : Exception
    {
        internal string ReasonCode { get; }
        internal DeviceConfigException(string reasonCode, string message) : base(message) { ReasonCode = reasonCode; }
    }

    internal static class DeviceConfigLoader
    {
        internal const int MaxFileBytes = 65536;
        internal const int MaxDescriptorFiles = 32;
        internal const int MaxMatches = 8;

        private static readonly Regex IdPattern = new Regex("^[a-z0-9][a-z0-9.-]{2,47}$", RegexOptions.CultureInvariant);
        private static readonly string[] BuiltInProtocols = { DeviceProtocols.If603, DeviceProtocols.G535 };

        private static readonly PeripheralCapabilities If603Capabilities = PeripheralCapabilities.Battery | PeripheralCapabilities.Dpi |
            PeripheralCapabilities.Polling | PeripheralCapabilities.Settings | PeripheralCapabilities.InputTester;
        private static readonly PeripheralCapabilities G535Capabilities = PeripheralCapabilities.Battery | PeripheralCapabilities.Settings;

        internal static DeviceConfig Parse(ReadOnlySpan<byte> json, string source, bool allowBuiltIn)
        {
            if (json.Length == 0) throw new DeviceConfigException("invalid-json", "the file is empty");
            if (json.Length > MaxFileBytes) throw new DeviceConfigException("file-too-large", "the file exceeds " + MaxFileBytes + " bytes");
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json.ToArray(), new JsonDocumentOptions
                {
                    AllowTrailingCommas = false,
                    CommentHandling = JsonCommentHandling.Disallow,
                    MaxDepth = 8
                });
            }
            catch (JsonException error) { throw new DeviceConfigException("invalid-json", error.Message); }
            using (document)
            {
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new DeviceConfigException("invalid-root", "the root must be an object");
                var fields = new Fields(root, "root");

                // User files must never smuggle in a built-in-only field.
                string[] allowed = allowBuiltIn
                    ? new[] { "schemaVersion", "id", "displayName", "manufacturer", "category", "protocol", "capabilities", "matches", "inputMatches", "pointer", "audio", "battery" }
                    : new[] { "schemaVersion", "id", "displayName", "manufacturer", "category", "protocol", "capabilities", "matches", "inputMatches", "pointer", "audio", "battery" };
                fields.RequireOnly(allowed);
                if (!allowBuiltIn)
                {
                    foreach (string reserved in new[] { "capabilities", "inputMatches", "pointer", "audio" })
                        if (fields.Has(reserved)) throw new DeviceConfigException("builtin-field", "`" + reserved + "` is built-in only");
                }

                int schemaVersion = fields.Int("schemaVersion", 1, 1, null, "schema-version");
                string protocol = fields.String("protocol", 1, 32);
                bool builtInProtocol = Array.IndexOf(BuiltInProtocols, protocol) >= 0;
                if (allowBuiltIn ? !builtInProtocol : protocol != DeviceProtocols.Descriptor)
                    throw new DeviceConfigException("protocol", "`" + protocol + "` is not allowed here");

                string id = fields.String("id", 1, 48);
                if (!IdPattern.IsMatch(id)) throw new DeviceConfigException("id", "`" + id + "` is not a valid profile id");
                string displayName = fields.String("displayName", 1, 80);
                string manufacturer = fields.String("manufacturer", 1, 80);
                PeripheralCategory category = Category(fields.String("category", 1, 16));

                IReadOnlyList<DeviceMatch> matches = Matches(fields.Required("matches"), allowBuiltIn);
                IReadOnlyList<InputMatch> inputMatches = fields.Has("inputMatches")
                    ? InputMatches(fields.Required("inputMatches")) : Array.Empty<InputMatch>();
                PointerOptions pointer = fields.Has("pointer") ? Pointer(fields.Required("pointer")) : null;
                AudioOptions audio = fields.Has("audio") ? Audio(fields.Required("audio")) : null;

                int inputBytes = -1, outputBytes = -1;
                if (protocol == DeviceProtocols.Descriptor)
                {
                    // One decode layout must describe every declared identity.
                    foreach (DeviceMatch match in matches)
                    {
                        if (inputBytes < 0) { inputBytes = match.InputBytes; outputBytes = match.OutputBytes; continue; }
                        if (match.InputBytes != inputBytes || match.OutputBytes != outputBytes)
                            throw new DeviceConfigException("matches", "every descriptor match must declare the same payload sizes");
                    }
                }
                DescriptorBattery battery = fields.Has("battery")
                    ? Battery(fields.Required("battery"), protocol == DeviceProtocols.Descriptor ? inputBytes : 64,
                        protocol == DeviceProtocols.Descriptor ? outputBytes : 64)
                    : null;

                PeripheralCapabilities capabilities;
                if (allowBuiltIn)
                {
                    capabilities = Capabilities(fields.Required("capabilities"));
                    PeripheralCapabilities expected = protocol == DeviceProtocols.If603 ? If603Capabilities : G535Capabilities;
                    if (capabilities != expected)
                        throw new DeviceConfigException("capabilities", "`" + protocol + "` supports exactly " + Describe(expected));
                }
                else capabilities = PeripheralCapabilities.Battery;

                // Per-protocol completeness.
                if (protocol == DeviceProtocols.If603)
                {
                    if (category != PeripheralCategory.Pointer) throw new DeviceConfigException("category", "builtin.if603 is a pointer");
                    if (inputMatches.Count == 0) throw new DeviceConfigException("input-matches", "builtin.if603 needs input identities");
                    if (pointer == null) throw new DeviceConfigException("pointer", "builtin.if603 needs pointer ranges");
                }
                else if (protocol == DeviceProtocols.G535)
                {
                    if (category != PeripheralCategory.Audio) throw new DeviceConfigException("category", "builtin.g535 is audio");
                    var priorities = new HashSet<int>();
                    foreach (DeviceMatch match in matches)
                        if (!priorities.Add(match.Priority)) throw new DeviceConfigException("matches", "match priorities must be unique");
                    if (audio == null) throw new DeviceConfigException("audio", "builtin.g535 needs audio settings");
                }
                else if (battery == null) throw new DeviceConfigException("battery", "descriptor.v1 needs a battery read");

                return new DeviceConfig
                {
                    SchemaVersion = schemaVersion,
                    Id = id,
                    DisplayName = displayName,
                    Manufacturer = manufacturer,
                    Category = category,
                    Capabilities = capabilities,
                    Protocol = protocol,
                    Matches = matches,
                    InputMatches = inputMatches,
                    Pointer = pointer,
                    Audio = audio,
                    Battery = battery,
                    SourceFile = source,
                    IsBuiltIn = allowBuiltIn
                };
            }
        }

        private static string Describe(PeripheralCapabilities capabilities)
        {
            var names = new List<string>();
            foreach (PeripheralCapabilities flag in new[] { PeripheralCapabilities.Battery, PeripheralCapabilities.Dpi,
                PeripheralCapabilities.Polling, PeripheralCapabilities.Settings, PeripheralCapabilities.InputTester })
                if ((capabilities & flag) != 0) names.Add(flag.ToString().ToLowerInvariant());
            return names.Count == 0 ? "no capabilities" : String.Join(", ", names);
        }

        private static PeripheralCategory Category(string value) => value switch
        {
            "pointer" => PeripheralCategory.Pointer,
            "audio" => PeripheralCategory.Audio,
            "keyboard" => PeripheralCategory.Keyboard,
            "controller" => PeripheralCategory.Controller,
            "other" => PeripheralCategory.Other,
            _ => throw new DeviceConfigException("category", "`" + value + "` is not a category")
        };

        private static PeripheralCapabilities Capabilities(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Array) throw new DeviceConfigException("capabilities", "capabilities must be an array");
            PeripheralCapabilities result = PeripheralCapabilities.None;
            foreach (JsonElement item in element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) throw new DeviceConfigException("capabilities", "capabilities must be strings");
                PeripheralCapabilities flag = item.GetString() switch
                {
                    "battery" => PeripheralCapabilities.Battery,
                    "dpi" => PeripheralCapabilities.Dpi,
                    "polling" => PeripheralCapabilities.Polling,
                    "settings" => PeripheralCapabilities.Settings,
                    "inputTester" => PeripheralCapabilities.InputTester,
                    _ => throw new DeviceConfigException("capabilities", "`" + item.GetString() + "` is not a capability")
                };
                if ((result & flag) != 0) throw new DeviceConfigException("capabilities", "duplicate capability `" + item.GetString() + "`");
                result |= flag;
            }
            return result;
        }

        private static IReadOnlyList<DeviceMatch> Matches(JsonElement element, bool allowBuiltIn)
        {
            if (element.ValueKind != JsonValueKind.Array) throw new DeviceConfigException("matches", "matches must be an array");
            var result = new List<DeviceMatch>();
            foreach (JsonElement item in element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) throw new DeviceConfigException("matches", "each match must be an object");
                var match = new Fields(item, "matches");
                match.RequireOnly(allowBuiltIn
                    ? new[] { "transport", "priority", "vendorId", "productId", "interface", "usagePage", "usage", "reportId", "inputBytes", "outputBytes", "featureBytes" }
                    : new[] { "vendorId", "productId", "interface", "usagePage", "usage", "reportId", "inputBytes", "outputBytes", "featureBytes" });
                PointerTransport transport = PointerTransport.Unknown;
                if (match.Has("transport"))
                {
                    transport = match.String("transport", 1, 16) switch
                    {
                        "usbCable" => PointerTransport.UsbCable,
                        "wirelessReceiver" => PointerTransport.WirelessReceiver,
                        var other => throw new DeviceConfigException("matches", "`" + other + "` is not a control transport")
                    };
                }
                result.Add(new DeviceMatch
                {
                    Transport = transport,
                    Priority = match.Int("priority", 0, 255, 0, "matches"),
                    VendorId = (ushort)match.Int("vendorId", 0, ushort.MaxValue, null, "matches"),
                    ProductId = (ushort)match.Int("productId", 0, ushort.MaxValue, null, "matches"),
                    InterfaceNumber = match.Int("interface", 0, ushort.MaxValue, 0, "matches"),
                    UsagePage = (ushort)match.Int("usagePage", 0, ushort.MaxValue, null, "matches"),
                    Usage = (ushort)match.Int("usage", 0, ushort.MaxValue, null, "matches"),
                    ReportId = (byte)match.Int("reportId", 0, byte.MaxValue, 0, "matches"),
                    InputBytes = match.Int("inputBytes", 0, 64, null, "matches"),
                    OutputBytes = match.Int("outputBytes", 0, 64, null, "matches"),
                    FeatureBytes = match.Int("featureBytes", 0, 64, 0, "matches")
                });
                if (result.Count > MaxMatches) throw new DeviceConfigException("matches", "at most " + MaxMatches + " matches are allowed");
            }
            if (result.Count == 0) throw new DeviceConfigException("matches", "at least one match is required");
            return result.AsReadOnly();
        }

        private static IReadOnlyList<InputMatch> InputMatches(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Array) throw new DeviceConfigException("input-matches", "inputMatches must be an array");
            var result = new List<InputMatch>();
            foreach (JsonElement item in element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) throw new DeviceConfigException("input-matches", "each input match must be an object");
                var match = new Fields(item, "inputMatches");
                match.RequireOnly(new[] { "bus", "vendorId", "productId", "interface", "relativeX", "relativeY", "left", "right", "middle" });
                HidBus bus = match.String("bus", 1, 16) switch
                {
                    "usb" => HidBus.Usb,
                    "bluetooth" => HidBus.Bluetooth,
                    var other => throw new DeviceConfigException("input-matches", "`" + other + "` is not an input bus")
                };
                result.Add(new InputMatch
                {
                    Bus = bus,
                    VendorId = (ushort)match.Int("vendorId", 0, ushort.MaxValue, null, "input-matches"),
                    ProductId = (ushort)match.Int("productId", 0, ushort.MaxValue, null, "input-matches"),
                    InterfaceNumber = match.Int("interface", 0, ushort.MaxValue, 0, "input-matches"),
                    RelativeX = match.Bool("relativeX"),
                    RelativeY = match.Bool("relativeY"),
                    Left = match.Bool("left"),
                    Right = match.Bool("right"),
                    Middle = match.Bool("middle")
                });
            }
            if (result.Count == 0) throw new DeviceConfigException("input-matches", "at least one input identity is required");
            return result.AsReadOnly();
        }

        private static PointerOptions Pointer(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object) throw new DeviceConfigException("pointer", "pointer must be an object");
            var pointer = new Fields(element, "pointer");
            pointer.RequireOnly(new[] { "dpiMinimum", "dpiMaximum", "dpiStep", "stageCount", "pollingRates" });
            int minimum = pointer.Int("dpiMinimum", 1, 100000, null, "pointer");
            int maximum = pointer.Int("dpiMaximum", 1, 100000, null, "pointer");
            int step = pointer.Int("dpiStep", 1, 10000, null, "pointer");
            if (maximum < minimum || (maximum - minimum) % step != 0)
                throw new DeviceConfigException("pointer", "dpiMaximum must be a multiple of dpiStep above dpiMinimum");
            var rates = IntArray(pointer.Required("pollingRates"), 1, 100000, "pointer", 1);
            return new PointerOptions
            {
                DpiMinimum = minimum,
                DpiMaximum = maximum,
                DpiStep = step,
                StageCount = pointer.Int("stageCount", 1, 12, null, "pointer"),
                PollingRates = rates
            };
        }

        private static AudioOptions Audio(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object) throw new DeviceConfigException("audio", "audio must be an object");
            var audio = new Fields(element, "audio");
            audio.RequireOnly(new[] { "micPassthroughMinimum", "micPassthroughMaximum", "autoOffMinutes" });
            int minimum = audio.Int("micPassthroughMinimum", 0, 100, null, "audio");
            int maximum = audio.Int("micPassthroughMaximum", 0, 100, null, "audio");
            if (maximum < minimum) throw new DeviceConfigException("audio", "micPassthroughMaximum must not be below the minimum");
            return new AudioOptions
            {
                MicPassthroughMinimum = minimum,
                MicPassthroughMaximum = maximum,
                AutoOffMinutes = IntArray(audio.Required("autoOffMinutes"), 0, 1440, "audio", 1)
            };
        }

        private static DescriptorBattery Battery(JsonElement element, int inputBytes, int outputBytes)
        {
            if (element.ValueKind != JsonValueKind.Object) throw new DeviceConfigException("battery", "battery must be an object");
            var battery = new Fields(element, "battery");
            battery.RequireOnly(new[] { "query", "prefix", "percentByte", "percentMask", "percentShift",
                "chargingByte", "chargingMask", "chargingShift", "chargingValues", "invalidPercent" });
            byte[] query = Hex(battery.Required("query"), 1, 64, "battery", "query");
            byte[] prefix = Hex(battery.Required("prefix"), 1, 8, "battery", "prefix");
            if (inputBytes >= 0) { if (prefix.Length > inputBytes) throw new DeviceConfigException("battery", "prefix is longer than inputBytes"); }
            if (outputBytes >= 0 && query.Length != outputBytes)
                throw new DeviceConfigException("battery", "query must be exactly outputBytes (" + outputBytes + ") long");
            int percentByte = battery.Int("percentByte", 0, inputBytes >= 0 ? inputBytes - 1 : 63, null, "battery");
            int chargingByte = battery.Int("chargingByte", 0, inputBytes >= 0 ? inputBytes - 1 : 63, null, "battery");
            int percentMask = battery.Int("percentMask", 1, 255, null, "battery");
            int chargingMask = battery.Int("chargingMask", 1, 255, null, "battery");

            JsonElement values = battery.Required("chargingValues");
            if (values.ValueKind != JsonValueKind.Object) throw new DeviceConfigException("battery", "chargingValues must be an object");
            var map = new List<KeyValuePair<int, bool>>(2);
            bool? charging = null;
            int count = 0;
            foreach (JsonProperty property in values.EnumerateObject())
            {
                count++;
                if (count > 2) throw new DeviceConfigException("battery", "chargingValues takes exactly two entries");
                if (!Int32.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int raw) || raw < 0 || raw > 255)
                    throw new DeviceConfigException("battery", "`" + property.Name + "` is not a byte value");
                foreach (var existing in map)
                    if (existing.Key == raw) throw new DeviceConfigException("battery", "duplicate charging value " + raw);
                if (property.Value.ValueKind != JsonValueKind.String)
                    throw new DeviceConfigException("battery", "chargingValues maps to charging or discharging");
                string state = property.Value.GetString();
                bool isCharging;
                if (state == "charging") isCharging = true;
                else if (state == "discharging") isCharging = false;
                else throw new DeviceConfigException("battery", "chargingValues maps to charging or discharging");
                if (charging.HasValue && charging.Value == isCharging)
                    throw new DeviceConfigException("battery", "chargingValues needs one charging and one discharging entry");
                charging = isCharging;
                map.Add(new KeyValuePair<int, bool>(raw, isCharging));
            }
            if (count != 2) throw new DeviceConfigException("battery", "chargingValues takes exactly two entries");

            IReadOnlyList<int> invalid = battery.Has("invalidPercent")
                ? IntArray(battery.Required("invalidPercent"), 0, 255, "battery", 0)
                : new[] { 255 };
            return new DescriptorBattery
            {
                Query = query,
                Prefix = prefix,
                PercentByte = percentByte,
                PercentMask = percentMask,
                PercentShift = battery.Int("percentShift", 0, 7, 0, "battery"),
                ChargingByte = chargingByte,
                ChargingMask = chargingMask,
                ChargingShift = battery.Int("chargingShift", 0, 7, 0, "battery"),
                ChargingValues = map.AsReadOnly(),
                InvalidPercent = invalid
            };
        }

        private static IReadOnlyList<int> IntArray(JsonElement element, int minimum, int maximum, string code, int minimumCount)
        {
            if (element.ValueKind != JsonValueKind.Array) throw new DeviceConfigException(code, "expected an array of numbers");
            var result = new List<int>();
            foreach (JsonElement item in element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out int value) || value < minimum || value > maximum)
                    throw new DeviceConfigException(code, "expected integers between " + minimum + " and " + maximum);
                if (result.Contains(value)) throw new DeviceConfigException(code, "duplicate value " + value);
                result.Add(value);
            }
            if (result.Count < minimumCount) throw new DeviceConfigException(code, "at least " + minimumCount + " value is required");
            return result.AsReadOnly();
        }

        private static byte[] Hex(JsonElement element, int minimum, int maximum, string code, string name)
        {
            if (element.ValueKind != JsonValueKind.String) throw new DeviceConfigException(code, "`" + name + "` must be a hex string");
            string text = element.GetString();
            var digits = new System.Text.StringBuilder(text.Length);
            foreach (char value in text)
            {
                if (value == ' ') continue;
                if (!Uri.IsHexDigit(value)) throw new DeviceConfigException(code, "`" + name + "` is not hexadecimal");
                digits.Append(value);
            }
            if (digits.Length == 0 || digits.Length % 2 != 0)
                throw new DeviceConfigException(code, "`" + name + "` must be whole bytes");
            int length = digits.Length / 2;
            if (length < minimum || length > maximum)
                throw new DeviceConfigException(code, "`" + name + "` must be " + minimum + "–" + maximum + " bytes");
            var bytes = new byte[length];
            for (int i = 0; i < length; i++) bytes[i] = Byte(digits[i * 2], digits[i * 2 + 1]);
            return bytes;
        }

        private static byte Byte(char high, char low) => (byte)((Digit(high) << 4) | Digit(low));

        private static int Digit(char value) => value <= '9' ? value - '0' : (value | 0x20) - 'a' + 10;

        // Strict object reader: duplicate and unknown keys are file-level errors.
        private sealed class Fields
        {
            private readonly JsonElement element;
            private readonly string scope;

            internal Fields(JsonElement element, string scope) { this.element = element; this.scope = scope; }

            internal bool Has(string name) => element.TryGetProperty(name, out _);

            internal void RequireOnly(string[] allowed)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (!seen.Add(property.Name)) throw new DeviceConfigException("duplicate-field", scope + "." + property.Name + " appears twice");
                    if (Array.IndexOf(allowed, property.Name) < 0)
                        throw new DeviceConfigException("unknown-field", scope + "." + property.Name + " is not part of schema 1");
                }
            }

            internal JsonElement Required(string name)
            {
                if (!element.TryGetProperty(name, out JsonElement value))
                    throw new DeviceConfigException("missing-field", scope + "." + name + " is required");
                return value;
            }

            internal string String(string name, int minimumLength, int maximumLength)
            {
                JsonElement value = Required(name);
                if (value.ValueKind != JsonValueKind.String) throw new DeviceConfigException("invalid-field", scope + "." + name + " must be a string");
                string text = value.GetString();
                if (text == null || text.Length < minimumLength || text.Length > maximumLength)
                    throw new DeviceConfigException("invalid-field", scope + "." + name + " must be " + minimumLength + "–" + maximumLength + " characters");
                return text;
            }

            internal int Int(string name, int minimum, int maximum, int? fallback, string code)
            {
                if (!element.TryGetProperty(name, out JsonElement value))
                {
                    if (fallback.HasValue) return fallback.Value;
                    throw new DeviceConfigException("missing-field", scope + "." + name + " is required");
                }
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int number) || number < minimum || number > maximum)
                    throw new DeviceConfigException(code, scope + "." + name + " must be " + minimum + "–" + maximum);
                return number;
            }

            internal bool Bool(string name)
            {
                if (!element.TryGetProperty(name, out JsonElement value)) return false;
                if (value.ValueKind != JsonValueKind.True && value.ValueKind != JsonValueKind.False)
                    throw new DeviceConfigException("invalid-field", scope + "." + name + " must be a boolean");
                return value.GetBoolean();
            }
        }
    }
}
