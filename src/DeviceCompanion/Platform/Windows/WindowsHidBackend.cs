// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Native = DeviceCompanion.WindowsHidReportTransport.Native;

namespace DeviceCompanion
{
    internal sealed class WindowsHidBackend : IHidBackend, IBluetoothInputDiscovery
    {
        private readonly WindowsHidNative native;
        internal WindowsHidBackend(WindowsHidNative native = null) => this.native = native ?? WindowsHidNative.Instance;
        public IReadOnlyList<HidEndpoint> Enumerate()
        {
            List<HidEndpoint> endpoints = new List<HidEndpoint>();
            Visit((path, physical, bus, vendor, product, iface, probe) => {
                if (bus != HidBus.Usb) return;
                Native.Attributes attributes = Attributes(probe);
                if (attributes.VendorId != vendor || attributes.ProductId != product)
                    throw new IOException(L.Get("Device.IdentityChanged"));
                HidEndpoint endpoint;
                if (IsMouseDongle(vendor, product, iface))
                    endpoint = new HidEndpoint(path, physical, bus, attributes.VendorId, attributes.ProductId,
                        attributes.Version, iface, 0xff01, 0x10, 0, 64, 64, 0);
                else if (!TryDescribeNumbered(probe, path, physical, bus, attributes, iface, out endpoint))
                    return;
                WindowsHidReportTransport.ValidateDevice(probe, endpoint, native);
                endpoints.Add(endpoint);
            });
            return endpoints;
        }
        private static bool IsMouseDongle(ushort vendor, ushort product, int iface) =>
            iface == 2 && (vendor == 0xa8a4 || vendor == 0xa8a5) && product == 0x2255;

