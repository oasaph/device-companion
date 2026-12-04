// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace DeviceCompanion
{
    internal static class ModePalette
    {
        internal static readonly Color[] Colors = {
            Color.FromRgb(110, 120, 133), Color.FromRgb(0, 116, 189), Color.FromRgb(0, 132, 106),
            Color.FromRgb(133, 71, 186), Color.FromRgb(187, 100, 0), Color.FromRgb(200, 57, 83), Color.FromRgb(62, 82, 170)
        };
        internal static readonly string[] Names = { L.Get("Views.Palette.Unavailable"), L.Get("Views.Palette.Blue"), L.Get("Views.Palette.Green"), L.Get("Views.Palette.Purple"), L.Get("Views.Palette.Amber"), L.Get("Views.Palette.Rose"), L.Get("Views.Palette.Indigo") };

        // One gauge slot per connected device: the tray must surface a low headset while
        // the mouse is healthy. A negative percent means connected but not yet read.
        internal readonly record struct BatteryGauge(int Percent, bool Charging);

        internal static WindowIcon CreateIcon(int stage, BatteryGauge? mouse, BatteryGauge? headset)
        {
            using var bitmap = RenderIcon(stage, mouse, headset);
            using var stream = new MemoryStream();
            bitmap.Save(stream, PngBitmapEncoderOptions.Default); stream.Position = 0;
            return new WindowIcon(stream);
        }
        internal static RenderTargetBitmap RenderIcon(int stage, BatteryGauge? mouse, BatteryGauge? headset)
        {
            var visual = new StageIcon(stage, mouse, headset);
            visual.Measure(new Size(32, 32)); visual.Arrange(new Rect(0, 0, 32, 32));
            var bitmap = new RenderTargetBitmap(new PixelSize(32, 32), new Vector(96, 96));
            try { bitmap.Render(visual); return bitmap; }
            catch { bitmap.Dispose(); throw; }
        }

        private sealed class StageIcon(int stage, BatteryGauge? mouse, BatteryGauge? headset) : Control
        {
            private static readonly Color Dark = Color.FromRgb(29, 36, 45);
            private static readonly Color Charge = Color.FromRgb(70, 235, 195);
            private static readonly Color Track = Color.FromRgb(103, 119, 136);
            private static readonly Color Unknown = Color.FromRgb(173, 185, 197);
            private static readonly Color Healthy = Color.FromRgb(240, 247, 255);
            private static readonly Color Low = Color.FromRgb(255, 103, 66);
            public override void Render(DrawingContext context)
            {
                // Stage and battery are independent readings: a known stage must survive a
                // missing battery value, and an absent device must not look like an error.
                bool stageKnown = stage != 0;
                var dark = new SolidColorBrush(Dark);
                var edge = new Pen(dark, 4.5);
                var track = new Pen(new SolidColorBrush(Track), 2.75);
                if (mouse.HasValue && headset.HasValue)
                {
                    // Two devices share one gauge: the left half is the mouse and the right
                    // half the headset, both filling from twelve o'clock so equal levels
                    // stay symmetric and neither device hides the other.
                    DrawGauge(context, edge, track, mouse.Value, -90, 180, SweepDirection.CounterClockwise);
                    DrawGauge(context, edge, track, headset.Value, -90, 180, SweepDirection.Clockwise);
                }
                else
                {
                    var only = mouse ?? headset;
                    if (only.HasValue) DrawGauge(context, edge, track, only.Value, -90, 360, SweepDirection.Clockwise);
                    else DrawDashes(context, edge, new Pen(new SolidColorBrush(Unknown), 2.75), -90, 360, SweepDirection.Clockwise);
                }
                // A stage badge stays legible when Windows scales the icon to 16px; the
                // product silhouette it replaced dissolved into noise at that size.
                context.DrawEllipse(new SolidColorBrush(Colors[Math.Clamp(stage, 0, Colors.Length - 1)]),
                    new Pen(Brushes.White, 1.25), new Point(16, 16), 10.5, 10.5);
                if (stageKnown)
                {
                    var text = new FormattedText(stage.ToString(L.Culture), L.Culture, FlowDirection.LeftToRight,
                        new Typeface(PlatformServices.Current.DefaultFont, FontStyle.Normal, FontWeight.Bold), 16, Brushes.White);
                    context.DrawText(text, new Point(16 - text.Width / 2, 16.6 - text.Height / 2));
                }
                else DrawIdleMark(context, new Pen(Brushes.White, 1.3));
                if ((mouse?.Charging ?? false) || (headset?.Charging ?? false)) DrawCharge(context, dark, new SolidColorBrush(Charge));
            }

            private static void DrawGauge(DrawingContext context, Pen edge, Pen track, BatteryGauge gauge,
                double start, double sweep, SweepDirection direction)
            {
                DrawSpan(context, edge, start, sweep, direction);
                DrawSpan(context, track, start, sweep, direction);
                if (gauge.Percent < 0)
                {
                    DrawDashes(context, edge, new Pen(new SolidColorBrush(Unknown), 2.75), start, sweep, direction);
                    return;
                }
                int percent = Math.Clamp(gauge.Percent, 0, 100);
                if (percent == 0) return;
                var arc = new Pen(new SolidColorBrush(gauge.Charging ? Charge : percent <= 20 ? Low : Healthy), 2.75);
                DrawSpan(context, arc, start, sweep * percent / 100.0, direction);
            }

            private static void DrawSpan(DrawingContext context, Pen pen, double start, double sweep, SweepDirection direction)
            {
                if (sweep >= 360) context.DrawEllipse(null, pen, new Point(16, 16), 13.5, 13.5);
                else if (sweep > 0) DrawArc(context, pen, start, sweep, direction);
            }

            // Same 18-on/12-off rhythm the single-device unknown ring always used.
            private static void DrawDashes(DrawingContext context, Pen edge, Pen dash, double start, double sweep, SweepDirection direction)
            {
                double sign = direction == SweepDirection.Clockwise ? 1 : -1;
                for (double offset = 0; offset < sweep - 0.01; offset += 30)
                {
                    double angle = start + sign * offset;
                    double length = Math.Min(18, sweep - offset);
                    DrawArc(context, edge, angle, length, direction);
                    DrawArc(context, dash, angle, length, direction);
                }
            }

            // No device yet: the product mark rather than a question mark, which reads as a fault.
            private static void DrawIdleMark(DrawingContext context, Pen pen)
            {
                context.DrawRectangle(null, pen, new Rect(12.4, 9.4, 7.2, 13.2), 3.6, 3.6);
                context.DrawLine(pen, new Point(16, 9.4), new Point(16, 13));
            }

            private static void DrawCharge(DrawingContext context, IBrush dark, IBrush charge)
            {
                // A badge on the gauge keeps the stage number intact while charging.
                var center = new Point(24.4, 24.2);
                double radius = 5.2, unit = radius / 4.8;
                context.DrawEllipse(dark, null, center, radius, radius);
                var bolt = new StreamGeometry();
                using (var path = bolt.Open())
                {
                    path.BeginFigure(new Point(center.X + 0.2 * unit, center.Y - 4 * unit), true);
                    path.LineTo(new Point(center.X + 3 * unit, center.Y + 0.5 * unit));
                    path.LineTo(new Point(center.X + 0.9 * unit, center.Y + 0.5 * unit));
                    path.LineTo(new Point(center.X - 0.2 * unit, center.Y + 4 * unit));
                    path.LineTo(new Point(center.X - 3 * unit, center.Y - 0.6 * unit));
                    path.LineTo(new Point(center.X - 0.8 * unit, center.Y - 0.6 * unit));
                    path.EndFigure(true);
                }
                context.DrawGeometry(charge, new Pen(dark, 0.9), bolt);
            }

            private static void DrawArc(DrawingContext context, Pen pen, double start, double sweep, SweepDirection direction)
            {
                if (sweep <= 0) return;
                Point At(double degrees) => new Point(16 + 13.5 * Math.Cos(degrees * Math.PI / 180), 16 + 13.5 * Math.Sin(degrees * Math.PI / 180));
                var geometry = new StreamGeometry();
                using (var path = geometry.Open())
                {
                    path.BeginFigure(At(start), false);
                    path.ArcTo(At(start + (direction == SweepDirection.Clockwise ? sweep : -sweep)),
                        new Size(13.5, 13.5), 0, sweep > 180, direction);
                    path.EndFigure(false);
                }
                context.DrawGeometry(null, pen, geometry);
            }
        }
    }
}
