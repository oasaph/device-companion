// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DeviceCompanion
{
    // Owns only Windows HID handles, report buffers, enumeration and completion.
    // Model selection and command/notification interpretation live above this layer.
    internal sealed class WindowsHidReportTransport : IHidReportTransport
    {
        private readonly WindowsHidNative native;
        private SafeFileHandle handle;
        private SafeFileHandle eventHandle;
        private IntPtr readBuffer;
        private IntPtr writeBuffer;
        private IntPtr overlapped;
        private readonly int readBytes;
        private readonly int writeBytes;
        private readonly byte[] nativeRead;
        private readonly byte[] nativeWrite;
        public HidEndpoint Endpoint { get; }
        public object SessionIdentity { get; } = new object();
        public bool RequiresContinuousSessionForWrites => false;

        internal WindowsHidReportTransport(HidEndpoint endpoint, WindowsHidNative native = null, WindowsHidBackend backend = null)
        {
            Endpoint = endpoint;
            this.native = native ?? WindowsHidNative.Instance;
            // Windows always frames a report with a leading ID byte, zero when
            // the collection is unnumbered; the endpoint sizes exclude it.
            readBytes = endpoint.InputPayloadBytes + 1;
            writeBytes = endpoint.OutputPayloadBytes + 1;
            nativeRead = new byte[readBytes];
            nativeWrite = new byte[writeBytes];
            try
            {
                // The IF-603 dongle is opened exclusively so no other tool can
                // interleave settings writes. Numbered HID++ receivers are also
                // held by Logitech's agent, so they must permit sharing.
                uint share = endpoint.NumberedReports ? 3u : 0u;
                handle = this.native.CreateFile(endpoint.NativePath, 0xc0000000, share, 0x40000000);
                if (handle.IsInvalid) throw this.native.Error(L.Get("Device.OpenTransport"));
                ValidateDevice(handle, endpoint, this.native);
                (backend ?? new WindowsHidBackend(this.native)).RevalidateMetadata(endpoint);
                eventHandle = this.native.CreateEvent();
                if (eventHandle.IsInvalid) throw this.native.Error(L.Get("Device.CreateEvent"));
                readBuffer = Marshal.AllocHGlobal(readBytes);
                writeBuffer = Marshal.AllocHGlobal(writeBytes);
                overlapped = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Native.Overlapped)));
            }
            catch { Dispose(); throw; }
        }
        public bool TryReadPayload(Span<byte> destination, int timeoutMilliseconds)
        {
            if (destination.Length != Endpoint.InputPayloadBytes) throw new ArgumentException(nameof(destination));
            if (!Transfer(false, timeoutMilliseconds, true, readBuffer, readBytes)) return false;
            Marshal.Copy(readBuffer, nativeRead, 0, readBytes);
            if (Endpoint.NumberedReports) HidReportFraming.DecodeNumbered(nativeRead, destination);
            else HidReportFraming.DecodeWindows(nativeRead, destination);
            return true;
        }
        public void WritePayload(ReadOnlySpan<byte> payload, int timeoutMilliseconds)
        {
            if (payload.Length != Endpoint.OutputPayloadBytes) throw new ArgumentException(nameof(payload));
            nativeWrite[0] = Endpoint.ReportId;
            payload.CopyTo(nativeWrite.AsSpan(1));
            Marshal.Copy(nativeWrite, 0, writeBuffer, writeBytes);
            Transfer(true, timeoutMilliseconds, false, writeBuffer, writeBytes);
        }
        public void Dispose()
        {
            // The serialized owner calls this only after Transfer drains pending I/O.
            if (handle != null) handle.Dispose();
            if (eventHandle != null) eventHandle.Dispose();
            if (overlapped != IntPtr.Zero) { Marshal.FreeHGlobal(overlapped); overlapped = IntPtr.Zero; }
            if (readBuffer != IntPtr.Zero) { Marshal.FreeHGlobal(readBuffer); readBuffer = IntPtr.Zero; }
            if (writeBuffer != IntPtr.Zero) { Marshal.FreeHGlobal(writeBuffer); writeBuffer = IntPtr.Zero; }
        }
        internal bool Transfer(bool write, int timeout, bool idle, IntPtr buffer, int length)
        {
            if (!native.ResetEvent(eventHandle)) throw native.Error(L.Get("Device.ResetEvent"));
            Native.Overlapped state = new Native.Overlapped();
            state.Event = eventHandle.DangerousGetHandle();
            Marshal.StructureToPtr(state, overlapped, false);
            uint transferred;
            bool completed = write ? native.WriteFile(handle, buffer, (uint)length, out transferred, overlapped) :
                native.ReadFile(handle, buffer, (uint)length, out transferred, overlapped);
            if (!completed)
            {
                int error = native.LastError;
                if (error != 997) throw new Win32Exception(error, L.Get(write ? "Device.WriteFailed" : "Device.ReadFailed"));
                uint wait = native.WaitForSingleObject(eventHandle, (uint)timeout);
                if (wait != 0)
                {
                    int waitError = wait == 0xffffffff ? native.LastError : 0;
                    native.CancelIoEx(handle, overlapped);
                    // Cancellation is asynchronous. Never free/reuse the OVERLAPPED,
                    // buffer or event until the OS has completed the pending operation.
                    // Driver cancellation itself has no safe bounded-release primitive.
                    bool drained = native.GetOverlappedResult(handle, overlapped, out transferred, true);
                    int drainError = drained ? 0 : native.LastError;
                    if (!drained && drainError != 995)
                        throw new Win32Exception(drainError, L.Get("Device.CancelCompletion"));
                    if (wait != 258) throw new Win32Exception(waitError, L.Get("Device.WaitCompletion"));
                    if (!idle) throw new TimeoutException(L.Get("Device.TransactionTimeout"));
                    // Completion can win the cancellation race. Do not discard that report.
                    if (!drained) return false;
                }
                else if (!native.GetOverlappedResult(handle, overlapped, out transferred, false))
                    throw native.Error(L.Get(write ? "Device.WriteCompletion" : "Device.ReadCompletion"));
            }
            if (transferred != length)
                throw new InvalidDataException(L.Get("Device.IncompleteReport", length));
            return true;
        }
        internal static void ValidateDevice(SafeFileHandle device, HidEndpoint identity, WindowsHidNative native)
        {
            Native.Attributes attributes = new Native.Attributes();
            attributes.Size = Marshal.SizeOf(typeof(Native.Attributes));
            if (!native.HidD_GetAttributes(device, ref attributes)) throw native.Error(L.Get("Device.InspectIdentity"));
            if (attributes.VendorId != identity.VendorId || attributes.ProductId != identity.ProductId || attributes.Version != identity.Revision)
                throw new IOException(L.Get("Device.IdentityChanged"));
            IntPtr preparsed;
            if (!native.HidD_GetPreparsedData(device, out preparsed)) throw native.Error(L.Get("Device.InspectCapabilities"));
            try
            {
                Native.Capabilities caps;
                if (native.HidP_GetCaps(preparsed, out caps) != 0x00110000)
                    throw new IOException(L.Get("Device.DecodeCapabilities"));
                if (caps.UsagePage != identity.UsagePage || caps.Usage != identity.Usage || caps.InputBytes != identity.InputPayloadBytes + 1 ||
                    caps.OutputBytes != identity.OutputPayloadBytes + 1 || caps.FeatureBytes != identity.FeaturePayloadBytes)
                    throw new IOException(L.Get("Device.UnsupportedCollection"));
                if (identity.ReportId == 0)
                {
                    ValidateReportIds(preparsed, 0, caps.InputButtonCaps, caps.InputValueCaps, native);
                    ValidateReportIds(preparsed, 1, caps.OutputButtonCaps, caps.OutputValueCaps, native);
                }
                else if (!Numbered(preparsed, 0, caps.InputButtonCaps, caps.InputValueCaps, native) &&
                    !Numbered(preparsed, 1, caps.OutputButtonCaps, caps.OutputValueCaps, native))
                    throw new IOException(L.Get("Device.UnsupportedCollection"));
            }
            finally { native.HidD_FreePreparsedData(preparsed); }
        }
        private static bool Numbered(IntPtr preparsed, int reportType, ushort buttons, ushort values, WindowsHidNative native)
        {
            if (buttons == 0 && values == 0) return false;
            int count = Math.Max((int)buttons, (int)values);
            IntPtr buffer = Marshal.AllocHGlobal(checked(count * 72));
            try
            {
                for (int kind = 0; kind < 2; kind++)
                {
                    ushort expected = kind == 0 ? buttons : values;
                    if (expected == 0) continue;
                    ushort actual = expected;
                    int status = kind == 0 ? native.HidP_GetButtonCaps(reportType, buffer, ref actual, preparsed) :
                        native.HidP_GetValueCaps(reportType, buffer, ref actual, preparsed);
                    if (status != 0x00110000 || actual != expected) throw new IOException(L.Get("Device.ValidateReportIds"));
                    for (int i = 0; i < actual; i++)
                        if (Marshal.ReadByte(buffer, i * 72 + 2) != 0) return true;
                }
                return false;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        private static void ValidateReportIds(IntPtr preparsed, int reportType, ushort buttons, ushort values, WindowsHidNative native)
        {
            if (buttons == 0 && values == 0) throw new IOException(L.Get("Device.NoReportFields"));
            int count = Math.Max((int)buttons, (int)values);
            IntPtr buffer = Marshal.AllocHGlobal(checked(count * 72));
            try
            {
                for (int kind = 0; kind < 2; kind++)
                {
                    ushort expected = kind == 0 ? buttons : values;
                    if (expected == 0) continue;
                    ushort actual = expected;
                    int status = kind == 0 ? native.HidP_GetButtonCaps(reportType, buffer, ref actual, preparsed) :
                        native.HidP_GetValueCaps(reportType, buffer, ref actual, preparsed);
                    if (status != 0x00110000 || actual != expected)
                        throw new IOException(L.Get("Device.ValidateReportIds"));
                    // HIDP_BUTTON_CAPS and HIDP_VALUE_CAPS both have size 72;
                    // their ReportID byte follows the two-byte UsagePage.
                    for (int i = 0; i < actual; i++)
                        if (Marshal.ReadByte(buffer, i * 72 + 2) != 0)
                            throw new IOException(L.Get("Device.NumberedReports"));
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        internal static class Native
        {
            [StructLayout(LayoutKind.Sequential)]
            internal struct InterfaceData
            {
                internal int Size;
                internal Guid ClassGuid;
                internal uint Flags;
                internal UIntPtr Reserved;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct DeviceInfo { internal int Size; internal Guid ClassGuid; internal uint DevInst; internal UIntPtr Reserved; }
            [StructLayout(LayoutKind.Sequential)]
            internal struct PropertyKey { internal Guid Format; internal uint Id; }
            [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", CharSet = CharSet.Unicode, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetDetail(IntPtr set, ref InterfaceData data, IntPtr detail, uint size, out uint required, ref DeviceInfo device);
            [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDevicePropertyW", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetProperty(IntPtr set, ref DeviceInfo device, ref PropertyKey key, out uint type, out Guid value, uint size, out uint required, uint flags);

            [StructLayout(LayoutKind.Sequential)]
            internal struct Attributes
            {
                internal int Size;
                internal ushort VendorId, ProductId, Version;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct Capabilities
            {
                internal ushort Usage, UsagePage, InputBytes, OutputBytes, FeatureBytes;
                [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] internal ushort[] Reserved;
                internal ushort LinkNodes;
                internal ushort InputButtonCaps, InputValueCaps, InputDataIndices;
                internal ushort OutputButtonCaps, OutputValueCaps, OutputDataIndices;
                internal ushort FeatureButtonCaps, FeatureValueCaps, FeatureDataIndices;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct Overlapped
            {
                internal UIntPtr Internal, InternalHigh;
                internal uint Offset, OffsetHigh;
                internal IntPtr Event;
            }

            internal static Win32Exception Error(string message)
            {
                return new Win32Exception(Marshal.GetLastWin32Error(), message);
            }

            [DllImport("hid.dll")] internal static extern void HidD_GetHidGuid(out Guid guid);
            [DllImport("hid.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_GetAttributes(SafeFileHandle device, ref Attributes attributes);
            [DllImport("hid.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr data);
            [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_FreePreparsedData(IntPtr data);
            [DllImport("hid.dll")] internal static extern int HidP_GetCaps(IntPtr data, out Capabilities caps);
            [DllImport("hid.dll")] internal static extern int HidP_GetButtonCaps(int type, IntPtr caps, ref ushort length, IntPtr data);
            [DllImport("hid.dll")] internal static extern int HidP_GetValueCaps(int type, IntPtr caps, ref ushort length, IntPtr data);
            [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern IntPtr SetupDiGetClassDevs(ref Guid guid, string enumerator, IntPtr parent, uint flags);
            [DllImport("setupapi.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr device, ref Guid guid, uint index, ref InterfaceData data);
            [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData data, IntPtr detail, uint size, out uint required, IntPtr device);
            [DllImport("setupapi.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern SafeFileHandle CreateEvent(IntPtr security, [MarshalAs(UnmanagedType.Bool)] bool manualReset, [MarshalAs(UnmanagedType.Bool)] bool initial, string name);
            [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool ResetEvent(SafeFileHandle handle);
            [DllImport("kernel32.dll", SetLastError = true)] internal static extern uint WaitForSingleObject(SafeFileHandle handle, uint timeout);
            [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool ReadFile(SafeFileHandle handle, IntPtr buffer, uint length, out uint transferred, IntPtr overlapped);
            [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool WriteFile(SafeFileHandle handle, IntPtr buffer, uint length, out uint transferred, IntPtr overlapped);
            [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool CancelIoEx(SafeFileHandle handle, IntPtr overlapped);
            [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetOverlappedResult(SafeFileHandle handle, IntPtr overlapped, out uint transferred, [MarshalAs(UnmanagedType.Bool)] bool wait);
        }
    }
}
