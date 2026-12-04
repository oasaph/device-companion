// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Layout;

namespace DeviceCompanion
{

    public sealed class InputTester : UserControl, IDisposable
    {
        private static readonly string[] ButtonNames = { L.Get("Views.Tester.Left"), L.Get("Views.Tester.Right"), L.Get("Views.Tester.Middle"), L.Get("Views.Tester.Back"), L.Get("Views.Tester.Forward") };
        private readonly InputTestState state = new InputTestState();
        private readonly IMouseObservationSource source;
        private bool pageActive;
        private string physicalId;
        private long reconnectAt;
        private readonly Func<long> now;
        private readonly DispatcherTimer refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly CheckBox animateFloor = new CheckBox { Content = L.Get("Views.Tester.Animate"), IsChecked = true };
        private readonly MotionFloor floor = new MotionFloor();
        private readonly TesterTelemetry telemetry = new TesterTelemetry();
        private readonly TextBlock dpiStatus = Ui.Text(""), wheelStatus = Ui.Text(""), movementStatus = Ui.Text("");
        private bool dpiAvailable, shownDpi, shownMoving, systemMotion;
        private bool wired, bluetoothInput;
        private long preferenceCheck;
        private readonly TextBlock status = Ui.Text("");
        private readonly TextBlock warning = Ui.Text("", foreground: Ui.Warning);
        private readonly TextBlock motion = Ui.Text("");
        private readonly TextBlock wheel = Ui.Text("");
        private readonly TextBlock[] buttons = new TextBlock[5];
        private readonly DeviceArtwork model = new DeviceArtwork { ShowInput = true, Width = 280, Height = 360, HorizontalAlignment = HorizontalAlignment.Center };
        private readonly InputProjection projection = new InputProjection();
        private int shownRecentMask, shownWheelDirection;
        private readonly TextBlock modelStatus = Ui.Text(L.Get("Views.Tester.Stopped"), 13, Ui.Muted);
        private bool dirty, shownLongHold, disposing;
        private bool seenTarget;
        private string stopMessage = L.Get("Views.Tester.Hidden");

        public bool IsTesting { get; private set; }
        // UI-thread notification: true follows successful registration, before the
        // message loop can dispatch input. False follows confirmed ownership release.
        public event Action<bool> TestingChanged;

        public InputTester() : this(PlatformServices.Current.CreateMouseObservationSource(), Stopwatch.StartNew()) { }

        private InputTester(IMouseObservationSource source, Stopwatch clock) : this(source, () => clock.ElapsedMilliseconds) { }

        internal InputTester(IMouseObservationSource source, Func<long> now)
        {
            this.source = source ?? throw new ArgumentNullException(nameof(source));
            this.now = now ?? throw new ArgumentNullException(nameof(now));
            var reset = Ui.Button(L.Get("Views.Tester.Reset"), ResetObservations);
            AutomationProperties.SetName(animateFloor, L.Get("Views.Tester.Animate"));
            animateFloor.IsCheckedChanged += delegate { RenderState(); };
            var observations = Ui.Stack(); observations.Spacing = 8;
            for (int i = 0; i < buttons.Length; i++)
            {
                buttons[i] = Ui.Text("", 14);
                observations.Children.Add(buttons[i]);
            }
            var modelView = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8 };
            modelView.Children.Add(Ui.Stack(dpiStatus, wheelStatus, movementStatus));
            var fittedModel = new Viewbox { Child = model, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            var surface = new Grid { ClipToBounds = true, Children = { floor, fittedModel } };
            Grid.SetRow(surface, 1); modelView.Children.Add(surface);
            Grid.SetRow(modelStatus, 2); modelView.Children.Add(modelStatus);
            var counts = Ui.Stack(observations, Ui.Text(L.Get("Views.Tester.Legend"), 12, Ui.Muted));
            var details = Ui.Stack(wheel, motion, warning,
                Ui.Text(L.Get(PlatformServices.Current.SupportsMappings ? "Views.Tester.Help" : "InputPlatform.Help"), 13, Ui.Muted));
            var views = new TabControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
            AutomationProperties.SetName(views, L.Get("Views.Tester.Views"));
            views.Items.Add(new TabItem { Header = L.Get("Views.Tester.Mouse"), Content = modelView });
            views.Items.Add(new TabItem { Header = L.Get("Views.Tester.Buttons"), Content = new Viewbox { Child = counts, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top } });
            views.Items.Add(new TabItem { Header = L.Get("Views.Tester.Details"), Content = new Viewbox { Child = details, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top } });
            views.SelectedIndex = 0;
            var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 10 };
            layout.Children.Add(Ui.Row(reset, animateFloor));
            status.FontSize = 13; Grid.SetRow(status, 1); layout.Children.Add(status);
            var card = Ui.Card(views); card.Padding = new Thickness(12); Grid.SetRow(card, 2); layout.Children.Add(card);
            layout.SizeChanged += delegate { double width = Math.Max(220, layout.Bounds.Width - 48); counts.Width = width; details.Width = width; };
            Content = layout;
            // Consume only this page's routed UI wheel event, never native Raw Input.
            // This also prevents template tab headers from scrolling during wheel tests.
            AddHandler(Avalonia.Input.InputElement.PointerWheelChangedEvent, (_, e) => e.Handled = true, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            refresh.Tick += RefreshTick;
            source.Observed += Observe;
            source.StatusChanged += SourceStatus;
            RenderState();
        }

