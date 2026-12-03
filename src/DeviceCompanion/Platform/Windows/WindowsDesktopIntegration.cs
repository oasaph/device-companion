// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Threading;
using Microsoft.Win32;

namespace DeviceCompanion
{
    internal sealed class WindowsStartupRegistration : IStartupRegistration
    {
        private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "DeviceCompanion";
        // Startup values owned by earlier product generations in the same install folder.
        private static readonly string[] LegacyValueNames = { "HrebosCompanion", "OsirisCompanion" };
        private static readonly string[] LegacyExecutableNames = { "HrebosCompanion.exe", "OsirisCompanion.exe" };
        private readonly RegistryKey registry;
        private readonly string keyPath, executable;
        internal WindowsStartupRegistration() : this(Registry.CurrentUser, KeyPath, Environment.ProcessPath) { }
        internal WindowsStartupRegistration(RegistryKey registry, string keyPath, string executable)
        { this.registry = registry; this.keyPath = keyPath; this.executable = executable; }
        public bool Enabled
        {
            get { using(var key=registry.OpenSubKey(keyPath)) return key!=null && String.Equals(key.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase); }
        }
        private string Command => BuildCommand(executable);

        internal static string BuildCommand(string executable)
        {
            if (String.IsNullOrWhiteSpace(executable) || !Path.IsPathFullyQualified(executable) ||
                !String.Equals(Path.GetFileName(executable), "DeviceCompanion.exe", StringComparison.OrdinalIgnoreCase))
                throw new IOException(L.Get("Core.ExecutableUnavailable"));
            return "\"" + Path.GetFullPath(executable) + "\" --tray";
        }

