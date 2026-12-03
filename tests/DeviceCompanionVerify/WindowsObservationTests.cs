// SPDX-License-Identifier: AGPL-3.0-only
#if DEVICE_WINDOWS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace DeviceCompanion
{
    internal static class WindowsObservationTests
    {
        internal static void Run()
        {
            TestCases.Run("raw-input.source.registration-conflict", Conflict);
            TestCases.Run("raw-input.source.cleanup-retention", Cleanup);
            TestCases.Run("raw-input.source.identity-cache-session", CacheAndSession);
        }
        private static void Check(bool value, string message)
        { if (!value) throw new InvalidOperationException("Windows observation: " + message); }
        private static void Conflict()
        {
            var native = new Native { Current = new IntPtr(99) };
            using var source = new WindowsMouseObservationSource(native);
            Check(!source.TryStart("A", out var failure) && failure == MouseObservationStatus.AmbiguousDevice, "existing process registration prevents takeover");
            Check(native.RegisterCalls == 0 && native.Created == 0 && native.Current == new IntPtr(99), "conflict neither creates sink nor changes registration");
            native.QueryFails = true;
            Check(!source.TryStart("A", out failure) && failure == MouseObservationStatus.UnsupportedDevice, "unknown ownership fails closed");
        }
        private static void Cleanup()
        {
            var native = new Native();
            using var source = new WindowsMouseObservationSource(native);
            var statuses = new List<MouseObservationStatus>(); source.StatusChanged += statuses.Add;
            int observations = 0; source.Observed += _ => observations++;
            Check(source.TryStart("A", out _), "register success");
            Check(statuses.Count == 0 && native.Flags == (0x100 | 0x2000), "status deferred and NOLEGACY never requested");
            native.FailRemove = true;
            Check(!source.TryStop(out var failure) && failure == MouseObservationStatus.CleanupFailed && source.IsRunning, "failed unregister retains ownership");
            source.ReadReport(IntPtr.Zero); native.Drain();
            Check(observations == 0 && statuses.Count == 0 && native.Reads == 0, "failed-stop session rejects packets and old queued ready callback");
            try { source.Dispose(); throw new InvalidOperationException("expected dispose rejection"); }
            catch (InvalidOperationException error) when (error.Message == L.Get("InputPlatform.CleanupFailed")) { }
            Check(native.Destroyed == 0 && native.Current != IntPtr.Zero, "failed disposal retains native sink and registration");
            native.FailRemove = false; source.Dispose();
            Check(native.Destroyed == 1 && native.Current == IntPtr.Zero && !source.IsRunning, "cleanup retry releases owned registration before destroying sink");
            source.Dispose(); Check(native.Destroyed == 1, "disposal idempotent after success");
        }
        private static void CacheAndSession()
        {
            var native = new Native();
            using var source = new WindowsMouseObservationSource(native);
            var state = new InputTestState();
            source.Observed += observation => state.Apply(observation, 0);
            Check(source.TryStart("A", out _), "start cache case");
            source.ReadReport(IntPtr.Zero); source.ReadReport(IntPtr.Zero);
            Check(native.IdentityCalls == 1 && state.X == 20 && state.Y == -10 && state.Reports == 2, "identity cached while packet fields survive shared-buffer name lookup");
            native.Physical = "B"; source.DeviceChanged(); source.ReadReport(IntPtr.Zero);
            Check(native.IdentityCalls == 2 && state.Reports == 2 && !state.Known[0], "device change invalidates cache and held knowledge, rejecting reused handle");
            native.Physical = "A"; source.DeviceChanged();
            source.ResetBoundary(); native.Drain();
            Check(native.Created == 2 && native.Destroyed == 1, "reset replaces native sink to discard queued old WM_INPUT");
            Action<MouseObservation> resetDuringPacket = observation => { if (observation.Kind == MouseObservationKind.Report) source.ResetBoundary(); };
            source.Observed += resetDuringPacket;
            source.ReadReport(IntPtr.Zero);
            Check(state.X == 20 && state.Downs[0] == 2, "reset from report callback suppresses remaining old packet");
            source.Observed -= resetDuringPacket;
            source.ReadReport(IntPtr.Zero);
            Check(state.X == 30 && state.Downs[0] == 3, "new session still delivers packets");
            native.Current = new IntPtr(999); int calls = native.RegisterCalls;
            Check(source.TryStop(out _) && !source.IsRunning && native.RegisterCalls == calls && native.Current == new IntPtr(999), "stop never removes a replacement registration owned elsewhere");
        }
        private sealed class Native : WindowsMouseObservationSource.NativeBoundary
        {
            internal IntPtr Current;
            internal bool QueryFails, FailRemove;
            internal int Created, Destroyed, RegisterCalls, IdentityCalls, Reads;
            internal uint Flags;
            internal string Physical = "A";
            private readonly Queue<Action> callbacks = new();
            internal override IntPtr CreateWindow(WindowsMouseObservationSource source) => new IntPtr(++Created);
            internal override void DestroyWindow() { Destroyed++; }
            internal override void Post(Action callback) => callbacks.Enqueue(callback);
            internal void Drain() { while (callbacks.Count != 0) callbacks.Dequeue()(); }
            internal override bool Register(ref WindowsMouseObservationSource.RawInputDevice registration)
            {
                RegisterCalls++;
                if (registration.Flags == 1) { if (FailRemove) return false; Current = IntPtr.Zero; }
                else { Current = registration.Target; Flags = registration.Flags; }
                return true;
            }
            internal override uint Registrations(IntPtr buffer, ref uint count, uint size)
            {
                if (QueryFails) return UInt32.MaxValue;
                if (Current == IntPtr.Zero) return 0;
                Marshal.StructureToPtr(new WindowsMouseObservationSource.RawInputDevice { UsagePage = 1, Usage = 2, Target = Current }, buffer, false);
                return 1;
            }
            internal override uint Read(IntPtr input, IntPtr buffer, ref uint capacity, uint headerSize)
            {
                Reads++;
                byte[] zero = new byte[checked((int)headerSize + 24)]; Marshal.Copy(zero, 0, buffer, zero.Length);
                Marshal.WriteInt32(buffer, 4, zero.Length); Marshal.WriteIntPtr(buffer, 8, new IntPtr(45));
                int offset = (int)headerSize;
                Marshal.WriteInt16(buffer, offset + 4, 1); Marshal.WriteInt32(buffer, offset + 12, 10); Marshal.WriteInt32(buffer, offset + 16, -5);
                return (uint)zero.Length;
            }
            internal override uint DeviceName(IntPtr device, IntPtr buffer, ref uint chars)
            {
                const string path = "scripted-mouse\0";
                chars = (uint)path.Length;
                if (buffer != IntPtr.Zero) Marshal.Copy(path.ToCharArray(), 0, buffer, path.Length);
                return chars;
            }
            internal override bool Identity(string path, out PeripheralInputIdentity identity)
            {
                IdentityCalls++;
                Check(path == "scripted-mouse", "native path parsed exactly");
                identity = new(path, Physical, HidBus.Usb, 0xA8A5, 0x2255, 0, true, true, true, true, true, true); return true;
            }
        }
    }
}
#endif
