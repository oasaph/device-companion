// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace DeviceCompanion
{
    internal static class LinuxDeviceDiscovery
    {
        internal static bool TryGetUsbIdentity(string sysPath, out string physicalId, out ushort vendor,
            out ushort product, out ushort revision, out int interfaceNumber)
        {
            physicalId = null; vendor = product = revision = 0; interfaceNumber = -1;
            string path = LinuxNative.Canonical(sysPath);
            IntPtr context = Udev.udev_new();
            if (context == IntPtr.Zero) throw LinuxNative.Error(12);
            IntPtr device = IntPtr.Zero;
            try
            {
                device = Udev.udev_device_new_from_syspath(context, path);
                if (device == IntPtr.Zero) return false;
                return TryGetUsbIdentity(device, out physicalId, out vendor, out product, out revision, out interfaceNumber);
            }
            finally { if (device != IntPtr.Zero) Udev.udev_device_unref(device); Udev.udev_unref(context); }
        }
        internal static bool TryGetUsbIdentity(IntPtr device, out string physicalId, out ushort vendor,
            out ushort product, out ushort revision, out int interfaceNumber)
        {
            physicalId = null; vendor = product = revision = 0; interfaceNumber = -1;
            IntPtr usb = Udev.udev_device_get_parent_with_subsystem_devtype(device, "usb", "usb_device");
            IntPtr iface = Udev.udev_device_get_parent_with_subsystem_devtype(device, "usb", "usb_interface");
            if (usb == IntPtr.Zero || iface == IntPtr.Zero) return false;
            if (!Hex(usb, "idVendor", out vendor) || !Hex(usb, "idProduct", out product) || !Hex(usb, "bcdDevice", out revision) ||
                !Hex(iface, "bInterfaceNumber", out ushort number) || number > 255) return false;
            interfaceNumber = number;
            physicalId = LinuxNative.Canonical(Udev.Text(Udev.udev_device_get_syspath(usb)));
            return true;
        }
        private static bool Hex(IntPtr device, string attribute, out ushort result) => ushort.TryParse(
            Udev.Text(Udev.udev_device_get_sysattr_value(device, attribute)), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result);
        internal static string OpenedSysPath(Microsoft.Win32.SafeHandles.SafeFileHandle handle)
        {
            if (LinuxNative.fstat(handle, out LinuxNative.Stat stat) != 0) throw LinuxNative.Error();
            if ((stat.Mode & 0xf000) != 0x2000) throw new IOException(L.Get("Device.IdentityChanged"));
            ulong major = ((stat.Rdev >> 8) & 0xfff) | ((stat.Rdev >> 32) & 0xfffff000);
            ulong minor = (stat.Rdev & 0xff) | ((stat.Rdev >> 12) & 0xffffff00);
            return LinuxNative.Canonical("/sys/dev/char/" + major.ToString(CultureInfo.InvariantCulture) + ":" + minor.ToString(CultureInfo.InvariantCulture));
        }
        internal static class Udev
        {
            internal static string Text(IntPtr value) => value == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(value);
            [DllImport("libudev.so.1")] internal static extern IntPtr udev_new();
            [DllImport("libudev.so.1")] internal static extern IntPtr udev_unref(IntPtr context);
            [DllImport("libudev.so.1")] internal static extern IntPtr udev_enumerate_new(IntPtr context);
            [DllImport("libudev.so.1")] internal static extern IntPtr udev_enumerate_unref(IntPtr enumeration);
            [DllImport("libudev.so.1")] internal static extern int udev_enumerate_add_match_subsystem(IntPtr enumeration, string subsystem);
            [DllImport("libudev.so.1")] internal static extern int udev_enumerate_scan_devices(IntPtr enumeration);
            [DllImport("libudev.so.1")] internal static extern IntPtr udev_enumerate_get_list_entry(IntPtr enumeration);
            [DllImport("libudev.so.1")] internal static extern IntPtr udev_list_entry_get_next(IntPtr entry);
            [DllImport("libudev.so.1")] internal static extern IntPtr udev_list_entry_get_name(IntPtr entry);
            [DllImport("libudev.so.1")] internal static extern IntPtr udev_device_new_from_syspath(IntPtr context, string path);
            [DllImport("libudev.so.1")] internal static extern IntPtr udev_device_unref(IntPtr device);
            [DllImport("libudev.so.1")] internal static extern IntPtr udev_device_get_parent_with_subsystem_devtype(IntPtr device, string subsystem, string type);
            [DllImport("libudev.so.1")] internal static extern IntPtr udev_device_get_devnode(IntPtr device);
            [DllImport("libudev.so.1")] internal static extern IntPtr udev_device_get_syspath(IntPtr device);
            [DllImport("libudev.so.1")] internal static extern IntPtr udev_device_get_sysattr_value(IntPtr device, string attribute);
        }
    }
}
