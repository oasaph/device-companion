// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Diagnostics;
using System.Text;

namespace DeviceCompanion
{
    public static class DesktopPlatformTests
    {
        public static void Run()
        {
            TestCases.Run("desktop.activation.queue", QueuedActivation);
            var platform = PlatformServices.Current;
            Check(platform.Hid != null && platform.Startup != null, "non-GUI composition requires neither Program nor Avalonia");
#if DEVICE_LINUX
            Check(!platform.CloseToTray && !platform.SupportsMappings && platform.RequiresContinuousSessionForWrites, "Linux capability policy");
            Check(platform.CreateMappingController() == null, "Linux has no mapping controller");
            Check(platform.SystemMotionAllowed, "Linux explicit animation preference has no fabricated desktop query");
            TestCases.Run("desktop.paths", Paths);
            TestCases.Run("desktop.startup.ownership", StartupOwnership);
            TestCases.Run("desktop.runtime.activation", RuntimeSafetyAndActivation);
            TestCases.Run("desktop.activation.invalid-client-process", InvalidClientsAndProcess);
            TestCases.Run("desktop.runtime.fallback", RuntimeFallback);
#else
            Check(platform.CloseToTray && platform.SupportsMappings && !platform.RequiresContinuousSessionForWrites, "Windows capability policy");
#endif
        }
        public static bool TryRunChild(string[] args, out int exitCode)
        {
            exitCode = 0;
#if DEVICE_LINUX
            if (args.Length == 2 && args[0] == "--activation-child")
            {
                using var child = new LinuxSingleInstanceService(args[1]);
                exitCode = child.TryAcquireOrActivate() ? 2 : 0;
                return true;
            }
#endif
            return false;
        }

