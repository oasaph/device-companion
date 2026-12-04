// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;

namespace DeviceCompanion
{
    // The reviewed built-in configs, embedded in the assembly. They are the
    // source of truth for identity, category, capabilities, matching and UI
    // ranges; the compiled codecs (`builtin.if603`, `builtin.g535`) keep the
    // protocol bytes. There is no user override of a built-in config.
    internal static class DeviceConfigCatalog
    {
        private const string ResourcePrefix = "DeviceCompanion.Devices.";
        private static readonly Lazy<DeviceConfig> if603 = new Lazy<DeviceConfig>(() => LoadResource("if603.json"));
        private static readonly Lazy<DeviceConfig> g535 = new Lazy<DeviceConfig>(() => LoadResource("g535.json"));
        private static readonly Lazy<If603Definition> if603Profile = new Lazy<If603Definition>(() => new If603Definition(If603Config));
        private static readonly Lazy<HeadsetDefinition> g535Profile = new Lazy<HeadsetDefinition>(() => new HeadsetDefinition(G535Config));

        internal static DeviceConfig If603Config => if603.Value;
        internal static DeviceConfig G535Config => g535.Value;
        internal static If603Definition If603 => if603Profile.Value;
        internal static HeadsetDefinition G535 => g535Profile.Value;

        // Pointer control models, in catalog order; the registry matches against these.
        internal static IReadOnlyList<PeripheralDefinition> BuiltIn { get; } =
            Array.AsReadOnly(new PeripheralDefinition[] { If603 });

        // Every built-in profile in fixed order (pointer, then audio).
        internal static IReadOnlyList<IPeripheralProfile> Profiles { get; } =
            Array.AsReadOnly(new IPeripheralProfile[] { If603, G535 });

        // The Bluetooth input identity the pointer codec binds for observation only.
        internal static InputMatch BluetoothInput
        {
            get
            {
                foreach (InputMatch match in If603Config.InputMatches)
                    if (match.Bus == HidBus.Bluetooth) return match;
                return null;
            }
        }

        internal static IPeripheralProfile FindProfile(string id)
        {
            foreach (IPeripheralProfile profile in Profiles)
                if (String.Equals(profile.Id, id, StringComparison.Ordinal)) return profile;
            return null;
        }

        // Exposed so tests can prove a broken resource reports its name and reason.
        internal static DeviceConfig Parse(ReadOnlySpan<byte> json, string source)
        {
            try { return DeviceConfigLoader.Parse(json, source, true); }
            catch (DeviceConfigException error)
            {
                throw new InvalidDataException(L.Get("Device.ConfigInvalid", source, error.ReasonCode, error.Message), error);
            }
        }

        private static DeviceConfig LoadResource(string name)
        {
            string resource = ResourcePrefix + name;
            using Stream stream = typeof(DeviceConfigCatalog).Assembly.GetManifestResourceStream(resource);
            if (stream == null) throw new InvalidDataException(L.Get("Device.ConfigMissing", resource));
            var bytes = new byte[stream.Length];
            int read = 0;
            while (read < bytes.Length)
            {
                int count = stream.Read(bytes, read, bytes.Length - read);
                if (count == 0) throw new InvalidDataException(L.Get("Device.ConfigMissing", resource));
                read += count;
            }
            return Parse(bytes, resource);
        }
    }
}
