// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DeviceCompanion
{
    // Decorative report-driven displacement; the mouse and its callouts stay stationary.
    internal sealed class MotionFloor : Control
    {
        private const double GridSpacing = 24;
        private static readonly Pen GridPen = new Pen(Ui.Stroke, 1);
        private double offsetX;
        private double offsetY;
        private bool enabled;

        public MotionFloor()
        {
            Opacity = 0.65;
            IsHitTestVisible = false;
        }

        // Absolute accumulated report offsets, not deltas. The caller owns motion consent/reset.
        internal void SetOffset(double x, double y, bool enabled)
        {
            double nextX = enabled ? -x % GridSpacing : 0;
            double nextY = enabled ? -y % GridSpacing : 0;
            if (this.enabled == enabled && offsetX == nextX && offsetY == nextY) return;
            this.enabled = enabled;
            offsetX = nextX;
            offsetY = nextY;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (!enabled) return;

            // Fill the available visualization viewport independently of mouse scaling.
            var floor = new Rect(Bounds.Size);
            if (floor.Width <= 0 || floor.Height <= 0) return;
            using (context.PushClip(floor))
            {
                context.DrawRectangle(Ui.Background, null, floor);
                for (double x = floor.Left + offsetX - GridSpacing; x < floor.Right; x += GridSpacing)
                    context.DrawLine(GridPen, new Point(x, floor.Top), new Point(x, floor.Bottom));
                for (double y = floor.Top + offsetY - GridSpacing; y < floor.Bottom; y += GridSpacing)
                    context.DrawLine(GridPen, new Point(floor.Left, y), new Point(floor.Right, y));
            }
        }
    }
}
