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
            private static readonly Geometry Body = Geometry.Parse("M11,6.5 L14,5.75 L18,5.75 L21,6.5 L23,10 C23,13 22,14 22.5,17 C25.5,23.5 22,26.5 16,26.5 C10,26.5 6.5,23.5 9.5,17 C10,14 9,13 9,10 Z");
            private static readonly Geometry Bolt = Geometry.Parse("M16,6.5 L13.5,9.5 L15.5,9.5 L15,12 L18.5,8.5 L16.5,8.5 Z");
            public override void Render(DrawingContext context)
            {
                bool known = stage != 0 && batteryPercent >= 0, charge = stage != 0 && charging;
                int percent = Math.Clamp(batteryPercent, 0, 100);
                var dark = new SolidColorBrush(Color.FromRgb(29, 36, 45));
                var edge = new Pen(dark, 4.5);
                var arc = new Pen(new SolidColorBrush(charge ? Color.FromRgb(70, 235, 195) : percent <= 20 ? Color.FromRgb(255, 103, 66) : Color.FromRgb(240, 247, 255)), 2.75);
                if (known)
                {
                    context.DrawEllipse(null, edge, new Rect(2.5, 2.5, 27, 27));
                    context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromRgb(103, 119, 136)), 2.75), new Rect(2.5, 2.5, 27, 27));
                    if (percent == 100) context.DrawEllipse(null, arc, new Rect(2.5, 2.5, 27, 27));
                    else if (percent > 0) DrawArc(context, arc, -90, percent * 3.6);
                }
                else
                {
                    var unknown = new Pen(new SolidColorBrush(Color.FromRgb(173, 185, 197)), 2.75);
                    for (int angle = -90; angle < 270; angle += 30) { DrawArc(context, edge, angle, 18); DrawArc(context, unknown, angle, 18); }
                }
                var outline = new Pen(Brushes.White, 1.25);
                context.DrawGeometry(new SolidColorBrush(Colors[Math.Clamp(stage, 0, Colors.Length - 1)]), outline, Body);
                context.DrawLine(outline, new Point(9.5, 11.5), new Point(14.5, 13.5));
                context.DrawLine(outline, new Point(17.5, 13.5), new Point(22.5, 11.5));
                context.DrawRectangle(dark, null, new Rect(14.5, 6, 3, 7.5));
                context.DrawRectangle(Brushes.White, null, new Rect(15.25, 7, 1.5, 3.5));
                if (charge) context.DrawGeometry(new SolidColorBrush(Color.FromRgb(70, 235, 195)), new Pen(dark, 0.8), Bolt);
                var text = new FormattedText(stage == 0 ? "?" : stage.ToString(L.Culture), L.Culture, FlowDirection.LeftToRight,
                    new Typeface(PlatformServices.Current.DefaultFont, FontStyle.Normal, FontWeight.Bold), 17, Brushes.White);
                context.DrawText(text, new Point(16 - text.Width / 2, 19.5 - text.Height / 2));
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
