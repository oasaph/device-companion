// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Threading;

namespace DeviceCompanion
{
    public sealed class InputController : IInputMappingController
    {
        private const int ShiftMask = 1, ControlMask = 2, AltMask = 4, WinMask = 8;
        private const uint KeyUp = 2, ExtendedKey = 1;
        private readonly uint _threadId;
        private readonly IInputNative _native;
        private readonly Dispatcher _dispatcher;
        private readonly DispatcherTimer _foregroundTimer;
        private readonly HookProcedure _hookProcedure;
        private readonly MousePressState _pressState = new MousePressState();
        private readonly Input[] _inputs = new Input[10];
        private readonly Input[] _cleanupInputs = new Input[5];
        private readonly StringBuilder _processPath = new StringBuilder(32768);
        private readonly int _inputSize = Marshal.SizeOf(typeof(Input));
        private List<AppProfile> _profiles = new List<AppProfile> { new AppProfile() };
        private AppProfile _profile;
        private IntPtr _hook;
        private bool _enabled, _disposed;
        private IntPtr _foregroundWindow;
        private uint _foregroundProcess;
        private string _foregroundExecutable;
        private string _lastError;
        private string _lastErrorReason;
        private string _notifiedProfile = "*";

        public event Action<string> ProfileChanged;

        public InputController() : this(new WindowsInputNative()) { }

        internal InputController(IInputNative native)
        {
            _dispatcher = Dispatcher.UIThread;
            if (!_dispatcher.CheckAccess()) throw new InvalidOperationException(L.Get("Core.InputCreateThread"));
            _native = native ?? throw new ArgumentNullException(nameof(native));
            _threadId = _native.GetCurrentThreadId();
            _profile = _profiles[0];
            _hookProcedure = MouseHook;
            _foregroundTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _foregroundTimer.Tick += ForegroundTick;
        }

        public string ActiveProfile { get { return _profile.Executable; } }
        public string LastError { get { return _lastError; } }
        public string LastErrorReason { get { return _lastErrorReason ?? "failure"; } }
        public bool IsEnabled { get { return _enabled && _hook != IntPtr.Zero && !_disposed; } }

        public bool HasPendingRelease { get { return _pressState.HasPendingRelease; } }

        // Call from Window.Closing and cancel closure while false. Keep the UI message pump
        // alive, then call again from a UI timer until true before disposing the window.
        public bool BeginShutdown()
        {
            CheckThread();
            if (_disposed) return true;
            _enabled = false;
            _foregroundTimer.Stop();
            UnhookWhenDrained();
            return _hook == IntPtr.Zero;
        }

        public void Configure(CompanionSettings settings)
        {
            CheckThread();
            if (_disposed) throw new ObjectDisposedException("InputController");
            if (settings == null) throw new ArgumentNullException("settings");
            settings.Validate();
            List<AppProfile> snapshots = new List<AppProfile>(settings.Profiles.Count);
            foreach (AppProfile profile in settings.Profiles) snapshots.Add(profile.Snapshot());
            _profiles = snapshots;
            _enabled = settings.Enabled;
            _lastError = null;
            _lastErrorReason = null;
            _profile = ProfileMapping.SelectProfile(_profiles, _foregroundExecutable);
            if (_enabled)
            {
                if (_hook == IntPtr.Zero)
                {
                    _hook = _native.SetWindowsHookEx(14, _hookProcedure, _native.GetModuleHandle(null), 0);
                    if (_hook == IntPtr.Zero)
                    {
                        _enabled = false;
                        _lastError = NativeError(L.Get("Core.HookInstall"), _native.LastError);
                        _lastErrorReason = "hook-install";
                    }
                }
                if (_enabled)
                {
                    RefreshForeground(true);
                    _foregroundTimer.Start();
                }
            }
            if (!_enabled)
            {
                _foregroundTimer.Stop();
                // Keep only a release drain: unhooking now would leak the ups of suppressed downs.
                UnhookWhenDrained();
            }
        }

        private void CheckThread()
        {
            if (_native.GetCurrentThreadId() != _threadId || !_dispatcher.CheckAccess())
                throw new InvalidOperationException(L.Get("Core.InputUseThread"));
        }

        private void ForegroundTick(object sender, EventArgs e)
        {
            if (!IsEnabled) return;
            RefreshForeground(false);
            if (String.Equals(_notifiedProfile, _profile.Executable, StringComparison.OrdinalIgnoreCase)) return;
            _notifiedProfile = _profile.Executable;
            Action<string> changed = ProfileChanged;
            if (changed != null) changed(_notifiedProfile);
        }

