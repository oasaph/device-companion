// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
#if DEVICE_WINDOWS
using Microsoft.Win32;
#endif

namespace DeviceCompanion
{
    public static class DesktopLifecycleTests
    {
        public static void Run()
        {
            TestCases.Run("desktop.paths.invalid-destination-marker", InvalidMigrationPaths);
            TestCases.Run("desktop.paths.untrusted-marker", LegacyMarker);
            TestCases.Run("desktop.paths.explicit-roots", ExplicitRoots);
#if DEVICE_WINDOWS
            TestCases.Run("desktop.paths.locked-source-retry", LockedSource);
            TestCases.Run("desktop.paths.reject-links", MigrationLinks);
            TestCases.Run("desktop.windows.startup-migration", StartupMigration);
            TestCases.Run("desktop.windows.startup-enable-disable", StartupEnableDisable);
            TestCases.Run("desktop.windows.instance-child-activation", InstanceActivationLifecycle);
            TestCases.Run("desktop.windows.toast-passive-lifecycle", ToastLifecycle);
            TestCases.Run("desktop.windows.toast-missing-screen-handle", ToastFallbacks);
#else
            TestCases.Run("desktop.paths.private-linux-data", PrivateLinuxData);
            TestCases.Run("desktop.linux.legacy-data-migration", LinuxLegacyDataMigration);
            TestCases.Run("desktop.linux.startup-migration", LinuxStartupMigration);
#endif
        }

