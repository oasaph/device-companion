// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DeviceCompanion
{
    // Original top-view interpretation of IF603 product photos, not a CAD outline.
    // Input labels are redundant with the tester's ordinary text and are not hit targets.
    internal sealed class DeviceArtwork : Control
    {
        // Shared by the overview, input projection and simplified navigation glyph.
        internal static readonly Geometry Shell = Geometry.Parse(
            "M 51,20 Q 73,13 100,15 Q 128,13 150,20 L 167,43 " +
            "Q 177,80 166,125 Q 156,160 164,191 Q 182,237 177,259 " +
            "C 172,292 143,308 100,308 C 57,308 28,292 23,259 " +
            "Q 18,237 36,191 Q 44,160 34,125 Q 23,80 33,43 Z");
        private static readonly Geometry LeftClick = Geometry.Parse(
            "M 51,23 Q 72,17 91,19 L 89,112 L 48,128 L 37,116 " +
            "Q 28,76 37,45 Z");
        private static readonly Geometry RightClick = Geometry.Parse(
            "M 109,19 Q 129,17 149,23 L 163,45 Q 172,76 163,116 " +
            "L 152,128 L 111,112 Z");
        private static readonly Geometry Channel = Geometry.Parse(
            "M 94,19 L 106,19 L 112,120 L 88,120 Z");
        // Inset into a continuous sidewall: neither button extends beyond the shell.
        private static readonly Geometry ThumbRecess = Geometry.Parse(
            "M 40,130 Q 45,159 41,190 L 49,197 Q 58,162 51,132 Z");
        private static readonly Geometry RearButton = Geometry.Parse(
            "M 44,164 L 52,165 Q 52,179 48,190 L 44,187 Q 47,175 44,164 Z");
        private static readonly Geometry ForwardButton = Geometry.Parse(
            "M 43,135 L 49,137 Q 53,149 52,157 L 45,156 Q 45,145 43,135 Z");
        private static readonly Geometry RearSeam = Geometry.Parse(
            "M 34,209 C 20,253 30,292 100,298 C 170,292 180,253 166,209");
        private static readonly Geometry SideContours = Geometry.Parse(
            "M 158,138 Q 150,165 157,191");
        private static readonly Geometry LeftLeader = Geometry.Parse("M -14,67 L 10,67 L 59,72");
        private static readonly Geometry RightLeader = Geometry.Parse("M 214,67 L 190,67 L 141,72");
        private static readonly Geometry MiddleLeader = Geometry.Parse("M 100,-5 L 100,41");
        private static readonly Geometry RearLeader = Geometry.Parse("M -14,187 L 5,187 L 48,179");
        private static readonly Geometry ForwardLeader = Geometry.Parse("M -14,139 L 7,139 L 48,146");
        private static readonly Geometry DpiLeader = Geometry.Parse("M 214,151 L 184,151 L 104,105");
        private static readonly Geometry WheelUp = Geometry.Parse("M 204,113 L 204,90 M 197,97 L 204,90 L 211,97");
        private static readonly Geometry WheelDown = Geometry.Parse("M 204,90 L 204,113 M 197,106 L 204,113 L 211,106");
        private static readonly Pen Edge = new Pen(Ui.Muted, 1.5);
        private static readonly Pen Seam = new Pen(Ui.Stroke, 1.2);
        private static readonly Pen ActiveEdge = new Pen(Ui.Accent, 2);
        private static readonly Pen Leader = new Pen(Ui.Muted, 1);
        private static readonly Pen ActiveLeader = new Pen(Ui.Accent, 1.5);
        private static readonly Pen WheelGroove = new Pen(Ui.Surface, 1);
        private static readonly FormattedText DpiLabel = Label(L.Get("Views.Artwork.DPI"));
        private static readonly FormattedText[] Labels = {
            Label(L.Get("Views.Artwork.L")), Label(L.Get("Views.Artwork.R")), Label(L.Get("Views.Artwork.M")), Label(L.Get("Views.Artwork.X1")), Label(L.Get("Views.Artwork.X2"))
        };
        private static readonly Point[] LabelPositions = {
            new Point(-34, 57), new Point(222, 57), new Point(94, -24),
            new Point(-44, 177), new Point(-44, 129)
        };
        private static readonly Geometry[] Leaders = {
            LeftLeader, RightLeader, MiddleLeader, RearLeader, ForwardLeader
        };
        private bool showInput;
        private bool live;
        private int heldMask;
        private int knownMask;
        private int recentButtonMask;
        private int wheelDirection;
        private bool dpiActive;

        public DeviceArtwork() { Width = 130; Height = 150; IsHitTestVisible = false; }

        internal bool ShowInput
        {
            get { return showInput; }
            set
            {
                if (showInput == value) return;
                showInput = value;
                InvalidateVisual();
            }
        }

        // Called on the UI thread. Snapshot masks rather than reading mutable state in Render.
        internal void SetInputState(InputTestState state, bool live, int recentButtonMask, int wheelDirection)
        {
            heldMask = knownMask = 0;
            for (int i = 0; i < 5; i++)
            {
                if (state.Known[i]) knownMask |= 1 << i;
                if (state.Known[i] && state.Held[i]) heldMask |= 1 << i;
            }
            this.live = live;
            this.recentButtonMask = live ? recentButtonMask & 31 : 0;
            this.wheelDirection = live ? Math.Sign(wheelDirection) : 0;
            InvalidateVisual();
        }

        // A reported DPI change is a pulse, not a sixth held RAWMOUSE button.
        internal void SetDpiActivity(bool active)
        {
            if (dpiActive == active) return;
            dpiActive = active;
            InvalidateVisual();
        }

        private static FormattedText Label(string text)
        {
            return new FormattedText(text, L.Culture, FlowDirection.LeftToRight,
                new Typeface(PlatformServices.Current.DefaultFont, FontStyle.Normal, FontWeight.SemiBold), 14, Ui.Muted);
        }

        private bool Highlighted(int index)
        {
            return showInput && live && ((heldMask | recentButtonMask) & (1 << index)) != 0;
        }

        private IBrush Fill(int index)
        {
            IBrush neutral = index == 2 ? Ui.SidebarMuted : Ui.Surface;
            if (!showInput) return neutral;
            int bit = 1 << index;
            if (!live) return (knownMask & bit) != 0 ? Ui.Stroke : neutral;
            if ((heldMask & bit) != 0) return Ui.Accent;
            if ((recentButtonMask & bit) != 0) return Ui.AccentSoft;
            return neutral;
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            double viewWidth = showInput ? 300 : 200;
            double viewHeight = showInput ? 352 : 328;
            double scale = Math.Min(Bounds.Width / viewWidth, Bounds.Height / viewHeight);
            if (!(scale > 0)) return;
            double x = (Bounds.Width - viewWidth * scale) / 2 + (showInput ? 50 * scale : 0);
            double y = (Bounds.Height - viewHeight * scale) / 2 + (showInput ? 28 * scale : 0);
            using (context.PushTransform(new Matrix(scale, 0, 0, scale, x, y)))
            {
                context.DrawEllipse(Ui.Stroke, null, new Rect(30, 294, 140, 25));
                context.DrawGeometry(Ui.ArtworkShell, Edge, Shell);
                context.DrawGeometry(null, Seam, RearSeam);
                context.DrawGeometry(null, Seam, SideContours);
                context.DrawGeometry(Fill(0), Highlighted(0) ? ActiveEdge : Edge, LeftClick);
                context.DrawGeometry(Fill(1), Highlighted(1) ? ActiveEdge : Edge, RightClick);
                context.DrawGeometry(Ui.Ink, null, Channel);
                context.DrawRectangle(Fill(2), Highlighted(2) ? ActiveEdge : Edge,
                    new Rect(93, 42, 14, 38), 5, 5);
                for (int i = 0; i < 6; i++)
                {
                    double grooveY = 48 + i * 5;
                    context.DrawLine(WheelGroove, new Point(96, grooveY), new Point(104, grooveY));
                }
                bool highlightDpi = showInput && live && dpiActive;
                context.DrawRectangle(highlightDpi ? Ui.Accent : Ui.Muted,
                    highlightDpi ? ActiveEdge : null, new Rect(96, 98, 8, 13), 2, 2);
                context.DrawGeometry(Ui.Stroke, null, ThumbRecess);
                context.DrawGeometry(Fill(3), Highlighted(3) ? ActiveEdge : Edge, RearButton);
                context.DrawGeometry(Fill(4), Highlighted(4) ? ActiveEdge : Edge, ForwardButton);
                // A quiet, unbranded rear-shell detail; do not reproduce the product trademark.
                context.DrawLine(Seam, new Point(94, 262), new Point(106, 262));
                context.DrawLine(Seam, new Point(97, 267), new Point(103, 267));
                if (showInput)
                {
                    for (int i = 0; i < Labels.Length; i++)
                    {
                        context.DrawGeometry(null, Highlighted(i) ? ActiveLeader : Leader, Leaders[i]);
                        context.DrawText(Labels[i], LabelPositions[i]);
                    }
                    context.DrawGeometry(null, highlightDpi ? ActiveLeader : Leader, DpiLeader);
                    context.DrawText(DpiLabel, new Point(218, 141));
                    if (wheelDirection != 0)
                        context.DrawGeometry(null, ActiveEdge, wheelDirection > 0 ? WheelUp : WheelDown);
                }
            }
        }
    }
    // Original, unbranded over-ear line art for the headset card and switcher.
    // Same fit/centering contract as DeviceArtwork without the input labels.
    internal sealed class HeadsetArtwork : Control
    {
        private static readonly Pen Edge = new Pen(Ui.Muted, 1.5);
        private static readonly Pen Seam = new Pen(Ui.Stroke, 1.2);
        private static readonly Pen Shadow = new Pen(Ui.Stroke, 1.5);
        private static readonly Geometry Headband = Geometry.Parse(
            "M 58,138 C 52,20 148,20 142,138 L 130,138 C 136,46 64,46 70,138 Z");
        private static readonly Geometry Boom = Geometry.Parse("M 41,247 C 30,264 24,266 24,270");

        public HeadsetArtwork() { Width = 130; Height = 150; IsHitTestVisible = false; }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            double scale = Math.Min(Bounds.Width / 200, Bounds.Height / 328);
            if (!(scale > 0)) return;
            double x = (Bounds.Width - 200 * scale) / 2;
            double y = (Bounds.Height - 328 * scale) / 2;
            using (context.PushTransform(new Matrix(scale, 0, 0, scale, x, y)))
            {
                context.DrawEllipse(null, Shadow, new Rect(40, 268, 120, 14));
                // Padded band with open arch: the inner contour is the head opening.
                context.DrawGeometry(Ui.ArtworkShell, Edge, Headband);
                // Slider cuffs keep the band ends visually anchored to the cups.
                context.DrawRectangle(Ui.ArtworkShell, Edge, new Rect(53, 138, 22, 14), 4, 4);
                context.DrawRectangle(Ui.ArtworkShell, Edge, new Rect(125, 138, 22, 14), 4, 4);
                context.DrawEllipse(Ui.Muted, null, new Point(64, 145), 2.4, 2.4);
                context.DrawEllipse(Ui.Muted, null, new Point(136, 145), 2.4, 2.4);
                context.DrawLine(Edge, new Point(64, 152), new Point(64, 172));
                context.DrawLine(Edge, new Point(136, 152), new Point(136, 172));
                // Round earcups, not capsules, with a recessed cushion pad.
                context.DrawEllipse(Ui.ArtworkShell, Edge, new Rect(34, 170, 60, 94));
                context.DrawEllipse(Ui.ArtworkShell, Edge, new Rect(106, 170, 60, 94));
                context.DrawEllipse(Ui.Background, Seam, new Rect(42, 184, 44, 66));
                context.DrawEllipse(Ui.Background, Seam, new Rect(114, 184, 44, 66));
                // Right-cup volume wheel mounted on the rim: an unfamiliar edge, not a face.
                context.DrawEllipse(Ui.Background, Edge, new Point(172, 218), 6.5, 6.5);
                context.DrawEllipse(Ui.Muted, null, new Point(172, 218), 2, 2);
                // Boom microphone hangs off the left cup's lower edge.
                context.DrawGeometry(null, Edge, Boom);
                context.DrawRectangle(Ui.Muted, Edge, new Rect(17, 270, 14, 20), 7, 7);
                context.DrawLine(Seam, new Point(18, 280), new Point(30, 280));
            }
        }
    }

    // Line-art navigation glyphs share one 20px optical grid: 1.6px strokes, balanced padding.
    internal sealed class NavigationGlyph : Control
    {
        private readonly int kind;
        private static readonly Pen Stroke = new Pen(new SolidColorBrush(Color.Parse("#ACBEC4")), 1.6, null, PenLineCap.Round, PenLineJoin.Round);
        // Gear teeth keep flat ends so the cog reads as machined, not as a sunburst.
        private static readonly Pen Tooth = new Pen(Stroke.Brush, 2, null, PenLineCap.Flat, PenLineJoin.Miter);
        public NavigationGlyph(int kind) { this.kind = kind; Width = Height = 20; IsHitTestVisible = false; }
        public override void Render(DrawingContext c)
        {
            base.Render(c);
            switch (kind)
            {
                case 0:
                    c.DrawRectangle(null, Stroke, new Rect(3, 3, 5.6, 5.6), 1.4, 1.4);
                    c.DrawRectangle(null, Stroke, new Rect(11.4, 3, 5.6, 5.6), 1.4, 1.4);
                    c.DrawRectangle(null, Stroke, new Rect(3, 11.4, 5.6, 5.6), 1.4, 1.4);
                    c.DrawRectangle(null, Stroke, new Rect(11.4, 11.4, 5.6, 5.6), 1.4, 1.4);
                    break;
                case 1:
                    for (int i = 0; i < 3; i++)
                    {
                        double y = 5 + i * 5;
                        c.DrawLine(Stroke, new Point(3, y), new Point(17, y));
                        c.DrawEllipse(Ui.Sidebar, Stroke, new Point(i == 1 ? 12.5 : 7.5, y), 2.1, 2.1);
                    }
                    break;
                case 2:
                    c.DrawRectangle(null, Stroke, new Rect(3, 3.6, 14, 12.8), 2, 2);
                    c.DrawLine(Stroke, new Point(3, 7.6), new Point(17, 7.6));
                    c.DrawLine(Stroke, new Point(7.6, 7.6), new Point(7.6, 16.4));
                    break;
                case 3:
                    c.DrawRectangle(null, Stroke, new Rect(2.6, 6, 13, 8), 2, 2);
                    c.DrawRectangle(Stroke.Brush, null, new Rect(16.2, 8.6, 1.6, 2.8), 0.8, 0.8);
                    c.DrawLine(Stroke, new Point(5.4, 10), new Point(9, 10));
                    break;
                case 4:
                    c.DrawRectangle(null, Stroke, new Rect(4.8, 2.4, 10.4, 15.2), 5.2, 5.2);
                    c.DrawLine(Stroke, new Point(10, 2.4), new Point(10, 7.4));
                    c.DrawRectangle(Stroke.Brush, null, new Rect(9.1, 8.6, 1.8, 3.2), 0.9, 0.9);
                    break;
                case 5:
                    c.DrawLine(Stroke, new Point(2, 11), new Point(5.6, 11));
                    c.DrawLine(Stroke, new Point(5.6, 11), new Point(8.4, 4.6));
                    c.DrawLine(Stroke, new Point(8.4, 4.6), new Point(11.8, 16));
                    c.DrawLine(Stroke, new Point(11.8, 16), new Point(14.6, 8.6));
                    c.DrawLine(Stroke, new Point(14.6, 8.6), new Point(18, 8.6));
                    break;
                case 6:
                    for (int i = 0; i < 8; i++)
                    {
                        double angle = Math.PI * i / 4;
                        double cos = Math.Cos(angle), sin = Math.Sin(angle);
                        c.DrawLine(Tooth, new Point(10 + 5 * cos, 10 + 5 * sin),
                            new Point(10 + 7 * cos, 10 + 7 * sin));
                    }
                    c.DrawEllipse(null, Stroke, new Point(10, 10), 5, 5);
                    c.DrawEllipse(null, Stroke, new Point(10, 10), 2, 2);
                    break;
                case 7:
                    c.DrawEllipse(null, Stroke, new Point(10, 10), 7.8, 7.8);
                    c.DrawEllipse(Stroke.Brush, null, new Point(10, 6.6), 1.1, 1.1);
                    c.DrawLine(Stroke, new Point(10, 9.4), new Point(10, 14.2));
                    break;
                case 8:
                    c.DrawRectangle(null, Stroke, new Rect(2.6, 3, 14.8, 14), 2, 2);
                    c.DrawLine(Stroke, new Point(8, 3), new Point(8, 17));
                    c.DrawLine(Stroke, new Point(4.6, 7), new Point(8.6, 7));
                    c.DrawLine(Stroke, new Point(4.6, 13), new Point(8.6, 13));
                    break;
            }
        }
    }
}
