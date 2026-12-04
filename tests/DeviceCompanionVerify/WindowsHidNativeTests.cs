// SPDX-License-Identifier: AGPL-3.0-only
#if DEVICE_WINDOWS
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using N = DeviceCompanion.WindowsHidReportTransport.Native;

namespace DeviceCompanion
{
    internal static class WindowsHidNativeTests
    {
        private const string Control = @"\\?\hid#vid_a8a5&pid_2255&mi_02#control";
        private const string Input = @"\\?\hid#vid_a8a5&pid_2255&mi_00#mouse";
        private const string Bluetooth = @"\\?\HID#{00001812-0000-1000-8000-00805F9B34FB}_Dev_VID&012717_PID&32B0_REV&2410_C6118A933E6B&Col01\9&3A406278&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        internal static void Run()
        {
            TestCases.Run("windows-hid.discovery.selection", Selection);
            TestCases.Run("windows-hid.discovery.locked-endpoint", LockedEndpoint);
            TestCases.Run("windows-hid.discovery.input-fields", InputFields);
            TestCases.Run("windows-hid.discovery.bluetooth-input", BluetoothInput);
            TestCases.Run("windows-hid.discovery.raw-mouse-interface", RawMouseInterface);
            TestCases.Run("windows-hid.open.revalidation", Revalidation);
            TestCases.Run("windows-hid.transfer.framing-lifetime", Framing);
            TestCases.Run("windows-hid.transfer.pending-cancellation", Cancellation);
            foreach (string failure in new[] { "class", "enum", "size-error", "size-small", "size-large", "detail", "file", "attributes", "preparsed", "caps", "field-status", "field-count", "numbered" })
            {
                string selected = failure;
                TestCases.Run("windows-hid.discovery.failure-" + selected, () => DiscoveryFailure(selected));
            }
            foreach (string mismatch in new[] { "vendor", "product", "revision", "usage", "page", "input", "output", "feature", "empty-input", "empty-output", "report-id" })
            {
                string selected = mismatch;
                TestCases.Run("windows-hid.open.reject-" + selected, () => SchemaMismatch(selected));
            }
            foreach (string failure in new[] { "reset", "read", "write", "read-completion", "write-completion", "wait", "drain", "short-read", "short-write", "oversize" })
            {
                string selected = failure;
                TestCases.Run("windows-hid.transfer.failure-" + selected, () => TransferFailure(selected));
            }
        }
        private static void Check(bool value, string message)
        { if (!value) throw new InvalidOperationException("Windows HID: " + message); }
        private static T Throws<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T error) { return error; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }
        private static HidEndpoint Endpoint(Fake native) => new(Control, native.Container.ToString("D"), HidBus.Usb,
            0xa8a5, 0x2255, 7, 2, 0xff01, 0x10, 0, 64, 64, 0);
        private static void Selection()
        {
            using var native = new Fake();
            native.Paths.InsertRange(0, new[] { "not-hid", Control.Replace("a8a5", "1234"), Control.Replace("2255", "1234"), Input });
            var backend = new WindowsHidBackend(native);
            var endpoints = backend.Enumerate();
            Check(endpoints.Count == 1 && endpoints[0] == Endpoint(native), "exact USB control metadata selected, including revision and container");
            Check(native.Opens.Count == 1 && native.Opens[0] == (Control, 0u, 3u, 0u), "unrelated paths never opened; metadata probe has no read/write access");
            Check(native.Handles.All(h => h.IsClosed) && native.Preparsed.Count == 0 && native.Destroyed == 1, "enumeration releases all metadata resources");
            native.Usb = false;
            Check(backend.Enumerate().Count == 0, "non-USB ancestor cannot become a control endpoint");
            native.IdFails = true;
            Check(backend.Enumerate().Count == 0, "unknown ancestry fails closed");
            native.IdFails = false; native.LoopParents = true;
            Check(backend.Enumerate().Count == 0 && native.ParentCalls >= 32, "cyclic ancestry is bounded");
            native.LoopParents = false; native.Usb = true;
            foreach (string property in new[] { "property", "property-type", "property-size", "property-empty" })
            {
                native.Failure = property;
                Check(backend.Enumerate().Single().PhysicalId == null, "missing/invalid container does not fabricate grouping: " + property);
            }
            native.Failure = ""; native.Vendor = 0xa8a4;
            Throws<IOException>(() => backend.Enumerate());
            Check(native.Preparsed.Count == 0 && native.Handles.All(h => h.IsClosed), "path/attribute mismatch closes probe");
        }
        private static void LockedEndpoint()
        {
            const string Second = @"\\?\hid#vid_a8a5&pid_2255&mi_02#second";
            using var native = new Fake();
            native.Paths.Clear();
            native.Paths.Add(Control);
            native.Paths.Add(Second);
            native.LockedPath = Control;
            var backend = new WindowsHidBackend(native);
            var endpoints = backend.Enumerate();
            Check(endpoints.Count == 1 && endpoints[0].NativePath == Second,
                "a collection held exclusively by another owner is skipped, not fatal");
            Check(native.Opens.Count(open => open.Item1 == Control && open.Item2 == 0) == 1, "the locked collection is attempted once");
            Check(native.Handles.All(handle => handle.IsClosed) && native.Preparsed.Count == 0 && native.Destroyed == 1,
                "locked probe closes and releases the enumeration");
            native.LockedPath = null;
            Check(backend.Enumerate().Count == 2, "released collections enumerate again");
        }
        private static void InputFields()
        {
            using var native = new Fake();
            native.Paths.Clear(); native.Paths.Add(Input); native.Mouse = true;
            native.Caps.UsagePage = 1; native.Caps.Usage = 2;
            native.Caps.InputButtonCaps = 1; native.Caps.InputValueCaps = 3;
            var backend = new WindowsHidBackend(native);
            Check(backend.TryGetInputIdentity(Input.ToUpperInvariant(), out var identity), "raw path comparison is case insensitive");
            Check(identity.PhysicalId == native.Container.ToString("D") && identity.IsMouse && identity.HasRelativeX && identity.HasRelativeY && identity.HasLeft && identity.HasRight && identity.HasMiddle, "native ranges and single usages decode exact mouse capabilities");
            native.Absolute = true;
            Check(backend.TryGetInputIdentity(Input, out identity) && !identity.HasRelativeX && !identity.HasRelativeY, "absolute axes not accepted as relative");
            native.WrongPages = true;
            Check(backend.TryGetInputIdentity(Input, out identity) && !identity.HasLeft && !identity.HasRight && !identity.HasMiddle, "non-button usage page ignored");
            native.Caps.InputButtonCaps = 0; native.Caps.InputValueCaps = 0; native.Caps.Usage = 1;
            Check(backend.TryGetInputIdentity(Input, out identity) && !identity.IsMouse && !identity.HasRelativeX && !identity.HasLeft, "empty collections do not invent axes or buttons");
            native.Vendor = 0xa8a4;
            Check(!backend.TryGetInputIdentity(Input, out _), "input path and native attributes must agree");
            native.Vendor = 0xa8a5;
            Check(!backend.TryGetInputIdentity(Control, out _), "unmatched raw path returns no identity");
            native.Paths.Add(Control);
            Check(!backend.TryGetInputIdentity(Control, out _), "control interface cannot become input");
            native.Caps.InputValueCaps = 1;
            foreach (string fault in new[] { "preparsed", "caps", "field-status", "field-count" })
            {
                native.Failure = fault;
                if (fault == "preparsed") Throws<Win32Exception>(() => backend.TryGetInputIdentity(Input, out _));
                else Throws<IOException>(() => backend.TryGetInputIdentity(Input, out _));
                Check(native.Preparsed.Count == 0 && native.Handles.All(h => h.IsClosed), "input capability failure releases resources: " + fault);
            }
        }
        private static void BluetoothInput()
        {
            using var native = new Fake();
            native.Paths.Clear(); native.Paths.Add(Bluetooth);
            native.Vendor = 0x2717; native.Product = 0x32b0;
            native.Mouse = true; native.Caps.UsagePage = 1; native.Caps.Usage = 2;
            native.Caps.InputButtonCaps = 1; native.Caps.InputValueCaps = 3;
            var backend = new WindowsHidBackend(native);
            Check(backend.Enumerate().Count == 0, "Bluetooth HID collections cannot become a control endpoint");
            Check(backend.TryGetInputIdentity(Bluetooth, out var identity) && identity.Bus == HidBus.Bluetooth &&
                identity.VendorId == 0x2717 && identity.ProductId == 0x32b0 && identity.InterfaceNumber == -1 &&
                identity.IsMouse && identity.HasRelativeX && identity.HasRelativeY &&
                identity.HasLeft && identity.HasRight && identity.HasMiddle &&
                identity.PhysicalId == native.Container.ToString("D"),
                "Bluetooth HID mouse collection resolves as input-only identity");
            var inputs = backend.EnumerateBluetoothInputs();
            Check(inputs.Count == 1 && inputs[0] == identity, "Bluetooth discovery returns the same validated mouse identity");
            native.Caps.Usage = 1;
            Check(backend.EnumerateBluetoothInputs().Count == 0, "Bluetooth discovery excludes non-mouse HID collections");
        }
        private static void RawMouseInterface()
        {
            // Real Windows API path shapes: Raw Input uses GUID_DEVINTERFACE_MOUSE,
            // SetupAPI HID enumeration uses GUID_DEVINTERFACE_HID for the same collection.
            const string stem = @"\\?\HID#VID_A8A5&PID_2255&MI_00&Col01#7&82108e8&0&0000";
            const string mouseClass = "#{378de44c-56ef-11d1-bc8c-00a0c91405dd}";
            const string hidClass = "#{4d1e55b2-f16f-11cf-88cb-001111000030}";
            using var native = new Fake();
            native.Paths.Clear(); native.Paths.Add(stem + hidClass); native.Mouse = true;
            native.Caps.UsagePage = 1; native.Caps.Usage = 2;
            native.Caps.InputButtonCaps = 1; native.Caps.InputValueCaps = 3;
            var backend = new WindowsHidBackend(native);
            Check(backend.TryGetInputIdentity(stem + mouseClass, out var identity) &&
                identity.NativePath == stem + hidClass && identity.PhysicalId == native.Container.ToString("D") &&
                identity.IsMouse && identity.HasRelativeX && identity.HasRelativeY && identity.HasLeft && identity.HasRight && identity.HasMiddle,
                "Raw mouse interface resolves the exact HID collection and validated capabilities");
            Check(!backend.TryGetInputIdentity(stem.Replace("Col01", "Col02") + mouseClass, out _) &&
                !backend.TryGetInputIdentity(stem.Replace("82108e8", "82108e9") + mouseClass, out _) &&
                !backend.TryGetInputIdentity(stem + "#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}", out _),
                "Other collections, physical instances and interface classes cannot alias the selected mouse");
            Check(native.Opens.All(open => open.Item1 == stem + hidClass && open.Item2 == 0),
                "Only the validated HID path is opened for metadata, never the mouse-class path");
        }

