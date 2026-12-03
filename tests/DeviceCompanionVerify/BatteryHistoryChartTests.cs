// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace DeviceCompanion
{
    internal static class BatteryHistoryChartTests
    {
        private static readonly DateTime Origin = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        private const int Width = 456, Height = 260;

        internal static void Run()
        {
            ObservationLifecycleTests.EnsureHeadless();
            TestCases.Run("history-chart.continuity-fill-isolated", Continuity);
            TestCases.Run("history-chart.charging-known-intervals", Charging);
            TestCases.Run("history-chart.selection-refresh-range-model", Selection);
            TestCases.Run("history-chart.pointer-touch-keyboard-focus", Interaction);
            TestCases.Run("history-chart.dense-exact-readings", Dense);
            TestCases.Run("history-chart.range-localized-label-bounds", Labels);
            TestCases.Run("history-chart.hover-exact-gap-dismiss", Hover);
            TestCases.Run("history-chart.smoothed-state-boundaries", Smoothing);
            if (!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("DEVICE_CHART_SCREENSHOTS")))
                TestCases.Run("history-chart.optional-screenshots", Screenshots);
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Battery chart: " + message);
        }

        private static BatteryHistorySample Sample(double seconds, int percent = 60, bool charging = false, string model = "chart-model") =>
            new BatteryHistorySample { ObservedAt = Origin.AddSeconds(seconds), Percent = percent, Charging = charging, ModelId = model, Source = "Observed" };

        private static BatteryHistorySnapshot History(params BatteryHistorySample[] samples)
        {
            var result = new BatteryHistorySnapshot();
            result.Samples.AddRange(samples);
            return result;
        }

        private static BatteryHistoryChart Chart(BatteryHistorySnapshot history, double seconds = 600, int width = Width)
        {
            var chart = new BatteryHistoryChart();
            chart.Measure(new Size(width, Height));
            chart.Arrange(new Rect(0, 0, width, Height));
            chart.SetHistory(history, Origin, Origin.AddSeconds(seconds));
            return chart;
        }

        private static Point At(BatteryHistoryChart chart, double seconds, double range = 600, int percent = 60) =>
            new Point(chart.PlotBounds.Left + chart.PlotBounds.Width * seconds / range,
                chart.PlotBounds.Bottom - chart.PlotBounds.Height * percent / 100);

        private static void Continuity()
        {
            var history = History(Sample(120), Sample(300));
            var chart = Chart(history);
            Point middle = At(chart, 210);
            byte[] joined = Render(chart);
            Check(HasColor(joined, Width, middle, Ui.Accent), "known neighbors need a connecting line");
            Check(HasColor(joined, Width, middle.WithY(middle.Y + 35), Ui.AccentSoft), "contiguous run needs quiet area");
            Check(!HasColor(joined, Width, At(chart, 60), Ui.Accent), "no line before first observation");
            Check(!HasColor(joined, Width, At(chart, 450), Ui.Accent), "no extrapolation after last observation");
            foreach (double gap in new[] { 120.0, 210.0, 300.0 })
            {
                history.Gaps.Clear();
                history.Gaps.Add(new BatteryHistoryGap { ObservedAt = Origin.AddSeconds(gap) });
                chart.SetHistory(history, Origin, Origin.AddSeconds(600));
                byte[] interrupted = Render(chart);
                Check(!HasColor(interrupted, Width, middle, Ui.Accent), "explicit gap must break line including endpoint equality");
                Check(!HasColor(interrupted, Width, middle.WithY(middle.Y + 35), Ui.AccentSoft), "gap must break area too");
                Check(HasColor(interrupted, Width, At(chart, 120), Ui.Accent) && HasColor(interrupted, Width, At(chart, 300), Ui.Accent), "isolated observations must remain visible");
            }
            chart.SetHistory(History(Sample(0), Sample(301)), Origin, Origin.AddSeconds(600));
            Check(!HasColor(Render(chart), Width, At(chart, 150), Ui.Accent), "over 300 seconds must not connect");
            chart.SetHistory(History(Sample(0), Sample(300)), Origin, Origin.AddSeconds(600));
            Check(HasColor(Render(chart), Width, At(chart, 150), Ui.Accent), "300-second boundary remains continuous");
            history.Gaps.Clear();
            history.Gaps.Add(new BatteryHistoryGap { ObservedAt = Origin.AddSeconds(500) });
            history.Gaps.Add(new BatteryHistoryGap { ObservedAt = Origin.AddSeconds(210) });
            chart.SetHistory(history, Origin, Origin.AddSeconds(600));
            Check(!HasColor(Render(chart), Width, middle, Ui.Accent), "out-of-order persisted gaps must still interrupt");
            chart.SetHistory(History(Sample(300), Sample(120)), Origin, Origin.AddSeconds(600));
            Check(!HasColor(Render(chart), Width, middle, Ui.Accent), "reversed time must not connect");
            chart.SetHistory(History(Sample(120, 0)), Origin, Origin.AddSeconds(600));
            Check(HasColor(Render(chart), Width, At(chart, 120, percent: 0), Ui.Accent), "actual zero-percent reading must remain visible");
            chart.SetHistory(History(), Origin, Origin.AddSeconds(600));
            Check(!HasColor(Render(chart), Width, At(chart, 120, percent: 0), Ui.Accent), "empty history must not fabricate zero readings");
        }

        private static void Charging()
        {
            var history = History(Sample(60, charging: true), Sample(180, charging: true), Sample(300), Sample(420, charging: true));
            var chart = Chart(history);
            double lane = chart.PlotBounds.Bottom + 12;
            byte[] image = Render(chart);
            Check(HasColor(image, Width, At(chart, 120).WithY(lane), Ui.BatteryCharging), "known adjacent charging readings need charging lane");
            Check(!HasColor(image, Width, At(chart, 240).WithY(lane), Ui.BatteryCharging), "charge must not extend through a noncharging endpoint");
            Check(!HasColor(image, Width, At(chart, 360).WithY(lane), Ui.BatteryCharging), "charge must not start before observation");
            Check(HasColor(image, Width, At(chart, 420).WithY(lane), Ui.BatteryCharging), "isolated charge observation remains a short mark");
            history.Gaps.Add(new BatteryHistoryGap { ObservedAt = Origin.AddSeconds(60) });
            chart.SetHistory(history, Origin, Origin.AddSeconds(600));
            Check(!HasColor(Render(chart), Width, At(chart, 120).WithY(lane), Ui.BatteryCharging), "charge lane must honor explicit gap");
            chart.SetHistory(History(Sample(60, charging: true), Sample(420, charging: true)), Origin, Origin.AddSeconds(600));
            Check(!HasColor(Render(chart), Width, At(chart, 240).WithY(lane), Ui.BatteryCharging), "charge lane must honor five-minute limit");
        }

        private static void Selection()
        {
            var first = Sample(60, 17);
            var second = Sample(180, 63, true);
            var chart = Chart(History(first, second));
            BatteryHistorySample emitted = null;
            int events = 0;
            chart.ReadingSelected += value => { emitted = value; events++; };
            chart.SelectRelative(1);
            Check(ReferenceEquals(chart.SelectedReading, first) && ReferenceEquals(emitted, first), "selection must expose actual sample");
            chart.SelectRelative(1);
            Check(ReferenceEquals(chart.SelectedReading, second), "next moves by raw observation");
            chart.SelectRelative(Int32.MaxValue);
            Check(events == 2, "selection clamped at end must not reemit");
            chart.SelectRelative(Int32.MinValue);
            Check(ReferenceEquals(chart.SelectedReading, first), "large previous offset clamps safely");
            chart.SelectLatest();
            var replacement = Sample(180, 63, true);
            chart.SetHistory(History(Sample(60, 17), replacement, Sample(240, 64)), Origin, Origin.AddSeconds(600));
            Check(ReferenceEquals(chart.SelectedReading, replacement) && ReferenceEquals(emitted, replacement), "refresh preserves selected timestamp, uses refreshed raw sample");
            chart.SetHistory(History(replacement), Origin.AddSeconds(200), Origin.AddSeconds(600));
            Check(chart.SelectedReading == null && emitted == null, "selection outside range must clear");
            chart.SetHistory(History(replacement), Origin, Origin.AddSeconds(600));
            chart.SelectLatest();
            chart.SetHistory(History(Sample(180, 63, true, "other-model")), Origin, Origin.AddSeconds(600));
            Check(chart.SelectedReading == null && emitted == null, "same timestamp in different model must not preserve selection");
            chart.SelectLatest(); chart.ClearSelection();
            Check(chart.SelectedReading == null && emitted == null, "clear emits null");
            chart.SetHistory(History(first, second), Origin, Origin);
            chart.SelectLatest();
            Check(chart.VisibleSamples.Count == 0 && chart.SelectedReading == null, "zero-width time range must stay empty");
            chart.SetHistory(History(first, second), Origin.AddSeconds(600), Origin);
            Check(chart.VisibleSamples.Count == 0, "reversed requested range must stay empty");
        }

        private static void Interaction()
        {
            var first = Sample(60, 30);
            var second = Sample(480, 70);
            var chart = Chart(History(first, second));
            var window = new Window { Width = Width, Height = Height, Content = chart };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Point pointer = At(chart, 350).WithY(chart.PlotBounds.Center.Y);
                window.MouseDown(pointer, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(pointer, MouseButton.Left, RawInputModifiers.None);
                Check(ReferenceEquals(chart.SelectedReading, second), "pointer selects nearest actual x, not reading index or interpolation");
                Check(chart.IsFocused && HasColor(Render(chart), Width, new Point(100, 1), Ui.Accent), "pointer focus has visible perimeter");
                Key(chart, Avalonia.Input.Key.Home);
                Check(ReferenceEquals(chart.SelectedReading, first), "Home selects first");
                Key(chart, Avalonia.Input.Key.Right);
                Check(ReferenceEquals(chart.SelectedReading, second), "Right selects next");
                Key(chart, Avalonia.Input.Key.Left);
                Check(ReferenceEquals(chart.SelectedReading, first), "Left selects previous");
                Key(chart, Avalonia.Input.Key.End);
                Check(ReferenceEquals(chart.SelectedReading, second), "End selects latest");
                Point selected = At(chart, 480, percent: 70);
                byte[] selectedImage = Render(chart);
                int cursorPixel = ((int)(chart.PlotBounds.Top + 8) * Width + (int)selected.X) * 4;
                Check(selectedImage[cursorPixel + 1] < 240, "selected reading has cursor");
                Key(chart, Avalonia.Input.Key.Escape);
                Check(chart.SelectedReading == null, "Escape clears");
                Point touchPoint = At(chart, 75);
                using var touch = window.TouchBegin(touchPoint, RawInputModifiers.None);
                window.TouchEnd(touch, touchPoint, RawInputModifiers.None);
                Check(ReferenceEquals(chart.SelectedReading, first), "touch selects actual nearest reading");
            }
            finally { window.Close(); }
        }

        private static void Hover()
        {
            WithLanguages(() =>
            {
                var first = Sample(60, 30);
                var second = Sample(180, 90, true);
                var history = History(first, second, Sample(540, 45));
                var chart = Chart(history);
                var window = new Window { Width = Width, Height = Height, Content = chart };
                try
                {
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    window.MouseMove(At(chart, 180));
                    Check(ToolTip.GetIsOpen(chart), "hover opens exact reading tooltip without clicking");
                    string text = ((TextBlock)ToolTip.GetTip(chart)).Text;
                    Check(text == L.Get("Views.History.SelectedReading", second.ObservedAt.ToLocalTime(), 90, L.Get("Views.History.Charging")), "tooltip uses localized raw value and state");
                    Check(chart.SelectedReading == null, "hover does not overwrite pinned selection");
                    Key(chart, Avalonia.Input.Key.Escape);
                    Check(!ToolTip.GetIsOpen(chart), "Escape dismisses hover");
                    window.MouseMove(At(chart, 60));
                    Check(ToolTip.GetIsOpen(chart), "moving to another reading reopens hover");
                    window.MouseMove(At(chart, 360));
                    Check(!ToolTip.GetIsOpen(chart), "recording gaps do not claim an observed value");
                    window.MouseMove(At(chart, 180));
                    window.MouseMove(new Point(5, 5));
                    Check(!ToolTip.GetIsOpen(chart), "leaving plot closes tooltip");
                    window.MouseMove(At(chart, 60));
                    chart.SetHistory(History(), Origin, Origin.AddSeconds(600));
                    Check(!ToolTip.GetIsOpen(chart), "refresh cannot leave stale hover data");
                }
                finally { window.Close(); }
            });
        }

        private static void Smoothing()
        {
            var spike = Sample(180, 100);
            var history = History(Sample(60, 60), spike, Sample(300, 60), Sample(420, 40, true), Sample(540, 80, true));
            var chart = Chart(history);
            byte[] image = Render(chart);
            Check(HasColor(image, Width, At(chart, 180, percent: 80), Ui.Accent), "weighted trend reduces isolated spike");
            Check(!HasColor(image, Width, At(chart, 180, percent: 100), Ui.Accent), "unselected spike is not drawn as raw trend");
            Check(HasColor(image, Width, At(chart, 300, percent: 60), Ui.Accent), "charge boundary preserves exact endpoint");
            Check(HasColor(image, Width, At(chart, 480, percent: 60), Ui.BatteryCharging), "charging curve has distinct color");
            chart.SelectRelative(1); chart.SelectRelative(1);
            Check(ReferenceEquals(chart.SelectedReading, spike) && spike.Percent == 100, "inspection retains original spike");
            history.Gaps.Add(new BatteryHistoryGap { ObservedAt = Origin.AddSeconds(180) });
            chart.ClearSelection();
            chart.SetHistory(history, Origin, Origin.AddSeconds(600));
            Check(HasColor(Render(chart), Width, At(chart, 180, percent: 100), Ui.Accent), "gap prevents neighboring smoothing");
            string output = Environment.GetEnvironmentVariable("DEVICE_CHART_SCREENSHOTS");
            if (!String.IsNullOrEmpty(output))
                Render(Chart(History(Sample(60, 60), spike, Sample(300, 60), Sample(420, 40, true), Sample(540, 80, true))), Path.Combine(output, "smoothing-colors.png"));
        }

        private static void Key(BatteryHistoryChart chart, Key key)
        {
            var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
            chart.RaiseEvent(args);
            Check(args.Handled, "inspection key must be handled");
        }

        private static void Dense()
        {
            var history = new BatteryHistorySnapshot();
            for (int i = 0; i < 20000; i++) history.Samples.Add(Sample(i, 60));
            var chart = Chart(history, 20000);
            Check(chart.VisibleSamples.Count == 20000, "dense input must not be downsampled");
            chart.SelectLatest();
            Check(ReferenceEquals(chart.SelectedReading, history.Samples[19999]), "last dense reading remains exact");
            chart.ClearSelection();
            byte[] image = Render(chart);
            Point center = At(chart, 10000, 20000);
            Check(HasColor(image, Width, center, Ui.Accent), "dense observations need a line");
            Check(!HasColor(image, Width, center.WithY(center.Y - 3), Ui.Accent), "dense chart must not render a dot on every reading");
            history.Gaps.Add(new BatteryHistoryGap { ObservedAt = Origin.AddSeconds(15000) });
            history.Gaps.Add(new BatteryHistoryGap { ObservedAt = Origin.AddSeconds(100) });
            chart.SetHistory(history, Origin.AddSeconds(1000), Origin.AddSeconds(1100));
            Check(chart.VisibleSamples.Count == 101, "requested range includes exact endpoints only");
            Check(ReferenceEquals(chart.VisibleSamples[0], history.Samples[1000]), "range filtering retains source sample identity");
        }

        private static void Labels()
        {
            WithLanguages(() =>
            {
                foreach (int width in new[] { 280, 456, 920 })
                    foreach (int days in new[] { 1, 7, 30 })
                    {
                        var chart = Chart(History(Sample(0)), days * 86400, width);
                        Check(chart.AxisLabelBounds.Count >= 2 && chart.AxisLabelBounds.Count <= 5, "responsive axis needs two to five labels");
                        double previousRight = Double.NegativeInfinity;
                        foreach (Rect bounds in chart.AxisLabelBounds)
                        {
                            Check(bounds.Left >= chart.PlotBounds.Left && bounds.Right <= chart.PlotBounds.Right + 0.01, "localized label must stay in horizontal plot bounds");
                            Check(bounds.Top > chart.PlotBounds.Bottom + 14 && bounds.Bottom <= Height, "axis labels must remain below charging strip and within control");
                            Check(bounds.Left >= previousRight + 11.9, "localized labels must not overlap");
                            previousRight = bounds.Right;
                        }
                        Render(chart);
                    }
            });
        }

        private static byte[] Render(BatteryHistoryChart chart, string savePath = null)
        {
            int width = (int)chart.Bounds.Width;
            using var bitmap = new RenderTargetBitmap(new PixelSize(width, Height), new Vector(96, 96));
            using (var context = bitmap.CreateDrawingContext())
            {
                context.DrawRectangle(Ui.Surface, null, new Rect(0, 0, width, Height));
                chart.Render(context);
            }
            if (savePath != null) bitmap.Save(savePath, PngBitmapEncoderOptions.Default);
            var bytes = new byte[width * Height * 4];
            var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try { bitmap.CopyPixels(new PixelRect(0, 0, width, Height), pinned.AddrOfPinnedObject(), bytes.Length, width * 4); }
            finally { pinned.Free(); }
            return bytes;
        }

        private static bool HasColor(byte[] pixels, int width, Point point, IBrush brush)
        {
            Color color = ((ISolidColorBrush)brush).Color;
            int x = (int)Math.Round(point.X), y = (int)Math.Round(point.Y);
            for (int row = Math.Max(0, y - 1); row <= Math.Min(Height - 1, y + 1); row++)
                for (int column = Math.Max(0, x - 1); column <= Math.Min(width - 1, x + 1); column++)
                {
                    int i = (row * width + column) * 4;
                    if (pixels[i + 3] > 200 && Math.Abs(pixels[i + 1] - color.G) < 12 &&
                        ((Math.Abs(pixels[i] - color.B) < 12 && Math.Abs(pixels[i + 2] - color.R) < 12) ||
                         (Math.Abs(pixels[i] - color.R) < 12 && Math.Abs(pixels[i + 2] - color.B) < 12))) return true;
                }
            return false;
        }

        private static void WithLanguages(Action action)
        {
            string language = L.Language;
            CultureInfo culture = CultureInfo.CurrentCulture, ui = CultureInfo.CurrentUICulture;
            CultureInfo defaultCulture = CultureInfo.DefaultThreadCurrentCulture, defaultUi = CultureInfo.DefaultThreadCurrentUICulture;
            try
            {
                foreach (string value in new[] { "en", "pt-BR" }) { L.Configure(value); action(); }
            }
            finally
            {
                L.Configure(language);
                CultureInfo.CurrentCulture = culture; CultureInfo.CurrentUICulture = ui;
                CultureInfo.DefaultThreadCurrentCulture = defaultCulture; CultureInfo.DefaultThreadCurrentUICulture = defaultUi;
            }
        }

        private static void Screenshots()
        {
            string root = Environment.GetEnvironmentVariable("DEVICE_CHART_SCREENSHOTS");
            Check(Path.IsPathFullyQualified(root), "screenshot directory must be absolute");
            Directory.CreateDirectory(root);
            WithLanguages(() =>
            {
                foreach (int days in new[] { 1, 7, 30 })
                {
                    var history = new BatteryHistorySnapshot();
                    int duration = days * 86400;
                    for (int at = 0; at <= duration; at += 180)
                    {
                        if (at > duration * 0.3 && at < duration * 0.42) continue;
                        double phase = (at % 86400) / 86400.0;
                        bool charging = phase > 0.7 && phase < 0.85;
                        int percent = charging ? 35 + (int)((phase - 0.7) / 0.15 * 55) : 90 - (int)(phase * 50);
                        history.Samples.Add(Sample(at, percent, charging));
                    }
                    history.Gaps.Add(new BatteryHistoryGap { ObservedAt = Origin.AddSeconds(duration * 0.6) });
                    Render(Chart(history, duration, 920), Path.Combine(root, L.Language + "-" + days + "d-dense-gaps-charging.png"));
                    Render(Chart(history, duration, 280), Path.Combine(root, L.Language + "-" + days + "d-narrow.png"));
                }
                Render(Chart(History(), 86400), Path.Combine(root, L.Language + "-empty.png"));
                Render(Chart(History(Sample(43200, 60, true)), 86400), Path.Combine(root, L.Language + "-single.png"));
            });
        }
    }
}
