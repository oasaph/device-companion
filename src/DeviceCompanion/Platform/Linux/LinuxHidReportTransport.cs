// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DeviceCompanion
{
    internal sealed class LinuxHidReportTransport : IHidReportTransport
    {
        private SafeFileHandle handle, endpointLock;
        private readonly byte[] native = new byte[65];
        public HidEndpoint Endpoint { get; }
        public object SessionIdentity { get; } = new object();
        public bool RequiresContinuousSessionForWrites => true;
        internal LinuxHidReportTransport(HidEndpoint endpoint)
        {
            Endpoint = endpoint;
            if (RuntimeInformation.ProcessArchitecture != Architecture.X64) throw new PlatformNotSupportedException(L.Get("Hid.Architecture"));
            try
            {
                if (!If603Definition.Instance.TryMatch(endpoint, out _) || String.IsNullOrEmpty(endpoint.PhysicalId))
                    throw new IOException(L.Get("Device.UnsupportedCollection"));
                string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint.PhysicalId + "/" + endpoint.InterfaceNumber.ToString(CultureInfo.InvariantCulture))));
                endpointLock = LinuxRuntimeDirectory.OpenLock("hid-" + key + ".lock");
                if (LinuxNative.flock(endpointLock, 2 | 4) != 0) throw LinuxNative.Error();
                handle = LinuxNative.Open(endpoint.NativePath, 2 | LinuxNative.NonBlock | LinuxNative.CloseOnExec | LinuxNative.NoFollow);
                Revalidate(endpoint);
            }
            catch { Dispose(); throw; }
        }
        private void Revalidate(HidEndpoint endpoint)
        {
            if (LinuxNative.RawInformation(handle, 0x80084803, out LinuxNative.RawInfo info) != 0) throw LinuxNative.Error();
            if (info.Bus != 3 || unchecked((ushort)info.Vendor) != endpoint.VendorId || unchecked((ushort)info.Product) != endpoint.ProductId)
                throw new IOException(L.Get("Device.IdentityChanged"));
            if (LinuxNative.DescriptorSize(handle, 0x80044801, out int size) != 0) throw LinuxNative.Error();
            if (size < 1 || size > 4096) throw new InvalidDataException(L.Get("Device.UnsupportedCollection"));
            byte[] descriptor = new byte[4100];
            BinaryPrimitives.WriteInt32LittleEndian(descriptor, size);
            if (LinuxNative.Descriptor(handle, 0x90044802, descriptor) != 0) throw LinuxNative.Error();
            if (BinaryPrimitives.ReadInt32LittleEndian(descriptor) != size) throw new IOException(L.Get("Device.IdentityChanged"));
            HidReportSchema schema = HidReportDescriptor.Parse(descriptor.AsSpan(4, size));
            if (!LinuxDeviceDiscovery.TryGetUsbIdentity(LinuxDeviceDiscovery.OpenedSysPath(handle), out string physical,
                out ushort vendor, out ushort product, out ushort revision, out int iface)) throw new IOException(L.Get("Device.IdentityChanged"));
            HidEndpoint opened = new HidEndpoint(endpoint.NativePath, physical, HidBus.Usb, vendor, product, revision, iface,
                schema.UsagePage, schema.Usage, schema.ReportId, schema.InputPayloadBytes, schema.OutputPayloadBytes, schema.FeaturePayloadBytes);
            RequireSameEndpoint(endpoint, opened);
        }
        internal static void RequireSameEndpoint(HidEndpoint expected, HidEndpoint opened)
        {
            if (expected != opened) throw new IOException(L.Get("Device.IdentityChanged"));
        }
        public bool TryReadPayload(Span<byte> destination, int timeoutMilliseconds)
        {
            if (destination.Length != 64 || timeoutMilliseconds < 1) throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));
            ThrowIfDisposed();
            long start = Stopwatch.GetTimestamp();
            try
            {
                while (true)
                {
                    int remaining = Remaining(start, timeoutMilliseconds);
                    if (remaining <= 0) return false;
                    LinuxNative.PollFd poll = new LinuxNative.PollFd { Fd = handle.DangerousGetHandle().ToInt32(), Events = 1 };
                    int ready = LinuxNative.poll(ref poll, 1, remaining);
                    if (ready == 0) return false;
                    if (ready < 0)
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error == 4) continue;
                        throw LinuxNative.Error(error);
                    }
                    if ((poll.Revents & (8 | 16 | 32)) != 0) throw LinuxNative.Error(19);
                    if ((poll.Revents & 1) == 0) continue;
                    nint count = LinuxNative.read(handle, native, 65);
                    if (count < 0)
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error == 4 || error == 11) continue;
                        throw LinuxNative.Error(error);
                    }
                    if (count == 0) throw LinuxNative.Error(19);
                    HidReportFraming.DecodeLinux(native.AsSpan(0, checked((int)count)), destination);
                    return true;
                }
            }
            catch { Dispose(); throw; }
        }
        public void WritePayload(ReadOnlySpan<byte> payload, int timeoutMilliseconds)
        {
            if (payload.Length != 64 || timeoutMilliseconds < 1) throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));
            ThrowIfDisposed();
            native[0] = 0; payload.CopyTo(native.AsSpan(1));
            long start = Stopwatch.GetTimestamp();
            try
            {
                // Even O_NONBLOCK output can wait in the kernel. Never release fd/buffer
                // from a competing cancellation task; this serialized owner waits for return.
                nint count = LinuxNative.write(handle, native, 65);
                int error = count < 0 ? Marshal.GetLastWin32Error() : 0;
                if (Remaining(start, timeoutMilliseconds) <= 0) throw new TimeoutException(L.Get("Hid.WriteOverrun"));
                if (count < 0) throw LinuxNative.Error(error);
                if (count != 65) throw new IOException(L.Get("Hid.IncompleteReport", 65));
                // Failed/short/EINTR writes are uncertain and are never retried.
            }
            catch { Dispose(); throw; }
        }
        private static int Remaining(long start, int timeout) => timeout - (int)Math.Min(int.MaxValue, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        private void ThrowIfDisposed() { if (handle == null || handle.IsClosed) throw new ObjectDisposedException(nameof(LinuxHidReportTransport)); }
        public void Dispose()
        {
            handle?.Dispose(); handle = null;
            endpointLock?.Dispose(); endpointLock = null;
        }
    }
}