        private static void Revalidation()
        {
            using var native = new Fake();
            var backend = new WindowsHidBackend(native);
            HidEndpoint endpoint = backend.Enumerate().Single();
            int probes = native.Opens.Count;
            using (var transport = backend.Open(endpoint))
            {
                Check(transport.Endpoint == endpoint && !transport.RequiresContinuousSessionForWrites, "open retains selected identity and Windows reacquisition policy");
                Check(native.Opens.Count == probes + 1 && native.Opens[^1] == (Control, 0xc0000000u, 0u, 0x40000000u), "exclusive overlapped open; metadata revalidation never opens competing probe");
                object session = transport.SessionIdentity;
                using var other = backend.Open(endpoint);
                Check(!ReferenceEquals(session, other.SessionIdentity), "each successful native open has distinct session identity");
            }
            foreach (string change in new[] { "physical", "missing", "duplicate", "bus", "case", "event" })
            {
                native.Paths.Clear(); native.Paths.Add(change == "case" ? Control.ToUpperInvariant() : Control);
                native.Usb = change != "bus";
                native.Container = change == "physical" ? Guid.NewGuid() : Guid.Parse(endpoint.PhysicalId);
                native.Failure = change == "event" ? "event" : "";
                if (change == "missing") native.Paths.Clear();
                if (change == "duplicate") native.Paths.Add(Control);
                int events = native.Events;
                if (change == "case") { using var transport = backend.Open(endpoint); }
                else if (change == "event") Throws<Win32Exception>(() => backend.Open(endpoint));
                else Throws<IOException>(() => backend.Open(endpoint));
                Check(native.Handles.All(h => h.IsClosed) && native.Preparsed.Count == 0, "failed/successful open releases resources: " + change);
                if (change != "case" && change != "event") Check(native.Events == events, "identity change rejected before event creation");
            }
            native.Paths.Clear(); native.Paths.Add(Control); native.Usb = true;
            native.Container = Guid.Parse(endpoint.PhysicalId); native.Failure = "";
            foreach (var changed in new[] { endpoint with { PhysicalId = "changed" }, endpoint with { Bus = HidBus.Other },
                endpoint with { VendorId = 0xa8a4 }, endpoint with { ProductId = 1 }, endpoint with { InterfaceNumber = 0 } })
                Throws<IOException>(() => backend.RevalidateMetadata(changed));
            foreach (string failure in new[] { "file", "attributes", "preparsed" })
            {
                native.Failure = failure;
                Throws<Win32Exception>(() => backend.Open(endpoint));
                Check(native.Preparsed.Count == 0 && native.Handles.All(h => h.IsClosed), "open native failure releases partially acquired resources: " + failure);
            }
        }
        private static void DiscoveryFailure(string failure)
        {
            using var native = new Fake { Failure = failure };
            if (failure == "caps" || failure == "field-status" || failure == "field-count" || failure == "numbered")
                Throws<IOException>(() => new WindowsHidBackend(native).Enumerate());
            else Throws<Win32Exception>(() => new WindowsHidBackend(native).Enumerate());
            Check(native.Destroyed == (failure == "class" ? 0 : 1), "SetupAPI list released exactly once on " + failure);
            Check(native.Handles.All(h => h.IsClosed) && native.Preparsed.Count == 0 && native.Transfers == 0, "discovery failure cannot leak probes or issue reports");
        }
        private static void SchemaMismatch(string mismatch)
        {
            using var native = new Fake();
            HidEndpoint endpoint = Endpoint(native);
            switch (mismatch)
            {
                case "vendor": native.Vendor++; break;
                case "product": native.Product++; break;
                case "revision": native.Revision++; break;
                case "usage": native.Caps.Usage++; break;
                case "page": native.Caps.UsagePage++; break;
                case "input": native.Caps.InputBytes--; break;
                case "output": native.Caps.OutputBytes--; break;
                case "feature": native.Caps.FeatureBytes = 1; break;
                case "empty-input": native.Caps.InputValueCaps = 0; break;
                case "empty-output": native.Caps.OutputValueCaps = 0; break;
                case "report-id": endpoint = endpoint with { ReportId = 1 }; break;
            }
            Throws<IOException>(() => new WindowsHidBackend(native).Open(endpoint));
            Check(native.Events == 0 && native.Transfers == 0 && native.Preparsed.Count == 0 && native.Handles.All(h => h.IsClosed), "schema rejected before I/O with no leaked resources: " + mismatch);
        }
        private static void Framing()
        {
            using var native = new Fake();
            native.Caps.InputButtonCaps = 1; native.Caps.OutputButtonCaps = 1;
            var transport = new WindowsHidBackend(native).Open(Endpoint(native));
            try
            {
                byte[] result = new byte[64];
                Check(transport.TryReadPayload(result, 123) && result.SequenceEqual(native.Report.Skip(1)), "sync read strips exactly ID0 and copies all payload bytes");
                byte[] output = Enumerable.Range(0, 64).Select(i => (byte)(255 - i)).ToArray();
                transport.WritePayload(output, 456);
                Check(native.Written.SequenceEqual(new byte[] { 0 }.Concat(output)), "sync output prepends ID0 without changing payload");
                int count = native.Transfers;
                Throws<ArgumentException>(() => transport.WritePayload(new byte[63], 1));
                Check(native.Transfers == count, "invalid output length rejected before native operation");
                native.Report[0] = 3;
                Throws<InvalidDataException>(() => transport.TryReadPayload(result, 1));
                Check(native.Cancels == 0 && native.Completions == 0, "synchronous completion does not wait or cancel");
            }
            finally { transport.Dispose(); transport.Dispose(); }
            Check(native.Handles.All(h => h.IsClosed), "idempotent disposal closes device and event");
        }
        private static void Cancellation()
        {
            foreach (bool write in new[] { false, true })
            foreach (bool drained in new[] { false, true })
            {
                using var native = new Fake { Pending = true, WaitResult = 258, DrainSuccess = drained };
                using var transport = new WindowsHidBackend(native).Open(Endpoint(native));
                byte[] payload = Enumerable.Repeat((byte)0xcc, 64).ToArray();
                if (write) Throws<TimeoutException>(() => transport.WritePayload(payload, 37));
                else
                {
                    Check(transport.TryReadPayload(payload, 37) == drained, "idle timeout returns false only when cancellation won");
                    Check(payload.SequenceEqual(drained ? native.Report.Skip(1) : Enumerable.Repeat((byte)0xcc, 64)), "completion-winning-cancel returns real report, aborted read leaves destination unchanged");
                }
                Check(native.Trace.SequenceEqual(new[] { "reset", write ? "write" : "read", "wait", "cancel", "drain" }), "one operation, cancellation and blocking drain ordered without retry");
                Check(native.Timeout == 37 && native.Transfers == 1 && native.LifetimeChecked, "original timeout forwarded; buffers/event/device alive through drain");
            }
            using var ready = new Fake { Pending = true };
            using var success = new WindowsHidBackend(ready).Open(Endpoint(ready));
            Check(success.TryReadPayload(new byte[64], 99), "signaled pending read completes");
            success.WritePayload(new byte[64], 99);
            Check(ready.Completions == 2 && ready.Cancels == 0 && ready.Trace.Count(x => x == "complete") == 2, "signaled operations query completion without blocking or cancellation");
            using var cancelRace = new Fake { Pending = true, WaitResult = 258, DrainSuccess = true, Failure = "cancel" };
            using var raced = new WindowsHidBackend(cancelRace).Open(Endpoint(cancelRace));
            Check(raced.TryReadPayload(new byte[64], 2) && cancelRace.Completions == 1 && cancelRace.LifetimeChecked,
                "failed cancel when completion wins still drains and returns report");
        }
        private static void TransferFailure(string failure)
        {
            using var native = new Fake();
            using var transport = new WindowsHidBackend(native).Open(Endpoint(native));
            native.Failure = failure;
            bool write = failure.Contains("write", StringComparison.Ordinal);
            native.Pending = failure.Contains("completion", StringComparison.Ordinal) || failure == "wait" || failure == "drain";
            native.WaitResult = failure == "wait" ? uint.MaxValue : failure == "drain" ? 258u : 0u;
            if (failure.StartsWith("short", StringComparison.Ordinal)) native.Transferred = 64;
            if (failure == "oversize") native.Transferred = 66;
            Action transfer = () => { if (write) transport.WritePayload(new byte[64], 10); else transport.TryReadPayload(new byte[64], 10); };
            if (failure.StartsWith("short", StringComparison.Ordinal) || failure == "oversize") Throws<InvalidDataException>(transfer);
            else Check(Throws<Win32Exception>(transfer).NativeErrorCode == 5, "native failure code retained: " + failure);
            Check(native.Transfers == (failure == "reset" ? 0 : 1), "failure never retries I/O: " + failure);
            Check(native.Cancels == (failure == "wait" || failure == "drain" ? 1 : 0), "only outstanding unsignaled operation is canceled");
            if (native.Cancels != 0) Check(native.LifetimeChecked && native.Completions == 1, "error paths drain before surfacing error");
        }