        private void RefreshForeground(bool force)
        {
            IntPtr window = _native.GetForegroundWindow();
            uint process;
            _native.GetWindowThreadProcessId(window, out process);
            if (force || window != _foregroundWindow || process != _foregroundProcess)
            {
                _foregroundWindow = window;
                _foregroundProcess = process;
                _foregroundExecutable = null;
                IntPtr handle = _native.OpenProcess(0x1000, false, process);
                if (handle != IntPtr.Zero)
                {
                    try
                    {
                        int length = _processPath.Capacity;
                        _processPath.Length = 0;
                        if (_native.QueryFullProcessImageName(handle, 0, _processPath, ref length))
                            _foregroundExecutable = Path.GetFileName(_processPath.ToString());
                    }
                    finally { _native.CloseHandle(handle); }
                }
            }
            _profile = ProfileMapping.SelectProfile(_profiles, _foregroundExecutable);
        }

        private IntPtr MouseHook(int code, IntPtr message, IntPtr data)
        {
            int kind = unchecked((int)message.ToInt64());
            // The hottest path does not marshal, allocate, inspect a process, or perform I/O.
            if (code < 0 || kind == 0x0200 || _disposed)
                return _native.CallNextHookEx(_hook, code, message, data);
            uint mouseData = unchecked((uint)Marshal.ReadInt32(data, 8));
            uint mouseFlags = unchecked((uint)Marshal.ReadInt32(data, 12));
            if ((mouseFlags & 3) != 0)
                return _native.CallNextHookEx(_hook, code, message, data);

            if (kind == 0x020A || kind == 0x020E)
            {
                int delta = unchecked((short)(mouseData >> 16));
                bool horizontal = kind == 0x020E;
                ScrollMapping mappedWheel = ProfileMapping.MapWheel(_profile, delta, horizontal,
                    _enabled && _profile.ShiftHorizontalScroll && IsDown(0x10),
                    horizontal ? MouseAction.PassThrough : _pressState.Wheel(delta, _enabled),
                    _enabled, false);
                if (mappedWheel.Action != MouseAction.PassThrough)
                {
                    if (SendAction(mappedWheel.Action))
                    {
                        _pressState.WheelHandled();
                        return new IntPtr(1);
                    }
                    // A failed layer action passes the original wheel through, not a second mapping.
                }
                else if (mappedWheel.ShouldInject && SendWheel(mappedWheel)) return new IntPtr(1);
                return _native.CallNextHookEx(_hook, code, message, data);
            }

            bool down;
            int button = DecodeButton(kind, mouseData, out down);
            if (button == 0) return _native.CallNextHookEx(_hook, code, message, data);
            if (!down)
            {
                int replaySide;
                bool consumed = _pressState.Up(button, out replaySide);
                if (replaySide != 0) ReplaySideClick(replaySide);
                if (consumed)
                {
                    if (!_enabled) UnhookWhenDrained();
                    return new IntPtr(1);
                }
                return _native.CallNextHookEx(_hook, code, message, data);
            }
            MouseAction mapped;
            if (_pressState.Down(button, _profile, _enabled, out mapped)) return new IntPtr(1);
            if (SendAction(mapped))
            {
                _pressState.ActionHandled(button);
                return new IntPtr(1);
            }
            return _native.CallNextHookEx(_hook, code, message, data);
        }

        private static int DecodeButton(int message, uint data, out bool down)
        {
            down = false;
            switch (message)
            {
                case 0x0201: down = true; return 1;
                case 0x0202: return 1;
                case 0x0204: down = true; return 2;
                case 0x0205: return 2;
                case 0x0207: down = true; return 3;
                case 0x0208: return 3;
                case 0x020B: down = true; break;
                case 0x020C: break;
                default: return 0;
            }
            uint side = data >> 16;
            return side == 1 ? 4 : side == 2 ? 5 : 0;
        }

        private bool SendWheel(ScrollMapping wheel)
        {
            // Mouse-only injection keeps every held modifier intact, including the user's Shift.
            Input input = new Input();
            input.Data.Mouse.MouseData = wheel.InjectionData;
            input.Data.Mouse.Flags = wheel.InjectionFlags;
            _inputs[0] = input;
            if (_native.SendInput(1, _inputs, _inputSize) == 1) return true;
            _lastError = NativeError(L.Get("Core.ScrollInjection"), _native.LastError);
            _lastErrorReason = "send-input";
            return false;
        }