        private static void Check(bool condition, string message)
        { if (!condition) throw new InvalidOperationException("Desktop lifecycle: " + message); }
        private static void Expect<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }
        private static string Root() => Path.Combine(Path.GetTempPath(), "device-companion-desktop-tests-" + Guid.NewGuid().ToString("N"));
        private static void InvalidMigrationPaths()
        {
            string root = Root(); Directory.CreateDirectory(root);
            try
            {
                string destination = Path.Combine(root, "DeviceCompanion");
                File.WriteAllText(destination, "not a directory");
                Expect<IOException>(() => AppPaths.InitializeDataDirectory(root));
                Check(File.ReadAllText(destination) == "not a directory", "destination file remains untouched");
                File.Delete(destination); Directory.CreateDirectory(destination);
                string marker = Path.Combine(destination, ".legacy-migration-complete");
                Directory.CreateDirectory(marker);
                Expect<IOException>(() => AppPaths.InitializeDataDirectory(root));
                Check(Directory.Exists(marker), "invalid marker directory is not deleted");
                Directory.Delete(marker);
                Check(AppPaths.InitializeDataDirectory(root) == destination && File.Exists(marker), "repair permits completion without legacy source");
            }
            finally { Directory.Delete(root, true); }
        }
        private static void LegacyMarker()
        {
            string root = Root(); string source = Path.Combine(root, "Osiris"); Directory.CreateDirectory(source);
            try
            {
                File.WriteAllText(Path.Combine(source, ".legacy-migration-complete"), "untrusted completion");
                File.WriteAllText(Path.Combine(source, "settings.json"), "recover me");
                string destination = AppPaths.InitializeDataDirectory(root);
                Check(File.ReadAllText(Path.Combine(destination, "settings.json")) == "recover me", "legacy completion marker cannot suppress copy");
                Check(new FileInfo(Path.Combine(destination, ".legacy-migration-complete")).Length == 0, "destination creates its own completion marker");
                Check(File.ReadAllText(Path.Combine(source, ".legacy-migration-complete")) == "untrusted completion", "legacy evidence is preserved");
            }
            finally { Directory.Delete(root, true); }
        }
        private static void ExplicitRoots()
        {
            string home = Root(), xdg = Root();
            foreach (string invalid in new string[] { null, "", "relative/data" })
            {
                Check(AppPaths.ResolveLinuxDataRoot(invalid, home) == Path.Combine(home, ".local", "share", "DeviceCompanion"), "invalid XDG data root falls back to explicit home");
                Check(AppPaths.ResolveLinuxConfigRoot(invalid, home) == Path.Combine(home, ".config"), "invalid XDG config root falls back to explicit home");
            }
            Check(AppPaths.ResolveLinuxDataRoot(xdg, home) == Path.Combine(xdg, "DeviceCompanion"), "absolute XDG data root stays independent");
            Check(AppPaths.ResolveLinuxConfigRoot(xdg, home) == xdg, "absolute config root is not data root");
            Check(!Directory.Exists(home) && !Directory.Exists(xdg), "resolution neither mutates environment nor creates directories");
        }

#if DEVICE_LINUX
        private static void PrivateLinuxData()
        {
            string root = Root(); Directory.CreateDirectory(root);
            try
            {
                string path = AppPaths.CreateLinuxDataDirectory(root, Path.Combine(root, "unused-home"));
                Check(path == Path.Combine(root, "DeviceCompanion") && Directory.Exists(path), "explicit root creates only its private application directory");
                Check(File.GetUnixFileMode(path) == (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute), "new data directory is owner-only");
                Check(AppPaths.CreateLinuxDataDirectory(root, root) == path, "existing private directory remains reusable");
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead);
                Expect<IOException>(() => AppPaths.CreateLinuxDataDirectory(root, root));
                // The private root now holds the migration completion marker, so remove it recursively.
                Directory.Delete(path, true); File.WriteAllText(path, "not a directory");
                Expect<IOException>(() => AppPaths.CreateLinuxDataDirectory(root, root));
                Check(File.ReadAllText(path) == "not a directory", "invalid data file is not replaced");
                File.Delete(path);
                string target = Path.Combine(root, "private-target"); Directory.CreateDirectory(target);
                Directory.CreateSymbolicLink(path, target);
                Expect<IOException>(() => AppPaths.CreateLinuxDataDirectory(root, root));
                Check(Directory.GetFileSystemEntries(target).Length == 0, "linked data root receives no writes");
                Directory.Delete(path);
                string home = Path.Combine(root, "home");
                string fallback = AppPaths.CreateLinuxDataDirectory("relative", home);
                Check(fallback == Path.Combine(home, ".local", "share", "DeviceCompanion") && Directory.Exists(fallback), "relative XDG creates private home fallback without environment mutation");
            }
            finally { Directory.Delete(root, true); }
        }
        private static void LinuxLegacyDataMigration()
        {
            string root = Root(); Directory.CreateDirectory(root);
            try
            {
                string legacy = Path.Combine(root, "HrebosCompanion");
                Directory.CreateDirectory(legacy);
                File.WriteAllText(Path.Combine(legacy, "settings.json"), "legacy settings");
                string path = AppPaths.CreateLinuxDataDirectory(root, root);
                Check(path == Path.Combine(root, "DeviceCompanion"), "renamed Linux data root created");
                Check(File.ReadAllText(Path.Combine(path, "settings.json")) == "legacy settings", "previous Linux data copied into the renamed root");
                Check(File.ReadAllText(Path.Combine(legacy, "settings.json")) == "legacy settings", "legacy Linux data preserved");
                Check(File.Exists(Path.Combine(path, ".legacy-migration-complete")), "completed Linux migration is marked");
                File.Delete(Path.Combine(path, "settings.json"));
                Check(AppPaths.CreateLinuxDataDirectory(root, root) == path, "completed Linux migration is idempotent");
                Check(!File.Exists(Path.Combine(path, "settings.json")), "completed migration does not resurrect deleted files");
            }
            finally { Directory.Delete(root, true); }
        }
        private static void LinuxStartupMigration()
        {
            string root = Root(); Directory.CreateDirectory(root);
            try
            {
                string executable = Path.Combine(root, "app", "DeviceCompanion");
                Directory.CreateDirectory(Path.GetDirectoryName(executable));
                File.WriteAllText(executable, "binary");
                string autostart = Path.Combine(root, "autostart"); Directory.CreateDirectory(autostart);
                string legacy = Path.Combine(autostart, "hrebos-companion.desktop");
                string current = Path.Combine(autostart, "device-companion.desktop");
                string owned = "[Desktop Entry]\nType=Application\nName=Device Companion\nExec=\"" + executable + "\"\nX-HrebosCompanion-Owned=true\n";
                File.WriteAllText(legacy, owned);
                var startup = new LinuxStartupRegistration(root, executable);
                startup.MigrateLegacy();
                Check(startup.Enabled && File.Exists(current), "owned legacy entry creates and verifies the new entry");
                Check(!File.Exists(legacy), "legacy entry removed only after the new entry verifies");
                File.WriteAllText(legacy, owned);
                File.WriteAllText(current, "[Desktop Entry]\nType=Application\nName=Other\nExec=other\n");
                startup.MigrateLegacy();
                Check(File.Exists(legacy) && File.ReadAllText(current).Contains("Name=Other"), "foreign new entry is preserved with the legacy entry");
                File.Delete(current);
                File.WriteAllText(legacy, "[Desktop Entry]\nType=Application\nName=Someone else\nExec=other\n");
                startup.MigrateLegacy();
                Check(File.Exists(legacy) && !File.Exists(current), "unowned legacy entry is preserved and not adopted");
            }
            finally { Directory.Delete(root, true); }
        }
