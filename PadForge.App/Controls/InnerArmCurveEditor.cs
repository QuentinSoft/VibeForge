using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PadForge.Engine;

namespace PadForge.Controls
{
    /// <summary>
    /// A width-envelope editor, separate from the response curve. The whole
    /// validated profile value is changed atomically, through a two-way binding.
    /// No input polling or curve conversion is done by the control.
    /// </summary>
    public sealed class InnerArmCurveEditor : FrameworkElement
    {
        public static readonly DependencyProperty CurveProperty = DependencyProperty.Register(
            nameof(Curve), typeof(string), typeof(InnerArmCurveEditor),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault |
                FrameworkPropertyMetadataOptions.AffectsRender, OnCurveChanged));

        public string Curve
        {
            get => (string)GetValue(CurveProperty);
            set => SetValue(CurveProperty, value);
        }

        private InnerArmCurve _settings = InnerArmCurve.Default;
        private int _dragIndex = -1;
        private int _selectedIndex;

        public InnerArmCurveEditor()
        {
            Focusable = true;
            ClipToBounds = true;
            Cursor = Cursors.Cross;
            DataContextChanged += (_, _) => EndDrag();
            IsEnabledChanged += (_, _) => { if (!IsEnabled) EndDrag(); };
            PadForge.Common.Themes.ThemeTokens.Follow(this, InvalidateVisual);
        }

        private static void OnCurveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var editor = (InnerArmCurveEditor)d;
            editor._settings = InnerArmCurve.Parse((string)e.NewValue);
        }

        private Rect Plot => new(12, 12, Math.Max(1, ActualWidth - 24), Math.Max(1, ActualHeight - 24));

        private Point Project(Rect plot, double position, double width)
            => new(plot.Left + plot.Width * position / 100, plot.Bottom - plot.Height * width / InnerArmCurve.MaxWidthPercent);

        private Point Handle(Rect plot, int index)
        {
            var point = _settings.Point(index);
            return Project(plot, point.Position, point.Width);
        }

        private Brush FindBrush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            var plot = Plot;
            var grid = new Pen(FindBrush("RadarGridBrush", Brushes.DimGray), 1);
            var frame = new Pen(FindBrush("SteelLineBrush", Brushes.Gray), 1);
            Brush accent = FindBrush("EmberHotBrush", Brushes.CornflowerBlue);
            Brush background = FindBrush("SteelGroundBrush", Brushes.Black);
            var line = new Pen(accent, 2);

            // Transparent full rect for predictable mouse hit-testing at edges.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            dc.DrawRectangle(background, frame, plot);
            for (int i = 1; i < 4; i++)
            {
                double x = plot.Left + plot.Width * i / 4;
                double y = plot.Top + plot.Height * i / 4;
                dc.DrawLine(grid, new Point(x, plot.Top), new Point(x, plot.Bottom));
                dc.DrawLine(i == 2 ? frame : grid, new Point(plot.Left, y), new Point(plot.Right, y));
            }

            // Include authored knots as well as uniform samples. The same
            // evaluator is used by the runtime and plot geometry.
            var distances = new SortedSet<double> { 0, 100, _settings.StartX, _settings.MidX, _settings.EndX };
            for (int i = 1; i < 128; i++) distances.Add(100.0 * i / 128);
            var path = new StreamGeometry();
            using (var ctx = path.Open())
            {
                ctx.BeginFigure(Project(plot, 0, 100 * _settings.Evaluate(0)), false, false);
                foreach (double x in distances)
                    ctx.LineTo(Project(plot, x, 100 * _settings.Evaluate(x / 100)), true, false);
            }
            path.Freeze();
            dc.DrawGeometry(null, line, path);

            for (int i = 0; i < 3; i++)
            {
                bool selected = i == _dragIndex || (IsKeyboardFocused && i == _selectedIndex);
                dc.DrawEllipse(selected ? accent : background, new Pen(accent, selected ? 2 : 1.5),
                    Handle(plot, i), selected ? 6 : 5, selected ? 6 : 5);
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (!IsEnabled) return;
            Point p = e.GetPosition(this);
            int hit = -1;
            double best = 14 * 14;
            for (int i = 0; i < 3; i++)
            {
                Vector delta = p - Handle(Plot, i);
                if (delta.LengthSquared <= best)
                {
                    hit = i;
                    best = delta.LengthSquared;
                }
            }
            if (hit < 0) return;
            Focus();
            _selectedIndex = hit;
            _dragIndex = hit;
            if (!CaptureMouse()) _dragIndex = -1;
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragIndex < 0 || !IsMouseCaptured) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndDrag();
                return;
            }
            Point p = e.GetPosition(this);
            Rect plot = Plot;
            ChangePoint(_dragIndex, (p.X - plot.Left) / plot.Width * 100,
                (plot.Bottom - p.Y) / plot.Height * InnerArmCurve.MaxWidthPercent);
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_dragIndex < 0) return;
            EndDrag();
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            _dragIndex = -1;
            InvalidateVisual();
            base.OnLostMouseCapture(e);
        }

        private void EndDrag()
        {
            _dragIndex = -1;
            if (IsMouseCaptured) ReleaseMouseCapture();
            InvalidateVisual();
        }

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            InvalidateVisual();
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnLostKeyboardFocus(e);
            InvalidateVisual();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!IsEnabled) return;
            if (e.Key is Key.D1 or Key.D2 or Key.D3)
            {
                _selectedIndex = (int)e.Key - (int)Key.D1;
                InvalidateVisual();
                e.Handled = true;
                return;
            }
            var p = _settings.Point(_selectedIndex);
            double step = (Keyboard.Modifiers & ModifierKeys.Control) != 0 ? 0.1 : 1;
            switch (e.Key)
            {
                case Key.Left: ChangePoint(_selectedIndex, p.Position - step, p.Width); break;
                case Key.Right: ChangePoint(_selectedIndex, p.Position + step, p.Width); break;
                case Key.Up: ChangePoint(_selectedIndex, p.Position, p.Width + step); break;
                case Key.Down: ChangePoint(_selectedIndex, p.Position, p.Width - step); break;
                default: return;
            }
            e.Handled = true;
        }

        private void ChangePoint(int index, double position, double width)
        {
            string next = _settings.WithPoint(index, position, width).ToStorage();
            if (next == Curve) return;
            SetCurrentValue(CurveProperty, next);
            GetBindingExpression(CurveProperty)?.UpdateSource();
        }
    }
}