        private bool SendAction(MouseAction action)
        {
            ushort key;
            int modifiers;
            bool extended = false;
            switch (action)
            {
                case MouseAction.Back: key = 0xA6; modifiers = 0; extended = true; break;
                case MouseAction.Forward: key = 0xA7; modifiers = 0; extended = true; break;
                case MouseAction.Copy: key = 0x43; modifiers = ControlMask; break;
                case MouseAction.Paste: key = 0x56; modifiers = ControlMask; break;
                case MouseAction.Undo: key = 0x5A; modifiers = ControlMask; break;
                case MouseAction.Redo: key = 0x59; modifiers = ControlMask; break;
                case MouseAction.NextTab: key = 0x09; modifiers = ControlMask; break;
                case MouseAction.PreviousTab: key = 0x09; modifiers = ControlMask | ShiftMask; break;
                case MouseAction.CloseTab: key = 0x57; modifiers = ControlMask; break;
                case MouseAction.VolumeUp: key = 0xAF; modifiers = 0; extended = true; break;
                case MouseAction.VolumeDown: key = 0xAE; modifiers = 0; extended = true; break;
                case MouseAction.Mute: key = 0xAD; modifiers = 0; extended = true; break;
                case MouseAction.PlayPause: key = 0xB3; modifiers = 0; extended = true; break;
                case MouseAction.ZoomIn: key = 0xBB; modifiers = ControlMask; break;
                case MouseAction.ZoomOut: key = 0xBD; modifiers = ControlMask; break;
                case MouseAction.DesktopLeft: key = 0x25; modifiers = ControlMask | WinMask; extended = true; break;
                case MouseAction.DesktopRight: key = 0x27; modifiers = ControlMask | WinMask; extended = true; break;
                default: return false;
            }
            // Observe only current key state, never install a keyboard hook or record keystrokes.
            // Extra held modifiers could turn a benign shortcut into another command. Leave the
            // original mouse event untouched rather than temporarily releasing the user's keys.
            int held = (IsDown(0x10) ? ShiftMask : 0) | (IsDown(0x11) ? ControlMask : 0) |
                (IsDown(0x12) ? AltMask : 0) | (IsDown(0x5B) || IsDown(0x5C) ? WinMask : 0);
            if ((held & ~modifiers) != 0 || IsDown(key))
            {
                _lastError = L.Get("Core.ConflictingKey");
                return false;
            }
            int added = modifiers & ~held;
            int count = 0;
            if ((added & ControlMask) != 0) AddKey(0x11, 0, ref count);
            if ((added & ShiftMask) != 0) AddKey(0x10, 0, ref count);
            if ((added & WinMask) != 0) AddKey(0x5B, ExtendedKey, ref count);
            int actionIndex = count;
            uint flags = extended ? ExtendedKey : 0;
            AddKey(key, flags, ref count);
            AddKey(key, flags | KeyUp, ref count);
            if ((added & WinMask) != 0) AddKey(0x5B, ExtendedKey | KeyUp, ref count);
            if ((added & ShiftMask) != 0) AddKey(0x10, KeyUp, ref count);
            if ((added & ControlMask) != 0) AddKey(0x11, KeyUp, ref count);
            uint sent = _native.SendInput((uint)count, _inputs, _inputSize);
            if (sent != (uint)count)
            {
                int error = _native.LastError;
                bool cleaned = ReleasePartialSequence(sent);
                _lastError = NativeError(L.Get("Core.PartialInput", sent, count), error);
                _lastErrorReason = "partial-send";
                if (!cleaned) _lastError = L.Get("Core.KeyReleaseFailed", _lastError);
            }
            // A failure before the action key was inserted must not swallow the mouse event.
            return sent > actionIndex;
        }

        private void AddKey(ushort key, uint flags, ref int count)
        {
            Input input = new Input();
            input.Type = 1;
            input.Data.Keyboard.VirtualKey = key;
            input.Data.Keyboard.Flags = flags;
            _inputs[count++] = input;
        }

        private bool ReleasePartialSequence(uint inserted)
        {
            int cleanup = 0;
            // SendInput inserts a serial sequence. Release only keys whose own downs were
            // inserted without their corresponding ups, never pre-existing held modifiers.
            for (int i = (int)inserted - 1; i >= 0; --i)
            {
                KeyboardInput key = _inputs[i].Data.Keyboard;
                if ((key.Flags & KeyUp) != 0) continue;
                bool released = false;
                for (int j = i + 1; j < inserted; ++j)
                {
                    if (_inputs[j].Data.Keyboard.VirtualKey == key.VirtualKey &&
                        (_inputs[j].Data.Keyboard.Flags & KeyUp) != 0) { released = true; break; }
                }
                if (released) continue;
                Input up = new Input();
                up.Type = 1;
                up.Data.Keyboard = key;
                up.Data.Keyboard.Flags |= KeyUp;
                _cleanupInputs[cleanup++] = up;
            }
            return cleanup == 0 || _native.SendInput((uint)cleanup, _cleanupInputs, _inputSize) == (uint)cleanup;
        }

