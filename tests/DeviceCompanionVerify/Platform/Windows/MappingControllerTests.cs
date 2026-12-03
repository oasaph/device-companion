// SPDX-License-Identifier: AGPL-3.0-only
#if DEVICE_WINDOWS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DeviceCompanion
{
    public static class MappingControllerTests
    {
        public static void Run()
        {
            ObservationLifecycleTests.EnsureHeadless();
            TestCases.Run("mapping.configure-install-remove-errors", ConfigureLifecycle);
            TestCases.Run("mapping.callback-routing-injected-bypass", CallbackRouting);
            TestCases.Run("mapping.actions-exact-key-sequences", ActionSequences);
            TestCases.Run("mapping.modifier-conflicts-preserve-user-keys", ModifierSafety);
            TestCases.Run("mapping.partial-injection-cleanup", PartialInjection);
            TestCases.Run("mapping.wheel-transform-and-layer", WheelRouting);
            TestCases.Run("mapping.side-tap-replay-cleanup", SideReplay);
            TestCases.Run("mapping.focus-cache-profile-notifications", ForegroundProfiles);
            TestCases.Run("mapping.shutdown-held-release-ownership", ShutdownDrain);
            TestCases.Run("mapping.thread-and-disposal-contract", ThreadAndDisposal);
        }

        private static void Check(bool value, string message)
        { if (!value) throw new InvalidOperationException("Mapping controller: " + message); }
        private static T Throws<T>(Action body) where T : Exception
        {
            try { body(); }
            catch (T error) { return error; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }
        private static CompanionSettings Settings(AppProfile profile = null, bool enabled = true) =>
            new CompanionSettings { Enabled = enabled, Profiles = new List<AppProfile> { profile ?? new AppProfile() } };
        private static void Tick(InputController controller) => typeof(InputController)
            .GetMethod("ForegroundTick", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(controller, new object[] { null, EventArgs.Empty });
        private static void Keys(InputController.Input[] inputs, params (ushort Key, uint Flags)[] expected)
        {
            Check(inputs.Length == expected.Length, "exact input sequence length");
            for (int i = 0; i < expected.Length; i++)
                Check(inputs[i].Type == 1 && inputs[i].Data.Keyboard.VirtualKey == expected[i].Key &&
                    inputs[i].Data.Keyboard.Flags == expected[i].Flags && inputs[i].Data.Keyboard.ScanCode == 0 &&
                    inputs[i].Data.Keyboard.Time == 0 && inputs[i].Data.Keyboard.ExtraInfo == UIntPtr.Zero,
                    "keyboard record " + i + " has expected key, flags and zero metadata");
        }
        private static void Mouse(InputController.Input[] inputs, int index, uint data, uint flags)
        {
            var input = inputs[index];
            Check(input.Type == 0 && input.Data.Mouse.MouseData == data && input.Data.Mouse.Flags == flags &&
                input.Data.Mouse.X == 0 && input.Data.Mouse.Y == 0 && input.Data.Mouse.Time == 0 &&
                input.Data.Mouse.ExtraInfo == UIntPtr.Zero, "mouse injection preserves delta/button and flags without key events");
        }

        private static void ConfigureLifecycle()
        {
            var native = new FakeNative();
            using var controller = new InputController(native);
            Check(!controller.IsEnabled && controller.ActiveProfile == "*" && controller.LastError == null,
                "construction has no native hook or process side effects");
            Check(native.Installs == 0 && native.Opens == 0, "constructor does not acquire hook or inspect focus");
            Throws<ArgumentNullException>(() => controller.Configure(null));
            var invalid = Settings(); invalid.Profiles.Clear();
            Throws<InvalidDataException>(() => controller.Configure(invalid));
            Check(native.Installs == 0, "invalid settings fail before installing");
            controller.Configure(Settings(enabled: false));
            Check(native.Installs == 0 && native.Removes == 0, "disabled settings do not acquire anything");
            foreach (int error in new[] { 0, 5 })
            {
                native.FailInstall = true; native.Error = error;
                controller.Configure(Settings());
                Check(!controller.IsEnabled && controller.LastError != null && native.Opens == 0,
                    "installation error fails closed without foreground work");
                Check(controller.LastError == NativeError(L.Get("Core.HookInstall"), error), "native install error is reported");
            }
            native.FailInstall = false;
            controller.Configure(Settings());
            Check(controller.IsEnabled && controller.LastError == null && native.Installs == 3 && native.Opens == 1,
                "explicit reconfigure recovers from install failure");
            controller.Configure(Settings());
            Check(native.Installs == 3 && native.Opens == 2, "reconfigure reuses hook but forces current focus");
            native.FailRemove = true;
            controller.Configure(Settings(enabled: false));
            Check(!controller.IsEnabled && native.Removes == 1 && controller.LastError == NativeError(L.Get("Core.HookRemove"), 5),
                "failed removal reports error and disables mapping");
            Throws<InvalidOperationException>(() => controller.Dispose());
            Check(native.Removes == 2 && !controller.IsEnabled, "failed disposal retains hook for retry");
            native.FailRemove = false;
            Check(controller.BeginShutdown() && native.Removes == 3, "shutdown retries owned hook removal");
        }
        private static string NativeError(string operation, int error) => error == 0 ? L.Get("Core.NativeNoCode", operation) :
            L.Get("Core.NativeError", operation, new System.ComponentModel.Win32Exception(error).Message, error);

        private static void CallbackRouting()
        {
            var native = new FakeNative();
            using var controller = new InputController(native);
            controller.Configure(Settings(new AppProfile { Middle = MouseAction.Copy }));
            Check(native.Callback(-1, new IntPtr(0x0207), IntPtr.Zero) == FakeNative.NextResult,
                "negative hook code forwards without dereferencing packet");
            Check(native.Callback(0, new IntPtr(0x0200), IntPtr.Zero) == FakeNative.NextResult,
                "movement hot path forwards without dereferencing packet");
            foreach (uint flags in new uint[] { 1, 2, 3 })
                Check(native.Emit(0x0207, flags: flags) == FakeNative.NextResult && !controller.HasPendingRelease,
                    "injected and lower-integrity injected events cannot acquire press ownership");
            Check(native.Emit(0x7777) == FakeNative.NextResult && native.Emit(0x020B, 3u << 16) == FakeNative.NextResult,
                "unknown messages and unsupported X buttons pass through");
            foreach (var pair in new[] { (0x0201, 0x0202), (0x0204, 0x0205), (0x020B, 0x020C) })
            {
                uint data = pair.Item1 == 0x020B ? 2u << 16 : 0;
                Check(native.Emit(pair.Item1, data) == FakeNative.NextResult && native.Emit(pair.Item2, data) == FakeNative.NextResult,
                    "unmapped physical button edges retain downstream delivery");
            }
            native.ReenterInjected = true;
            Check(native.Emit(0x0207) == new IntPtr(1) && controller.HasPendingRelease && native.Sends.Count == 1,
                "mapped down injects exactly once even when its injected callback is delivered synchronously");
            Check(native.Emit(0x0207) == new IntPtr(1) && native.Sends.Count == 1, "repeat down is consumed without repeated action");
            Check(native.Emit(0x0208) == new IntPtr(1) && !controller.HasPendingRelease,
                "mapped release is consumed without injection");
            Check(native.Opens == 1, "callbacks never query foreground processes");
        }

        private static void ActionSequences()
        {
            var actions = new (MouseAction Action, ushort Key, int Modifiers, bool Extended)[]
            {
                (MouseAction.Back, 0xA6, 0, true), (MouseAction.Forward, 0xA7, 0, true),
                (MouseAction.Copy, 0x43, 2, false), (MouseAction.Paste, 0x56, 2, false),
                (MouseAction.Undo, 0x5A, 2, false), (MouseAction.Redo, 0x59, 2, false),
                (MouseAction.NextTab, 0x09, 2, false), (MouseAction.PreviousTab, 0x09, 3, false),
                (MouseAction.CloseTab, 0x57, 2, false), (MouseAction.VolumeUp, 0xAF, 0, true),
                (MouseAction.VolumeDown, 0xAE, 0, true), (MouseAction.Mute, 0xAD, 0, true),
                (MouseAction.PlayPause, 0xB3, 0, true), (MouseAction.ZoomIn, 0xBB, 2, false),
                (MouseAction.ZoomOut, 0xBD, 2, false), (MouseAction.DesktopLeft, 0x25, 10, true),
                (MouseAction.DesktopRight, 0x27, 10, true)
            };
            var native = new FakeNative();
            using var controller = new InputController(native);
            foreach (var action in actions)
            {
                controller.Configure(Settings(new AppProfile { Middle = action.Action }));
                native.Sends.Clear();
                Check(native.Emit(0x0207) == new IntPtr(1), action.Action + " consumes successful down");
                var expected = new List<(ushort, uint)>();
                if ((action.Modifiers & 2) != 0) expected.Add((0x11, 0));
                if ((action.Modifiers & 1) != 0) expected.Add((0x10, 0));
                if ((action.Modifiers & 8) != 0) expected.Add((0x5B, 1));
                expected.Add((action.Key, action.Extended ? 1u : 0u));
                expected.Add((action.Key, action.Extended ? 3u : 2u));
                if ((action.Modifiers & 8) != 0) expected.Add((0x5B, 3));
                if ((action.Modifiers & 1) != 0) expected.Add((0x10, 2));
                if ((action.Modifiers & 2) != 0) expected.Add((0x11, 2));
                Check(native.Sends.Count == 1, action.Action + " uses a single serial injection");
                Keys(native.Sends[0], expected.ToArray());
                Check(native.Emit(0x0208) == new IntPtr(1), action.Action + " owns its physical release");
            }
        }

        private static void ModifierSafety()
        {
            var native = new FakeNative();
            using var controller = new InputController(native);
            controller.Configure(Settings(new AppProfile { Middle = MouseAction.Copy }));
            foreach (int key in new[] { 0x10, 0x12, 0x5B, 0x5C, 0x43 })
            {
                native.Held.Add(key);
                Check(native.Emit(0x0207) == FakeNative.NextResult && native.Sends.Count == 0 &&
                    controller.LastError == L.Get("Core.ConflictingKey") && !controller.HasPendingRelease,
                    "conflicting modifier or already-held action key passes through without synthetic releases");
                Check(native.Emit(0x0208) == FakeNative.NextResult, "failed action does not suppress physical up");
                native.Held.Clear();
            }
            native.Held.Add(0x11);
            Check(native.Emit(0x0207) == new IntPtr(1), "already-held required Ctrl is reused");
            Keys(native.Sends[^1], (0x43, 0), (0x43, 2)); native.Emit(0x0208);
            controller.Configure(Settings(new AppProfile { Middle = MouseAction.PreviousTab }));
            native.Held.Add(0x10);
            native.Emit(0x0207); Keys(native.Sends[^1], (0x09, 0), (0x09, 2)); native.Emit(0x0208);
            native.Held.Remove(0x10); native.Held.Add(0x5C);
            controller.Configure(Settings(new AppProfile { Middle = MouseAction.DesktopRight }));
            native.Emit(0x0207); Keys(native.Sends[^1], (0x27, 1), (0x27, 3)); native.Emit(0x0208);
        }

        private static void PartialInjection()
        {
            // Explicit expected cleanup for each serial prefix of Ctrl, Shift, Tab down/up, Shift up, Ctrl up.
            var cleanup = new (ushort, uint)[][]
            {
                Array.Empty<(ushort, uint)>(), new (ushort, uint)[] { (0x11, 2) },
                new (ushort, uint)[] { (0x10, 2), (0x11, 2) },
                new (ushort, uint)[] { (0x09, 2), (0x10, 2), (0x11, 2) },
                new (ushort, uint)[] { (0x10, 2), (0x11, 2) }, new (ushort, uint)[] { (0x11, 2) }
            };
            for (uint inserted = 0; inserted < 6; inserted++)
            {
                var native = new FakeNative();
                using var controller = new InputController(native);
                controller.Configure(Settings(new AppProfile { Middle = MouseAction.PreviousTab }));
                native.Results.Enqueue(inserted);
                Check(native.Emit(0x0207) == (inserted > 2 ? new IntPtr(1) : FakeNative.NextResult),
                    "only an inserted action key permits suppressing physical down");
                Check(native.Sends.Count == (inserted == 0 ? 1 : 2), "cleanup only follows inserted key downs");
                if (inserted != 0) Keys(native.Sends[1], cleanup[inserted]);
                Check(controller.LastError == NativeError(L.Get("Core.PartialInput", inserted, 6), 5), "original injection error retained");
                Check(native.Emit(0x0208) == (inserted > 2 ? new IntPtr(1) : FakeNative.NextResult),
                    "physical release ownership matches whether action was inserted");
            }
            var failed = new FakeNative();
            using var failedController = new InputController(failed);
            failedController.Configure(Settings(new AppProfile { Middle = MouseAction.DesktopLeft }));
            failed.Results.Enqueue(3); failed.Results.Enqueue(0);
            Check(failed.Emit(0x0207) == new IntPtr(1), "partial inserted action still owns physical edge when cleanup fails");
            Keys(failed.Sends[1], (0x25, 3), (0x5B, 3), (0x11, 2));
            Check(failedController.LastError == L.Get("Core.KeyReleaseFailed", NativeError(L.Get("Core.PartialInput", 3u, 6), 5)),
                "failed cleanup escalates original injection diagnostic");
            failed.Emit(0x0208);
            failed.Held.Add(0x11); failed.Sends.Clear();
            failedController.Configure(Settings(new AppProfile { Middle = MouseAction.Copy }));
            failed.Results.Enqueue(1);
            failed.Emit(0x0207); Keys(failed.Sends[1], (0x43, 2)); failed.Emit(0x0208);
            Check(failed.Held.Contains(0x11), "cleanup never releases preexisting Ctrl");
        }

        private static void WheelRouting()
        {
            var native = new FakeNative();
            using var controller = new InputController(native);
            controller.Configure(Settings());
            Check(native.Wheel(120) == FakeNative.NextResult && native.Sends.Count == 0, "unchanged wheel remains native");
            controller.Configure(Settings(new AppProfile { ReverseScroll = true, ScrollMultiplier = 3, ShiftHorizontalScroll = true }));
            Check(native.Wheel(-17) == new IntPtr(1), "transformed vertical wheel consumes original");
            Mouse(native.Sends[^1], 0, 51, 0x0800);
            native.Held.Add(0x10);
            Check(native.Wheel(17) == new IntPtr(1), "held Shift converts vertical to horizontal");
            Mouse(native.Sends[^1], 0, unchecked((uint)-51), 0x1000);
            Check(native.Wheel(-120, horizontal: true) == new IntPtr(1), "native horizontal wheel transforms independently");
            Mouse(native.Sends[^1], 0, 360, 0x1000);
            native.Results.Enqueue(0);
            Check(native.Wheel(120) == FakeNative.NextResult && controller.LastError == NativeError(L.Get("Core.ScrollInjection"), 5),
                "failed wheel injection passes original through and reports error");
            int sends = native.Sends.Count;
            Check(native.Wheel(0) == FakeNative.NextResult && native.Sends.Count == sends, "zero wheel delta injects nothing");
            native.Held.Clear();
            controller.Configure(Settings(new AppProfile { ShiftEnabled = true, ScrollMultiplier = 2 }));
            native.Emit(0x020B, 1u << 16);
            Check(native.Wheel(120) == new IntPtr(1), "shift layer takes precedence over scroll scaling");
            Keys(native.Sends[^1], (0xAF, 1), (0xAF, 3));
            Check(native.Wheel(-120) == new IntPtr(1), "negative wheel chooses layer down action");
            Keys(native.Sends[^1], (0xAE, 1), (0xAE, 3));
            sends = native.Sends.Count;
            native.Emit(0x020C, 1u << 16);
            Check(native.Sends.Count == sends, "used layer never replays side tap");
            native.Emit(0x020B, 1u << 16); native.Results.Enqueue(0);
            Check(native.Wheel(120) == FakeNative.NextResult && native.Sends.Count == sends + 1,
                "failed layer action passes original, not a second scaled wheel injection");
            native.Emit(0x020C, 1u << 16);
            Check(native.Sends[^1].Length == 2 && native.Sends[^1][0].Type == 0,
                "failed layer action leaves unused shift tap eligible for replay");
        }

        private static void SideReplay()
        {
            for (uint inserted = 0; inserted <= 2; inserted++)
            {
                var native = new FakeNative();
                using var controller = new InputController(native);
                controller.Configure(Settings(new AppProfile { ShiftEnabled = true, ShiftButton = 2 }));
                Check(native.Emit(0x020B, 2u << 16) == new IntPtr(1) && native.Sends.Count == 0, "shift down defers side click");
                native.Results.Enqueue(inserted);
                Check(native.Emit(0x020C, 2u << 16) == new IntPtr(1) && !controller.HasPendingRelease, "shift tap consumes release");
                Check(native.Sends[0].Length == 2, "side replay is a single down/up sequence");
                Mouse(native.Sends[0], 0, 2, 0x0080); Mouse(native.Sends[0], 1, 2, 0x0100);
                Check(native.Sends.Count == (inserted == 1 ? 2 : 1), "only partially inserted side down needs cleanup");
                if (inserted == 1) Mouse(native.Sends[1], 0, 2, 0x0100);
                Check(controller.LastError == (inserted == 2 ? null : NativeError(L.Get("Core.SideReplay"), 5)), "side replay failure is visible");
            }
            var layer = new FakeNative();
            using var mapped = new InputController(layer);
            mapped.Configure(Settings(new AppProfile { ShiftEnabled = true }));
            layer.Emit(0x020B, 1u << 16);
            Check(layer.Emit(0x0201) == new IntPtr(1), "layer maps left down");
            Keys(layer.Sends[^1], (0x11, 0), (0x10, 0), (0x09, 0), (0x09, 2), (0x10, 2), (0x11, 2));
            Check(layer.Emit(0x0202) == new IntPtr(1), "layer left release suppressed");
            Check(layer.Emit(0x0204) == new IntPtr(1), "layer maps right down");
            Keys(layer.Sends[^1], (0x11, 0), (0x09, 0), (0x09, 2), (0x11, 2));
            layer.Emit(0x0205); layer.Emit(0x020C, 1u << 16);
            Check(layer.Sends.Count == 2, "used layer buttons suppress side replay");
        }

        private static void ForegroundProfiles()
        {
            var native = new FakeNative { Executable = @"C:\apps\EDITOR.EXE" };
            using var controller = new InputController(native);
            var changes = new List<string>(); controller.ProfileChanged += changes.Add;
            var profile = new AppProfile { Executable = "editor.exe", Middle = MouseAction.Copy };
            var settings = Settings(); settings.Profiles.Add(profile);
            controller.Configure(settings);
            Check(controller.ActiveProfile == "editor.exe" && native.Opens == 1 && native.Closes == 1 && changes.Count == 0,
                "configure selects current process and closes inspection handle without inline notification");
            profile.Middle = MouseAction.Paste;
            native.Emit(0x0207); Keys(native.Sends[^1], (0x11, 0), (0x43, 0), (0x43, 2), (0x11, 2)); native.Emit(0x0208);
            Check(controller.ActiveProfile == "editor.exe", "caller mutations cannot change configured snapshot");
            Tick(controller); Tick(controller);
            Check(changes.SequenceEqual(new[] { "editor.exe" }) && native.Opens == 1,
                "same window/process cached and profile notification deduplicated");
            native.Window = new IntPtr(11); Tick(controller);
            Check(native.Opens == 2 && changes.Count == 1, "window change refreshes process path without duplicate profile notification");
            native.Process++; native.Executable = @"C:\apps\other.exe"; Tick(controller);
            Check(controller.ActiveProfile == "*" && changes.SequenceEqual(new[] { "editor.exe", "*" }) && native.Closes == 3,
                "process change on same window refreshes and notifies fallback");
            native.Process++; native.DenyOpen = true; Tick(controller);
            Check(controller.ActiveProfile == "*" && native.Closes == 3, "inaccessible process uses fallback without closing invalid handle");
            native.Process++; native.DenyOpen = false; native.FailQuery = true; Tick(controller);
            Check(controller.ActiveProfile == "*" && native.Closes == 4, "failed image query still closes process handle");
            native.Process++; native.FailQuery = false; native.Executable = @"C:\apps\editor.exe"; Tick(controller);
            Check(controller.ActiveProfile == "editor.exe" && changes.Count == 3, "accessible focus recovers after failures");
            int opens = native.Opens;
            controller.Configure(Settings(enabled: false)); native.Process++; Tick(controller);
            Check(native.Opens == opens && changes.Count == 3, "disabled timer callback performs no process inspection or notifications");
        }

        private static void ShutdownDrain()
        {
            var native = new FakeNative();
            using var controller = new InputController(native);
            controller.Configure(Settings(new AppProfile { Middle = MouseAction.Copy, SideForward = MouseAction.Paste }));
            native.Emit(0x0207); native.Emit(0x020B, 2u << 16);
            Check(controller.HasPendingRelease && !controller.BeginShutdown() && !controller.IsEnabled && native.Removes == 0,
                "shutdown disables new mappings but keeps hook until suppressed releases drain");
            var error = Throws<InvalidOperationException>(() => controller.Dispose());
            Check(error.Message == L.Get("Core.ReleaseBeforeDispose"), "disposal reports held physical release rather than silently leaking it");
            Check(native.Emit(0x0201) == FakeNative.NextResult && native.Emit(0x0202) == FakeNative.NextResult,
                "release-drain mode never acquires fresh mappings");
            Check(native.Wheel(120) == FakeNative.NextResult, "disabled drain does not transform wheel");
            Check(native.Emit(0x0208) == new IntPtr(1) && native.Removes == 0 && controller.HasPendingRelease,
                "first release cannot remove hook while another owned edge remains");
            Check(native.Emit(0x020C, 2u << 16) == new IntPtr(1) && native.Removes == 1 && !controller.HasPendingRelease,
                "final owned release removes hook immediately");
            Check(controller.BeginShutdown(), "drained shutdown completes");
            controller.Configure(Settings(new AppProfile { Middle = MouseAction.Copy })); native.Emit(0x0207);
            controller.Configure(Settings(enabled: false));
            Check(native.Removes == 1 && controller.HasPendingRelease, "disabled reconfigure also retains release drain");
            native.Emit(0x0208); Check(native.Removes == 2, "disabled reconfigure drains before removal");
        }

        private static void ThreadAndDisposal()
        {
            var native = new FakeNative();
            var controller = new InputController(native);
            try
            {
                native.ThreadId++;
                Throws<InvalidOperationException>(() => controller.Configure(Settings()));
                Throws<InvalidOperationException>(() => controller.BeginShutdown());
                Throws<InvalidOperationException>(() => controller.Dispose());
                native.ThreadId--;
                Exception construction = null, access = null;
                var thread = new Thread(() =>
                {
                    try { new InputController(native); } catch (Exception error) { construction = error; }
                    try { controller.Configure(Settings()); } catch (Exception error) { access = error; }
                });
                thread.Start(); thread.Join();
                Check(construction is InvalidOperationException && construction.Message == L.Get("Core.InputCreateThread") &&
                    access is InvalidOperationException && access.Message == L.Get("Core.InputUseThread"),
                    "Avalonia thread affinity is required even when native thread ID matches");
                Throws<ArgumentNullException>(() => new InputController(null));
                controller.Configure(Settings()); controller.Dispose(); controller.Dispose();
                Check(controller.BeginShutdown() && !controller.IsEnabled && native.Removes == 1, "dispose and shutdown are idempotent");
                Throws<ObjectDisposedException>(() => controller.Configure(Settings()));
                Check(native.Callback(0, new IntPtr(0x0207), IntPtr.Zero) == FakeNative.NextResult,
                    "late callback after disposal forwards before packet dereference");
                int opens = native.Opens; Tick(controller); Check(native.Opens == opens, "late foreground tick after disposal is inert");
            }
            finally { native.ThreadId = 1; controller.Dispose(); }
        }

        private sealed class FakeNative : InputController.IInputNative
        {
            internal static readonly IntPtr NextResult = new IntPtr(73);
            internal InputController.HookProcedure Callback;
            internal uint ThreadId = 1, Process = 42;
            internal IntPtr Window = new IntPtr(10);
            internal string Executable = @"C:\apps\other.exe";
            internal int Error = 5, Installs, Removes, Opens, Closes;
            internal bool FailInstall, FailRemove, DenyOpen, FailQuery, ReenterInjected;
            internal readonly HashSet<int> Held = new();
            internal readonly Queue<uint> Results = new();
            internal readonly List<InputController.Input[]> Sends = new();
            private readonly IntPtr hook = new IntPtr(101), processHandle = new IntPtr(202);
            public int LastError => Error;
            public uint GetCurrentThreadId() => ThreadId;
            public IntPtr GetModuleHandle(string name)
            { Check(name == null, "hook uses current module"); return new IntPtr(303); }
            public IntPtr SetWindowsHookEx(int id, InputController.HookProcedure callback, IntPtr module, uint thread)
            {
                Check(id == 14 && module == new IntPtr(303) && thread == 0, "low-level mouse hook arguments");
                Callback = callback; Installs++; return FailInstall ? IntPtr.Zero : hook;
            }
            public bool UnhookWindowsHookEx(IntPtr value)
            { Check(value == hook, "removes only owned hook"); Removes++; return !FailRemove; }
            public IntPtr CallNextHookEx(IntPtr value, int code, IntPtr message, IntPtr data) => NextResult;
            public uint SendInput(uint count, InputController.Input[] inputs, int size)
            {
                Check(size == Marshal.SizeOf<InputController.Input>() && count > 0 && count <= inputs.Length,
                    "native injection length and record ABI");
                var copy = new InputController.Input[count]; Array.Copy(inputs, copy, (int)count); Sends.Add(copy);
                if (ReenterInjected) Check(Emit(0x0207, flags: 1) == NextResult, "injected recursion forwarded");
                return Results.Count == 0 ? count : Results.Dequeue();
            }
            public short GetAsyncKeyState(int key) => Held.Contains(key) ? unchecked((short)0x8000) : (short)0;
            public IntPtr GetForegroundWindow() => Window;
            public uint GetWindowThreadProcessId(IntPtr window, out uint process)
            { Check(window == Window, "focus PID queried from observed window"); process = Process; return 7; }
            public IntPtr OpenProcess(uint access, bool inherit, uint process)
            { Check(access == 0x1000 && !inherit && process == Process, "focus inspection requests limited access only"); Opens++; return DenyOpen ? IntPtr.Zero : processHandle; }
            public bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size)
            {
                Check(process == processHandle && flags == 0 && size == name.Capacity && name.Length == 0,
                    "image path query uses reset reusable buffer and owned handle");
                if (FailQuery) return false;
                name.Append(Executable); size = Executable.Length; return true;
            }
            public bool CloseHandle(IntPtr handle)
            { Check(handle == processHandle, "closes owned process handle"); Closes++; return true; }
            internal IntPtr Wheel(short delta, bool horizontal = false) => Emit(horizontal ? 0x020E : 0x020A, unchecked((uint)(ushort)delta << 16));
            internal IntPtr Emit(int message, uint data = 0, uint flags = 0)
            {
                // Synthetic MSLLHOOKSTRUCT bytes: controller still reads the real native packet layout.
                IntPtr packet = Marshal.AllocHGlobal(32);
                try
                {
                    for (int i = 0; i < 32; i += 4) Marshal.WriteInt32(packet, i, 0);
                    Marshal.WriteInt32(packet, 8, unchecked((int)data)); Marshal.WriteInt32(packet, 12, unchecked((int)flags));
                    return Callback(0, new IntPtr(message), packet);
                }
                finally { Marshal.FreeHGlobal(packet); }
            }
        }
    }
}
#endif
