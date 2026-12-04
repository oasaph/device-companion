// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DeviceCompanion
{
    internal static class ApplicationBehaviorTests
    {
        internal static void Run()
        {
            ObservationLifecycleTests.EnsureHeadless();
            TestCases.Run("application.process-ownership", ProcessOwnership);
            TestCases.Run("application.recovery-and-startup-failures", Startup);
            TestCases.Run("application.localized-scrollbar-controls", Scrollbars);
            TestCases.Run("application.theme-palette", ThemePalette);
            TestCases.Run("icons.stage-charge-and-unknown-rendering", Icons);
        }
        private static void ProcessOwnership()
        {
            foreach (bool owner in new[] { false, true })
            foreach (bool fail in new[] { false, true })
            {
                var instance = new Instance { Owner = owner };
                using var errors = new StringWriter();
                int starts = 0;
                string[] args = { "--tray" };
                int result = Program.Run(args, () => instance, actual =>
                {
                    Check(ReferenceEquals(args, actual) && ReferenceEquals(Program.Instance, instance), "Owned startup passes exact arguments and activation service");
                    starts++; if (fail) throw new IOException("startup fixture");
                }, errors);
                Check(starts == (owner ? 1 : 0) && result == (owner && fail ? 1 : 0) && instance.Disposed && Program.Instance == null,
                    "Only owner starts; every exit releases service and reports failure status");
                Check((errors.ToString().Length > 0) == (owner && fail), "Only failed start reports an error");
            }
        }
        private sealed class Instance : ISingleInstanceService
        {
            internal bool Owner, Disposed;
            public event Action ActivationRequested { add { } remove { } }
            public bool TryAcquireOrActivate() => Owner;
            public void Dispose() => Disposed = true;
        }
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
        private static void Startup()
        {
            string language = L.Language;
            try
            {
                foreach (string mode in new[] { "valid", "decline", "recover", "preserve-fails", "initialize-fails", "window-fails" })
                {
                    var life = new Lifetime(); var boundary = new StartupServices(mode);
                    try
                    {
                        var work = App.StartDesktop(new[] { "--tray" }, window => life.MainWindow = window, life.Shutdown, boundary); ShellBehaviorTests.Pump(() => work.IsCompleted); work.GetAwaiter().GetResult();
                        if (mode == "valid" || mode == "recover")
                        {
                            Check(life.MainWindow?.IsVisible == true && boundary.Tray && boundary.Migrated && boundary.Activated, "Successful startup shows selected window and hooks activation");
                            Check(boundary.Preserved == (mode == "recover"), "Only accepted corrupt settings are preserved");
                            Check(boundary.Settings.Enabled == (mode == "valid"), "Recovery starts safe defaults, valid settings retained");
                            Check(boundary.Diagnostics.Snapshot().Any(item => item.Kind == "startup" && item.Level == "info"), "Startup summary is not recorded for the exported report");
                        }
                        else
                        {
                            Check(life.ExitCode == (mode == "decline" ? 0 : 1) && life.MainWindow == null, "Failed/declined startup cannot launch a normal window");
                            Check(boundary.DialogsBoundary.Messages == (mode == "decline" ? 0 : 1), "Failure reports one actionable message");
                            if (mode == "decline") Check(!boundary.Preserved && !boundary.Migrated, "Declining recovery preserves original and startup registration");
                        }
                    }
                    finally { life.MainWindow?.Close(); foreach (var window in boundary.DialogsBoundary.Owners) window.Close(); }
                }
            }
            finally { L.Configure(language); }
        }
        private static void Scrollbars()
        {
            string language = L.Language;
            var window = new Window { Width = 320, Height = 240 };
            try
            {
                L.Configure("pt-BR"); FrameworkLocalization.Install(); FrameworkLocalization.Install();
                foreach (var orientation in new[] { Orientation.Vertical, Orientation.Horizontal })
                {
                    var bar = new ScrollBar { Orientation = orientation, Minimum = 0, Maximum = 100, Value = 30, ViewportSize = 10, Width = 150, Height = 150 };
                    window.Content = bar; window.Show(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
                    var parts = bar.GetVisualDescendants().OfType<Control>().Where(c => c.Name == "PART_LineUpButton" || c.Name == "PART_LineDownButton" || c is Thumb).ToArray();
                    Check(parts.Length >= 3, "Real Fluent scrollbar exposes navigation and thumb");
                    foreach (var part in parts)
                    {
                        string key = part is Thumb ? "Position" : part.Name == "PART_LineUpButton" ? orientation == Orientation.Vertical ? "ScrollUp" : "ScrollLeft" : orientation == Orientation.Vertical ? "ScrollDown" : "ScrollRight";
                        Check(AutomationProperties.GetName(part) == L.Get("Framework.Scroll." + key), "Scrollbar accessible action follows orientation and language");
                    }
                }
            }
            finally { window.Close(); L.Configure(language); FrameworkLocalization.Install(); }
        }
        private static void ThemePalette()
        {
            ObservationLifecycleTests.EnsureHeadless();
            var app = Application.Current;
            try
            {
                Ui.ApplyTheme("dark");
                Check(Ui.IsDark, "dark preference selects dark palette");
                Check(((ISolidColorBrush)Ui.Background).Color == Avalonia.Media.Color.Parse("#151B1F"), "dark background token");
                Check(((ISolidColorBrush)Ui.Ink).Color == Avalonia.Media.Color.Parse("#E7EDEF"), "dark ink token");
                Ui.ApplyTheme("light");
                Check(!Ui.IsDark, "light preference selects light palette");
                Check(((ISolidColorBrush)Ui.Background).Color == Avalonia.Media.Color.Parse("#F5F6F3"), "light background token");
            }
            finally
            {
                app.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
                Ui.SyncTheme(app);
            }
        }
        private static byte[] Icon(int stage, ModePalette.BatteryGauge? mouse, ModePalette.BatteryGauge? headset = null)
        {
            using var bitmap = ModePalette.RenderIcon(stage, mouse, headset);
            Check(bitmap.PixelSize.Width == 32 && bitmap.PixelSize.Height == 32, "Tray icon keeps native dimensions");
            var pixels = new byte[32 * 32 * 4];
            var pinned = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { bitmap.CopyPixels(new PixelRect(0, 0, 32, 32), pinned.AddrOfPinnedObject(), pixels.Length, 128); }
            finally { pinned.Free(); }
            return pixels;
        }
        private static void Icons()
        {
            var unknown = Icon(0, new ModePalette.BatteryGauge(-1, false));
            var empty = Icon(1, new ModePalette.BatteryGauge(0, false));
            var low = Icon(1, new ModePalette.BatteryGauge(10, false));
            var half = Icon(1, new ModePalette.BatteryGauge(50, false));
            var full = Icon(1, new ModePalette.BatteryGauge(100, false));
            var charging = Icon(1, new ModePalette.BatteryGauge(50, true));
            Check(!unknown.SequenceEqual(empty) && !empty.SequenceEqual(low) && !low.SequenceEqual(half) && !half.SequenceEqual(full), "Unknown/empty/partial/full readings have different raster cues");
            Check(!half.SequenceEqual(charging), "Charging adds its distinct cue");
            Check(full.SequenceEqual(Icon(1, new ModePalette.BatteryGauge(120, false))) && empty.SequenceEqual(Icon(1, new ModePalette.BatteryGauge(0, false))), "Out-of-range high percentage clamps to a full gauge");
            for (int stage = 2; stage <= 6; stage++) Check(!half.SequenceEqual(Icon(stage, new ModePalette.BatteryGauge(50, false))), "Stage identification differs from stage one");
            Check(unknown.Where((_, i) => i % 4 == 3).Any(alpha => alpha > 0), "Icons are not blank transparent placeholders");
            var both = Icon(1, new ModePalette.BatteryGauge(50, false), new ModePalette.BatteryGauge(50, false));
            Check(!half.SequenceEqual(both), "A second device splits the gauge instead of being hidden");
            Check(!both.SequenceEqual(Icon(1, new ModePalette.BatteryGauge(50, false), new ModePalette.BatteryGauge(10, false))), "Each gauge half carries its own reading");
            Check(!Icon(1, new ModePalette.BatteryGauge(50, false), new ModePalette.BatteryGauge(50, true)).SequenceEqual(both), "Either device charging raises the cue");
        }
        private sealed class Lifetime
        {
            internal Window MainWindow;
            internal int ExitCode = -1;
            internal void Shutdown(int exitCode) { ExitCode = exitCode; MainWindow?.Close(); }
        }
        private sealed class StartupServices(string mode) : App.StartupBoundary
        {
            internal readonly DialogServices DialogsBoundary = new(mode != "decline");
            internal bool Preserved, Migrated, Activated, Tray;
            internal CompanionSettings Settings;
            internal override ViewDialogs Dialogs => DialogsBoundary;
            internal override void InitializeData() { if (mode == "initialize-fails") throw new IOException("fixture data denied"); }
            internal override CompanionSettings Load() => mode == "valid" || mode == "window-fails" ? new CompanionSettings { Enabled = true, Language = "en" } : throw new InvalidDataException("fixture corrupted settings");
            internal override void PreserveInvalidSettings() { if (mode == "preserve-fails") throw new IOException("fixture cannot preserve"); Preserved = true; }
            internal readonly DiagnosticsState Diagnostics = new DiagnosticsState();
            internal override void MigrateStartup() => Migrated = true;
            internal override DiagnosticsState CreateDiagnostics() => Diagnostics;
            internal override Window CreateWindow(CompanionSettings settings, bool tray, DiagnosticsState diagnostics)
            { if (mode == "window-fails") throw new IOException("fixture window failed"); Settings = settings; Tray = tray; return new Window(); }
            internal override void RegisterActivation(Window window) => Activated = true;
        }
        private sealed class DialogServices(bool accept) : ViewDialogs
        {
            internal readonly List<Window> Owners = new();
            internal int Messages;
            internal override Task<bool> Confirm(Window owner, string title, string message, string acceptLabel = null, string cancelLabel = null) { Owners.Add(owner); return Task.FromResult(accept); }
            internal override Task Message(Window owner, string title, string message) { Owners.Add(owner); Messages++; return Task.CompletedTask; }
        }
    }
}
