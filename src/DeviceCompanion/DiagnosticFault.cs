// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;

namespace DeviceCompanion
{
    // Exception messages are never exported: they embed data-directory paths.
    // A stable reason slug plus the error codes is enough to diagnose a failure.
    internal static class DiagnosticFault
    {
        internal static string Reason(Exception error) => error switch
        {
            null => "event",
            TimeoutException => "timeout",
            InvalidDataException => "invalid-data",
            UnauthorizedAccessException => "access-denied",
            Win32Exception => "win32",
            ReceiverNotFoundException => "receiver-missing",
            HeadsetOfflineException => "offline",
            ObjectDisposedException => "closed",
            OperationCanceledException => "cancelled",
            IOException => "io",
            InvalidOperationException => "state",
            _ => "failure"
        };

        internal static string Detail(Exception error)
        {
            if (error == null) return "event";
            var text = new StringBuilder(Reason(error))
                .Append(" (hresult=0x").Append(error.HResult.ToString("X8", CultureInfo.InvariantCulture)).Append(')');
            if (error is Win32Exception win32)
                text.Append(" win32=").Append(win32.NativeErrorCode.ToString(CultureInfo.InvariantCulture));
            else if (error is INativeErrorCode native)
                text.Append(" errno=").Append(native.ErrorCode.ToString(CultureInfo.InvariantCulture));
            return text.ToString();
        }
    }
}