        private void RefreshTick(object sender, EventArgs e) => RefreshObservations();

        internal void RefreshObservations()
        {
            if (!pageActive) return;
            if (!IsEffectivelyVisible) { StopTesting(); return; }
            long now = this.now();
            bool preferencesChanged = false;
            if (now >= preferenceCheck) { bool allowed = PlatformServices.Current.SystemMotionAllowed; preferencesChanged = allowed != systemMotion; systemMotion = allowed; preferenceCheck = now + 1000; }
            if (pageActive && !IsTesting && now >= reconnectAt) { reconnectAt = now + 1000; StartTesting(); }
            if (dirty || preferencesChanged || telemetry.DpiActive(now) != shownDpi || telemetry.Moving(now) != shownMoving || state.HasLongHold(now) != shownLongHold || projection.RecentButtons(now) != shownRecentMask || projection.WheelDirection(now) != shownWheelDirection) RenderState();
        }

        internal void UpdateDpiContext(bool available, int stage, bool cable, bool bluetooth = false)
        {
            bool changed = dpiAvailable != available || wired != cable || bluetoothInput != bluetooth;
            if (!pageActive || telemetry.Stage == 0 || wired != cable) telemetry.SetBaseline(stage);
            dpiAvailable = available; wired = cable; bluetoothInput = bluetooth;
            if (changed) { dirty = true; if (!pageActive) RenderState(); }
        }
        internal void ObserveDpiStage(int stage)
        {
            if (!pageActive || !IsEffectivelyVisible || !dpiAvailable) return;
            telemetry.ObserveDpi(stage, now()); dirty = true;
        }
        internal void EnsureObserving()
        {
            if (!disposing && IsEffectivelyVisible && TopLevel.GetTopLevel(this)?.IsVisible == true) StartTesting();
        }
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            Dispatcher.UIThread.Post(EnsureObserving);
        }

        internal void SetDevice(string selectedPhysicalId)
        {
            Dispatcher.UIThread.VerifyAccess();
            if (String.Equals(physicalId, selectedPhysicalId, StringComparison.Ordinal)) return;
            bool active = pageActive;
            StopTesting();
            physicalId = selectedPhysicalId;
            state.InvalidateButtonKnowledge(); projection.Reset(); telemetry.Reset(); seenTarget = false;
            if (active) StartTesting();
        }

