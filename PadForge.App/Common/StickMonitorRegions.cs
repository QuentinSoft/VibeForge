using System;
using System.Collections.Generic;
using PadForge.Engine;
using System.Windows;
using System.Windows.Media;
using PadForge.Engine.Data;

namespace PadForge.Common
{
    /// <summary>
    /// Original visual guide for configured stick deadzones in the common
    /// 200-by-200 plot frame. Fully dead center is separate from regions
    /// which suppress only one axis. These are configuration guides; the
    /// live output marker still comes from the actual tuning pipeline.
    /// </summary>
    internal sealed class StickMonitorRegions
    {
        private const double Center = 100;
        private const double Size = 200;

        private StickMonitorRegions(Geometry center, Geometry directional)
        {
            CenterGate = Freeze(center);
            DirectionalGate = Freeze(directional);
        }

        public Geometry CenterGate { get; }
        public Geometry DirectionalGate { get; }

        public static StickMonitorRegions Create(DeadZoneShape shape, double widthX, double widthY, InnerArmCurve armCurve = null, DirectionalDeadzoneOptions directionalOptions = default)
        {
            if (directionalOptions.ActiveFor(shape).Enabled) return CreateDirectional(shape, directionalOptions, armCurve);
            double x = Clamp(widthX), y = Clamp(widthY);
            if (armCurve?.ActiveFor(shape) != null)
                return CreateCustom(shape, x, y, armCurve);
            Geometry center = Geometry.Empty, directional = Geometry.Empty;

            switch (shape)
            {
                case DeadZoneShape.Radial:
                case DeadZoneShape.ScaledRadial:
                    center = Ellipse(x, y);
                    break;
                case DeadZoneShape.Square:
                    center = RectGate(x, y);
                    break;
                case DeadZoneShape.Axial:
                    center = RectGate(x, y);
                    directional = Strips(x, y, false);
                    break;
                case DeadZoneShape.DiagonalCross:
                    // The runtime's diagonal coordinates are the half-sum
                    // and half-difference. Perpendicular width is sqrt(2)
                    // times the configured threshold in plot coordinates.
                    x *= Math.Sqrt(2);
                    y *= Math.Sqrt(2);
                    center = RotateAndClip(RectGate(x, y));
                    directional = Strips(x, y, true);
                    break;
                case DeadZoneShape.Hybrid:
                    center = Ellipse(x, y);
                    directional = Sloped(x, y);
                    break;
                case DeadZoneShape.SlopedAxial:
                case DeadZoneShape.SlopedScaledAxial:
                    directional = Sloped(x, y);
                    break;
            }

            // Do not double-paint the overlap. In the center the output is
            // zero; outside it the directional guide shows axis suppression.
            if (!center.IsEmpty() && !directional.IsEmpty())
                directional = new CombinedGeometry(GeometryCombineMode.Exclude, directional, center);

            return new StickMonitorRegions(center, directional);
        }