        // Logitech receivers expose HID++ through numbered reports. The
        // collection usage and frame sizes come from the device itself so a
        // second receiver model only needs its own matcher above.
        private bool TryDescribeNumbered(SafeFileHandle probe, string path, string physical, HidBus bus,
            Native.Attributes attributes, int iface, out HidEndpoint endpoint)
        {
            endpoint = null;
            if (attributes.VendorId != 0x046d || attributes.ProductId != 0x0ac4) return false;
            if (!native.HidD_GetPreparsedData(probe, out IntPtr preparsed)) throw native.Error(L.Get("Device.InspectCapabilities"));
            try
            {
                if (native.HidP_GetCaps(preparsed, out Native.Capabilities caps) != 0x00110000)
                    throw new IOException(L.Get("Device.DecodeCapabilities"));
                if ((caps.UsagePage != 0x000c || caps.Usage != 0x0001) &&
                    (caps.UsagePage != 0xff43 || caps.Usage != 0x0202)) return false;
                if (caps.InputBytes < 2 || caps.OutputBytes < 2) return false;
                if (!HasNumberedReports(preparsed, caps)) return false;
                endpoint = new HidEndpoint(path, physical, bus, attributes.VendorId, attributes.ProductId,
                    attributes.Version, iface, caps.UsagePage, caps.Usage, HeadsetDefinition.QueryReportId,
                    caps.InputBytes - 1, caps.OutputBytes - 1, caps.FeatureBytes);
                return true;
            }
            finally { native.HidD_FreePreparsedData(preparsed); }
        }
        private bool HasNumberedReports(IntPtr preparsed, Native.Capabilities caps) =>
            HasReportId(preparsed, 0, caps.InputButtonCaps, caps.InputValueCaps) ||
            HasReportId(preparsed, 1, caps.OutputButtonCaps, caps.OutputValueCaps);
        private bool HasReportId(IntPtr preparsed, int reportType, ushort buttons, ushort values)
        {
            int count = Math.Max((int)buttons, (int)values);
            if (count == 0) return false;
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
                    if (status != 0x00110000 || actual != expected) throw new IOException(L.Get("Device.DecodeCapabilities"));
                    for (int i = 0; i < actual; i++)
                        if (Marshal.ReadByte(buffer, i * 72 + 2) != 0) return true;
                }
                return false;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        public IHidReportTransport Open(HidEndpoint endpoint) => new WindowsHidReportTransport(endpoint, native, this);
        internal void RevalidateMetadata(HidEndpoint endpoint)
        {
            bool found = false;
            EnumerateMetadata((path, physical, bus, vendor, product, iface, bluetooth) => {
                if (found || bluetooth || !String.Equals(path, endpoint.NativePath, StringComparison.OrdinalIgnoreCase) ||
                    !String.Equals(physical, endpoint.PhysicalId, StringComparison.Ordinal) || bus != endpoint.Bus ||
                    vendor != endpoint.VendorId || product != endpoint.ProductId || iface != endpoint.InterfaceNumber)
                    throw new IOException(L.Get("Device.IdentityChanged"));
                found = true;
            }, endpoint.NativePath);
            if (!found) throw new IOException(L.Get("Device.IdentityChanged"));
        }
        internal bool TryGetInputIdentity(string rawPath, out PeripheralInputIdentity identity)
        {
            rawPath = WindowsHidPath.InputCollectionPath(rawPath);
            PeripheralInputIdentity found = null;
            VisitInput((path, physical, bus, vendor, product, iface, bluetooth, probe) => {
                if (!String.Equals(path, rawPath, StringComparison.OrdinalIgnoreCase)) return;
                // Bluetooth Raw Input is a mouse collection with no vendor control
                // interface; require that mouse capability before binding it.
                found = ReadInputIdentity(path, physical, bus, vendor, product, iface, bluetooth, probe);
            }, rawPath, false);
            identity = found;
            return found != null;
        }
        public IReadOnlyList<PeripheralInputIdentity> EnumerateBluetoothInputs()
        {
            List<PeripheralInputIdentity> inputs = new List<PeripheralInputIdentity>();
            VisitInput((path, physical, bus, vendor, product, iface, bluetooth, probe) => {
                PeripheralInputIdentity input = ReadInputIdentity(path, physical, bus, vendor, product, iface, true, probe);
                if (input != null) inputs.Add(input);
            }, null, true);
            return inputs;
        }
        private PeripheralInputIdentity ReadInputIdentity(string path, string physical, HidBus bus, ushort vendor,
            ushort product, int iface, bool requireMouse, SafeFileHandle probe)
        {
            Native.Attributes attributes = Attributes(probe);
            if (attributes.VendorId != vendor || attributes.ProductId != product) return null;
            if (!native.HidD_GetPreparsedData(probe, out IntPtr preparsed)) throw native.Error(L.Get("Device.InspectCapabilities"));
            try
            {
                if (native.HidP_GetCaps(preparsed, out Native.Capabilities caps) != 0x00110000)
                    throw new IOException(L.Get("Device.DecodeCapabilities"));
                bool mouse = caps.UsagePage == 1 && caps.Usage == 2;
                if (requireMouse && !mouse) return null;
                bool x = false, y = false, left = false, right = false, middle = false;
                InspectFields(preparsed, caps.InputValueCaps, false, (page, min, max, relative) => {
                    if (page != 1 || !relative) return;
                    x |= min <= 0x30 && max >= 0x30; y |= min <= 0x31 && max >= 0x31;
                });
                InspectFields(preparsed, caps.InputButtonCaps, true, (page, min, max, relative) => {
                    if (page != 9) return;
                    left |= min <= 1 && max >= 1; right |= min <= 2 && max >= 2; middle |= min <= 3 && max >= 3;
                });
                return new PeripheralInputIdentity(path, physical, bus, vendor, product, iface,
                    mouse, x, y, left, right, middle);
            }
            finally { native.HidD_FreePreparsedData(preparsed); }
        }
        private void InspectFields(IntPtr preparsed, ushort count, bool buttons, Action<ushort, ushort, ushort, bool> visit)
        {
            if (count == 0) return;
            IntPtr buffer = Marshal.AllocHGlobal(checked(count * 72));
            try
            {
                ushort actual = count;
                int status = buttons ? native.HidP_GetButtonCaps(0, buffer, ref actual, preparsed) : native.HidP_GetValueCaps(0, buffer, ref actual, preparsed);
                if (status != 0x00110000 || actual != count) throw new IOException(L.Get("Device.DecodeCapabilities"));
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = IntPtr.Add(buffer, i * 72);
                    ushort page = unchecked((ushort)Marshal.ReadInt16(item));
                    ushort min = unchecked((ushort)Marshal.ReadInt16(item, 56));
                    ushort max = Marshal.ReadByte(item, 12) != 0 ? unchecked((ushort)Marshal.ReadInt16(item, 58)) : min;
                    visit(page, min, max, Marshal.ReadByte(item, 15) == 0);
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        private Native.Attributes Attributes(SafeFileHandle probe)
        {
            Native.Attributes attributes = new Native.Attributes { Size = Marshal.SizeOf<Native.Attributes>() };
            if (!native.HidD_GetAttributes(probe, ref attributes)) throw native.Error(L.Get("Device.InspectIdentity"));
            return attributes;
        }
        private void Visit(Action<string, string, HidBus, ushort, ushort, int, SafeFileHandle> visitor, string exactPath = null)
        {
            EnumerateMetadata((path, physical, bus, vendor, product, iface, bluetooth) => {
                if (bluetooth || bus != HidBus.Usb) return;
                if (!IsMouseDongle(vendor, product, iface) && !(vendor == 0x046d && product == 0x0ac4)) return;
                using SafeFileHandle probe = OpenProbe(path);
                if (probe == null) return;
                visitor(path, physical, bus, vendor, product, iface, probe);
            }, exactPath);
        }
        // A collection another handle already owns exclusively (this app's own
        // mouse transport is one) cannot be inspected or opened until that owner
        // releases it. Letting it abort the whole enumeration would hide every
        // other device for as long as the owner lives.
        private SafeFileHandle OpenProbe(string path)
        {
            SafeFileHandle probe = native.CreateFile(path, 0, 3, 0);
            if (!probe.IsInvalid) return probe;
            int error = native.LastError;
            probe.Dispose();
            if (error == SharingViolation) return null;
            throw new Win32Exception(error, L.Get("Device.InspectTransport"));
        }
        private const int SharingViolation = 32;
        private void VisitInput(Action<string, string, HidBus, ushort, ushort, int, bool, SafeFileHandle> visitor,
            string exactPath, bool bluetoothOnly)
        {
            EnumerateMetadata((path, physical, bus, vendor, product, iface, bluetooth) => {
                if (bluetoothOnly && !bluetooth) return;
                if (!bluetooth && iface != 0) return;
                using SafeFileHandle probe = native.CreateFile(path, 0, 3, 0);
                if (probe.IsInvalid) throw native.Error(L.Get("Device.InspectTransport"));
                visitor(path, physical, bus, vendor, product, iface, bluetooth, probe);
            }, exactPath, bluetoothOnly);
        }
        // SetupAPI properties remain readable while the report transport owns its
        // exclusive handle. Revalidation must not open a competing HID handle.
        // USB and Bluetooth interfaces share this metadata pass; callers apply
        // their own control/input filtering before opening a probe.
        private void EnumerateMetadata(Action<string, string, HidBus, ushort, ushort, int, bool> visitor, string exactPath, bool bluetoothOnly = false)
        {
            native.HidD_GetHidGuid(out Guid guid);
            IntPtr devices = native.SetupDiGetClassDevs(ref guid);
            if (devices == new IntPtr(-1)) throw native.Error(L.Get("Device.EnumerateInterfaces"));
            try
            {
                for (uint index = 0; ; index++)
                {
                    Native.InterfaceData data = new Native.InterfaceData { Size = Marshal.SizeOf<Native.InterfaceData>() };
                    if (!native.SetupDiEnumDeviceInterfaces(devices, ref guid, index, ref data))
                    {
                        int error = native.LastError;
                        if (error == 259) break;
                        throw new Win32Exception(error, L.Get("Device.EnumerateInterface"));
                    }
                    native.GetDetailSize(devices, ref data, out uint needed);
                    if (native.LastError != 122 || needed < 6 || needed > 65536) throw native.Error(L.Get("Device.PathSize"));
                    IntPtr detail = Marshal.AllocHGlobal((int)needed);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        Native.DeviceInfo info = new Native.DeviceInfo { Size = Marshal.SizeOf<Native.DeviceInfo>() };
                        if (!native.GetDetail(devices, ref data, detail, needed, out needed, ref info)) throw native.Error(L.Get("Device.InterfacePath"));
                        string path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                        if (exactPath != null && !String.Equals(path, exactPath, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!WindowsHidPath.TryParseInput(path, out ushort vendor, out ushort product, out int iface, out bool bluetooth)) continue;
                        Native.PropertyKey key = new Native.PropertyKey { Format = new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), Id = 2 };
                        string physical = null;
                        if (native.GetProperty(devices, ref info, ref key, out uint type, out Guid container, out uint size) &&
                            type == 13 && size == 16 && container != Guid.Empty) physical = container.ToString("D");
                        HidBus bus = bluetooth ? HidBus.Bluetooth : (bluetoothOnly ? HidBus.Other : (HasUsbParent(info.DevInst) ? HidBus.Usb : HidBus.Other));
                        visitor(path, physical, bus, vendor, product, iface, bluetooth);
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { native.SetupDiDestroyDeviceInfoList(devices); }
        }
        private bool HasUsbParent(uint node)
        {
            char[] id = new char[1024];
            for (int depth = 0; depth < 32; depth++)
            {
                if (native.GetDeviceId(node, id) != 0) return false;
                int end = Array.IndexOf(id, '\0');
                if (end > 0 && id.AsSpan(0, end).StartsWith("USB\\VID_", StringComparison.OrdinalIgnoreCase)) return true;
                if (native.GetParent(out uint parent, node) != 0) return false;
                node = parent;
            }
            return false;
        }
    }

    // Thin native boundary: selection, metadata decoding and I/O lifetime stay in
    // the backend/transport. Overrides supply native results without opening HID.
    internal class WindowsHidNative
    {
        internal static readonly WindowsHidNative Instance = new WindowsHidNative();
        internal virtual int LastError => Marshal.GetLastWin32Error();
        internal Win32Exception Error(string message) => new Win32Exception(LastError, message);
        internal virtual SafeFileHandle CreateFile(string path, uint access, uint share, uint flags) => Native.CreateFile(path, access, share, IntPtr.Zero, 3, flags, IntPtr.Zero);
        internal virtual SafeFileHandle CreateEvent() => Native.CreateEvent(IntPtr.Zero, true, false, null);
        internal virtual bool ResetEvent(SafeFileHandle handle) => Native.ResetEvent(handle);
        internal virtual uint WaitForSingleObject(SafeFileHandle handle, uint timeout) => Native.WaitForSingleObject(handle, timeout);
        internal virtual bool ReadFile(SafeFileHandle handle, IntPtr buffer, uint length, out uint transferred, IntPtr overlapped) => Native.ReadFile(handle, buffer, length, out transferred, overlapped);
        internal virtual bool WriteFile(SafeFileHandle handle, IntPtr buffer, uint length, out uint transferred, IntPtr overlapped) => Native.WriteFile(handle, buffer, length, out transferred, overlapped);
        internal virtual bool CancelIoEx(SafeFileHandle handle, IntPtr overlapped) => Native.CancelIoEx(handle, overlapped);
        internal virtual bool GetOverlappedResult(SafeFileHandle handle, IntPtr overlapped, out uint transferred, bool wait) => Native.GetOverlappedResult(handle, overlapped, out transferred, wait);
        internal virtual bool HidD_GetAttributes(SafeFileHandle device, ref Native.Attributes attributes) => Native.HidD_GetAttributes(device, ref attributes);
        internal virtual bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr data) => Native.HidD_GetPreparsedData(device, out data);
        internal virtual bool HidD_FreePreparsedData(IntPtr data) => Native.HidD_FreePreparsedData(data);
        internal virtual int HidP_GetCaps(IntPtr data, out Native.Capabilities caps) => Native.HidP_GetCaps(data, out caps);
        internal virtual int HidP_GetButtonCaps(int type, IntPtr caps, ref ushort length, IntPtr data) => Native.HidP_GetButtonCaps(type, caps, ref length, data);
        internal virtual int HidP_GetValueCaps(int type, IntPtr caps, ref ushort length, IntPtr data) => Native.HidP_GetValueCaps(type, caps, ref length, data);
        internal virtual void HidD_GetHidGuid(out Guid guid) => Native.HidD_GetHidGuid(out guid);
        internal virtual IntPtr SetupDiGetClassDevs(ref Guid guid) => Native.SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, 0x12);
        internal virtual bool SetupDiEnumDeviceInterfaces(IntPtr set, ref Guid guid, uint index, ref Native.InterfaceData data) => Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, index, ref data);
        internal virtual void GetDetailSize(IntPtr set, ref Native.InterfaceData data, out uint needed) => Native.SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out needed, IntPtr.Zero);
        internal virtual bool GetDetail(IntPtr set, ref Native.InterfaceData data, IntPtr detail, uint size, out uint required, ref Native.DeviceInfo device) => Native.GetDetail(set, ref data, detail, size, out required, ref device);
        internal virtual bool GetProperty(IntPtr set, ref Native.DeviceInfo device, ref Native.PropertyKey key, out uint type, out Guid value, out uint required) => Native.GetProperty(set, ref device, ref key, out type, out value, 16, out required, 0);
        internal virtual bool SetupDiDestroyDeviceInfoList(IntPtr set) => Native.SetupDiDestroyDeviceInfoList(set);
        internal virtual uint GetParent(out uint parent, uint node) => CM_Get_Parent(out parent, node, 0);
        internal virtual uint GetDeviceId(uint node, char[] id) => CM_Get_Device_IDW(node, id, (uint)id.Length, 0);
        [DllImport("cfgmgr32.dll")] private static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern uint CM_Get_Device_IDW(uint node, [Out] char[] id, uint length, uint flags);
    }
}