        private void StartTesting()
        {
            Dispatcher.UIThread.VerifyAccess();
            if (disposing || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) == null) return;
            if (IsTesting)
            {
                if (pageActive) return;
                StopTesting();
                if (IsTesting) return; // Registration is still owned after failed cleanup.
            }
            pageActive = true;
            refresh.Start();
            systemMotion = PlatformServices.Current.SystemMotionAllowed;
            if (!source.TryStart(physicalId, out var failure))
            {
                ObservationStatus = failure;
                stopMessage = L.Get("InputPlatform." + failure);
                reconnectAt = now() + 1000;
                RenderState();
                return;
            }
            state.InvalidateButtonKnowledge(); projection.Reset(); seenTarget = false;
            IsTesting = true;
            try { TestingChanged?.Invoke(true); }
            catch { StopTesting(); throw; }
            RenderState();
        }

        private void Observe(MouseObservation observation)
        {
            if (!IsTesting || !pageActive) return;
            long now = this.now();
            state.Apply(observation, now);
            projection.Observe(observation, now);
            if (observation.Kind == MouseObservationKind.RelativeMotion)
                telemetry.ObserveMotion(observation.X, observation.Y, now, animateFloor.IsChecked == true && systemMotion);
            if (observation.Kind == MouseObservationKind.Discontinuity) telemetry.StopMotion();
            if (observation.Kind == MouseObservationKind.Report) seenTarget = true;
            dirty = true;
        }

        internal MouseObservationStatus ObservationStatus { get; private set; }

        private void SourceStatus(MouseObservationStatus value)
        {
            ObservationStatus = value;
            if (!pageActive) return;
            if (!source.IsRunning && IsTesting)
            {
                IsTesting = false; state.InvalidateButtonKnowledge(); projection.Reset(); telemetry.StopMotion();
                TestingChanged?.Invoke(false);
            }
            stopMessage = L.Get("InputPlatform." + value);
            if (value == MouseObservationStatus.LostSynchronization) seenTarget = false;
            dirty = true;
        }

        public void StopTesting()
        {
            Dispatcher.UIThread.VerifyAccess();
            bool wasTesting = IsTesting;
            refresh.Stop(); pageActive = false;
            projection.Reset(); telemetry.Stop(); state.InvalidateButtonKnowledge();
            bool stopped = source.TryStop(out var failure);
            IsTesting = source.IsRunning;
            ObservationStatus = stopped ? MouseObservationStatus.Stopped : failure;
            stopMessage = stopped ? L.Get("Views.Tester.Retained") : L.Get("InputPlatform." + failure);
            if (!disposing) RenderState();
            if (wasTesting && !IsTesting) TestingChanged?.Invoke(false);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsVisibleProperty && !IsVisible && pageActive) StopTesting();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            if (pageActive) StopTesting();
            base.OnDetachedFromVisualTree(e);
        }

        public void Dispose()
        {
            Dispatcher.UIThread.VerifyAccess();
            if (disposing) return;
            StopTesting();
            source.Dispose(); // Retains native resources and permits retry if unregister failed.
            if (IsTesting) { IsTesting = false; TestingChanged?.Invoke(false); }
            disposing = true;
            refresh.Tick -= RefreshTick;
            source.Observed -= Observe;
            source.StatusChanged -= SourceStatus;
        }

        private void ResetObservations()
        {
            source.ResetBoundary(); state.Reset(); projection.Reset(); telemetry.Reset(); seenTarget = false;
            dirty = true; RenderState();
        }


        private void RenderState()
        {
            dirty = false;
            shownLongHold = IsTesting && state.HasLongHold(now());
            status.Text = !IsTesting ? stopMessage : seenTarget
                ? L.Get(PlatformServices.Current.SupportsMappings ? "Views.Tester.Live" : "InputPlatform.Live")
                : L.Get("Views.Tester.Prompt");
            for (int i = 0; i < buttons.Length; i++)
            {
                string buttonState = !state.Known[i] ? L.Get("Views.Tester.NotObserved") : IsTesting
                    ? (state.Held[i] ? L.Get("Views.Tester.Down") : L.Get("Views.Tester.Up"))
                    : (state.Held[i] ? L.Get("Views.Tester.LastDown") : L.Get("Views.Tester.LastUp"));
                buttons[i].Text = L.Get("Views.Tester.ButtonState", ButtonNames[i], buttonState, state.Downs[i], state.Ups[i]);
                buttons[i].FontWeight = IsTesting && state.Held[i] ? FontWeight.Bold : FontWeight.Normal;
            }
            shownRecentMask = IsTesting ? projection.RecentButtons(now()) : 0;
            shownWheelDirection = IsTesting ? projection.WheelDirection(now()) : 0;
            model.SetInputState(state, IsTesting, shownRecentMask, shownWheelDirection);
            shownDpi = pageActive && dpiAvailable && telemetry.DpiActive(now());
            shownMoving = IsTesting && telemetry.Moving(now());
            model.SetDpiActivity(shownDpi);
            floor.SetOffset(telemetry.FloorX, telemetry.FloorY, animateFloor.IsChecked == true && systemMotion);
            dpiStatus.Text = !dpiAvailable ? L.Get(bluetoothInput ? "Views.Tester.DpiUnavailableBluetooth" : "Views.Tester.DpiUnavailable")
                : L.Get(telemetry.PreviousStage > 0
                    ? (wired ? "Views.Tester.DpiChangedCable" : "Views.Tester.DpiChanged")
                    : (wired ? "Views.Tester.DpiCable" : "Views.Tester.Dpi"), telemetry.Stage, telemetry.DpiEvents, telemetry.PreviousStage);
            wheelStatus.Text = L.Get("Views.Tester.WheelStatus", state.VerticalPositive, state.VerticalNegative);
            movementStatus.Text = L.Get("Views.Tester.Movement", shownMoving ? L.Get("Views.Tester.Moving") : L.Get("Views.Tester.Stationary"), shownMoving ? telemetry.DeltaX : 0, shownMoving ? telemetry.DeltaY : 0, telemetry.TravelX, telemetry.TravelY);
            modelStatus.Text = IsTesting ? "" : stopMessage;
            modelStatus.IsVisible = !IsTesting;
            wheel.Text = L.Get("Views.Tester.WheelDetails", state.VerticalPositive, state.VerticalNegative, state.VerticalDelta, state.HorizontalPositive, state.HorizontalNegative, state.HorizontalDelta);
            motion.Text = L.Get("Views.Tester.MotionDetails", state.X, state.Y, state.Reports, state.AbsoluteReports);
            warning.Text = shownLongHold
                ? L.Get("Views.Tester.LongHold")
                : L.Get("Views.Tester.WheelReports");
        }

    }
}