        private static StickMonitorRegions CreateDirectional(DeadZoneShape shape, DirectionalDeadzoneOptions d, InnerArmCurve curve)
        {
            Geometry ellipse = Geometry.Empty, box = Geometry.Empty;
            if (d.Left + d.Right > 0 && d.Up + d.Down > 0)
            {
                box = new RectangleGeometry(new Rect(Center - d.Left, Center - d.Up, d.Left + d.Right, d.Up + d.Down));
                var path = new StreamGeometry();
                using (var ctx = path.Open())
                {
                    for (int i = 0; i < 128; i++)
                    {
                        double a = i * 2 * Math.PI / 128, x = Math.Cos(a), y = Math.Sin(a);
                        var pt = new Point(Center + x * (x < 0 ? d.Left : d.Right), Center + y * (y < 0 ? d.Up : d.Down));
                        if (i == 0) ctx.BeginFigure(pt, true, true); else ctx.LineTo(pt, true, false);
                    }
                }
                ellipse = path;
            }
            if (shape is DeadZoneShape.Radial or DeadZoneShape.ScaledRadial) return new(ellipse, Geometry.Empty);
            if (shape == DeadZoneShape.Square) return new(box, Geometry.Empty);
            var positions = new SortedSet<double>();
            for (int i = -128; i <= 128; i++) positions.Add(i / 128.0);
            if (curve != null)
                foreach (double knot in new[] { curve.StartX / 100, curve.MidX / 100, curve.EndX / 100 })
                { positions.Add(knot); positions.Add(-knot); }
            bool sloped = shape != DeadZoneShape.Axial;
            Geometry Strip(double negative, double positive, bool vertical)
            {
                if (negative + positive <= 0) return Geometry.Empty;
                var path = new StreamGeometry();
                using (var ctx = path.Open())
                {
                    Point At(double pos, bool neg)
                    {
                        double w = neg ? negative : positive;
                        w = curve != null ? curve.WidthAt(shape, w, Math.Abs(pos)) : w * (sloped ? Math.Abs(pos) : 1);
                        double v = Center + (neg ? -w : w);
                        return vertical ? new Point(v, Center + pos * Center) : new Point(Center + pos * Center, v);
                    }
                    bool first = true;
                    foreach (double pos in positions)
                    {
                        var pt = At(pos, true);
                        if (first) { ctx.BeginFigure(pt, true, true); first = false; } else ctx.LineTo(pt, true, false);
                    }
                    var reversed = new List<double>(positions);
                    reversed.Reverse();
                    foreach (double pos in reversed) ctx.LineTo(At(pos, false), true, false);
                }
                return path;
            }
            var vertical = Strip(d.Left, d.Right, true);
            var horizontal = Strip(d.Up, d.Down, false);
            var center = Combine(GeometryCombineMode.Intersect, vertical, horizontal);
            if (shape == DeadZoneShape.Hybrid) center = Combine(GeometryCombineMode.Union, center, ellipse);
            var directional = Combine(GeometryCombineMode.Union, vertical, horizontal);
            return new(center, Combine(GeometryCombineMode.Exclude, directional, center));
        }

        // The same analytic envelope as the engine, sampled in the calibrated
        // input frame for display only. Include exact knots so a short segment
        // between two adjacent authored points cannot disappear between samples.
        private static StickMonitorRegions CreateCustom(DeadZoneShape shape, double x, double y, InnerArmCurve curve)
        {
            var distances = new SortedSet<double> { 0, 1, curve.StartX / 100, curve.MidX / 100, curve.EndX / 100 };
            for (int i = 1; i < 128; i++) distances.Add(i / 128.0);
            var positions = new List<double>(distances.Count * 2 - 1);
            foreach (double d in distances)
                if (d > 0) positions.Add(-d);
            positions.AddRange(distances);
            positions.Sort();

            Geometry vertical = CustomStrip(shape, x, positions, curve, true);
            Geometry horizontal = CustomStrip(shape, y, positions, curve, false);
            if (shape == DeadZoneShape.DiagonalCross)
            {
                vertical = RotateCustomDiagonal(vertical);
                horizontal = RotateCustomDiagonal(horizontal);
            }

            Geometry center = Combine(GeometryCombineMode.Intersect, vertical, horizontal);
            if (shape == DeadZoneShape.Hybrid)
                center = Combine(GeometryCombineMode.Union, center, Ellipse(x, y));
            Geometry directional = Combine(GeometryCombineMode.Union, vertical, horizontal);
            directional = Combine(GeometryCombineMode.Exclude, directional, center);
            return new StickMonitorRegions(center, directional);
        }

        private static Geometry Combine(GeometryCombineMode mode, Geometry a, Geometry b)
        {
            if (a.IsEmpty()) return mode == GeometryCombineMode.Union ? b : Geometry.Empty;
            if (b.IsEmpty()) return mode == GeometryCombineMode.Intersect ? Geometry.Empty : a;
            return new CombinedGeometry(mode, a, b);
        }

