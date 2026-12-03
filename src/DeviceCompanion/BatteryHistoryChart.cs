// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace DeviceCompanion
{
    internal sealed class BatteryHistoryChart : Control
    {
        private readonly Pen gridPen = new Pen(Ui.Stroke, 1);
        private readonly Pen readingPen = new Pen(Ui.Accent, 2);
        private readonly Pen chargingPen = new Pen(Ui.BatteryCharging, 4);
        private readonly Pen chargingLinePen = new Pen(Ui.BatteryCharging, 2);
        private readonly Pen cursorPen = new Pen(Ui.Muted, 1);
        private readonly FormattedText[] levelLabels = new FormattedText[3];
        private readonly List<BatteryHistorySample> samples = new List<BatteryHistorySample>();
        private readonly List<bool> connected = new List<bool>();
        private readonly List<(Point Point, bool Charging)> singletons = new List<(Point, bool)>();
        private readonly List<Point> chargingSingletons = new List<Point>();
        private readonly List<FormattedText> timeLabels = new List<FormattedText>(5);
        private readonly List<Rect> timeLabelBounds = new List<Rect>(5);
        private readonly IReadOnlyList<BatteryHistorySample> visibleSamples;
        private readonly IReadOnlyList<Rect> axisLabelBounds;
        private StreamGeometry line, area, charging, chargeLine, chargeArea, transitions;
        private FormattedText emptyLabel;
        private DateTime from, to;
        private int selectedIndex = -1;
        private int hoveredIndex = -1;
        private TopLevel tooltipRoot;
        private readonly TextBlock tooltipText = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 280 };

        internal event Action<BatteryHistorySample> ReadingSelected;
        internal BatteryHistorySample SelectedReading => selectedIndex >= 0 ? samples[selectedIndex] : null;
        internal Rect PlotBounds { get; private set; }
        internal IReadOnlyList<BatteryHistorySample> VisibleSamples => visibleSamples;
        internal IReadOnlyList<Rect> AxisLabelBounds => axisLabelBounds;

        internal BatteryHistoryChart()
        {
            Height = 260;
            Focusable = true;
            ClipToBounds = true;
            ToolTip.SetServiceEnabled(this, false);
            ToolTip.SetPlacement(this, PlacementMode.Pointer);
            ToolTip.SetTip(this, tooltipText);
            visibleSamples = samples.AsReadOnly();
            axisLabelBounds = timeLabelBounds.AsReadOnly();
            for (int i = 0; i < levelLabels.Length; i++)
                levelLabels[i] = Label(L.Get("Views.History.Percent", i * 50));
            GotFocus += (_, _) => InvalidateVisual();
            LostFocus += (_, _) => InvalidateVisual();
        }

        internal void SetHistory(BatteryHistorySnapshot history, DateTime start, DateTime end)
        {
            BatteryHistorySample selected = SelectedReading;
            SetHover(-1);
            from = start;
            to = end;
            samples.Clear();
            connected.Clear();
            selectedIndex = -1;
            // Clock corrections can leave gaps out of order, but sample order is evidence:
            // never sort it and accidentally join observations across a reversed clock.
            var gaps = new DateTime[history.Gaps.Count];
            bool ordered = true;
            for (int i = 0; i < gaps.Length; i++)
            {
                gaps[i] = history.Gaps[i].ObservedAt;
                if (i > 0 && gaps[i] < gaps[i - 1]) ordered = false;
            }
            if (!ordered) Array.Sort(gaps);
            BatteryHistorySample previous = null;
            foreach (BatteryHistorySample sample in history.Samples)
            {
                if (end <= start || sample.ObservedAt < start || sample.ObservedAt > end)
                {
                    previous = null;
                    continue;
                }
                bool joins = previous != null && sample.ObservedAt >= previous.ObservedAt &&
                    sample.ObservedAt - previous.ObservedAt <= TimeSpan.FromSeconds(300) &&
                    String.Equals(sample.ModelId, previous.ModelId, StringComparison.Ordinal);
                if (joins)
                {
                    int index = Array.BinarySearch(gaps, previous.ObservedAt);
                    if (index < 0) index = ~index;
                    joins = index == gaps.Length || gaps[index] > sample.ObservedAt;
                }
                if (selected != null && sample.ObservedAt == selected.ObservedAt &&
                    String.Equals(sample.ModelId, selected.ModelId, StringComparison.Ordinal))
                    selectedIndex = samples.Count;
                samples.Add(sample);
                connected.Add(joins);
                previous = sample;
            }
            RebuildDrawing();
            if (selected != null) ReadingSelected?.Invoke(SelectedReading);
            InvalidateVisual();
        }

        internal void SelectRelative(int offset)
        {
            if (samples.Count == 0) return;
            int index = selectedIndex < 0 ? (offset < 0 ? samples.Count - 1 : 0) :
                (int)Math.Clamp((long)selectedIndex + offset, 0, samples.Count - 1);
            Select(index);
        }

        internal void SelectLatest()
        {
            if (samples.Count > 0) Select(samples.Count - 1);
        }

        internal void ClearSelection() => Select(-1);

        private void Select(int index)
        {
            if (selectedIndex == index) return;
            selectedIndex = index;
            ReadingSelected?.Invoke(SelectedReading);
            InvalidateVisual();
        }

        private int NearestReading(double x)
        {
            int nearest = -1;
            double distance = Double.PositiveInfinity;
            for (int i = 0; i < samples.Count; i++)
            {
                double candidate = Math.Abs(X(samples[i].ObservedAt) - x);
                if (candidate < distance) { distance = candidate; nearest = i; }
            }
            return nearest;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            Point point = e.GetPosition(this);
            int nearest = PlotBounds.Contains(point) ? NearestReading(point.X) : -1;
            bool observed = nearest >= 0 && Math.Abs(X(samples[nearest].ObservedAt) - point.X) <= 6;
            for (int i = 1; nearest >= 0 && !observed && i < samples.Count; i++)
                observed = connected[i] && point.X >= X(samples[i - 1].ObservedAt) && point.X <= X(samples[i].ObservedAt);
            SetHover(observed ? nearest : -1);
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            SetHover(-1);
        }

        private void SetHover(int index)
        {
            if (index == hoveredIndex) return;
            hoveredIndex = index;
            if (index >= 0)
            {
                BatteryHistorySample sample = samples[index];
                tooltipText.Text = L.Get("Views.History.SelectedReading", sample.ObservedAt.ToLocalTime(), sample.Percent,
                    L.Get(sample.Charging ? "Views.History.Charging" : "Views.History.OnBattery"));
            }
            ToolTip.SetIsOpen(this, index >= 0);
            InvalidateVisual();
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            tooltipRoot = TopLevel.GetTopLevel(this);
            tooltipRoot?.AddHandler(KeyDownEvent, DismissTooltip, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            SetHover(-1);
            tooltipRoot?.RemoveHandler(KeyDownEvent, DismissTooltip);
            tooltipRoot = null;
            base.OnDetachedFromVisualTree(e);
        }

        private void DismissTooltip(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) SetHover(-1);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Pointer.Type != PointerType.Touch) return;
            Focus();
            if (samples.Count != 0 && PlotBounds.Width > 0)
            {
                Select(NearestReading(e.GetPosition(this).X));
            }
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.Key)
            {
                case Key.Left: SelectRelative(-1); break;
                case Key.Right: SelectRelative(1); break;
                case Key.Home: if (samples.Count > 0) Select(0); break;
                case Key.End: SelectLatest(); break;
                case Key.Escape: SetHover(-1); ClearSelection(); break;
                default: return;
            }
            e.Handled = true;
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == BoundsProperty)
            {
                SetHover(-1);
                RebuildDrawing();
                InvalidateVisual();
            }
        }

        private void RebuildDrawing()
        {
            PlotBounds = new Rect(44, 16, Math.Max(0, Bounds.Width - 56), Math.Max(0, Bounds.Height - 86));
            singletons.Clear();
            chargingSingletons.Clear();
            timeLabels.Clear();
            timeLabelBounds.Clear();
            line = area = charging = chargeLine = chargeArea = transitions = null;
            emptyLabel = null;
            if (PlotBounds.Width <= 0 || PlotBounds.Height <= 0) return;
            BuildTimeLabels();
            if (samples.Count == 0)
            {
                emptyLabel = Label(L.Get("Views.History.ChartEmpty"));
                emptyLabel.MaxTextWidth = PlotBounds.Width;
                return;
            }
            line = new StreamGeometry();
            area = new StreamGeometry();
            charging = new StreamGeometry();
            chargeLine = new StreamGeometry();
            chargeArea = new StreamGeometry();
            transitions = new StreamGeometry();
            using var lineContext = line.Open();
            using var areaContext = area.Open();
            using var chargeContext = charging.Open();
            using var chargeLineContext = chargeLine.Open();
            using var chargeAreaContext = chargeArea.Open();
            using var transitionContext = transitions.Open();
            for (int first = 0; first < samples.Count;)
            {
                int last = first;
                while (last + 1 < samples.Count && connected[last + 1] && samples[last + 1].Charging == samples[first].Charging) last++;
                bool isCharging = samples[first].Charging;
                var stroke = isCharging ? chargeLineContext : lineContext;
                var fill = isCharging ? chargeAreaContext : areaContext;
                Point start = Position(samples[first]);
                if (first == last) singletons.Add((start, isCharging));
                else
                {
                    stroke.BeginFigure(start, false);
                    fill.BeginFigure(new Point(start.X, PlotBounds.Bottom), true);
                    fill.LineTo(start);
                    Point previous = start;
                    for (int i = first + 1; i <= last; i++)
                    {
                        Point point = Position(samples[i]);
                        // Display-only three-reading weighted average; never cross a gap or
                        // charge-state boundary. Endpoints and all inspectable readings stay exact.
                        if (i < last)
                            point = point.WithY((Position(samples[i - 1]).Y + 2 * point.Y + Position(samples[i + 1]).Y) / 4);
                        double third = (point.X - previous.X) / 3;
                        var control1 = new Point(previous.X + third, previous.Y);
                        var control2 = new Point(point.X - third, point.Y);
                        stroke.CubicBezierTo(control1, control2, point);
                        fill.CubicBezierTo(control1, control2, point);
                        previous = point;
                    }
                    stroke.EndFigure(false);
                    fill.LineTo(new Point(previous.X, PlotBounds.Bottom));
                    fill.EndFigure(true);
                }
                if (last + 1 < samples.Count && connected[last + 1])
                {
                    // The precise charge-state transition time is unknown between readings.
                    transitionContext.BeginFigure(Position(samples[last]), false);
                    transitionContext.LineTo(Position(samples[last + 1]));
                    transitionContext.EndFigure(false);
                }
                first = last + 1;
            }
            // Charging is a separate observation lane, not an inferred session duration.
            for (int first = 0; first < samples.Count; first++)
            {
                if (!samples[first].Charging) continue;
                int last = first;
                while (last + 1 < samples.Count && connected[last + 1] && samples[last + 1].Charging) last++;
                var start = new Point(X(samples[first].ObservedAt), PlotBounds.Bottom + 12);
                if (first == last) chargingSingletons.Add(start);
                else
                {
                    chargeContext.BeginFigure(start, false);
                    chargeContext.LineTo(new Point(X(samples[last].ObservedAt), start.Y));
                    chargeContext.EndFigure(false);
                }
                first = last;
            }
        }

        private void BuildTimeLabels()
        {
            if (to <= from) return;
            bool shortRange = to - from <= TimeSpan.FromDays(1);
            // Measure actual localized labels, including UTC offsets during an ambiguous
            // local hour. Reducing tick count preserves the actual UTC spacing through DST.
            for (int count = 5; count >= 2; count--)
            {
                timeLabels.Clear();
                timeLabelBounds.Clear();
                bool fits = true;
                for (int i = 0; i < count; i++)
                {
                    DateTime at = from.AddTicks((to.Ticks - from.Ticks) * i / (count - 1));
                    DateTime local = at.ToLocalTime();
                    string text = local.ToString(shortRange ? "d MMM\nHH:mm" : "d MMM", L.Culture);
                    if (shortRange && TimeZoneInfo.Local.IsAmbiguousTime(local))
                        text += local.ToString(" zzz", L.Culture);
                    FormattedText label = Label(text);
                    double left = Math.Clamp(X(at) - label.Width / 2, PlotBounds.Left,
                        Math.Max(PlotBounds.Left, PlotBounds.Right - label.Width));
                    var bounds = new Rect(left, PlotBounds.Bottom + 26, label.Width, label.Height);
                    if (bounds.Right > PlotBounds.Right || bounds.Bottom > Bounds.Height - 2 ||
                        (i > 0 && bounds.Left < timeLabelBounds[i - 1].Right + 12)) fits = false;
                    timeLabels.Add(label);
                    timeLabelBounds.Add(bounds);
                }
                if (fits) return;
            }
            // At widths too small for even two complete labels, omit rather than overlap.
            timeLabels.Clear();
            timeLabelBounds.Clear();
        }

        private static FormattedText Label(string text) => new FormattedText(text, L.Culture,
            FlowDirection.LeftToRight, Typeface.Default, 12, Ui.Muted);
        private double X(DateTime at) => PlotBounds.Left + (at - from).TotalSeconds / (to - from).TotalSeconds * PlotBounds.Width;
        private Point Position(BatteryHistorySample sample) => new Point(X(sample.ObservedAt),
            PlotBounds.Bottom - PlotBounds.Height * sample.Percent / 100.0);

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            // The whole canvas is a pointer target, including empty space between readings.
            context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
            if (PlotBounds.Width <= 0 || PlotBounds.Height <= 0) return;
            if (area != null) context.DrawGeometry(Ui.AccentSoft, null, area);
            if (chargeArea != null) context.DrawGeometry(Ui.BatteryChargingSoft, null, chargeArea);
            for (int i = 0; i < levelLabels.Length; i++)
            {
                double y = PlotBounds.Bottom - PlotBounds.Height * i / 2;
                context.DrawLine(gridPen, new Point(PlotBounds.Left, y), new Point(PlotBounds.Right, y));
                context.DrawText(levelLabels[i], new Point(PlotBounds.Left - levelLabels[i].Width - 8, y - levelLabels[i].Height / 2));
            }
            if (line != null) context.DrawGeometry(null, readingPen, line);
            if (chargeLine != null) context.DrawGeometry(null, chargingLinePen, chargeLine);
            if (transitions != null) context.DrawGeometry(null, cursorPen, transitions);
            foreach (var point in singletons) context.DrawEllipse(point.Charging ? Ui.BatteryCharging : Ui.Accent, null, point.Point, 2.5, 2.5);
            if (charging != null) context.DrawGeometry(null, chargingPen, charging);
            foreach (Point point in chargingSingletons)
                context.DrawRectangle(Ui.BatteryCharging, null, new Rect(point.X - 1.5, point.Y - 2, 3, 4));
            for (int i = 0; i < timeLabels.Count; i++) context.DrawText(timeLabels[i], timeLabelBounds[i].TopLeft);
            if (emptyLabel != null)
            {
                var bounds = new Rect(PlotBounds.Center.X - emptyLabel.Width / 2 - 6,
                    PlotBounds.Center.Y - emptyLabel.Height / 2 - 4, emptyLabel.Width + 12, emptyLabel.Height + 8);
                context.DrawRectangle(Ui.Surface, null, bounds);
                context.DrawText(emptyLabel, new Point(bounds.Left + 6, bounds.Top + 4));
            }
            BatteryHistorySample inspected = hoveredIndex >= 0 ? samples[hoveredIndex] : SelectedReading;
            if (inspected != null)
            {
                Point point = Position(inspected);
                context.DrawLine(cursorPen, new Point(point.X, PlotBounds.Top), new Point(point.X, PlotBounds.Bottom));
                context.DrawEllipse(Ui.Surface, inspected.Charging ? chargingLinePen : readingPen, point, 4, 4);
            }
            if (IsFocused) context.DrawRectangle(null, readingPen, new Rect(1, 1, Math.Max(0, Bounds.Width - 2), Math.Max(0, Bounds.Height - 2)));
        }
    }
}
