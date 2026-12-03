// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Media;

namespace DeviceCompanion
{
    internal interface IStartupRegistration
    {
        bool Enabled { get; }
        void SetEnabled(bool enabled);
    }

    internal interface ISingleInstanceService : IDisposable
    {
        bool TryAcquireOrActivate();
        event Action ActivationRequested;
    }

    // Construction must remain safe for verifier/capture hosts without Avalonia or Program.
    internal sealed class PlatformServices
    {
        private static readonly Lazy<PlatformServices> current = new(() => new PlatformServices());
        private static readonly Lazy<FontFamily> defaultFont = new(() => new FontFamily("Segoe UI"));
        internal static PlatformServices Current => current.Value;
#if DEVICE_WINDOWS
        private readonly Lazy<IHidBackend> hid = new(() => new WindowsHidBackend());
        private readonly Lazy<IStartupRegistration> startup = new(() => new WindowsStartupRegistration());
        internal bool CloseToTray => true;
        internal bool RequiresContinuousSessionForWrites => false;
        internal bool SupportsMappings => true;
        internal bool SystemMotionAllowed => WindowsDesktopPreferences.SystemMotionAllowed;
        internal FontFamily DefaultFont => defaultFont.Value;
        internal IMouseObservationSource CreateMouseObservationSource() => new WindowsMouseObservationSource();
        internal IInputMappingController CreateMappingController() => new InputController();
        internal ISingleInstanceService CreateInstanceService() => new WindowsSingleInstanceService();
#else
        private readonly Lazy<IHidBackend> hid = new(() => new LinuxHidBackend());
        private readonly Lazy<IStartupRegistration> startup = new(() => new LinuxStartupRegistration());
        internal bool CloseToTray => false;
        internal bool RequiresContinuousSessionForWrites => true;
        internal bool SupportsMappings => false;
        internal bool SystemMotionAllowed => true;
        internal FontFamily DefaultFont => FontFamily.Default;
        internal IMouseObservationSource CreateMouseObservationSource() => new LinuxEvdevObservationSource();
        internal IInputMappingController CreateMappingController() => null;
        internal ISingleInstanceService CreateInstanceService() => new LinuxSingleInstanceService();
#endif
        internal IHidBackend Hid => hid.Value;
        internal IStartupRegistration Startup => startup.Value;
        private PlatformServices() { }

        internal void OpenFolder(string path)
        {
            path = Path.GetFullPath(path);
#if DEVICE_WINDOWS
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
#else
            var info = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            info.ArgumentList.Add(path);
            using var process = Process.Start(info) ?? throw new IOException(L.Get("Desktop.OpenFolderFailed"));
            // Launchers normally hand off promptly. Never block the UI awaiting a file manager.
            if (process.WaitForExit(1000) && process.ExitCode != 0)
                throw new IOException(L.Get("Desktop.OpenFolderFailed"));
#endif
        }
    }

    // Retain early requests until the GUI subscribes, without touching a dispatcher here.
    internal sealed class ActivationQueue
    {
        private readonly object gate = new();
        private Action handlers;
        private bool pending;
        internal event Action Requested
        {
            add
            {
                bool deliver;
                lock (gate) { handlers += value; deliver = pending; pending = false; }
                if (deliver) value();
            }
            remove { lock (gate) handlers -= value; }
        }
        internal void Signal()
        {
            Action handler;
            lock (gate) { handler = handlers; if (handler == null) pending = true; }
            handler?.Invoke();
        }
    }
}
