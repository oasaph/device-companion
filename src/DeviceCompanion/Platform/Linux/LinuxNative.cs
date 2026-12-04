// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DeviceCompanion
{
    internal static class LinuxNative
    {
        internal const int NonBlock = 0x800, CloseOnExec = 0x80000, NoFollow = 0x20000;
        [StructLayout(LayoutKind.Sequential)] internal struct PollFd { internal int Fd; internal short Events, Revents; }
        [StructLayout(LayoutKind.Sequential)] internal struct RawInfo { internal uint Bus; internal short Vendor, Product; }
        // Linux x86_64 glibc struct stat, not a portable Unix ABI.
        [StructLayout(LayoutKind.Explicit, Size = 144)] internal struct Stat
        {
            [FieldOffset(24)] internal uint Mode;
            [FieldOffset(40)] internal ulong Rdev;
        }
        [DllImport("libc", SetLastError = true)] internal static extern int open(string path, int flags, uint mode = 0);
        [DllImport("libc", SetLastError = true)] internal static extern int close(int fd);
        [DllImport("libc", SetLastError = true)] internal static extern int flock(SafeFileHandle fd, int operation);
        [DllImport("libc", SetLastError = true)] internal static extern int fstat(SafeFileHandle fd, out Stat stat);
        [DllImport("libc", SetLastError = true)] internal static extern int poll(ref PollFd fds, nuint count, int timeout);
        [DllImport("libc", SetLastError = true)] internal static extern nint read(SafeFileHandle fd, [Out] byte[] buffer, nuint length);
        [DllImport("libc", SetLastError = true)] internal static extern nint write(SafeFileHandle fd, byte[] buffer, nuint length);
        [DllImport("libc", SetLastError = true, EntryPoint = "ioctl")] internal static extern int RawInformation(SafeFileHandle fd, nuint request, out RawInfo info);
        [DllImport("libc", SetLastError = true, EntryPoint = "ioctl")] internal static extern int DescriptorSize(SafeFileHandle fd, nuint request, out int size);
        [DllImport("libc", SetLastError = true, EntryPoint = "ioctl")] internal static extern int Descriptor(SafeFileHandle fd, nuint request, byte[] buffer);
        [DllImport("libc", SetLastError = true)] private static extern IntPtr realpath(string path, IntPtr resolved);
        [DllImport("libc")] private static extern void free(IntPtr ptr);
        internal static string Canonical(string path)
        {
            IntPtr p = realpath(path, IntPtr.Zero);
            if (p == IntPtr.Zero) throw Error();
            try { return Marshal.PtrToStringUTF8(p); }
            finally { free(p); }
        }
        internal static SafeFileHandle Open(string path, int flags)
        {
            int fd = open(path, flags);
            if (fd < 0) throw Error();
            return new SafeFileHandle((IntPtr)fd, true);
        }
        internal static IOException Error(int error = 0)
        {
            if (error == 0) error = Marshal.GetLastWin32Error();
            string key = error == 1 || error == 13 ? "Hid.PermissionDenied" : error == 16 || error == 11 ? "Hid.Busy" :
                error == 19 || error == 6 || error == 2 ? "Hid.Disconnected" : "Hid.Failed";
            return new HidAccessException(key, error);
        }
    }
    internal sealed class HidAccessException : IOException, INativeErrorCode
    {
        internal int NativeError { get; }
        int INativeErrorCode.ErrorCode => NativeError;
        internal HidAccessException(string key, int error) : base(L.Get(key), new Win32Exception(error)) { NativeError = error; }
    }
}