        // Every handle is a non-owning SafeFileHandle over allocated test memory.
        // The fake frees that memory after production has closed its wrappers;
        // no OS device, event, SetupAPI or HID entry point is invoked.
        private sealed class Fake : WindowsHidNative, IDisposable
        {
            internal string Failure = "";
            internal string LockedPath;
            internal readonly List<string> Paths = new() { Control };
            internal Guid Container = Guid.Parse("12770853-2674-4cb1-a21d-5b74976ec670");
            internal ushort Vendor = 0xa8a5, Product = 0x2255, Revision = 7;
            internal N.Capabilities Caps = new() { UsagePage = 0xff01, Usage = 0x10, InputBytes = 65, OutputBytes = 65, InputValueCaps = 1, OutputValueCaps = 1 };
            internal bool Usb = true, IdFails, LoopParents, Mouse, Absolute, WrongPages, Pending, DrainSuccess, LifetimeChecked;
            internal uint WaitResult, Transferred = 65, Timeout;
            internal int Destroyed, Events, ParentCalls, Transfers, Cancels, Completions;
            internal readonly List<(string, uint, uint, uint)> Opens = new();
            internal readonly List<SafeFileHandle> Handles = new();
            internal readonly HashSet<IntPtr> Preparsed = new();
            internal readonly List<string> Trace = new();
            internal readonly byte[] Report = Enumerable.Range(0, 65).Select(i => (byte)i).ToArray();
            internal byte[] Written;
            private readonly List<IntPtr> allocations = new();
            private int error;
            private IntPtr pendingBuffer, pendingOverlapped;
            private SafeFileHandle device, eventHandle;
            internal override int LastError => error;
            private SafeFileHandle Handle(bool invalid)
            {
                IntPtr pointer = invalid ? new IntPtr(-1) : Marshal.AllocHGlobal(8);
                if (!invalid) allocations.Add(pointer);
                var handle = new SafeFileHandle(pointer, false); Handles.Add(handle); return handle;
            }
            internal override SafeFileHandle CreateFile(string path, uint access, uint share, uint flags)
            {
                Opens.Add((path, access, share, flags));
                if (access == 0 && String.Equals(path, LockedPath, StringComparison.OrdinalIgnoreCase)) { error = 32; return device = Handle(true); }
                error = 5; return device = Handle(Failure == "file");
            }
            internal override SafeFileHandle CreateEvent() { Events++; error = 5; return eventHandle = Handle(Failure == "event"); }
            internal override void HidD_GetHidGuid(out Guid guid) => guid = Guid.Empty;
            internal override IntPtr SetupDiGetClassDevs(ref Guid guid) { error = 5; return new IntPtr(Failure == "class" ? -1 : 17); }
            internal override bool SetupDiEnumDeviceInterfaces(IntPtr set, ref Guid guid, uint index, ref N.InterfaceData data)
            {
                if (Failure == "enum") { error = 5; return false; }
                if (index >= Paths.Count) { error = 259; return false; }
                data.Reserved = (UIntPtr)index; return true;
            }
            internal override void GetDetailSize(IntPtr set, ref N.InterfaceData data, out uint needed)
            {
                needed = Failure == "size-small" ? 5u : Failure == "size-large" ? 65537u : (uint)(8 + (Paths[(int)data.Reserved].Length + 1) * 2);
                error = Failure == "size-error" ? 5 : 122;
            }
            internal override bool GetDetail(IntPtr set, ref N.InterfaceData data, IntPtr detail, uint size, out uint required, ref N.DeviceInfo info)
            {
                required = size; error = 5;
                if (Failure == "detail") return false;
                Check(Marshal.ReadInt32(detail) == (IntPtr.Size == 8 ? 8 : 6), "native detail cbSize initialized");
                char[] path = (Paths[(int)data.Reserved] + '\0').ToCharArray();
                Marshal.Copy(path, 0, IntPtr.Add(detail, 4), path.Length); info.DevInst = 1; return true;
            }
            internal override bool GetProperty(IntPtr set, ref N.DeviceInfo device, ref N.PropertyKey key, out uint type, out Guid value, out uint required)
            {
                Check(key.Id == 2 && key.Format == Guid.Parse("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), "requests container ID property");
                type = Failure == "property-type" ? 1u : 13u; required = Failure == "property-size" ? 8u : 16u;
                value = Failure == "property-empty" ? Guid.Empty : Container; return Failure != "property";
            }
            internal override bool SetupDiDestroyDeviceInfoList(IntPtr set) { Destroyed++; return true; }
            internal override uint GetDeviceId(uint node, char[] id)
            { Array.Clear(id); (Usb && node == 2 ? "USB\\VID_A8A5&PID_2255" : "HID\\CHILD").CopyTo(0, id, 0, Usb && node == 2 ? 21 : 9); return IdFails ? 1u : 0u; }
            internal override uint GetParent(out uint parent, uint node)
            { ParentCalls++; parent = node + 1; return LoopParents || node == 1 ? 0u : 1u; }
            internal override bool HidD_GetAttributes(SafeFileHandle handle, ref N.Attributes attributes)
            {
                Check(attributes.Size == Marshal.SizeOf<N.Attributes>(), "attributes size supplied");
                attributes.VendorId = Vendor; attributes.ProductId = Product; attributes.Version = Revision; error = 5; return Failure != "attributes";
            }
            internal override bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data)
            {
                error = 5; data = IntPtr.Zero;
                if (Failure == "preparsed") return false;
                data = Marshal.AllocHGlobal(8); Preparsed.Add(data); return true;
            }
            internal override bool HidD_FreePreparsedData(IntPtr data)
            { Check(Preparsed.Remove(data), "preparsed freed once"); Marshal.FreeHGlobal(data); return true; }
            internal override int HidP_GetCaps(IntPtr data, out N.Capabilities caps) { caps = Caps; return Failure == "caps" ? 0 : 0x00110000; }
            internal override int HidP_GetButtonCaps(int type, IntPtr buffer, ref ushort count, IntPtr data) => Fields(buffer, ref count, true);
            internal override int HidP_GetValueCaps(int type, IntPtr buffer, ref ushort count, IntPtr data) => Fields(buffer, ref count, false);
            private int Fields(IntPtr buffer, ref ushort count, bool buttons)
            {
                for (int i = 0; i < count; i++)
                {
                    byte[] item = new byte[72];
                    item[2] = Failure == "numbered" ? (byte)1 : (byte)0;
                    if (Mouse)
                    {
                        item[0] = WrongPages ? (byte)12 : buttons ? (byte)9 : i == 2 ? (byte)12 : (byte)1;
                        item[12] = buttons ? (byte)1 : (byte)0;
                        item[15] = Absolute ? (byte)1 : (byte)0;
                        item[56] = buttons ? (byte)1 : (byte)(0x30 + i); item[58] = 3;
                    }
                    Marshal.Copy(item, 0, IntPtr.Add(buffer, i * 72), item.Length);
                }
                if (Failure == "field-count") count--;
                return Failure == "field-status" ? 0 : 0x00110000;
            }
            internal override bool ResetEvent(SafeFileHandle handle) { Trace.Add("reset"); error = 5; return Failure != "reset"; }
            internal override bool ReadFile(SafeFileHandle handle, IntPtr buffer, uint length, out uint transferred, IntPtr overlapped)
            { Marshal.Copy(Report, 0, buffer, 65); return Transfer(false, handle, buffer, length, out transferred, overlapped); }
            internal override bool WriteFile(SafeFileHandle handle, IntPtr buffer, uint length, out uint transferred, IntPtr overlapped)
            { Written = new byte[65]; Marshal.Copy(buffer, Written, 0, 65); return Transfer(true, handle, buffer, length, out transferred, overlapped); }
            private bool Transfer(bool write, SafeFileHandle handle, IntPtr buffer, uint length, out uint transferred, IntPtr overlapped)
            {
                Transfers++; Trace.Add(write ? "write" : "read"); transferred = Transferred;
                Check(length == 65 && !handle.IsClosed, "exact report size on open device");
                pendingBuffer = buffer; pendingOverlapped = overlapped;
                Check(Marshal.PtrToStructure<N.Overlapped>(overlapped).Event == eventHandle.DangerousGetHandle(), "OVERLAPPED references owned event");
                error = Pending ? 997 : 5;
                return !Pending && Failure != (write ? "write" : "read");
            }
            internal override uint WaitForSingleObject(SafeFileHandle handle, uint timeout)
            { Trace.Add("wait"); Timeout = timeout; error = 5; return WaitResult; }
            internal override bool CancelIoEx(SafeFileHandle handle, IntPtr overlapped)
            { Trace.Add("cancel"); Cancels++; Check(overlapped == pendingOverlapped, "cancel exact operation"); return Failure != "cancel"; }
            internal override bool GetOverlappedResult(SafeFileHandle handle, IntPtr overlapped, out uint transferred, bool wait)
            {
                Trace.Add(wait ? "drain" : "complete"); Completions++; transferred = Transferred;
                Check(!device.IsClosed && !eventHandle.IsClosed && overlapped == pendingOverlapped, "device/event/OVERLAPPED retained until completion");
                Check(Marshal.PtrToStructure<N.Overlapped>(overlapped).Event == eventHandle.DangerousGetHandle(), "OVERLAPPED not cleared during drain");
                Check(Marshal.ReadByte(pendingBuffer, 64) == (Written == null ? Report[64] : Written[64]), "native buffer contents retained through completion");
                LifetimeChecked = true;
                bool success = wait ? DrainSuccess : !Failure.Contains("completion", StringComparison.Ordinal);
                error = wait && Failure != "drain" ? 995 : 5;
                return success;
            }
            public void Dispose()
            {
                foreach (var handle in Handles) handle.Dispose();
                foreach (IntPtr pointer in allocations) Marshal.FreeHGlobal(pointer);
                foreach (IntPtr pointer in Preparsed) Marshal.FreeHGlobal(pointer);
            }
        }
    }
}
#endif
