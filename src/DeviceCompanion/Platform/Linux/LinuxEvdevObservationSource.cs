// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace DeviceCompanion
{
    internal sealed class LinuxEvdevObservationSource : IMouseObservationSource
    {
        private readonly byte[] readBuffer = new byte[EvdevDecoder.RecordBytes * 256];
        private readonly byte[] keyState = new byte[96];
        private readonly Action<MouseObservation> emit;
        private readonly NativeBoundary native;
        private readonly Action synchronize;
        private DispatcherTimer timer;
        private EvdevHandle handle;
        private EvdevDecoder decoder;
        private long session, tickSession;
        private bool disposed, initialBaseline;
        private string selectedPhysicalId;
        public event Action<MouseObservation> Observed;
        public event Action<MouseObservationStatus> StatusChanged;
        public bool IsRunning { get; private set; }
        internal LinuxEvdevObservationSource() : this(new NativeBoundary()) { }
        internal LinuxEvdevObservationSource(NativeBoundary native)
        { this.native = native; emit = Emit; synchronize = Synchronize; }

        public bool TryStart(string physicalId, out MouseObservationStatus failure)
        {
            Dispatcher.UIThread.VerifyAccess();
            ObjectDisposedException.ThrowIf(disposed, this);
            if (IsRunning)
            {
                if (String.Equals(selectedPhysicalId, physicalId, StringComparison.Ordinal)) { failure = MouseObservationStatus.Ready; return true; }
                TryStop(out _);
            }
            failure = native.Availability(physicalId);
            if (failure != MouseObservationStatus.Ready) return false;
            PeripheralInputIdentity selected = null;
            try
            {
                foreach (string path in native.Enumerate())
                {
                    if (!native.Identity(path, out var candidate) || !EvdevSelection.Matches(candidate, physicalId)) continue;
                    if (selected != null) { failure = MouseObservationStatus.AmbiguousDevice; return false; }
                    selected = candidate;
                }
                if (selected == null) { failure = MouseObservationStatus.MissingDevice; return false; }
                var opened = native.Open(selected.NativePath, out int error);
                if (opened == null) { failure = ErrorStatus(error); return false; }
                try
                {
                    string sysPath = native.DeviceSysPath(opened);
                    if (!native.Identity(sysPath, out var actual) || !EvdevSelection.SameOpenedDevice(selected, actual) ||
                        !native.Capabilities(opened, actual, out bool highVertical, out bool highHorizontal))
                    { failure = MouseObservationStatus.UnsupportedDevice; return false; }
                    handle = opened; opened = null;
                    decoder = new EvdevDecoder(highVertical, highHorizontal, emit, synchronize);
                    selectedPhysicalId = physicalId;
                    initialBaseline = true; IsRunning = true; session++;
                    timer ??= CreateTimer();
                    timer.Start();
                    failure = MouseObservationStatus.Ready;
                    return true;
                }
                finally { opened?.Dispose(); }
            }
            catch (UnauthorizedAccessException) { failure = MouseObservationStatus.PermissionDenied; return false; }
            catch (IOException) { failure = MouseObservationStatus.MissingDevice; return false; }
        }
        private DispatcherTimer CreateTimer()
        {
            var value = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            value.Tick += Tick;
            return value;
        }
        public bool TryStop(out MouseObservationStatus failure)
        {
            Dispatcher.UIThread.VerifyAccess();
            session++; IsRunning = false; initialBaseline = false;
            timer?.Stop(); decoder?.Reset(); decoder = null;
            handle?.Dispose(); handle = null;
            failure = MouseObservationStatus.Stopped;
            return true;
        }
        public void ResetBoundary()
        {
            Dispatcher.UIThread.VerifyAccess();
            if (!IsRunning) { session++; return; }
            string physicalId = selectedPhysicalId;
            // A new evdev open has a fresh kernel queue. Revalidate the fd identity,
            // not merely the eventN pathname, and never replay pre-reset frames.
            TryStop(out _);
            Observed?.Invoke(new(MouseObservationKind.Discontinuity));
            if (!TryStart(physicalId, out var failure)) StatusChanged?.Invoke(failure);
        }
        public void Dispose()
        {
            if (disposed) return;
            TryStop(out _);
            if (timer != null) timer.Tick -= Tick;
            disposed = true;
        }
        private void Emit(MouseObservation value)
        {
            if (IsRunning && tickSession == session) Observed?.Invoke(value);
        }
        private void Tick(object sender, EventArgs args) => ReadAvailable();
        internal void ReadAvailable()
        {
            if (!IsRunning) return;
            tickSession = session;
            if (initialBaseline)
            {
                initialBaseline = false;
                Synchronize();
                if (IsRunning && tickSession == session) StatusChanged?.Invoke(MouseObservationStatus.Ready);
            }
            int remainingBytes = readBuffer.Length;
            int interrupted = 0;
            while (IsRunning && tickSession == session && remainingBytes > 0)
            {
                nint bytes = native.Read(handle, readBuffer, remainingBytes, out int error);
                if (bytes < 0)
                {
                    if (error == 4 && ++interrupted <= 16) continue; // EINTR, bounded UI work.
                    if (error == 11 || error == 4) return; // EAGAIN or interrupt storm.
                    Disconnect(ErrorStatus(error)); return;
                }
                if (bytes == 0) { Disconnect(MouseObservationStatus.MissingDevice); return; }
                int count = checked((int)bytes);
                remainingBytes -= count;
                decoder.Feed(readBuffer.AsSpan(0, count));
            }
        }
        private void Synchronize()
        {
            if (!IsRunning || tickSession != session) return;
            Array.Clear(keyState);
            if (!native.Keys(handle, keyState))
            { Disconnect(MouseObservationStatus.LostSynchronization); return; }
            for (int i = 0; i < 5 && IsRunning && tickSession == session; i++)
                Emit(new(MouseObservationKind.ButtonBaseline, i, EvdevNative.Bit(keyState, 0x110 + i) ? 1 : 0));
        }
        private void Disconnect(MouseObservationStatus status)
        {
            if (!IsRunning) return;
            Emit(new(MouseObservationKind.Discontinuity));
            TryStop(out _);
            StatusChanged?.Invoke(status);
        }
        private static MouseObservationStatus ErrorStatus(int error) => error == 13 || error == 1
            ? MouseObservationStatus.PermissionDenied : error == 16 ? MouseObservationStatus.AmbiguousDevice : MouseObservationStatus.MissingDevice;

        // Only system calls and discovery cross this boundary. Session, fd ownership,
        // revalidation, decoding, and callback ordering remain in the real source.
        internal class NativeBoundary
        {
            internal virtual MouseObservationStatus Availability(string physicalId) => GetAvailability(physicalId);
            internal virtual System.Collections.Generic.IEnumerable<string> Enumerate() => Directory.EnumerateDirectories("/sys/class/input", "event*");
            internal virtual bool Identity(string path, out PeripheralInputIdentity identity) => TryReadSysIdentity(path, out identity);
            internal virtual EvdevHandle Open(string path, out int error)
            {
                int fd = EvdevNative.Open(path, EvdevNative.NonBlockingRead);
                error = fd < 0 ? Marshal.GetLastPInvokeError() : 0;
                return fd < 0 ? null : new EvdevHandle(fd);
            }
            internal virtual string DeviceSysPath(EvdevHandle handle) => EvdevNative.DeviceSysPath(handle);
            internal virtual bool Capabilities(EvdevHandle handle, PeripheralInputIdentity identity, out bool vertical, out bool horizontal) => ReadCapabilities(handle, identity, out vertical, out horizontal);
            internal virtual nint Read(EvdevHandle handle, byte[] buffer, int count, out int error)
            {
                nint result = EvdevNative.Read(handle, buffer, (nuint)count);
                error = result < 0 ? Marshal.GetLastPInvokeError() : 0;
                return result;
            }
            internal virtual bool Keys(EvdevHandle handle, byte[] keys) => EvdevNative.Ioctl(handle, EvdevNative.ReadRequest(0x18, keys.Length), keys) >= 0;
        }

        private static MouseObservationStatus GetAvailability(string physicalId)
        {
            if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return MouseObservationStatus.UnsupportedDevice;
            bool handler = false, nodes = false, disabled = false;
            try
            {
                foreach (string line in File.ReadLines("/proc/bus/input/handlers"))
                    if (line.Contains("Name=evdev", StringComparison.Ordinal)) { handler = true; break; }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            try
            {
                if (Directory.Exists("/dev/input"))
                    foreach (string unused in Directory.EnumerateFiles("/dev/input", "event*")) { nodes = true; break; }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (!handler)
            {
                try
                {
                    if (File.Exists("/proc/config.gz"))
                    {
                        using var file = File.OpenRead("/proc/config.gz");
                        using var gzip = new GZipStream(file, CompressionMode.Decompress);
                        using var reader = new StreamReader(gzip);
                        disabled = ConfigDisablesEvdev(reader);
                    }
                    else
                    {
                        string release = File.ReadAllText("/proc/sys/kernel/osrelease").Trim();
                        if (release.Length > 0 && release.IndexOfAny(new[] { '/', '\\' }) < 0)
                        {
                            using var reader = File.OpenText("/boot/config-" + release);
                            disabled = ConfigDisablesEvdev(reader);
                        }
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return EvdevSelection.Availability(handler, nodes, disabled, physicalId);
        }
        private static bool ConfigDisablesEvdev(TextReader reader)
        {
            string line;
            while ((line = reader.ReadLine()) != null)
                if (line.Trim() == "# CONFIG_INPUT_EVDEV is not set" || line.Trim() == "CONFIG_INPUT_EVDEV=n") return true;
            return false;
        }
        private static bool TryReadSysIdentity(string sysPath, out PeripheralInputIdentity identity)
        {
            identity = null;
            if (!LinuxDeviceDiscovery.TryGetUsbIdentity(sysPath, out string physical, out ushort vendor,
                out ushort product, out _, out int usbInterface)) return false;
            // Ignore unrelated USB nodes before permissions or capability access.
            if ((vendor != 0xA8A4 && vendor != 0xA8A5) || product != 0x2255 || usbInterface != 0) return false;
            string device = Path.Combine(sysPath, "device");
            string eventName = Path.GetFileName(Directory.ResolveLinkTarget(sysPath, true)?.FullName ?? sysPath);
            if (!eventName.StartsWith("event", StringComparison.Ordinal)) return false;
            string rel = File.ReadAllText(Path.Combine(device, "capabilities/rel"));
            string keys = File.ReadAllText(Path.Combine(device, "capabilities/key"));
            string props = File.ReadAllText(Path.Combine(device, "properties"));
            // The evdev mouse signature does not require CONFIG_INPUT_MOUSEDEV's
            // optional mouseN handler. Reject direct/keyboard composites instead.
            bool mouse = !SysBit(props, 1) && SysBit(rel, 0) && SysBit(rel, 1) &&
                SysBit(keys, 0x110) && SysBit(keys, 0x111) && SysBit(keys, 0x112) &&
                !SysBit(keys, 30) && !SysBit(keys, 28);
            identity = new PeripheralInputIdentity("/dev/input/" + eventName, physical, HidBus.Usb, vendor, product,
                usbInterface, mouse, SysBit(rel, 0), SysBit(rel, 1), SysBit(keys, 0x110), SysBit(keys, 0x111), SysBit(keys, 0x112));
            return true;
        }
        private static bool SysBit(string text, int bit)
        {
            string[] words = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            int index = words.Length - 1 - bit / 64;
            return index >= 0 && UInt64.TryParse(words[index], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong value) &&
                (value & (1UL << (bit % 64))) != 0;
        }
        private static bool ReadCapabilities(EvdevHandle fd, PeripheralInputIdentity sys, out bool highVertical, out bool highHorizontal)
        {
            highVertical = highHorizontal = false;
            byte[] id = new byte[8], types = new byte[8], rel = new byte[8], key = new byte[96];
            if (EvdevNative.Ioctl(fd, EvdevNative.ReadRequest(0x02, id.Length), id) < 0 ||
                EvdevNative.Ioctl(fd, EvdevNative.ReadRequest(0x20, types.Length), types) < 0 ||
                EvdevNative.Ioctl(fd, EvdevNative.ReadRequest(0x22, rel.Length), rel) < 0 ||
                EvdevNative.Ioctl(fd, EvdevNative.ReadRequest(0x21, key.Length), key) < 0) return false;
            if (BinaryPrimitives.ReadUInt16LittleEndian(id) != 3 ||
                BinaryPrimitives.ReadUInt16LittleEndian(id.AsSpan(2)) != sys.VendorId ||
                BinaryPrimitives.ReadUInt16LittleEndian(id.AsSpan(4)) != sys.ProductId ||
                !EvdevNative.Bit(types, 1) || !EvdevNative.Bit(types, 2) || !EvdevNative.Bit(rel, 0) || !EvdevNative.Bit(rel, 1) ||
                !EvdevNative.Bit(key, 0x110) || !EvdevNative.Bit(key, 0x111) || !EvdevNative.Bit(key, 0x112)) return false;
            // Keyboard-capable composite nodes are not the device-specific mouse endpoint.
            if (EvdevNative.Bit(key, 30) || EvdevNative.Bit(key, 28)) return false;
            highVertical = EvdevNative.Bit(rel, 11); highHorizontal = EvdevNative.Bit(rel, 12);
            return true;
        }
    }
}