        private void ReplaySideClick(int side)
        {
            Input down = new Input();
            down.Data.Mouse.MouseData = (uint)side;
            down.Data.Mouse.Flags = 0x0080;
            Input up = down;
            up.Data.Mouse.Flags = 0x0100;
            _inputs[0] = down;
            _inputs[1] = up;
            uint sent = _native.SendInput(2, _inputs, _inputSize);
            if (sent != 2)
            {
                int error = _native.LastError;
                if (sent == 1)
                {
                    _cleanupInputs[0] = up;
                    _native.SendInput(1, _cleanupInputs, _inputSize);
                }
                _lastError = NativeError(L.Get("Core.SideReplay"), error);
            }
        }

        private bool IsDown(int key)
        {
            return (_native.GetAsyncKeyState(key) & 0x8000) != 0;
        }

        private void UnhookWhenDrained()
        {
            if (_pressState.HasPendingRelease) return;
            RemoveHook();
        }

        private void RemoveHook()
        {
            if (_hook == IntPtr.Zero) return;
            if (!_native.UnhookWindowsHookEx(_hook))
            {
                _lastError = NativeError(L.Get("Core.HookRemove"), _native.LastError);
                _lastErrorReason = "unhook";
                return;
            }
            _hook = IntPtr.Zero;
            _pressState.Clear();
        }

        private static string NativeError(string operation, int error)
        {
            return error == 0 ? L.Get("Core.NativeNoCode", operation) :
                L.Get("Core.NativeError", operation, new Win32Exception(error).Message, error);
        }

        public void Dispose()
        {
            CheckThread();
            if (_disposed) return;
            if (!BeginShutdown())
                throw new InvalidOperationException(_pressState.HasPendingRelease ?
                    L.Get("Core.ReleaseBeforeDispose") : _lastError);
            _foregroundTimer.Tick -= ForegroundTick;
            _disposed = true;
            GC.KeepAlive(_hookProcedure);
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseInput
        {
            public int X, Y;
            public uint MouseData, Flags, Time;
            public UIntPtr ExtraInfo;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct KeyboardInput
        {
            public ushort VirtualKey, ScanCode;
            public uint Flags, Time;
            public UIntPtr ExtraInfo;
        }
        [StructLayout(LayoutKind.Explicit)]
        internal struct InputUnion
        {
            [FieldOffset(0)] public MouseInput Mouse;
            [FieldOffset(0)] public KeyboardInput Keyboard;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Input { public uint Type; public InputUnion Data; }
        internal delegate IntPtr HookProcedure(int code, IntPtr message, IntPtr data);

        // Only OS calls cross this boundary; routing, focus caching and injection cleanup
        // remain in the controller, including the reusable native input buffers.
        internal interface IInputNative
        {
            int LastError { get; }
            uint GetCurrentThreadId();
            IntPtr GetModuleHandle(string name);
            IntPtr SetWindowsHookEx(int id, HookProcedure callback, IntPtr module, uint thread);
            bool UnhookWindowsHookEx(IntPtr hook);
            IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
            uint SendInput(uint count, Input[] inputs, int size);
            short GetAsyncKeyState(int key);
            IntPtr GetForegroundWindow();
            uint GetWindowThreadProcessId(IntPtr window, out uint process);
            IntPtr OpenProcess(uint access, bool inherit, uint process);
            bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);
            bool CloseHandle(IntPtr handle);
        }

        private sealed class WindowsInputNative : IInputNative
        {
            public int LastError => Marshal.GetLastWin32Error();
            public uint GetCurrentThreadId() => InputController.GetCurrentThreadId();
            public IntPtr GetModuleHandle(string name) => InputController.GetModuleHandle(name);
            public IntPtr SetWindowsHookEx(int id, HookProcedure callback, IntPtr module, uint thread) => InputController.SetWindowsHookEx(id, callback, module, thread);
            public bool UnhookWindowsHookEx(IntPtr hook) => InputController.UnhookWindowsHookEx(hook);
            public IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data) => InputController.CallNextHookEx(hook, code, message, data);
            public uint SendInput(uint count, Input[] inputs, int size) => InputController.SendInput(count, inputs, size);
            public short GetAsyncKeyState(int key) => InputController.GetAsyncKeyState(key);
            public IntPtr GetForegroundWindow() => InputController.GetForegroundWindow();
            public uint GetWindowThreadProcessId(IntPtr window, out uint process) => InputController.GetWindowThreadProcessId(window, out process);
            public IntPtr OpenProcess(uint access, bool inherit, uint process) => InputController.OpenProcess(access, inherit, process);
            public bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size) => InputController.QueryFullProcessImageName(process, flags, name, ref size);
            public bool CloseHandle(IntPtr handle) => InputController.CloseHandle(handle);
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int id, HookProcedure callback, IntPtr module, uint thread);
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, [In] Input[] inputs, int size);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
    }
}
