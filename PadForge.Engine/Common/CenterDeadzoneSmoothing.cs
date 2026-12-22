using System;
using System.Globalization;
using PadForge.Engine.Data;

namespace PadForge.Engine
{
    /// <summary>
    /// Stateless soft exit from an inner deadzone. The configured gate remains
    /// unchanged; a narrow region outside it fades the post-curve response
    /// (including the anti-deadzone floor) in with zero slope at both ends.
    /// No sample history or time-dependent filtering.
    /// </summary>
    public static class CenterDeadzoneSmoothing
    {
        public const double MaxBand = 0.05; // normalized travel, not milliseconds

        public static double ClampPercent(double value)
            => Math.Round(double.IsFinite(value) ? Math.Clamp(value, 0, 100) : 0, 2);

        public static double Band(double percent) => ClampPercent(percent) * (MaxBand / 100);

        public static string Canonicalize(string value)
        {
            double percent = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                ? ClampPercent(parsed) : 0;
            return percent.ToString("0.##", CultureInfo.InvariantCulture);
        }

        // All three distances use the same normalized frame. Never affect
        // a zero-width gate or the calibrated full-travel endpoint. Cap the
        // transition by the gate size and a quarter of remaining travel.
        public static double Weight(double magnitude, double gate, double full, double band)
        {
            if (band <= 0 || gate <= 0) return 1;
            double distance = magnitude - gate;
            if (distance <= 0) return 0;
            double width = Math.Min(band, Math.Min(gate, (full - gate) * 0.25));
            if (width <= 0 || distance >= width) return 1;
            double t = distance / width;
            return t * t * (3 - 2 * t);
        }

        public static double AxialWeight(double magnitude, double gate, double full, double band)
        {
            if (gate <= 0 || band <= 0) return 1;
            if (full <= gate) full = Math.Min(gate + 0.01, 1);
            return Weight(magnitude, gate, full, band);
        }

        /// <summary>
        /// Smooth the same calibrated inner gates used by the remapper.
        /// Radial and square gates use one ray weight, preserving direction.
        /// Axial arms fade independently, while the rotated X gate fades the
        /// center exit as a pair so its diagonal and cardinal locks stay exact.
        /// The caller has already selected the sign-specific max ranges.
        /// </summary>
        public static void ComputeWeights(double x, double y, double dzX, double dzY,
            double maxX, double maxY, DeadZoneShape shape, InnerArmCurve armCurve, double band,
            out double weightX, out double weightY)
        {
            weightX = weightY = 1;
            if (band <= 0 || (dzX <= 0 && dzY <= 0) || (x == 0 && y == 0)) return;
            double ax = Math.Abs(x), ay = Math.Abs(y);

            switch (shape)
            {
                case DeadZoneShape.Radial:
                case DeadZoneShape.ScaledRadial:
                case DeadZoneShape.Hybrid:
                    double radial = RadialWeight(ax, ay, dzX, dzY, maxX, maxY, band);
                    weightX = weightY = radial;
                    if (shape != DeadZoneShape.Hybrid) return;
                    // Hybrid's radial stage preserves the input ray: the
                    // sloped arm gate is evaluated on that same ray. Its
                    // authored width is sampled in the original input frame.
                    SlopedWeights(ax, ay, dzX, dzY, maxX, maxY, armCurve, band,
                        out double wx, out double wy);
                    weightX *= wx;
                    weightY *= wy;
                    return;
                case DeadZoneShape.SlopedAxial:
                case DeadZoneShape.SlopedScaledAxial:
                    SlopedWeights(ax, ay, dzX, dzY, maxX, maxY, armCurve, band, out weightX, out weightY);
                    return;
                case DeadZoneShape.Square:
                    weightX = weightY = RectangularRayWeight(ax, ay, ax, ay, dzX, dzY, maxX, maxY, band);
                    return;
                case DeadZoneShape.DiagonalCross:
                    double u = Math.Abs((x + y) * 0.5), v = Math.Abs((y - x) * 0.5);
                    if (armCurve != null)
                    {
                        dzX *= armCurve.Evaluate(v);
                        dzY *= armCurve.Evaluate(u);
                    }
                    weightX = weightY = RectangularRayWeight(ax, ay, u, v, dzX, dzY, maxX, maxY, band);
                    return;
                case DeadZoneShape.Axial:
                    if (armCurve != null)
                    {
                        dzX *= armCurve.Evaluate(ay);
                        dzY *= armCurve.Evaluate(ax);
                    }
                    weightX = AxialWeight(ax, dzX, maxX, band);
                    weightY = AxialWeight(ay, dzY, maxY, band);
                    return;
            }
        }

        private static void SlopedWeights(double ax, double ay, double dzX, double dzY,
            double maxX, double maxY, InnerArmCurve armCurve, double band, out double wx, out double wy)
        {
            if (armCurve != null)
            {
                dzX *= armCurve.Evaluate(ay);
                dzY *= armCurve.Evaluate(ax);
            }
            wx = Weight(ax, dzX * ay, maxX, band);
            wy = Weight(ay, dzY * ax, maxY, band);
        }

        private static double RadialWeight(double ax, double ay, double dzX, double dzY,
            double maxX, double maxY, double band)
        {
            // The ellipse cannot extend past its axis radii. Most samples
            // outside the narrow band can bypass all square roots/divisions.
            if (ax >= dzX + band || ay >= dzY + band) return 1;
            const double epsilon = 1e-10; // same elliptical gate as ComputeRadial
            double r = Math.Sqrt(ax * ax + ay * ay);
            if (r <= epsilon) return 0;
            double ux = ax / r, uy = ay / r;
            dzX = Math.Max(dzX, epsilon);
            dzY = Math.Max(dzY, epsilon);
            double gate = EllipseRadius(ux, uy, dzX, dzY);
            double full = EllipseRadius(ux, uy, Math.Max(maxX, epsilon), Math.Max(maxY, epsilon));
            if (full <= gate) full = gate + 0.01;
            return Weight(r, gate, full, band);
        }

        private static double EllipseRadius(double ux, double uy, double x, double y)
        {
            if (x == y) return x;
            double dx = ux / x, dy = uy / y;
            return 1 / Math.Sqrt(dx * dx + dy * dy);
        }

        private static double RectangularRayWeight(double ax, double ay, double u, double v,
            double dzU, double dzV, double maxX, double maxY, double band)
        {
            // For either the straight or rotated gate these coordinate
            // differences cannot exceed the corresponding raw ray distance.
            if (u >= dzU + band || v >= dzV + band) return 1;
            const double epsilon = 1e-12;
            double travel = Math.Max(ax / Math.Max(maxX, epsilon), ay / Math.Max(maxY, epsilon));
            if (travel >= 1 || travel <= epsilon) return 1;
            double r = Math.Sqrt(ax * ax + ay * ay);
            double gate = r * Math.Min(u > 0 ? dzU / u : double.PositiveInfinity,
                v > 0 ? dzV / v : double.PositiveInfinity);
            double full = r / travel;
            return Weight(r, gate, full, band);
        }
    }
}
