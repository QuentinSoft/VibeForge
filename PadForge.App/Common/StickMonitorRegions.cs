using System;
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

        public static StickMonitorRegions Create(DeadZoneShape shape, double widthX, double widthY)
        {
            double x = Clamp(widthX), y = Clamp(widthY);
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
