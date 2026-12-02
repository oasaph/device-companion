using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Hrebos
{
    internal static class WindowsDesktopPreferences
    {
        internal static bool SystemMotionAllowed => SystemParametersInfo(0x1042, 0, out bool enabled, 0) && enabled;
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint action, uint parameter, [MarshalAs(UnmanagedType.Bool)] out bool enabled, uint flags);
    }

    internal sealed class WindowsSingleInstanceService : ISingleInstanceService
    {
        private readonly ActivationQueue activation = new();
        private Mutex instance, legacy;
        private EventWaitHandle ready;
        private RegisteredWaitHandle wait;
        private bool instanceOwned, legacyOwned;
        private readonly string mutexName, legacyMutexName, eventName;
        private readonly Action allowForeground;
        internal WindowsSingleInstanceService() : this(InstanceActivation.MutexName, InstanceActivation.LegacyMutexName,
            InstanceActivation.EventName, () => InstanceActivation.AllowSetForegroundWindow(0xffffffff)) { }
        internal WindowsSingleInstanceService(string mutexName, string legacyMutexName, string eventName, Action allowForeground)
        { this.mutexName = mutexName; this.legacyMutexName = legacyMutexName; this.eventName = eventName; this.allowForeground = allowForeground; }
        public event Action ActivationRequested { add => activation.Requested += value; remove => activation.Requested -= value; }
        public bool TryAcquireOrActivate()
        {
            if (instance != null) throw new InvalidOperationException();
            ready = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
            instance = new Mutex(true, mutexName, out instanceOwned);
            legacy = new Mutex(true, legacyMutexName, out legacyOwned);
            if (!instanceOwned || !legacyOwned) { allowForeground(); ready.Set(); return false; }
            wait = ThreadPool.RegisterWaitForSingleObject(ready, (_, _) => activation.Signal(), null, Timeout.Infinite, false);
            return true;
        }
        public void Dispose()
        {
            wait?.Unregister(null);
            ready?.Dispose();
            if (legacyOwned) { legacy.ReleaseMutex(); legacyOwned = false; }
            if (instanceOwned) { instance.ReleaseMutex(); instanceOwned = false; }
            legacy?.Dispose(); instance?.Dispose();
        }
    }
}
