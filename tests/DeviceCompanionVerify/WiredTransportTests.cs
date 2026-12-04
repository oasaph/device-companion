// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace DeviceCompanion
{
    // Pure regression tests: no native constructor, handle, or hardware operation.
    internal static class WiredTransportTests
    {
        private const string Cable = @"\\?\hid#vid_a8a4&pid_2255&mi_02#7&1df3efd&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        private const string Receiver = @"\\?\hid#vid_a8a5&pid_2255&mi_02#receiver#{4d1e55b2-f16f-11cf-88cb-001111000030}";

        internal static void Run()
        {
            TestCases.Run("wired.identity-selection", IdentityAndSelection);
            TestCases.Run("wired.registry-model-contract", RegistrySelection);
            TestCases.Run("wired.captured-replies", CapturedReplies);
            TestCases.Run("wired.pre-io-write-guards", WriteGuards);
            TestCases.Run("wired.notification-isolation", NotificationIsolationAndConnectionDedup);
        }

        private static void RegistrySelection()
        {
            PeripheralRegistry registry = PeripheralRegistry.Default;
            Check(registry.Models.Count == 1 && registry.Models[0].Id == "hrebos.osiris-if603" &&
                registry.Models[0].DisplayName == "HREBOS Osiris IF-603", "Only the supported model is registered");
            PeripheralDefinition model = registry.Models[0];
            Check(model.Manufacturer == "Hrebos" && model.Settings.DpiMinimum == 200 && model.Settings.DpiMaximum == 8000 &&
                model.Settings.DpiStep == 100 && model.Settings.StageCount == 6 &&
                model.Settings.PollingRates.SequenceEqual(new[] {125, 250, 500, 1000}), "Model owns settings ranges");
            Check(model.Capabilities == (PeripheralCapabilities.Battery | PeripheralCapabilities.Dpi | PeripheralCapabilities.Polling |
                PeripheralCapabilities.Settings | PeripheralCapabilities.InputTester), "Model declares supported capabilities");
            var cableEndpoint = new ScriptedHidTransport().Endpoint;
            var receiverEndpoint = new ScriptedHidTransport(false).Endpoint;
            Check(registry.TryMatch(cableEndpoint, out PeripheralCandidate cable) && cable.Model == model &&
                cable.Identity.VendorId == 0xa8a4 && cable.Identity.InputPayloadBytes == 64 && cable.Identity.InterfaceNumber == 2,
                "Registry matches observed cable control identity");
            Check(registry.TryMatch(receiverEndpoint, out PeripheralCandidate receiver), "Registry matches receiver control identity");
            Check(registry.Select(new[] { receiver, cable }) == cable, "Registry preserves model cable priority");
            Check(!registry.TryMatch(cableEndpoint with { ProductId = 0x1234 }, out PeripheralCandidate unknown), "Unknown model cannot select a driver");
            Check(!registry.TryMatch(cableEndpoint with { InterfaceNumber = 0 }, out unknown), "Input collection cannot open control driver");
            var input = new PeripheralInputIdentity("fixture-input", "fixture-usb-A", HidBus.Usb, 0xa8a4, 0x2255, 0, true, true, true, true, true, true);
            Check(registry.TryMatchInput(input, out PeripheralDefinition inputModel, out PointerTransport transport) &&
                inputModel == model && transport == PointerTransport.UsbCable, "Observed input collection uses model matcher");
            Check(!registry.TryMatchInput(input with { ProductId = 0x1234 }, out inputModel, out transport), "Unknown raw input stays unselected");
            var bluetooth = new PeripheralInputIdentity("fixture-bt", "fixture-bt-A", HidBus.Bluetooth,
                DeviceConfigCatalog.BluetoothInput.VendorId, DeviceConfigCatalog.BluetoothInput.ProductId, -1, true, true, true, true, true, true);
            Check(registry.TryMatchInput(bluetooth, out inputModel, out transport) &&
                inputModel == model && transport == PointerTransport.Bluetooth, "Bluetooth mouse input uses the model matcher");
            Check(!registry.TryMatchInput(bluetooth with { VendorId = 0x1234 }, out inputModel, out transport) &&
                !registry.TryMatchInput(bluetooth with { IsMouse = false }, out inputModel, out transport) &&
                !registry.TryMatchInput(bluetooth with { HasLeft = false }, out inputModel, out transport),
                "Bluetooth input requires the IF-603 identity and a complete mouse collection");
            Reject<ReceiverNotFoundException>(() => registry.Select(Array.Empty<PeripheralCandidate>()));
            Reject<IOException>(() => registry.Select(new[] { cable, cable }));
            PeripheralRegistry ambiguous = new PeripheralRegistry(new ScriptedHidTransport(), model, model);
            Reject<IOException>(() => ambiguous.TryMatch(cableEndpoint, out unknown));
            Check(!ambiguous.TryMatchInput(input, out inputModel, out transport) && inputModel == null &&
                transport == PointerTransport.Unknown, "Overlapping model identities never use registration order");
            Reject<InvalidOperationException>(() => registry.ValidateRequested(new PointerSnapshot {
                DevicePath = Cable.Replace("pid_2255", "pid_1234"), Transport = PointerTransport.UsbCable
            }, new[] {800, 1200, 1600, 2400, 4000, 8000}, 1, 3));
            Check(!new PointerSnapshot { Transport = PointerTransport.UsbCable }.SupportsDpiNotifications,
                "An unidentified model cannot claim notifications");
        }

        private static void IdentityAndSelection()
        {
#if DEVICE_WINDOWS
            Check(WindowsHidPath.TryParse(Cable, out ushort vendor, out ushort product, out int iface) && vendor == 0xa8a4 && product == 0x2255 && iface == 2, "Captured cable path");
            Check(WindowsHidPath.TryParse(Receiver.ToUpperInvariant(), out vendor, out product, out iface) && vendor == 0xa8a5, "Case-insensitive receiver tokens");
            Check(WindowsHidPath.TryParse(Cable.Replace("vid_a8a4&pid_2255", "pid_2255&vid_a8a4"), out vendor, out product, out iface), "Hardware token order");
            const string bluetooth = @"\\?\HID#{00001812-0000-1000-8000-00805F9B34FB}_Dev_VID&012717_PID&32B0_REV&2410_C6118A933E6B&Col01\9&3A406278&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
            Check(WindowsHidPath.TryParseInput(bluetooth, out vendor, out product, out iface, out bool isBluetooth) &&
                vendor == 0x2717 && product == 0x32b0 && iface == -1 && isBluetooth, "Captured Bluetooth HID path identity");
            Check(WindowsHidPath.InputCollectionPath(bluetooth.Replace("#{4d1e55b2-f16f-11cf-88cb-001111000030}", "#{378de44c-56ef-11d1-bc8c-00a0c91405dd}")) == bluetooth,
                "Bluetooth mouse-class raw path resolves to the HID collection");
            Check(!WindowsHidPath.TryParseInput(bluetooth.Replace("00001812", "00001813"), out vendor, out product, out iface, out isBluetooth),
                "Non-HID Bluetooth service is not an input path");
            foreach (string invalid in new[] { null, "", "prefix" + Cable, Cable.Replace("hid#", "usb#"), Cable.Replace("vid_a8a4", "vid_a8a40"),
                Cable.Replace("vid_a8a4", "vid_a8a4&vid_a8a5"), Cable.Replace("pid_2255", "pid_2255&pid_2255"),
                Cable.Replace("&mi_02", "&&mi_02"), Cable.Replace("mi_02", "mi_00&mi_02"), Cable.Replace("mi_02", "mi_020") })
                Check(!WindowsHidPath.TryParse(invalid, out vendor, out product, out iface), "Reject malformed Windows identity");
#endif
            var cable = new ScriptedHidTransport().Candidate;
            var receiver = new ScriptedHidTransport(false).Candidate;
            Check(DeviceIdentity.SelectDevice(new[] { receiver }) == receiver, "Receiver-only selection");
            Check(DeviceIdentity.SelectDevice(new[] { cable }) == cable, "Cable-only selection");
            Check(DeviceIdentity.SelectDevice(new[] { receiver, cable }) == cable, "Cable preference");
            Check(DeviceIdentity.SelectDevice(new[] { receiver, receiver, cable }) == cable, "Cable wins over ambiguous receivers");
            Reject<IOException>(() => DeviceIdentity.SelectDevice(new[] { receiver, receiver }));
            Reject<IOException>(() => DeviceIdentity.SelectDevice(new[] { cable, cable, receiver }));
            Reject<ReceiverNotFoundException>(() => DeviceIdentity.SelectDevice(Array.Empty<PeripheralCandidate>()));
        }

        private static void CapturedReplies()
        {
            byte[] firmware = Hex("aa 03 00 32 38 00 00 00 59 4a 58 2e 63 6f 2e 6d 6f 75 73 65 aa 02 03 32 32 30 4e 6f 76 20 20 34 20 32 30 32 35 31 30 3a 35 33 3a 35 35 4d 61 79 20 20 36 20 32 30 32 34 31 35 3a 31 35 3a 34 35");
            byte[] original = (byte[])firmware.Clone();
            Check(Protocol.DecodeFirmware(firmware, PointerTransport.UsbCable) == @"YJX.co.mouse\xAA\x02\x03220Nov  4 202510:53:55May  6 202415:15:45", "Lossless printable cable firmware");
            Check(firmware.SequenceEqual(original), "Firmware bytes preserved");
            Reject<InvalidDataException>(() => Protocol.DecodeFirmware(firmware, PointerTransport.WirelessReceiver));
            Reject<InvalidDataException>(() => Protocol.DecodeFirmware(firmware, PointerTransport.Unknown));
            foreach (int index in new[] { 0, 1, 2, 4, 5, 6, 7, 8, 20, 21, 22, 23, 24, 25, 26, 63 })
            {
                byte[] bad = (byte[])firmware.Clone();
                bad[index] = 0;
                if (original[index] == 0) bad[index] = 1;
                Reject<InvalidDataException>(() => Protocol.DecodeFirmware(bad, PointerTransport.UsbCable));
            }
            Reject<InvalidDataException>(() => Protocol.DecodeFirmware(firmware.Take(63).ToArray(), PointerTransport.UsbCable));
            byte[] wireless = new byte[64];
            Array.Copy(Hex("aa 03 00 32 38 00 00 00"), wireless, 8);
            System.Text.Encoding.ASCII.GetBytes("YJX.co.mouse271220").CopyTo(wireless, 8);
            Check(Protocol.DecodeFirmware(wireless, PointerTransport.WirelessReceiver) == "YJX.co.mouse271220", "Wireless ASCII unchanged");
            Reject<InvalidDataException>(() => Protocol.DecodeFirmware(wireless, PointerTransport.UsbCable));
            firmware[63] = (byte)'\\';
            Check(Protocol.DecodeFirmware(firmware, PointerTransport.UsbCable).EndsWith(@"\x5C", StringComparison.Ordinal), "Escape literal backslash unambiguously");

            byte[] settings = Hex("aa 0e 00 e4 38 00 00 00 00 01 03 06 03 20 03 b0 04 40 06 60 09 a0 0f 40 1f 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 02 01 0a ff ff 00 00 00 00 00 00 00 00 00 00");
            PointerSnapshot snapshot = Protocol.DecodeSettings(settings);
            snapshot.Transport = PointerTransport.UsbCable;
            Check(snapshot.Dpi.SequenceEqual(new[] { 800, 1200, 1600, 2400, 4000, 8000 }) && snapshot.ActiveStage == 3 && snapshot.PollingCode == 3, "Captured cable settings");
            Check(snapshot.SupportsDpiNotifications, "Cable DPI notifications supported");
            snapshot.Transport = PointerTransport.WirelessReceiver;
            Check(snapshot.SupportsDpiNotifications, "Receiver DPI notifications retained");
            snapshot.Transport = PointerTransport.Bluetooth;
            Check(!snapshot.SupportsDpiNotifications, "Bluetooth snapshots cannot claim vendor DPI notifications");

            byte[] battery = new byte[64];
            Array.Copy(Hex("aa 30 a5 71 0a 01 01 00 64 01"), battery, 10);
            Protocol.ValidateWiredBatteryReply(battery);
            Reject<InvalidDataException>(() => Protocol.ValidateReply(battery, 0x30));
            foreach (int index in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 })
            {
                byte[] bad = (byte[])battery.Clone();
                bad[index] = 255;
                Reject<InvalidDataException>(() => Protocol.ValidateWiredBatteryReply(bad));
            }
            battery[3] = 0x0b;
            Reject<InvalidDataException>(() => Protocol.ValidateWiredBatteryReply(battery));
            Protocol.ValidateReply(battery, 0x30);
            byte[] online = new byte[64];
            Array.Copy(Hex("aa ed 00 2e 2e 00 00 00 00"), online, 9);
            PointerConnectionState state;
            Check(!Protocol.TryDecodeConnectionReply(online, out state) && state == PointerConnectionState.Unknown, "Cable ED never proves online");
            Check(!Protocol.TryDecodeConnectionNotification(online, out state), "Cable ED not a receiver event");
            Reject<InvalidDataException>(() => Protocol.ValidateReply(online, 0xed));
        }

        private static void WriteGuards()
        {
            foreach (PointerTransport deviceTransport in Enum.GetValues<PointerTransport>())
            foreach (PointerTransport snapshotTransport in Enum.GetValues<PointerTransport>())
            {
                bool writable = deviceTransport == PointerTransport.UsbCable || deviceTransport == PointerTransport.WirelessReceiver;
                if (writable && deviceTransport == snapshotTransport)
                {
                    DeviceIdentity.RequireSettingsWrite(deviceTransport, snapshotTransport);
                    continue;
                }
                Reject<InvalidOperationException>(() => DeviceIdentity.RequireSettingsWrite(deviceTransport, snapshotTransport));
                if (writable)
                {
                    var scripted = new ScriptedHidTransport(deviceTransport == PointerTransport.UsbCable);
                    using MouseDevice device = scripted.Device();
                    Reject<InvalidOperationException>(() => device.Apply(new PointerSnapshot { Transport = snapshotTransport }, null, 0, 0));
                    Check(scripted.Writes.Count == 0, "Transport guard runs before I/O");
                    scripted.Complete();
                }
            }
            PointerMonitor monitor = new PointerMonitor();
            Reject<InvalidOperationException>(() => monitor.ApplyAsync(new PointerSnapshot { Transport = PointerTransport.Unknown }, null, 0, 0));
            string cableFirmware = @"YJX.co.mouse\xAA\x02\x03220Nov  4 202510:53:55May  6 202415:15:45";
            Check(Protocol.SupportsSettingsWrites(PointerTransport.UsbCable, cableFirmware), "Captured cable firmware permits settings writes");
            Check(!Protocol.SupportsSettingsWrites(PointerTransport.Bluetooth, cableFirmware), "Bluetooth input has no settings write channel");
            Check(!DeviceConfigCatalog.If603.SupportsDpiNotifications(PointerTransport.Bluetooth), "Bluetooth input has no vendor DPI notifications");
            Check(!Protocol.SupportsSettingsWrites(PointerTransport.UsbCable, cableFirmware + "other") &&
                !Protocol.SupportsSettingsWrites(PointerTransport.UsbCable, "YJX.co.mouse271220") &&
                !Protocol.SupportsSettingsWrites(PointerTransport.WirelessReceiver, cableFirmware), "Changed or cross-transport firmware cannot enable writes");
            byte[] raw = new byte[64];
            Hex("aa 0e 00 e4 38 00 00 00 00 01 03 06 03 20 03 b0 04 40 06 60 09 a0 0f 40 1f").CopyTo(raw, 0);
            for (int i = 25; i < raw.Length; i++) raw[i] = (byte)(i + 1);
            byte[] cableWrite = Protocol.BuildSettingsWrite(raw, new[] {800,1200,1600,2400,4000,8000}, 2, 3, PointerTransport.UsbCable);
            Check(cableWrite.Take(8).SequenceEqual(Hex("55 0f ae 0a 2f 01 01 00")), "Cable source-backed write header");
            for (int i = 8; i < 64; i++) Check(cableWrite[i] == (i == 12 ? 2 : raw[i]), "Cable stage write preserves opaque bytes");
            Check(raw[12] == 3, "Cable writer preserves original snapshot");
        }

        private static void NotificationIsolationAndConnectionDedup()
        {
            var scripted = new ScriptedHidTransport().Snapshot(true);
            using MouseDevice device = scripted.Device();
            device.ReadSnapshot();
            DeviceConnectionState connection = ((IPeripheralDriver)device).Connection;
            StageNotificationOrder notifications = ((IPeripheralDriver)device).Notifications;
            long generation = connection.Generation;
            foreach (string header in new[] {
                "aa ed 00 2e 2e 00 00 00 00", // Captured unsupported cable ED.
                "aa ed ae 00 01 01 01 01 01", // Even valid receiver offline events are ignored.
                "aa fa ae 00 0a 01 01 01 10 04",
                "aa fa a5 00 38 01 01 00 d0 64 01" })
            {
                scripted.Receive(ScriptedHidTransport.Payload(header));
                Check(device.ReadNotification(1), "Consume unsupported cable unsolicited frame");
                Check(connection.State == PointerConnectionState.PointerOnline && connection.Generation == generation &&
                    connection.Battery.Current.Percent == 100 && notifications.Revision == 0,
                    "Cable unsolicited frame must not alter authoritative telemetry");
            }

            // Captured cable cycle 4,5,6,1,2,3; full settings read ended at 3.
            byte[] dpiReport = ScriptedHidTransport.Payload("aa fa 00 cf 0a 01 01 00 10 04 03 00 6b 3e 93 8a 20 c6");
            int delivered = 0, latest = 0;
            device.StageChanged += stage => { delivered++; latest = stage; };
            foreach (int expected in new[] { 4, 5, 6, 1, 2, 3 })
            {
                dpiReport[9] = (byte)expected;
                dpiReport[3] = (byte)(0xcb + expected);
                int decoded;
                Check(Protocol.TryDecodeStageNotification(dpiReport, 0, PointerTransport.UsbCable, out decoded) && decoded == expected, "Decode captured cable stage");
                Check(!Protocol.TryDecodeStageNotification(dpiReport, 0, out decoded), "Cable frame must not decode as receiver");
                scripted.Receive((byte[])dpiReport.Clone()); device.ReadNotification(1);
                Check(latest == expected, "Deliver cable stage immediately without settings query");
            }
            Check(delivered == 6 && notifications.Revision == 6 && connection.Battery.Current.Percent == 100, "Six cable events preserve battery state");
            int ordered;
            Check(notifications.TryGetAfter(5, out ordered) && ordered == 3 && !notifications.TryGetAfter(6, out ordered), "Cable event ordering relative to snapshot");
            foreach (int index in new[] { 1, 2, 4, 5, 6, 7, 8, 9 })
            {
                byte old = dpiReport[index]; dpiReport[index] = 255;
                int ignored;
                Check(!Protocol.TryDecodeStageNotification(dpiReport, 0, PointerTransport.UsbCable, out ignored), "Reject malformed cable DPI frame");
                scripted.Receive((byte[])dpiReport.Clone()); device.ReadNotification(1);
                Check(delivered == 6, "Malformed frame cannot deliver a stage");
                dpiReport[index] = old;
            }
            connection.Observe(PointerConnectionState.PointerOffline);
            scripted.Receive(dpiReport); device.ReadNotification(1); scripted.Complete();
            Check(delivered == 6 && notifications.Revision == 6, "Cable event cannot revive offline telemetry");

            PointerMonitor monitor = new PointerMonitor();
            MethodInfo publish = typeof(PointerMonitor).GetMethod("PublishConnection", BindingFlags.Instance | BindingFlags.NonPublic);
            int published = 0;
            monitor.ConnectionChanged += reading => published++;
            ConnectionReading online = new ConnectionReading { State = PointerConnectionState.PointerOnline, Transport = PointerTransport.WirelessReceiver };
            publish.Invoke(monitor, new object[] { online });
            publish.Invoke(monitor, new object[] { online });
            Check(published == 1, "Suppress duplicate state and transport");
            online.Transport = PointerTransport.UsbCable;
            publish.Invoke(monitor, new object[] { online });
            Check(published == 2, "Same state on different transport must publish");
            online.State = PointerConnectionState.PointerOffline;
            publish.Invoke(monitor, new object[] { online });
            Check(published == 3, "Cable offline transition must publish");
            online.ModelId = DeviceConfigCatalog.If603.Id;
            publish.Invoke(monitor, new object[] { online });
            Check(published == 4, "Model identity changes must publish even when state and transport are unchanged");
            BatteryState identifiedBattery = new BatteryState();
            identifiedBattery.Observe(75, false, false, DeviceConfigCatalog.If603.Id);
            Check(identifiedBattery.Current.ModelId == DeviceConfigCatalog.If603.Id, "Battery telemetry carries stable model identity");
        }


        private static byte[] Hex(string value) { return value.Split(' ').Select(x => Convert.ToByte(x, 16)).ToArray(); }
        private static void Check(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException("Wired transport regression: " + description);
        }
        private static void Reject<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (Exception error)
            {
                if (error.GetType() == typeof(T)) return;
                throw new InvalidOperationException("Wired transport regression: expected exactly " + typeof(T).Name, error);
            }
            throw new InvalidOperationException("Wired transport regression: expected " + typeof(T).Name);
        }
    }
}