#endif

        public static bool TryRunChild(string[] args, out int exitCode)
        {
            exitCode = 0;
#if DEVICE_WINDOWS
            if (args.Length == 2 && args[0] == "--windows-instance-child")
            {
                int foregroundRequests = 0;
                using var service = Instance(args[1], () => foregroundRequests++);
                bool acquired = service.TryAcquireOrActivate();
                exitCode = !acquired && foregroundRequests == 1 ? 0 : 19;
                return true;
            }
#endif
            return false;
        }
#if DEVICE_WINDOWS
        private static void LockedSource()
        {
            string root = Root(), source = Path.Combine(root, "Osiris"); Directory.CreateDirectory(source);
            try
            {
                string original = Path.Combine(source, "settings.json"); File.WriteAllText(original, "original settings");
                string destination = Path.Combine(root, "DeviceCompanion");
                using (var locked = new FileStream(original, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Expect<IOException>(() => AppPaths.InitializeDataDirectory(root));
                Check(!File.Exists(Path.Combine(destination, ".legacy-migration-complete")), "unreadable source cannot commit migration");
                Check(Directory.GetFiles(destination, ".migration-*.tmp").Length == 0, "failed read removes temporary artifacts");
                AppPaths.InitializeDataDirectory(root);
                Check(File.ReadAllText(Path.Combine(destination, "settings.json")) == "original settings", "released source retries without data loss");
            }
            finally { Directory.Delete(root, true); }
        }
        private static void MigrationLinks()
        {
            // Junctions require neither Developer Mode nor symbolic-link privilege on Windows.
            foreach (string location in new[] { "source", "destination", "entry", "nested-target" })
            {
                string root = Root(); Directory.CreateDirectory(root);
                string outside = Path.Combine(root, "outside"); Directory.CreateDirectory(outside);
                string source = Path.Combine(root, "Osiris"), destination = Path.Combine(root, "DeviceCompanion");
                string link = location == "source" ? source : location == "destination" ? destination :
                    location == "entry" ? Path.Combine(source, "backups") : Path.Combine(destination, "backups");
                Directory.CreateDirectory(Path.GetDirectoryName(link));
                if (location == "nested-target") Directory.CreateDirectory(Path.Combine(source, "backups"));
                File.WriteAllText(Path.Combine(outside, "sentinel"), "do not migrate");
                try
                {
                    var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    start.ArgumentList.Add("/c"); start.ArgumentList.Add("mklink"); start.ArgumentList.Add("/J"); start.ArgumentList.Add(link); start.ArgumentList.Add(outside);
                    using (var process = Process.Start(start))
                    {
                        Check(process.WaitForExit(5000) && process.ExitCode == 0, "isolated junction fixture created");
                    }
                    Expect<IOException>(() => AppPaths.InitializeDataDirectory(root));
                    Check(File.ReadAllText(Path.Combine(outside, "sentinel")) == "do not migrate", "linked data is never changed");
                    Check(!File.Exists(Path.Combine(destination, ".legacy-migration-complete")), "link failure leaves no completion marker");
                }
                finally
                {
                    if (Directory.Exists(link)) Directory.Delete(link);
                    Directory.Delete(root, true);
                }
            }
        }
        private static void StartupMigration()
        {
            string keyPath = @"Software\DeviceCompanion.Verifier\" + Guid.NewGuid().ToString("N");
            string executable = Path.Combine(Root(), "DeviceCompanion.exe");
            string folder = Path.GetDirectoryName(executable);
            string predecessor = "\"" + Path.Combine(folder, "HrebosCompanion.exe") + "\" --tray";
            string oldest = "\"" + Path.Combine(folder, "OsirisCompanion.exe") + "\" --tray";
            var startup = new WindowsStartupRegistration(Registry.CurrentUser, keyPath, executable);
            try
            {
                Check(!startup.Enabled, "missing registry key is disabled"); startup.MigrateOwnedLegacy();
                using (var missing = Registry.CurrentUser.OpenSubKey(keyPath)) Check(missing == null, "migration never creates absent key");
                using var key = Registry.CurrentUser.CreateSubKey(keyPath);
                key.SetValue("HrebosCompanion", "foreign command");
                key.SetValue("OsirisCompanion", "foreign command");
                startup.MigrateOwnedLegacy();
                Check(key.GetValue("DeviceCompanion") == null && (string)key.GetValue("HrebosCompanion") == "foreign command" &&
                    (string)key.GetValue("OsirisCompanion") == "foreign command", "unowned legacy entries stay untouched");
                key.SetValue("HrebosCompanion", predecessor);
                key.SetValue("OsirisCompanion", oldest);
                foreach (object conflict in new object[] { "foreign current", 42 })
                {
                    key.SetValue("DeviceCompanion", conflict); startup.MigrateOwnedLegacy();
                    Check(Equals(key.GetValue("DeviceCompanion"), conflict) && (string)key.GetValue("HrebosCompanion") == predecessor &&
                        (string)key.GetValue("OsirisCompanion") == oldest, "conflicting current value prevents legacy deletion");
                }
                key.DeleteValue("DeviceCompanion"); startup.MigrateOwnedLegacy();
                Check(startup.Enabled && key.GetValue("HrebosCompanion") == null && key.GetValue("OsirisCompanion") == null,
                    "owned migration enables the new name only after readback and removes both legacy values");
                Check(key.GetValueKind("DeviceCompanion") == RegistryValueKind.String, "startup command stored as string");
                key.SetValue("HrebosCompanion", predecessor.ToUpperInvariant());
                key.SetValue("DeviceCompanion", WindowsStartupRegistration.BuildCommand(executable).ToUpperInvariant());
                startup.MigrateOwnedLegacy();
                Check(startup.Enabled && key.GetValue("HrebosCompanion") == null, "case-insensitive already-owned current entry completes migration");
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(keyPath, false); }
        }
        private static void StartupEnableDisable()
        {
            string keyPath = @"Software\DeviceCompanion.Verifier\" + Guid.NewGuid().ToString("N");
            string executable = Path.Combine(Root(), "DeviceCompanion.exe");
            var startup = new WindowsStartupRegistration(Registry.CurrentUser, keyPath, executable);
            try
            {
                startup.SetEnabled(true); Check(startup.Enabled, "explicit opt-in roundtrips through isolated registry");
                using var key = Registry.CurrentUser.OpenSubKey(keyPath, true);
                key.SetValue("HrebosCompanion", "unowned"); startup.SetEnabled(false);
                Check(!startup.Enabled && (string)key.GetValue("HrebosCompanion") == "unowned", "disable keeps unrelated legacy startup");
                string folder = Path.GetDirectoryName(executable);
                key.SetValue("HrebosCompanion", "\"" + Path.Combine(folder, "HrebosCompanion.exe") + "\" --tray");
                key.SetValue("OsirisCompanion", "\"" + Path.Combine(folder, "OsirisCompanion.exe") + "\" --tray");
                startup.SetEnabled(true); startup.SetEnabled(false);
                Check(!startup.Enabled && key.GetValue("HrebosCompanion") == null && key.GetValue("OsirisCompanion") == null,
                    "disable removes same-installation legacy registrations");
                startup.SetEnabled(false); Check(!startup.Enabled, "repeated disable remains disabled");
                foreach (string invalid in new string[] { null, "", "DeviceCompanion.exe", Path.Combine(Root(), "other.exe") })
                {
                    var rejected = new WindowsStartupRegistration(Registry.CurrentUser, keyPath, invalid);
                    Expect<IOException>(() => rejected.SetEnabled(true));
                    Check(key.GetValue("DeviceCompanion") == null, "invalid executable cannot write startup");
                }
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(keyPath, false); }
        }
        private static WindowsSingleInstanceService Instance(string prefix, Action foreground = null) =>
            new(prefix + ".current", prefix + ".activate", foreground ?? (() => { }));
        private static void InstanceActivationLifecycle()
        {
            string prefix = "Local\\DeviceCompanionVerify." + Guid.NewGuid().ToString("N");
            using var delivered = new ManualResetEventSlim();
            using (var owner = Instance(prefix))
            {
                Check(owner.TryAcquireOrActivate(), "first instance owns the isolated identity");
                Expect<InvalidOperationException>(() => owner.TryAcquireOrActivate());
                Action handler = delivered.Set; owner.ActivationRequested += handler;
                var start = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, CreateNoWindow = true };
                if (String.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
                    start.ArgumentList.Add(typeof(DesktopLifecycleTests).Assembly.Location);
                start.ArgumentList.Add("--windows-instance-child"); start.ArgumentList.Add(prefix);
                using (var process = Process.Start(start))
                {
                    bool exited = process.WaitForExit(10000);
                    if (!exited) process.Kill(true);
                    Check(exited && process.ExitCode == 0, "separate process yields and requests activation instead of ownership");
                }
                Check(delivered.Wait(5000), "native event reaches owner's activation subscriber");
                owner.ActivationRequested -= handler;
            }
            using var replacement = Instance(prefix);
            Check(replacement.TryAcquireOrActivate(), "disposing owner releases the native identity");
            replacement.Dispose(); // Consumer shutdown may dispose twice.
        }
        private static string ToastText(ProfileToast toast) => toast.GetLogicalDescendants().OfType<TextBlock>().Single().Text;
        private static void ToastLifecycle()
        {
            ObservationLifecycleTests.EnsureHeadless();
            var native = new ToastNative { Area = (new PixelRect(100, 200, 1200, 800), 2) };
            var timer = new ToastTimer();
            using var toast = new ProfileToast(native, timer);
            toast.ShowProfile("*", true);
            Check(toast.IsVisible && ToastText(toast) == L.Get("Core.ProfileActive", L.Get("Core.DefaultProfile")), "show renders localized default profile state");
            Check(!toast.ShowActivated && !toast.ShowInTaskbar && !toast.Focusable && !toast.IsHitTestVisible && toast.Topmost && !toast.CanResize, "toast never requests focus, taskbar entry or pointer interception");
            Check(toast.MaxWidth == 564 && toast.MaxHeight == 364, "working-area constraints honor screen scaling");
            Check(native.Style == (8 | 0x08000000 | 0x20 | 0x80 | 0x80000) && native.OpacityCalls == 2, "passive styles preserve existing native bits before and after show");
            Check(native.Flags == 0x50 && native.X + native.Width == 1282 && native.Y + native.Height == 982 && native.Shows == 1, "position uses bottom-right margin and nonactivation flags");
            Check(timer.Running && timer.Duration == TimeSpan.FromMilliseconds(1800), "profile starts the production feedback duration");
            timer.Advance(TimeSpan.FromMilliseconds(1700));
            Check(toast.IsVisible, "feedback remains visible before expiry");
            toast.ShowProfile("editor.exe", false);
            Check(ToastText(toast) == L.Get("Core.ProfilePaused", "editor.exe") && native.Shows == 2, "subsequent profile replaces visible feedback");
            timer.Advance(TimeSpan.FromMilliseconds(100));
            Check(toast.IsVisible && timer.Starts == 2, "replacement restarts expiry instead of retaining the previous deadline");
            timer.Advance(TimeSpan.FromMilliseconds(1699));
            Check(toast.IsVisible, "replacement stays visible until its own deadline");
            timer.Advance(TimeSpan.FromMilliseconds(1));
            Check(!toast.IsVisible && !timer.Running, "timer event invokes the production hide handler and stops scheduling");
            toast.ShowProfile("editor.exe", true); toast.HideOverlay();
            Check(!toast.IsVisible && !timer.Running, "explicit hide ends overlay and cancels expiry immediately");
            toast.ShowProfile("editor.exe", true);
            Check(timer.Running, "reshowing feedback schedules expiry again");
            toast.Dispose(); int shows = native.Shows;
            Check(!timer.Running && timer.Subscribers == 0, "dispose cancels expiry and removes timer callback");
            timer.Advance(TimeSpan.FromSeconds(10));
            toast.ShowProfile("ignored", true); toast.HideOverlay(); toast.Dispose();
            Check(!toast.IsVisible && native.Shows == shows && !timer.Running, "disposed overlay cannot be resurrected or rescheduled");
        }
        private static void ToastFallbacks()
        {
            ObservationLifecycleTests.EnsureHeadless();
            var native = new ToastNative();
            using (var toast = new ProfileToast(native))
            {
                toast.ShowProfile("no-screen", true);
                Check(toast.IsVisible && native.Shows == 1 && native.Positions == 0, "screen absence still shows passive feedback without invented placement");
            }
            native = new ToastNative { NativeHandle = IntPtr.Zero, Area = (new PixelRect(0, 0, 20, 20), 2) };
            using (var toast = new ProfileToast(native))
            {
                toast.ShowProfile("no-handle", false);
                Check(toast.IsVisible && native.Shows == 0 && native.OpacityCalls == 0 && native.Positions == 0, "missing native handle leaves headless window visible without native calls");
                Check(toast.MaxWidth == 1 && toast.MaxHeight == 1, "tiny working area constraints never become negative");
            }
        }
        private sealed class ToastTimer : IProfileToastTimer
        {
            private EventHandler tick;
            private TimeSpan remaining;
            internal bool Running;
            internal int Starts, Subscribers;
            internal TimeSpan Duration;
            public event EventHandler Tick
            {
                add { tick += value; Subscribers++; }
                remove { tick -= value; Subscribers--; }
            }
            public void Start(TimeSpan duration) { Duration = remaining = duration; Running = true; Starts++; }
            public void Stop() => Running = false;
            internal void Advance(TimeSpan elapsed)
            {
                if (!Running) return;
                remaining -= elapsed;
                if (remaining <= TimeSpan.Zero) tick?.Invoke(this, EventArgs.Empty);
            }
        }
        private sealed class ToastNative : IProfileToastNative
        {
            internal (PixelRect Area, double Scaling)? Area;
            internal IntPtr NativeHandle = new(123);
            internal int Style = 8, OpacityCalls, Shows, Positions, X, Y, Width, Height;
            internal uint Flags;
            public (PixelRect Area, double Scaling)? WorkingArea(Window window) => Area;
            public IntPtr Handle(Window window) => NativeHandle;
            public int GetExtendedStyle(IntPtr handle) => Style;
            public void SetExtendedStyle(IntPtr handle, int style) => Style = style;
            public void SetOpacity(IntPtr handle) => OpacityCalls++;
            public void Position(IntPtr handle, int x, int y, int width, int height, uint flags)
            { Positions++; X = x; Y = y; Width = width; Height = height; Flags = flags; }
            public void ShowWithoutActivation(IntPtr handle) => Shows++;
        }
#endif
    }
}
