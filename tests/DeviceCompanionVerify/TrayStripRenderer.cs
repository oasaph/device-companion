// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace DeviceCompanion
{
    // Renders the documented tray icon states as one strip so the README and the site
    // show the shipped raster instead of a hand-drawn approximation.
    internal static class TrayStripRenderer
    {
        private const string Option = "--render-tray-strip";
        private const int Width = 280, Height = 64, Slot = 64, Gap = 8;

        private static readonly (int Stage, ModePalette.BatteryGauge? Mouse, ModePalette.BatteryGauge? Headset)[] States =
        {
            (0, null, null),
            (3, new ModePalette.BatteryGauge(55, false), new ModePalette.BatteryGauge(90, false)),
            (1, new ModePalette.BatteryGauge(15, true), null),
            (3, new ModePalette.BatteryGauge(100, false), null)
        };

        internal static bool TryRun(string[] args, out int exit)
        {
            exit = 0;
            // Only this shape is ours; anything else stays with the strict verifier parser.
            if (args.Length != 2 || args[0] != Option || args[1].StartsWith("--", StringComparison.Ordinal)) return false;
            string target = Path.GetFullPath(args[1]);
            L.Configure("system");
            if (Application.Current == null)
                AppBuilder.Configure<Application>().UseSkia()
                    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            using (var bitmap = new RenderTargetBitmap(new PixelSize(Width, Height), new Vector(96, 96)))
            {
                var strip = new Strip();
                strip.Measure(new Size(Width, Height));
                strip.Arrange(new Rect(0, 0, Width, Height));
                bitmap.Render(strip);
                string directory = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                using (var stream = File.Create(target)) bitmap.Save(stream, PngBitmapEncoderOptions.Default);
            }
            Console.WriteLine("Rendered tray strip {0}x{1} to {2}", Width, Height, target);
            return true;
        }

        private sealed class Strip : Control
        {
            public override void Render(DrawingContext context)
            {
                context.FillRectangle(new SolidColorBrush(Color.Parse("#F5F6F3")), new Rect(0, 0, Width, Height));
                for (int index = 0; index < States.Length; index++)
                {
                    var state = States[index];
                    // The shipped icon is 32 px; each slot doubles it so the strip stays legible at document width.
                    using (var icon = ModePalette.RenderIcon(state.Stage, state.Mouse, state.Headset))
                        context.DrawImage(icon, new Rect(0, 0, 32, 32), new Rect(index * (Slot + Gap), 0, Slot, Slot));
                }
            }
        }
    }
}