        internal static bool IsOwnedLegacyCommand(string value, string executable)
        {
            if (String.IsNullOrWhiteSpace(value) || String.IsNullOrWhiteSpace(executable) ||
                !Path.IsPathFullyQualified(executable) ||
                !String.Equals(Path.GetFileName(executable), "DeviceCompanion.exe", StringComparison.OrdinalIgnoreCase)) return false;
            string folder = Path.GetDirectoryName(Path.GetFullPath(executable));
            foreach (string name in LegacyExecutableNames)
                if (String.Equals(value, "\"" + Path.Combine(folder, name) + "\" --tray", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        internal static void MigrateLegacy() => new WindowsStartupRegistration().MigrateOwnedLegacy();

        internal void MigrateOwnedLegacy()
        {
            using (var key = registry.OpenSubKey(keyPath, writable: true))
            {
                if (key == null) return;
                object current = key.GetValue(ValueName);
                // Never replace another command, even if it happens to use our value name.
                if (current != null && !String.Equals(current as string, Command, StringComparison.OrdinalIgnoreCase)) return;
                bool owned = false;
                foreach (string name in LegacyValueNames)
                    if (IsOwnedLegacyCommand(key.GetValue(name) as string, executable)) owned = true;
                if (!owned) return;
                key.SetValue(ValueName, Command, RegistryValueKind.String);
                if (!String.Equals(key.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase))
                    throw new IOException(L.Get("Core.StartupMismatch"));
                foreach (string name in LegacyValueNames)
                    if (IsOwnedLegacyCommand(key.GetValue(name) as string, executable)) key.DeleteValue(name, false);
            }
        }
        public void SetEnabled(bool enabled)
        {
            using(var key=registry.CreateSubKey(keyPath))
            {
                if(enabled) key.SetValue(ValueName,Command,RegistryValueKind.String);
                else
                {
                    key.DeleteValue(ValueName, false);
                    foreach (string name in LegacyValueNames)
                        if (IsOwnedLegacyCommand(key.GetValue(name) as string, executable))
                            key.DeleteValue(name, false);
                }
            }
            if(Enabled!=enabled) throw new IOException(L.Get("Core.StartupMismatch"));
        }
    }

    internal static class InstanceActivation
    {
        internal const string MutexName = "Local\\DeviceCompanion";
        internal const string EventName = "Local\\DeviceCompanion.Activate";
        [DllImport("user32.dll")] internal static extern bool AllowSetForegroundWindow(uint process);
    }

    internal sealed class ProfileToast : Window, IDisposable
    {
        private readonly TextBlock label = Ui.Text("");
        private readonly IProfileToastTimer timer;
        private bool disposed;
        private readonly IProfileToastNative native;

        internal ProfileToast() : this(new WindowsProfileToastNative()) { }

        internal ProfileToast(IProfileToastNative native, IProfileToastTimer timer = null)
        {
            this.native = native;
            this.timer = timer ?? new ProfileToastTimer();
            Title = L.Get("Core.ProfileTitle");
            WindowDecorations = Avalonia.Controls.WindowDecorations.None;
            ShowInTaskbar = false;
            ShowActivated = false;
            CanResize = false;
            Topmost = true;
            Focusable = false;
            IsHitTestVisible = false;
            Width = 340;
            SizeToContent = SizeToContent.Height;
            Content = Ui.Card(label);
            this.timer.Tick += HideAfterDelay;
        }

        internal void ShowProfile(string profile, bool enabled)
        {
            Dispatcher.UIThread.VerifyAccess();
            if (disposed) return;
            label.Text = L.Get(enabled ? "Core.ProfileActive" : "Core.ProfilePaused",
                profile == "*" ? L.Get("Core.DefaultProfile") : profile);
            var screen = native.WorkingArea(this);
            if (screen != null)
            {
                MaxWidth = Math.Max(1, screen.Value.Area.Width / screen.Value.Scaling - 36);
                MaxHeight = Math.Max(1, screen.Value.Area.Height / screen.Value.Scaling - 36);
            }
            var handle = native.Handle(this);
            if (handle != IntPtr.Zero) ApplyPassiveStyles(handle);
            Show(); // ShowActivated=false also covers first creation of the native handle.
            handle = native.Handle(this);
            if (handle != IntPtr.Zero)
            {
                ApplyPassiveStyles(handle);
                if (screen != null)
                {
                    var work = screen.Value.Area;
                    int width = (int)Math.Ceiling(Bounds.Width * RenderScaling);
                    int height = (int)Math.Ceiling(Bounds.Height * RenderScaling);
                    native.Position(handle, work.Right - width - 18, work.Bottom - height - 18, width, height, 0x0010 | 0x0040);
                }
                native.ShowWithoutActivation(handle);
            }
            timer.Stop();
            timer.Start(TimeSpan.FromMilliseconds(1800));
        }


        private void ApplyPassiveStyles(IntPtr handle)
        {
            // NOACTIVATE | TRANSPARENT | TOOLWINDOW | LAYERED: no focus, taskbar or pointer interception.
            native.SetExtendedStyle(handle, native.GetExtendedStyle(handle) | 0x08000000 | 0x20 | 0x80 | 0x80000);
            native.SetOpacity(handle);
        }

        private void HideAfterDelay(object sender, EventArgs e) => HideOverlay();

        internal void HideOverlay()
        {
            timer.Stop();
            if (!disposed) Hide();
        }

        public void Dispose()
        {
            if (disposed) return;
            timer.Stop();
            timer.Tick -= HideAfterDelay;
            disposed = true;
            Close();
        }

    }

    internal interface IProfileToastTimer
    {
        event EventHandler Tick;
        void Start(TimeSpan duration);
        void Stop();
    }

    internal sealed class ProfileToastTimer : IProfileToastTimer
    {
        private readonly DispatcherTimer timer = new();
        public event EventHandler Tick { add => timer.Tick += value; remove => timer.Tick -= value; }
        public void Start(TimeSpan duration) { timer.Interval = duration; timer.Start(); }
        public void Stop() => timer.Stop();
    }

    internal interface IProfileToastNative
    {
        (PixelRect Area, double Scaling)? WorkingArea(Window window);
        IntPtr Handle(Window window);
        int GetExtendedStyle(IntPtr handle);
        void SetExtendedStyle(IntPtr handle, int style);
        void SetOpacity(IntPtr handle);
        void Position(IntPtr handle, int x, int y, int width, int height, uint flags);
        void ShowWithoutActivation(IntPtr handle);
    }

    internal sealed class WindowsProfileToastNative : IProfileToastNative
    {
        public (PixelRect Area, double Scaling)? WorkingArea(Window window)
        {
            GetCursorPos(out var cursor);
            var screen = window.Screens.ScreenFromPoint(new PixelPoint(cursor.X, cursor.Y)) ?? window.Screens.Primary;
            return screen == null ? null : (screen.WorkingArea, screen.Scaling);
        }
        public IntPtr Handle(Window window) => window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        public int GetExtendedStyle(IntPtr handle) => GetWindowLong(handle, -20);
        public void SetExtendedStyle(IntPtr handle, int style) => SetWindowLong(handle, -20, style);
        public void SetOpacity(IntPtr handle) => SetLayeredWindowAttributes(handle, 0, 255, 2);
        public void Position(IntPtr handle, int x, int y, int width, int height, uint flags) =>
            SetWindowPos(handle, new IntPtr(-1), x, y, width, height, flags);
        public void ShowWithoutActivation(IntPtr handle) => ShowWindow(handle, 4);
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { internal int X, Y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr handle, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr handle, int index, int value);
        [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr handle, uint colorKey, byte alpha, uint flags);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr handle, int command);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
