// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using Forms = System.Windows.Forms;

namespace DeviceCompanion
{
    internal sealed class WindowsMouseObservationSource : IMouseObservationSource
    {
        private const int BufferCapacity = 4096, WmInput = 0x00FF, WmInputDeviceChange = 0x00FE;
        private const uint RidInput = 0x10000003, RidiDeviceName = 0x20000007;
        private readonly Dictionary<IntPtr, bool> devices = new();
        private readonly NativeBoundary native;
        private readonly Action<MouseObservation> emit;
        private IntPtr targetWindow;
        private IntPtr buffer;
        private bool registered, disposed, accepting;
        private string physicalId;
        private long session, packetSession;
        public event Action<MouseObservation> Observed;
        public event Action<MouseObservationStatus> StatusChanged;
        public bool IsRunning { get; private set; }

        internal WindowsMouseObservationSource() : this(new NativeBoundary()) { }
        internal WindowsMouseObservationSource(NativeBoundary native) { this.native = native; emit = Emit; }
        public bool TryStart(string selectedPhysicalId, out MouseObservationStatus failure)
        {
            Dispatcher.UIThread.VerifyAccess();
            ObjectDisposedException.ThrowIf(disposed, this);
            failure = MouseObservationStatus.MissingDevice;
            if (String.IsNullOrEmpty(selectedPhysicalId)) return false;
            if (accepting && String.Equals(physicalId, selectedPhysicalId, StringComparison.Ordinal)) { failure = MouseObservationStatus.Ready; return true; }
            if (!TryStop(out failure)) return false;
            buffer = buffer == IntPtr.Zero ? Marshal.AllocHGlobal(BufferCapacity) : buffer;
            if (!TryGetMouseRegistration(out _, out bool found)) { failure = MouseObservationStatus.UnsupportedDevice; return false; }
            if (found) { failure = MouseObservationStatus.AmbiguousDevice; return false; }
            try { if (targetWindow == IntPtr.Zero) targetWindow = native.CreateWindow(this); }
            catch (System.ComponentModel.Win32Exception) { failure = MouseObservationStatus.UnsupportedDevice; return false; }
            var registration = new RawInputDevice { UsagePage = 1, Usage = 2, Flags = 0x100 | 0x2000, Target = targetWindow };
            if (!native.Register(ref registration))
            { failure = MouseObservationStatus.UnsupportedDevice; return false; }
            registered = IsRunning = accepting = true;
            physicalId = selectedPhysicalId;
            devices.Clear();
            long started = ++session;
            native.Post(() => { if (accepting && session == started) StatusChanged?.Invoke(MouseObservationStatus.Ready); });
            failure = MouseObservationStatus.Ready;
            return true;
        }
        public bool TryStop(out MouseObservationStatus failure)
        {
            Dispatcher.UIThread.VerifyAccess();
            accepting = false; session++; devices.Clear();
            failure = MouseObservationStatus.Stopped;
            if (!registered) { ReleaseWindow(); return true; }
            if (!TryGetMouseRegistration(out var current, out bool found))
            { failure = MouseObservationStatus.CleanupFailed; return false; }
            if (!found || current.Target != targetWindow) { ReleaseWindow(); return true; }
            var removal = new RawInputDevice { UsagePage = 1, Usage = 2, Flags = 1 };
            if (!native.Register(ref removal))
            { failure = MouseObservationStatus.CleanupFailed; return false; }
            ReleaseWindow();
            return true;
        }
        private void ReleaseWindow()
        {
            registered = IsRunning = false;
            // Destroy only after unregister succeeded (or ownership was lost), so
            // queued native packets cannot be interpreted in a later session.
            if (targetWindow != IntPtr.Zero) { native.DestroyWindow(); targetWindow = IntPtr.Zero; }
        }

        public void ResetBoundary()
        {
            Dispatcher.UIThread.VerifyAccess();
            bool restart = accepting;
            string selected = physicalId;
            if (!TryStop(out var failure)) { StatusChanged?.Invoke(failure); return; }
            Observed?.Invoke(new(MouseObservationKind.Discontinuity));
            if (restart)
            {
                if (!TryStart(selected, out failure)) StatusChanged?.Invoke(failure);
            }
            else StatusChanged?.Invoke(MouseObservationStatus.Stopped);
        }
        public void Dispose()
        {
            Dispatcher.UIThread.VerifyAccess();
            if (disposed) return;
            // Failed unregister retains sink and buffer: disposal can be retried safely.
            if (!TryStop(out _)) throw new InvalidOperationException(L.Get("InputPlatform.CleanupFailed"));
            if (buffer != IntPtr.Zero) { Marshal.FreeHGlobal(buffer); buffer = IntPtr.Zero; }
            disposed = true;
        }
        private void Emit(MouseObservation observation)
        {
            if (accepting && packetSession == session) Observed?.Invoke(observation);
        }
        private sealed class RawInputWindow : Forms.NativeWindow
        {
            private readonly WindowsMouseObservationSource owner;
            internal RawInputWindow(WindowsMouseObservationSource owner)
            {
                this.owner = owner;
                CreateHandle(new Forms.CreateParams { Caption = L.Get("Views.Tester.ListenerTitle", AppIdentity.Name), Parent = new IntPtr(-3) });
            }
            protected override void WndProc(ref Forms.Message message)
            {
                try
                {
                    if (message.Msg == WmInputDeviceChange) owner.DeviceChanged();
                    else if (message.Msg == WmInput && owner.accepting) owner.ReadReport(message.LParam);
                }
                finally { base.WndProc(ref message); } // Required foreground WM_INPUT cleanup.
            }
        }
        internal void DeviceChanged()
        {
            devices.Clear(); session++;
            if (accepting) Observed?.Invoke(new(MouseObservationKind.Discontinuity));
        }

