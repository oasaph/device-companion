// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace DeviceCompanion
{
    // One validated device definition. Built-in configs and user descriptors
    // share this type so the shell, catalog and plugin loader only ever see the
    // same shape; `Protocol` says which compiled codec owns the device.
    internal sealed class DeviceConfig
    {
        internal int SchemaVersion { get; init; }
        internal string Id { get; init; }
        internal string DisplayName { get; init; }
        internal string Manufacturer { get; init; }
        internal PeripheralCategory Category { get; init; }
        internal PeripheralCapabilities Capabilities { get; init; }
        internal string Protocol { get; init; }
        internal IReadOnlyList<DeviceMatch> Matches { get; init; }
        internal IReadOnlyList<InputMatch> InputMatches { get; init; }
        internal PointerOptions Pointer { get; init; }
        internal AudioOptions Audio { get; init; }
        internal DescriptorBattery Battery { get; init; }
        internal string SourceFile { get; init; }
        internal bool IsBuiltIn { get; init; }
    }

    // A control-collection identity. `Transport` and `Priority` are built-in
    // only; a descriptor always matches USB and exactly one rule.
    internal sealed class DeviceMatch
    {
        internal HidBus Bus { get; init; } = HidBus.Usb;
        internal PointerTransport Transport { get; init; } = PointerTransport.Unknown;
        internal ushort VendorId { get; init; }
        internal ushort ProductId { get; init; }
        internal int InterfaceNumber { get; init; }
        internal ushort UsagePage { get; init; }
        internal ushort Usage { get; init; }
        internal byte ReportId { get; init; }
        internal int InputBytes { get; init; }
        internal int OutputBytes { get; init; }
        internal int FeatureBytes { get; init; }
        internal int Priority { get; init; }
    }

    // An input-observation identity (built-in pointer only). The flags are the
    // HID collections the pointer decoder requires before it will bind.
    internal sealed class InputMatch
    {
        internal HidBus Bus { get; init; }
        internal ushort VendorId { get; init; }
        internal ushort ProductId { get; init; }
        internal int InterfaceNumber { get; init; }
        internal bool RelativeX { get; init; }
        internal bool RelativeY { get; init; }
        internal bool Left { get; init; }
        internal bool Right { get; init; }
        internal bool Middle { get; init; }
    }

    internal sealed class PointerOptions
    {
        internal int DpiMinimum { get; init; }
        internal int DpiMaximum { get; init; }
        internal int DpiStep { get; init; }
        internal int StageCount { get; init; }
        internal IReadOnlyList<int> PollingRates { get; init; }
    }

    // Write-only audio settings: the device never reports their current values.
    internal sealed class AudioOptions
    {
        internal int MicPassthroughMinimum { get; init; }
        internal int MicPassthroughMaximum { get; init; }
        internal IReadOnlyList<int> AutoOffMinutes { get; init; }

        internal bool IsAutoOff(int minutes)
        {
            foreach (int allowed in AutoOffMinutes) if (allowed == minutes) return true;
            return false;
        }
    }

    // The declarative descriptor.v1 read: one fixed HID output report and the
    // byte layout of its reply. No settings, no input observation, no code.
    internal sealed class DescriptorBattery
    {
        internal byte[] Query { get; init; }
        internal byte[] Prefix { get; init; }
        internal int PercentByte { get; init; }
        internal int PercentMask { get; init; }
        internal int PercentShift { get; init; }
        internal int ChargingByte { get; init; }
        internal int ChargingMask { get; init; }
        internal int ChargingShift { get; init; }
        // Raw value -> charging state; exactly one true and one false entry.
        internal IReadOnlyList<KeyValuePair<int, bool>> ChargingValues { get; init; }
        internal IReadOnlyList<int> InvalidPercent { get; init; }
    }

    internal static class DeviceProtocols
    {
        internal const string If603 = "builtin.if603";
        internal const string G535 = "builtin.g535";
        internal const string Descriptor = "descriptor.v1";
    }
}
