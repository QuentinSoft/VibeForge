using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PadForge.ViewModels;

namespace PadForge.Common
{
    /// <summary>Ember artifact stick trail (#175): a smooth connected dotted
    /// line tracing the recent stick path, cold for the raw position and
    /// ember for the forged output. Dots are emitted by arc-length
    /// resampling: a new dot appears exactly every SPACING units of travel,
    /// interpolated along the path, so the trail is single-file and evenly
    /// spaced at any hand speed and immune to sensor jitter. Dots age out
    /// over about a second, so the trail drains when the stick rests. The
    /// UI-rate sampler runs only while enabled, loaded and visible.</summary>
    public static class StickTrailBehavior
    {
        private const int MaxDots = 46;
        private const double PlotSize = 200;
        private const double DotSize = 3.0;
        private const double Spacing = 0.02;      // normalized units between dots (~4px)
        private const double FadeMs = 1100;       // age at which a dot fully dissolves

        public static readonly DependencyProperty IsEnabledProperty =
            DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(StickTrailBehavior),
                new PropertyMetadata(false, OnIsEnabledChanged));

        public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);
        public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);

        public static readonly DependencyProperty ShowRawProperty =
            DependencyProperty.RegisterAttached("ShowRaw", typeof(bool), typeof(StickTrailBehavior),
                new PropertyMetadata(true, OnLayerChanged));
        public static void SetShowRaw(DependencyObject obj, bool value) => obj.SetValue(ShowRawProperty, value);
        public static bool GetShowRaw(DependencyObject obj) => (bool)obj.GetValue(ShowRawProperty);

        public static readonly DependencyProperty ShowOutputProperty =
            DependencyProperty.RegisterAttached("ShowOutput", typeof(bool), typeof(StickTrailBehavior),
                new PropertyMetadata(true, OnLayerChanged));
        public static void SetShowOutput(DependencyObject obj, bool value) => obj.SetValue(ShowOutputProperty, value);
        public static bool GetShowOutput(DependencyObject obj) => (bool)obj.GetValue(ShowOutputProperty);

        private static void OnLayerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not Canvas canvas || canvas.GetValue(StateProperty) is not TrailState state) return;
            if (!(bool)e.NewValue) ResetSignal(e.Property == ShowRawProperty ? state.Raw : state.Out);
            RefreshTimer(canvas, state);
        }

        private static readonly DependencyProperty StateProperty =
            DependencyProperty.RegisterAttached("State", typeof(TrailState), typeof(StickTrailBehavior),
                new PropertyMetadata(null));


        private sealed class Signal
        {
            public Ellipse[] Dots;
            public double[] AgeMs;
            public int Head;
            public int Count;
            public double LastX;
            public double LastY;
            public bool HasLast;
        }

        private sealed class TrailState
        {
            public DispatcherTimer Timer;
            public Signal Raw;
            public Signal Out;
            public long LastTimestamp;
        }

        private static Signal MakeSignal(Canvas canvas, Brush brush)
        {
            var sig = new Signal
            {
                Dots = new Ellipse[MaxDots],
                AgeMs = new double[MaxDots],
            };
            for (int i = 0; i < MaxDots; i++)
            {
                sig.Dots[i] = new Ellipse
                {
                    Width = DotSize,
                    Height = DotSize,
                    Fill = brush,
                    Opacity = 0,
                    IsHitTestVisible = false,
                };
                canvas.Children.Add(sig.Dots[i]);
            }
            return sig;
        }

        private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not Canvas canvas) return;
            var state = (TrailState)canvas.GetValue(StateProperty);
            if (!(bool)e.NewValue)
            {
                if (state != null) Stop(state);
                return;
            }

            // Lazy installation: the clean monitor defaults to no trail.
            // No timer, dots or theme handlers are allocated until requested.
            if (state == null)
            {
                if (!SystemParameters.ClientAreaAnimation) return;
                state = CreateState(canvas);
                canvas.SetValue(StateProperty, state);
            }
            RefreshTimer(canvas, state);
        }

        private static TrailState CreateState(Canvas canvas)
        {
            var state = new TrailState
            {
                Raw = MakeSignal(canvas, PadForge.Common.Themes.ThemeLook.InputBrush),
                Out = MakeSignal(canvas, PadForge.Common.Themes.ThemeLook.TrailBrush),
            };
            PadForge.Common.Themes.ThemeTokens.Follow(canvas, () =>
            {
                foreach (var dot in state.Raw.Dots) dot.Fill = PadForge.Common.Themes.ThemeLook.InputBrush;
                foreach (var dot in state.Out.Dots) dot.Fill = PadForge.Common.Themes.ThemeLook.TrailBrush;
            });
            // The input service publishes preview samples at 30Hz. Sampling
            // twice per sample adds layout work without adding information.
            state.Timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
            state.Timer.Tick += (_, _) =>
            {
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                double elapsedMs = (now - state.LastTimestamp) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                state.LastTimestamp = now;

                if (!GetIsEnabled(canvas) || !canvas.IsLoaded || !canvas.IsVisible)
                {
                    Stop(state);
                    return;
                }
                if (!SystemParameters.ClientAreaAnimation || AmbientMotionProbe.Instance.IsWindowMinimized ||
                    canvas.DataContext is not StickConfigItem stick)
                {
                    if (state.Raw.HasLast || state.Out.HasLast)
                    {
                        ResetSignal(state.Raw);
                        ResetSignal(state.Out);
                    }
                    return;
                }
                if (GetShowRaw(canvas)) StepSignal(state.Raw, stick.RawPosX, stick.RawPosY, elapsedMs);
                if (GetShowOutput(canvas)) StepSignal(state.Out, stick.LiveX, stick.LiveY, elapsedMs);
            };
            // The element remains IsVisible while minimized. Stop the
            // actual timer (not just drawing) until the window can render.
            bool observing = false;
            EventHandler onRenderability = (_, _) => RefreshTimer(canvas, state);
            void Attach()
            {
                if (!observing)
                {
                    AmbientMotionProbe.Instance.RenderabilityChanged += onRenderability;
                    observing = true;
                }
                RefreshTimer(canvas, state);
            }
            canvas.Loaded += (_, _) => Attach();
            canvas.Unloaded += (_, _) =>
            {
                if (observing)
                {
                    AmbientMotionProbe.Instance.RenderabilityChanged -= onRenderability;
                    observing = false;
                }
                Stop(state);
            };
            if (canvas.IsLoaded) Attach();
            canvas.IsVisibleChanged += (_, _) => RefreshTimer(canvas, state);
            canvas.DataContextChanged += (_, _) =>
            {
                ResetSignal(state.Raw);
                ResetSignal(state.Out);
            };
            return state;
        }

        private static void RefreshTimer(Canvas canvas, TrailState state)
        {
            if (!GetIsEnabled(canvas) || !canvas.IsLoaded || !canvas.IsVisible || !SystemParameters.ClientAreaAnimation ||
                AmbientMotionProbe.Instance.IsWindowMinimized || (!GetShowRaw(canvas) && !GetShowOutput(canvas)))
            {
                Stop(state);
                return;
            }
            if (!state.Timer.IsEnabled)
            {
                state.LastTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
                state.Timer.Start();
            }
        }

        private static void Stop(TrailState state)
        {
            state.Timer.Stop();
            ResetSignal(state.Raw);
            ResetSignal(state.Out);
        }

        private static void ResetSignal(Signal s)
        {
            s.Head = 0;
            s.Count = 0;
            s.HasLast = false;
            foreach (var dot in s.Dots) dot.Opacity = 0;
        }

        private static void StepSignal(Signal s, double x, double y, double elapsedMs)
        {
            if (!double.IsFinite(x) || !double.IsFinite(y)) return;
            x = Math.Clamp(x, 0, 1);
            y = Math.Clamp(y, 0, 1);
            if (!s.HasLast)
            {
                s.LastX = x;
                s.LastY = y;
                s.HasLast = true;
            }

            // Arc-length resampling: emit dots at exact SPACING intervals
            // along the segment from the last emitted point to the current
            // position, so the trail reads as one connected dotted line.
            double dx = x - s.LastX, dy = y - s.LastY;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            int guard = 0;
            while (dist >= Spacing && guard++ < MaxDots)
            {
                double t = Spacing / dist;
                s.LastX += dx * t;
                s.LastY += dy * t;
                Emit(s, s.LastX, s.LastY);
                dx = x - s.LastX;
                dy = y - s.LastY;
                dist = Math.Sqrt(dx * dx + dy * dy);
            }

            // Age and render every dot; old dots dissolve so a resting
            // stick's trail drains away instead of lingering.
            for (int i = 0; i < s.Count; i++)
            {
                int idx = (s.Head - s.Count + i + MaxDots * 2) % MaxDots;
                s.AgeMs[idx] += Math.Max(0, elapsedMs);
                double rampAlpha = (i + 1) / (double)s.Count * 0.5;
                double ageAlpha = Math.Max(0, 1.0 - s.AgeMs[idx] / FadeMs);
                var dot = s.Dots[idx];
                dot.Opacity = rampAlpha * ageAlpha;
            }
            // Drop fully dissolved dots off the tail.
            while (s.Count > 0)
            {
                int tail = (s.Head - s.Count + MaxDots) % MaxDots;
                if (s.AgeMs[tail] < FadeMs) break;
                s.Dots[tail].Opacity = 0;
                s.Count--;
            }
        }

        private static void Emit(Signal s, double x, double y)
        {
            // A dot never moves after emission; only its opacity changes.
            Canvas.SetLeft(s.Dots[s.Head], x * PlotSize - DotSize / 2);
            Canvas.SetTop(s.Dots[s.Head], y * PlotSize - DotSize / 2);
            s.AgeMs[s.Head] = 0;
            s.Head = (s.Head + 1) % MaxDots;
            if (s.Count < MaxDots) s.Count++;
        }
    }
}