        private bool TryGetMouseRegistration(out RawInputDevice mouse, out bool found)
        {
            mouse = default; found = false;
            uint size = (uint)Marshal.SizeOf<RawInputDevice>(), count = BufferCapacity / size;
            uint written = native.Registrations(buffer, ref count, size);
            if (written == UInt32.MaxValue) return false;
            if (written > BufferCapacity / size) return false;
            for (uint i = 0; i < written; i++)
            {
                var device = Marshal.PtrToStructure<RawInputDevice>(IntPtr.Add(buffer, checked((int)(i * size))));
                if (device.UsagePage == 1 && device.Usage == 2) { mouse = device; found = true; break; }
            }
            return true;
        }
        internal void ReadReport(IntPtr rawInput)
        {
            if (!accepting) return;
            uint headerSize = (uint)(8 + 2 * IntPtr.Size), capacity = BufferCapacity;
            uint copied = native.Read(rawInput, buffer, ref capacity, headerSize);
            if (copied == UInt32.MaxValue || copied < headerSize + 24 || copied > BufferCapacity || Marshal.ReadInt32(buffer) != 0) return;
            int declaredSize = Marshal.ReadInt32(buffer, 4);
            if (declaredSize < headerSize + 24 || declaredSize > copied) return;
            IntPtr device = Marshal.ReadIntPtr(buffer, 8);
            int offset = (int)headerSize;
            ushort motionFlags = unchecked((ushort)Marshal.ReadInt16(buffer, offset));
            ushort buttonFlags = unchecked((ushort)Marshal.ReadInt16(buffer, offset + 4));
            short wheelDelta = Marshal.ReadInt16(buffer, offset + 6);
            int x = Marshal.ReadInt32(buffer, offset + 12), y = Marshal.ReadInt32(buffer, offset + 16);
            // Identity lookup reuses the native buffer; capture all fields first.
            if (!IsTarget(device)) return;
            packetSession = session;
            RawMouseDecoder.Emit(motionFlags, buttonFlags, wheelDelta, x, y, emit);
        }
        private bool IsTarget(IntPtr device)
        {
            if (device == IntPtr.Zero) return false;
            if (devices.TryGetValue(device, out bool target)) return target;
            uint chars = 0;
            if (native.DeviceName(device, IntPtr.Zero, ref chars) == UInt32.MaxValue || chars == 0 || chars > BufferCapacity / 2) return false;
            uint written = native.DeviceName(device, buffer, ref chars);
            if (written == UInt32.MaxValue || written == 0 || written > BufferCapacity / 2) return false;
            int length = (int)written;
            if (Marshal.ReadInt16(buffer, (length - 1) * 2) == 0) length--;
            string path = Marshal.PtrToStringUni(buffer, length);
            target = native.Identity(path, out var identity) &&
                !String.IsNullOrEmpty(identity.PhysicalId) && String.Equals(identity.PhysicalId, physicalId, StringComparison.Ordinal) &&
                PeripheralRegistry.Default.TryMatchInput(identity, out _, out _);
            devices[device] = target;
            return target;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct RawInputDevice { internal ushort UsagePage, Usage; internal uint Flags; internal IntPtr Target; }
        internal class NativeBoundary
        {
            private readonly WindowsHidBackend backend = new();
            private RawInputWindow window;
            internal virtual IntPtr CreateWindow(WindowsMouseObservationSource source) { window = new RawInputWindow(source); return window.Handle; }
            internal virtual void DestroyWindow() { window?.DestroyHandle(); window = null; }
            internal virtual void Post(Action callback) => Dispatcher.UIThread.Post(callback);
            internal virtual bool Register(ref RawInputDevice registration) => RegisterRawInputDevices(ref registration, 1, (uint)Marshal.SizeOf<RawInputDevice>());
            internal virtual uint Registrations(IntPtr buffer, ref uint count, uint size) => GetRegisteredRawInputDevices(buffer, ref count, size);
            internal virtual uint Read(IntPtr input, IntPtr buffer, ref uint capacity, uint headerSize) => GetRawInputData(input, RidInput, buffer, ref capacity, headerSize);
            internal virtual uint DeviceName(IntPtr device, IntPtr buffer, ref uint chars) => GetRawInputDeviceInfo(device, RidiDeviceName, buffer, ref chars);
            internal virtual bool Identity(string path, out PeripheralInputIdentity identity) => backend.TryGetInputIdentity(path, out identity);
        }

        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterRawInputDevices(ref RawInputDevice devices, uint count, uint size);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRegisteredRawInputDevices(IntPtr devices, ref uint count, uint size);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputData(IntPtr input, uint command, IntPtr data, ref uint size, uint headerSize);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);
    }
}
