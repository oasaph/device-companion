// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace DeviceCompanion
{
    internal sealed class LinuxSingleInstanceService : ISingleInstanceService
    {
        private static readonly byte[] Request = "activate\n"u8.ToArray();
        private readonly ActivationQueue activation = new();
        private readonly CancellationTokenSource stopped = new();
        private readonly string directory;
        private SafeFileHandle file;
        private Socket listener;
        private Task worker;
        private string socketPath;
        private bool owned, socketOwned, disposed;
        internal LinuxSingleInstanceService() { }
        internal LinuxSingleInstanceService(string directory) { this.directory = directory; }
        public event Action ActivationRequested { add => activation.Requested += value; remove => activation.Requested -= value; }

        public bool TryAcquireOrActivate()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (file != null) throw new InvalidOperationException();
            string root = directory ?? LinuxRuntimeDirectory.GetPath();
            file = LinuxRuntimeDirectory.OpenLockIn(root, "instance.lock");
            socketPath = Path.Combine(root, "activate.sock");
            if (System.Text.Encoding.UTF8.GetByteCount(socketPath) > 107) throw new IOException(L.Get("Desktop.UnsafePath", socketPath));
            if (LinuxRuntimeDirectory.Flock(file.DangerousGetHandle().ToInt32(), 2 | 4) != 0)
            {
                if (Marshal.GetLastPInvokeError() != 11) throw new IOException(L.Get("Desktop.ActivationFailed"));
                var deadline = Stopwatch.StartNew();
                while (deadline.ElapsedMilliseconds < 2000)
                {
                    try
                    {
                        using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(Math.Max(1, 2000 - deadline.ElapsedMilliseconds)));
                        client.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), timeout.Token).AsTask().GetAwaiter().GetResult();
                        int sent = 0;
                        while (sent < Request.Length)
                        {
                            int count = client.SendAsync(Request.AsMemory(sent), SocketFlags.None, timeout.Token).AsTask().GetAwaiter().GetResult();
                            if (count == 0) throw new IOException(L.Get("Desktop.ActivationFailed"));
                            sent += count;
                        }
                        client.Shutdown(SocketShutdown.Send);
                        return false;
                    }
                    catch (Exception error) when (error is SocketException || error is OperationCanceledException) { Thread.Sleep(25); }
                }
                throw new IOException(L.Get("Desktop.ActivationFailed"));
            }
            owned = true;
            LinuxRuntimeDirectory.RemoveOwnedSocket(socketPath);
            listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(socketPath));
            socketOwned = true;
            File.SetUnixFileMode(socketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            listener.Listen(4);
            worker = ListenAsync();
            return true;
        }

        private async Task ListenAsync()
        {
            byte[] bytes = new byte[16];
            while (!stopped.IsCancellationRequested)
            {
                try
                {
                    using var client = await listener.AcceptAsync(stopped.Token).ConfigureAwait(false);
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopped.Token);
                    timeout.CancelAfter(2000);
                    int used = 0;
                    while (used < bytes.Length)
                    {
                        int count = await client.ReceiveAsync(bytes.AsMemory(used), SocketFlags.None, timeout.Token).ConfigureAwait(false);
                        if (count == 0) break;
                        used += count;
                    }
                    if (used == Request.Length && bytes.AsSpan(0, used).SequenceEqual(Request)) activation.Signal();
                }
                catch (OperationCanceledException) { }
                catch (SocketException) when (stopped.IsCancellationRequested) { break; }
                catch (ObjectDisposedException) when (stopped.IsCancellationRequested) { break; }
                catch (SocketException) { /* A failed client does not release the instance lock. */ }
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            stopped.Cancel(); listener?.Dispose();
            try { worker?.GetAwaiter().GetResult(); }
            finally
            {
                try { if (owned && socketOwned && socketPath != null) LinuxRuntimeDirectory.RemoveOwnedSocket(socketPath); }
                finally { file?.Dispose(); stopped.Dispose(); }
            }
        }
    }
}
