// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;

namespace DeviceCompanion
{
    internal enum HidBus { Usb, Bluetooth, Other }
    internal sealed record HidEndpoint(string NativePath, string PhysicalId, HidBus Bus,
        ushort VendorId, ushort ProductId, ushort Revision, int InterfaceNumber,
        ushort UsagePage, ushort Usage, byte ReportId, int InputPayloadBytes,
        int OutputPayloadBytes, int FeaturePayloadBytes)
    {
        // A nonzero ReportId marks a collection whose frames start with a
        // report-ID byte; the value is the output report this app writes.
        internal bool NumberedReports => ReportId != 0;
    }
    internal sealed record PeripheralInputIdentity(string NativePath, string PhysicalId, HidBus Bus,
        ushort VendorId, ushort ProductId, int InterfaceNumber, bool IsMouse,
        bool HasRelativeX, bool HasRelativeY, bool HasLeft, bool HasRight, bool HasMiddle);
    internal interface IHidBackend
    {
        IReadOnlyList<HidEndpoint> Enumerate();
        IHidReportTransport Open(HidEndpoint endpoint);
    }
    // Optional capability: standard HID input collections on a Bluetooth link.
    // These expose no vendor control collection, so they are discovery-only.
    internal interface IBluetoothInputDiscovery
    {
        IReadOnlyList<PeripheralInputIdentity> EnumerateBluetoothInputs();
    }
    internal interface IHidReportTransport : IDisposable
    {
        HidEndpoint Endpoint { get; }
        object SessionIdentity { get; }
        bool TryReadPayload(Span<byte> destination, int timeoutMilliseconds);
        void WritePayload(ReadOnlySpan<byte> payload, int timeoutMilliseconds);
        bool RequiresContinuousSessionForWrites { get; }
    }
    internal static class HidReportFraming
    {
        internal static void DecodeWindows(ReadOnlySpan<byte> native, Span<byte> payload)
        {
            if (native.Length != 65 || native[0] != 0 || payload.Length != 64)
                throw new InvalidDataException(L.Get("Device.UnsupportedCollection"));
            native.Slice(1).CopyTo(payload);
        }
        internal static void DecodeLinux(ReadOnlySpan<byte> native, Span<byte> payload)
        {
            if (native.Length != 64 || payload.Length != 64)
                throw new InvalidDataException(L.Get("Device.UnsupportedCollection"));
            native.CopyTo(payload);
        }
        // Numbered frames carry their report ID first. Short replies from a
        // larger collection are zero-padded to the declared payload length.
        internal static void DecodeNumbered(ReadOnlySpan<byte> native, Span<byte> payload)
        {
            if (native.Length < 2 || native[0] == 0 || native.Length > payload.Length + 1)
                throw new InvalidDataException(L.Get("Device.UnsupportedCollection"));
            payload.Clear();
            native.Slice(1).CopyTo(payload);
        }
    }
}
