// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DeviceCompanion
{
    internal static class LinuxRuntimeDirectory
    {
        internal const int NoFollow = 0x20000, CloseOnExec = 0x80000;
        internal static string GetPath() => GetPath(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"),
            Environment.GetEnvironmentVariable("XDG_DATA_HOME"), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Path.Combine("/tmp", "device-companion-" + GetUid().ToString(System.Globalization.CultureInfo.InvariantCulture)));

        internal static string GetPath(string root, string dataRoot, string home, string fallback)
        {
            string path = !string.IsNullOrEmpty(root) && Path.IsPathFullyQualified(root)
                ? Path.Combine(root, "DeviceCompanion")
                : Path.Combine(AppPaths.ResolveLinuxDataRoot(dataRoot, home), "runtime");
            if (Encoding.UTF8.GetByteCount(Path.Combine(path, "activate.sock")) > 107 || Path.GetFullPath(path).StartsWith("/mnt/", StringComparison.Ordinal))
                path = fallback;
            EnsurePrivateDirectory(path);
            return path;
        }

        internal static void EnsurePrivateDirectory(string path)
        {
            path = Path.GetFullPath(path);
            string parent = Path.GetDirectoryName(path);
            EnsureDirectoryAncestors(parent);
            if (Mkdir(path, 0x1c0) != 0 && Marshal.GetLastPInvokeError() != 17) throw UnsafePath(path);
            using var handle = OpenChecked(path, 0x10000 | NoFollow | CloseOnExec, 0);
            if (FStat(handle.DangerousGetHandle().ToInt32(), out var value) != 0 || value.Uid != GetUid() || (value.Mode & 0xf000) != 0x4000 || (value.Mode & 0x1ff) != 0x1c0)
                throw UnsafePath(path);
        }

        internal static SafeFileHandle OpenLock(string fileName) => OpenLockIn(GetPath(), fileName);
        internal static SafeFileHandle OpenLockIn(string directory, string fileName)
        {
            if (Path.GetFileName(fileName) != fileName || string.IsNullOrEmpty(fileName)) throw new ArgumentException(nameof(fileName));
            EnsurePrivateDirectory(directory);
            string path = Path.Combine(directory, fileName);
            var handle = OpenChecked(path, 2 | 0x40 | NoFollow | CloseOnExec, 0x180);
            if (FStat(handle.DangerousGetHandle().ToInt32(), out var value) != 0 || value.Uid != GetUid() || (value.Mode & 0xf000) != 0x8000 || (value.Mode & 0x1ff) != 0x180 || value.Links != 1)
            { handle.Dispose(); throw UnsafePath(path); }
            return handle;
        }

        internal static void RemoveOwnedSocket(string path)
        {
            if (LStat(path, out var value) != 0)
            { if (Marshal.GetLastPInvokeError() == 2) return; throw UnsafePath(path); }
            if (value.Uid != GetUid() || (value.Mode & 0xf000) != 0xc000 || value.Links != 1) throw UnsafePath(path);
            if (Unlink(path) != 0) throw UnsafePath(path);
        }
        private static SafeFileHandle OpenChecked(string path, int flags, uint mode)
        {
            int fd = Open(path, flags, mode);
            if (fd < 0) throw UnsafePath(path);
            return new SafeFileHandle(new IntPtr(fd), true);
        }
        internal static void EnsureDirectoryAncestors(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            EnsureDirectoryAncestors(Path.GetDirectoryName(path));
            if (LStat(path, out var facts) != 0)
            {
                if (Marshal.GetLastPInvokeError() != 2 || (Mkdir(path, 0x1c0) != 0 && Marshal.GetLastPInvokeError() != 17)) throw UnsafePath(path);
                if (LStat(path, out facts) != 0) throw UnsafePath(path);
            }
            if ((facts.Mode & 0xf000) != 0x4000 || (facts.Uid != 0 && facts.Uid != GetUid()) ||
                ((facts.Mode & 0x12) != 0 && (facts.Mode & 0x200) == 0)) throw UnsafePath(path);
        }
        private static IOException UnsafePath(string path) => new IOException(L.Get("Desktop.UnsafePath", path));
        // Linux x86_64 stat; Linux builds are explicitly linux-x64.
        [StructLayout(LayoutKind.Explicit, Size = 144)]
        private struct Stat
        {
            [FieldOffset(16)] internal ulong Links;
            [FieldOffset(24)] internal uint Mode;
            [FieldOffset(28)] internal uint Uid;
        }
        [DllImport("libc", EntryPoint = "geteuid")] internal static extern uint GetUid();
        [DllImport("libc", EntryPoint = "mkdir", SetLastError = true)] private static extern int Mkdir(string path, uint mode);
        [DllImport("libc", EntryPoint = "open", SetLastError = true)] private static extern int Open(string path, int flags, uint mode);
        [DllImport("libc", EntryPoint = "fstat", SetLastError = true)] private static extern int FStat(int fd, out Stat facts);
        [DllImport("libc", EntryPoint = "lstat", SetLastError = true)] private static extern int LStat(string path, out Stat facts);
        [DllImport("libc", EntryPoint = "unlink", SetLastError = true)] private static extern int Unlink(string path);
        [DllImport("libc", EntryPoint = "flock", SetLastError = true)] internal static extern int Flock(int fd, int operation);
    }
}
