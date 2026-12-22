using System;
using System.Windows;
using System.Windows.Media;
using PadForge.Engine;

namespace PadForge.Common
{
    /// <summary>Angular overlay in the monitor's 200-unit output frame.
    /// Built on configuration changes, not on live input samples.</summary>
    internal static class DiagonalStabilityRegions
    {
        internal static (Geometry Coverage, Geometry Core, Geometry Guides) Create(in PreparedDiagonalStability tuning)
        {
            if (!tuning.Active) return (Geometry.Empty, Geometry.Empty, Geometry.Empty);
            var coverage = Sector(tuning.Target, tuning.HalfWidth);
            var core = tuning.CoreHalfWidth == tuning.HalfWidth
                ? coverage : Sector(tuning.Target, tuning.CoreHalfWidth);
            var guides = new StreamGeometry();
            using (var ctx = guides.Open())
            {
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sy = -1; sy <= 1; sy += 2)
                    {
                        ctx.BeginFigure(new Point(100, 100), false, false);
                        ctx.LineTo(Rim(tuning.Target, sx, sy), true, false);
                    }
            }
            guides.Freeze();
            return (coverage, core, guides);
        }

        private static Geometry Sector(double target, double halfWidth)
        {
            if (halfWidth <= 0) return Geometry.Empty;
            var region = new StreamGeometry();
            double min = target - halfWidth, max = target + halfWidth;
            using (var ctx = region.Open())
            {
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sy = -1; sy <= 1; sy += 2)
                    {
                        ctx.BeginFigure(new Point(100, 100), true, true);
                        ctx.LineTo(Rim(min, sx, sy), true, false);
                        if (min < Math.PI / 4 && max > Math.PI / 4)
                            ctx.LineTo(new Point(100 + sx * 100, 100 - sy * 100), true, false);
                        ctx.LineTo(Rim(max, sx, sy), true, false);
                    }
            }
            region.Freeze();
            return region;
        }

        private static Point Rim(double angle, int sx, int sy)
        {
            double x = Math.Cos(angle), y = Math.Sin(angle);
            double scale = 100 / Math.Max(x, y);
            return new Point(100 + sx * x * scale, 100 - sy * y * scale);
        }
    }
}
