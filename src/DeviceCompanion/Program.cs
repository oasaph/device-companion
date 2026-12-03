// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Threading;
using Avalonia;

namespace DeviceCompanion
{
    internal static class Program
    {
        internal static ISingleInstanceService Instance;
        [STAThread]
        private static void Main(string[] args)
        {
            Environment.ExitCode = Run(args, PlatformServices.Current.CreateInstanceService,
                arguments => BuildAvaloniaApp().StartWithClassicDesktopLifetime(arguments), Console.Error);
        }
        public static AppBuilder BuildAvaloniaApp() { return AppBuilder.Configure<App>().UsePlatformDetect(); }
        internal static int Run(string[] args, Func<ISingleInstanceService> createInstance, Action<string[]> start, System.IO.TextWriter errors)
        {
            L.Configure("system");
            try
            {
                using (Instance = createInstance())
                {
                    if (Instance.TryAcquireOrActivate()) start(args);
                }
                return 0;
            }
            catch (Exception error)
            {
                errors.WriteLine(L.Get("Core.StartFailedBody", error.Message));
                return 1;
            }
            finally { Instance = null; }
        }
    }
}
