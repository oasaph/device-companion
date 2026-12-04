// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using Udev = DeviceCompanion.LinuxDeviceDiscovery.Udev;

namespace DeviceCompanion
{
    internal sealed class LinuxHidBackend : IHidBackend
    {
        public IReadOnlyList<HidEndpoint> Enumerate()
        {
            List<HidEndpoint> endpoints = new List<HidEndpoint>();
            IntPtr context = Udev.udev_new();
            if (context == IntPtr.Zero) throw LinuxNative.Error(12);
            IntPtr enumeration = IntPtr.Zero;
            try
            {
                enumeration = Udev.udev_enumerate_new(context);
                if (enumeration == IntPtr.Zero) throw LinuxNative.Error(12);
                int result = Udev.udev_enumerate_add_match_subsystem(enumeration, "hidraw");
                if (result < 0) throw LinuxNative.Error(-result);
                result = Udev.udev_enumerate_scan_devices(enumeration);
                if (result < 0) throw LinuxNative.Error(-result);
                for (IntPtr entry = Udev.udev_enumerate_get_list_entry(enumeration); entry != IntPtr.Zero; entry = Udev.udev_list_entry_get_next(entry))
                {
                    IntPtr device = Udev.udev_device_new_from_syspath(context, Udev.Text(Udev.udev_list_entry_get_name(entry)));
                    if (device == IntPtr.Zero) continue; // Removed while enumerating.
                    try
                    {
                        if (!LinuxDeviceDiscovery.TryGetUsbIdentity(device, out string physical, out ushort vendor, out ushort product, out ushort revision, out int iface)) continue;
                        bool mouse = iface == 2 && (vendor == 0xa8a4 || vendor == 0xa8a5) && product == 0x2255;
                        bool headset = vendor == DeviceConfigCatalog.G535.VendorId && product == DeviceConfigCatalog.G535.ProductId;
                        if (!mouse && !headset) continue;
                        string node = Udev.Text(Udev.udev_device_get_devnode(device));
                        if (String.IsNullOrEmpty(node)) throw new IOException(L.Get("Hid.Disconnected"));
                        IntPtr hid = Udev.udev_device_get_parent_with_subsystem_devtype(device, "hid", null);
                        if (hid == IntPtr.Zero) throw new IOException(L.Get("Device.UnsupportedCollection"));
                        HidReportSchema schema;
                        try
                        {
                            ReadOnlySpan<byte> descriptor = ReadDescriptor(Path.Combine(Udev.Text(Udev.udev_device_get_syspath(hid)), "report_descriptor"));
                            schema = headset ? HidReportDescriptor.ParseNumbered(descriptor) : HidReportDescriptor.Parse(descriptor);
                        }
                        catch (UnauthorizedAccessException) { throw LinuxNative.Error(13); }
                        catch (InvalidDataException) when (headset) { continue; } // Another collection of the same receiver. 
                        endpoints.Add(new HidEndpoint(node, physical, HidBus.Usb, vendor, product, revision, iface,
                            schema.UsagePage, schema.Usage, schema.ReportId, schema.InputPayloadBytes, schema.OutputPayloadBytes, schema.FeaturePayloadBytes));
                    }
                    finally { Udev.udev_device_unref(device); }
                }
            }
            finally { if (enumeration != IntPtr.Zero) Udev.udev_enumerate_unref(enumeration); Udev.udev_unref(context); }
            return endpoints;
        }
        private static byte[] ReadDescriptor(string path)
        {
            using FileStream stream = File.OpenRead(path);
            byte[] bytes = new byte[4097];
            int count = 0, read;
            while (count < bytes.Length && (read = stream.Read(bytes, count, bytes.Length - count)) != 0) count += read;
            if (count == 0 || count > 4096) throw new InvalidDataException(L.Get("Device.UnsupportedCollection"));
            Array.Resize(ref bytes, count);
            return bytes;
        }
        public IHidReportTransport Open(HidEndpoint endpoint) => new LinuxHidReportTransport(endpoint);
    }
}
