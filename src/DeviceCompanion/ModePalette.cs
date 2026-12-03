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

        internal static WindowIcon CreateIcon(int stage, int batteryPercent, bool charging)
        {
            using var bitmap = RenderIcon(stage, batteryPercent, charging);
            using var stream = new MemoryStream();
            bitmap.Save(stream, PngBitmapEncoderOptions.Default); stream.Position = 0;
            return new WindowIcon(stream);
        }
        internal static RenderTargetBitmap RenderIcon(int stage, int batteryPercent, bool charging)
        {
            var visual = new StageIcon(stage, batteryPercent, charging);
            visual.Measure(new Size(32, 32)); visual.Arrange(new Rect(0, 0, 32, 32));
            var bitmap = new RenderTargetBitmap(new PixelSize(32, 32), new Vector(96, 96));
            try { bitmap.Render(visual); return bitmap; }
            catch { bitmap.Dispose(); throw; }
        }

        private sealed class StageIcon(int stage, int batteryPercent, bool charging) : Control
        {
            private static readonly Color Dark = Color.FromRgb(29, 36, 45);
            private static readonly Color Charge = Color.FromRgb(70, 235, 195);
            public override void Render(DrawingContext context)
            {
                // Stage and battery are independent readings: a known stage must survive a
                // missing battery value, and an absent device must not look like an error.
                bool stageKnown = stage != 0, batteryKnown = batteryPercent >= 0;
                int percent = Math.Clamp(batteryPercent, 0, 100);
                var dark = new SolidColorBrush(Dark);
                var edge = new Pen(dark, 4.5);
                var arc = new Pen(new SolidColorBrush(charging ? Charge : percent <= 20 ? Color.FromRgb(255, 103, 66) : Color.FromRgb(240, 247, 255)), 2.75);
                var ring = new Rect(2.5, 2.5, 27, 27);
                if (batteryKnown)
                {
                    context.DrawEllipse(null, edge, ring);
                    context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromRgb(103, 119, 136)), 2.75), ring);
                    if (percent == 100) context.DrawEllipse(null, arc, ring);
                    else if (percent > 0) DrawArc(context, arc, -90, percent * 3.6);
                }
                else
                {
                    var unknown = new Pen(new SolidColorBrush(Color.FromRgb(173, 185, 197)), 2.75);
                    for (int angle = -90; angle < 270; angle += 30) { DrawArc(context, edge, angle, 18); DrawArc(context, unknown, angle, 18); }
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
                if (charging) DrawCharge(context, dark, new SolidColorBrush(Charge));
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

            private static void DrawArc(DrawingContext context, Pen pen, double start, double sweep)
            {
                Point At(double degrees) => new Point(16 + 13.5 * Math.Cos(degrees * Math.PI / 180), 16 + 13.5 * Math.Sin(degrees * Math.PI / 180));
                var geometry = new StreamGeometry();
                using (var path = geometry.Open())
                {
                    path.BeginFigure(At(start), false);
                    path.ArcTo(At(start + sweep), new Size(13.5, 13.5), 0, sweep > 180, SweepDirection.Clockwise);
                    path.EndFigure(false);
                }
                context.DrawGeometry(null, pen, geometry);
            }
        }
    }
}