        private static void Check(bool condition, string message)
        { if (!condition) throw new InvalidOperationException("Desktop platform regression: " + message); }
        private static void QueuedActivation()
        {
            var queue = new ActivationQueue();
            queue.Signal(); queue.Signal();
            int received = 0;
            Action handler = () => received++;
            queue.Requested += handler;
            Check(received == 1, "early activations coalesce and reach first GUI subscriber");
            queue.Signal(); Check(received == 2, "subscribed activation delivered");
            queue.Requested -= handler;
        }
#if DEVICE_LINUX
        private static void Paths()
        {
            Check(AppPaths.ResolveLinuxDataRoot("/var/tmp/data", "/home/test") == "/var/tmp/data/DeviceCompanion", "absolute XDG data root");
            Check(AppPaths.ResolveLinuxDataRoot(null, "/home/test") == "/home/test/.local/share/DeviceCompanion", "unset XDG data root");
            Check(AppPaths.ResolveLinuxDataRoot("relative", "/home/test") == "/home/test/.local/share/DeviceCompanion", "relative XDG data ignored");
            Check(AppPaths.ResolveLinuxConfigRoot("relative", "/home/test") == "/home/test/.config", "relative config root ignored");
            Check(AppPaths.ResolveLinuxConfigRoot("/var/tmp/config", "/home/test") == "/var/tmp/config", "absolute config root");
        }
        private static void StartupOwnership()
        {
            string root = Path.Combine(Path.GetTempPath(), "device-companion-desktop-" + Guid.NewGuid().ToString("N"));
            try
            {
                string executable = Path.Combine(root, "app space % quote\" dollar$ slash\\", "DeviceCompanion");
                var registration = new LinuxStartupRegistration(root, executable);
                Check(!registration.Enabled, "startup opt-in by default");
                registration.SetEnabled(true);
                Check(registration.Enabled, "owned startup enabled");
                string path = Path.Combine(root, "autostart", "device-companion.desktop");
                string text = File.ReadAllText(path);
                string expected = "[Desktop Entry]\nType=Application\nName=Device Companion\nExec=\"" + root +
                    "/app space %% quote" + new string('\\', 2) + "\" dollar" + new string('\\', 2) + "$ slash" +
                    new string('\\', 4) + "/DeviceCompanion\"\nTerminal=false\nX-DeviceCompanion-Owned=true\n";
                Check(text == expected, "complete desktop-entry serialization including escape layers and visible startup");
                ExpectIo(() => LinuxStartupRegistration.BuildEntry("/tmp/not=executable"), "equals sign is forbidden in Exec program name");
                var moved = new LinuxStartupRegistration(root, Path.Combine(root, "new", "DeviceCompanion"));
                Check(!moved.Enabled, "moving app requires re-enabling");
                moved.SetEnabled(true); Check(moved.Enabled && !registration.Enabled, "owned entry updates after move");
                moved.SetEnabled(false); Check(!File.Exists(path), "owned entry removed on disable");
                File.WriteAllText(path, "[Desktop Entry]\nType=Application\nName=Other\nExec=other\n");
                string original = File.ReadAllText(path);
                ExpectIo(() => registration.SetEnabled(true), "unowned startup not overwritten");
                ExpectIo(() => registration.SetEnabled(false), "unowned startup not deleted");
                Check(File.ReadAllText(path) == original, "unowned startup unchanged");
                File.Delete(path);
                string target = Path.Combine(root, "unowned"); File.WriteAllText(target, "unowned");
                File.CreateSymbolicLink(path, target);
                ExpectIo(() => registration.SetEnabled(true), "symlink startup rejected");
                Check(File.ReadAllText(target) == "unowned", "symlink target unchanged");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
        private static void RuntimeSafetyAndActivation()
        {
            string root = Path.Combine(Path.GetTempPath(), "device-companion-runtime-test-" + Guid.NewGuid().ToString("N"));
            LinuxRuntimeDirectory.EnsurePrivateDirectory(root);
            try
            {
                Check(File.GetUnixFileMode(root) == (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute), "runtime directory is0700");
                string linked = Path.Combine(root, "linked"); Directory.CreateSymbolicLink(linked, root);
                ExpectIo(() => LinuxRuntimeDirectory.EnsurePrivateDirectory(linked), "runtime symlink rejected");
                Directory.Delete(linked);
                string unsafeMode = Path.Combine(root, "public"); Directory.CreateDirectory(unsafeMode);
                File.SetUnixFileMode(unsafeMode, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.OtherRead);
                ExpectIo(() => LinuxRuntimeDirectory.EnsurePrivateDirectory(unsafeMode), "existing permissive runtime rejected");
                string socket = Path.Combine(root, "activate.sock");
                using (var stale = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified)) stale.Bind(new UnixDomainSocketEndPoint(socket));
                using (var owner = new LinuxSingleInstanceService(root))
                {
                    Check(owner.TryAcquireOrActivate(), "first owner acquires lock and replaces owned stale socket");
                    string lockTarget = Path.Combine(root, "other-lock"); File.WriteAllText(lockTarget, "preserve");
                    string linkedLock = Path.Combine(root, "linked.lock"); File.CreateSymbolicLink(linkedLock, lockTarget);
                    ExpectIo(() => { using var rejected = LinuxRuntimeDirectory.OpenLockIn(root, "linked.lock"); }, "lock symlink rejected");
                    Check(File.ReadAllText(lockTarget) == "preserve", "lock symlink target retained");
                    File.Delete(linkedLock);
                    using var notified = new ManualResetEventSlim();
                    owner.ActivationRequested += () => notified.Set();
                    using (var second = new LinuxSingleInstanceService(root)) Check(!second.TryAcquireOrActivate(), "second instance activates rather than owning");
                    Check(notified.Wait(2500), "activation reaches existing owner");
                    Check(File.Exists(socket), "non-owner disposal preserves owner socket");
                    Check(File.GetUnixFileMode(socket) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "socket mode0600");
                }
                Check(!File.Exists(socket), "owner removes socket on shutdown");
                File.WriteAllText(socket, "unrelated");
                using (var blocked = new LinuxSingleInstanceService(root)) ExpectIo(() => blocked.TryAcquireOrActivate(), "only stale sockets may be removed");
                Check(File.ReadAllText(socket) == "unrelated", "non-socket artifact retained");
            }
            finally { Directory.Delete(root, true); }
        }
        private static void InvalidClientsAndProcess()
        {
            string root = Path.Combine(Path.GetTempPath(), "device-companion-ipc-" + Guid.NewGuid().ToString("N"));
            LinuxRuntimeDirectory.EnsurePrivateDirectory(root);
            try
            {
                using var owner = new LinuxSingleInstanceService(root);
                Check(owner.TryAcquireOrActivate(), "activation owner starts");
                int activations = 0;
                using var received = new ManualResetEventSlim();
                owner.ActivationRequested += () => { Interlocked.Increment(ref activations); received.Set(); };
                string socket = Path.Combine(root, "activate.sock");
                foreach (string malformed in new[] { "", "activate", "ACTIVATE\n", "activate\nextra", "1234567890123456" })
                {
                    using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                    client.Connect(new UnixDomainSocketEndPoint(socket));
                    byte[] bytes = Encoding.UTF8.GetBytes(malformed);
                    int sent = 0;
                    while (sent < bytes.Length) sent += client.Send(bytes.AsSpan(sent));
                    client.Shutdown(SocketShutdown.Send);
                }
                var start = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
                if (String.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
                    start.ArgumentList.Add(typeof(DesktopPlatformTests).Assembly.Location);
                start.ArgumentList.Add("--activation-child"); start.ArgumentList.Add(root);
                using (var child = Process.Start(start))
                {
                    try
                    {
                        Check(child.WaitForExit(10000), "activation child exits within deadline");
                        Check(child.ExitCode == 0, "independent process activates owner instead of acquiring: " + child.StandardError.ReadToEnd());
                    }
                    finally { if (!child.HasExited) { child.Kill(true); child.WaitForExit(); } }
                }
                Check(received.Wait(2500) && Volatile.Read(ref activations) == 1, "invalid clients never activate and cannot prevent next valid process");
                Check(File.Exists(socket), "child disposal preserves owner socket");
            }
            finally { Directory.Delete(root, true); }
        }

        private static void RuntimeFallback()
        {
            string root = Path.Combine(Path.GetTempPath(), "device-companion-path-" + Guid.NewGuid().ToString("N"));
            try
            {
                string data = Path.Combine(root, "data"), home = Path.Combine(root, "home"), fallback = Path.Combine(root, "short");
                string ordinary = LinuxRuntimeDirectory.GetPath(Path.Combine(root, "run"), data, home, fallback);
                Check(ordinary == Path.Combine(root, "run", "DeviceCompanion"), "absolute runtime root used");
                string relative = LinuxRuntimeDirectory.GetPath("relative", data, home, fallback);
                Check(relative == Path.Combine(data, "DeviceCompanion", "runtime"), "relative runtime falls back to private data child");
                string longRoot = Path.Combine(root, new string('x', 108));
                Check(LinuxRuntimeDirectory.GetPath(longRoot, data, home, fallback) == fallback, "socket byte limit chooses short fallback");
                Check(!Directory.Exists(longRoot), "overlong rejected candidate not created");
                Check(LinuxRuntimeDirectory.GetPath("/mnt/c/unsafe", data, home, fallback) == fallback, "mounted Windows path never owns socket");
                using (var owner = new LinuxSingleInstanceService(fallback)) Check(owner.TryAcquireOrActivate(), "selected fallback supports actual lock and socket lifecycle");
                Directory.Delete(fallback, true);
                Directory.CreateSymbolicLink(fallback, ordinary);
                ExpectIo(() => LinuxRuntimeDirectory.GetPath(longRoot, data, home, fallback), "fallback symlink rejected rather than followed");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        private static void ExpectIo(Action action, string message)
        {
            try { action(); }
            catch (IOException) { return; }
            throw new InvalidOperationException("Desktop platform regression: " + message);
        }
#endif
    }
}
