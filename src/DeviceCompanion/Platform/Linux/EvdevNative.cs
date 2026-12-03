// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DeviceCompanion
{
    internal static class EvdevNative
    {
        internal const int NonBlockingRead = 0x800 | 0x80000; // O_RDONLY | O_NONBLOCK | O_CLOEXEC
        [DllImport("libc", SetLastError = true, EntryPoint = "open")]
        internal static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
        [DllImport("libc", SetLastError = true, EntryPoint = "close")]
        internal static extern int Close(int fd);
        [DllImport("libc", SetLastError = true, EntryPoint = "read")]
        internal static extern nint Read(EvdevHandle fd, [Out] byte[] data, nuint count);
        [DllImport("libc", SetLastError = true, EntryPoint = "ioctl")]
        internal static extern int Ioctl(EvdevHandle fd, nuint request, [Out] byte[] data);
        [DllImport("libc", SetLastError = true, EntryPoint = "fstat")]
        private static extern int Fstat(EvdevHandle fd, [Out] byte[] stat);
        internal static nuint ReadRequest(int number, int bytes) => (nuint)(0x80000000U | ((uint)bytes << 16) | (0x45U << 8) | (uint)number);
        internal static string DeviceSysPath(EvdevHandle fd)
        {
            // Supported ABI is Linux x86_64; stat.st_mode=24, st_rdev=40.
            byte[] stat = new byte[144];
            if (Fstat(fd, stat) != 0) throw new System.IO.IOException("fstat", new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError()));
            if ((BinaryPrimitives.ReadUInt32LittleEndian(stat.AsSpan(24)) & 0xF000) != 0x2000)
                throw new System.IO.IOException("Not a character device");
            ulong dev = BinaryPrimitives.ReadUInt64LittleEndian(stat.AsSpan(40));
            ulong major = ((dev >> 8) & 0xFFF) | ((dev >> 32) & 0xFFFFF000);
            ulong minor = (dev & 0xFF) | ((dev >> 12) & 0xFFFFFF00);
            return "/sys/dev/char/" + major + ":" + minor;
        }
        internal static bool Bit(byte[] bits, int bit) => bit >= 0 && bit / 8 < bits.Length && (bits[bit / 8] & (1 << (bit % 8))) != 0;
    }
    internal sealed class EvdevHandle : SafeHandleMinusOneIsInvalid
    {
        internal EvdevHandle(int fd, bool ownsHandle = true) : base(ownsHandle) { SetHandle((IntPtr)fd); }
        protected override bool ReleaseHandle() => EvdevNative.Close(handle.ToInt32()) == 0;
    }
}