        private static Geometry CustomStrip(DeadZoneShape shape, double width, List<double> positions,
            InnerArmCurve curve, bool vertical)
        {
            if (width <= 0 || (curve.StartY == 0 && curve.MidY == 0 && curve.EndY == 0))
                return Geometry.Empty;

            Point At(double distance, double sign)
            {
                double position = Center + distance * Center;
                double perpendicular = Center + sign * curve.WidthAt(shape, width, Math.Abs(distance));
                return vertical ? new Point(perpendicular, position) : new Point(position, perpendicular);
            }

            var path = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var ctx = path.Open())
            {
                ctx.BeginFigure(At(positions[0], -1), true, true);
                for (int i = 1; i < positions.Count; i++)
                    ctx.LineTo(At(positions[i], -1), true, false);
                for (int i = positions.Count - 1; i >= 0; i--)
                    ctx.LineTo(At(positions[i], 1), true, false);
            }
            return path;
        }

        private static Geometry RotateCustomDiagonal(Geometry geometry)
        {
            if (geometry.IsEmpty()) return Geometry.Empty;
            // Plot distance along U/V = normalized half-sum/difference * sqrt(2).
            var transform = new TransformGroup();
            transform.Children.Add(new ScaleTransform(Math.Sqrt(2), Math.Sqrt(2), Center, Center));
            transform.Children.Add(new RotateTransform(-45, Center, Center));
            geometry.Transform = transform;
            return new CombinedGeometry(GeometryCombineMode.Intersect, geometry, PlotClip());
        }

        private static double Clamp(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 100) : 0;

        private static Geometry Ellipse(double x, double y) => x <= 0 || y <= 0
            ? Geometry.Empty : new EllipseGeometry(new Point(Center, Center), x, y);

        private static Geometry RectGate(double x, double y) => x <= 0 || y <= 0
            ? Geometry.Empty : new RectangleGeometry(new Rect(Center - x, Center - y, 2 * x, 2 * y));

        private static Geometry PlotClip() => new RectangleGeometry(new Rect(0, 0, Size, Size));

        private static Geometry RotateAndClip(Geometry geometry)
        {
            if (geometry.IsEmpty()) return Geometry.Empty;
            geometry.Transform = new RotateTransform(-45, Center, Center);
            return new CombinedGeometry(GeometryCombineMode.Intersect, geometry, PlotClip());
        }

        private static Geometry Strips(double x, double y, bool diagonal)
        {
            if (x == 0 && y == 0) return Geometry.Empty;
            // Extend diagonal strips beyond the square before rotating.
            double start = diagonal ? -100 : 0, span = diagonal ? 400 : Size;
            var group = new GeometryGroup { FillRule = FillRule.Nonzero };
            if (x > 0) group.Children.Add(new RectangleGeometry(new Rect(Center - x, start, 2 * x, span)));
            if (y > 0) group.Children.Add(new RectangleGeometry(new Rect(start, Center - y, span, 2 * y)));
            return diagonal ? RotateAndClip(group) : group;
        }

        private static Geometry Sloped(double x, double y)
        {
            if (x == 0 && y == 0) return Geometry.Empty;
            var path = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var ctx = path.Open())
            {
                if (x > 0)
                {
                    Wedge(ctx, new Point(Center - x, 0), new Point(Center + x, 0));
                    Wedge(ctx, new Point(Center + x, Size), new Point(Center - x, Size));
                }
                if (y > 0)
                {
                    Wedge(ctx, new Point(Size, Center - y), new Point(Size, Center + y));
                    Wedge(ctx, new Point(0, Center + y), new Point(0, Center - y));
                }
            }
            return path;
        }

        private static void Wedge(StreamGeometryContext ctx, Point a, Point b)
        {
            ctx.BeginFigure(new Point(Center, Center), true, true);
            ctx.LineTo(a, true, false);
            ctx.LineTo(b, true, false);
        }

        private static Geometry Freeze(Geometry geometry)
        {
            if (!geometry.IsFrozen) geometry.Freeze();
            return geometry;
        }
    }
}
