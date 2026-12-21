using System;

namespace PadForge.Engine
{
    /// <summary>Stateless, allocation-free stick geometry. All public tuning
    /// percentages are in [0,100]; inner gate helpers use normalized units.</summary>
    public static class StickEdgeTuning
    {
        private const double Epsilon = 1e-12;

        /// <summary>Rectangular inner gate: both components must be inside
        /// their respective thresholds to zero the pair. Remap along the
        /// calibrated ray between the rectangle and the outer square.</summary>
        public static void ComputeSquare(double x, double y, double dzX, double dzY,
            double maxX, double maxY, out double remX, out double remY)
        {
            double ax = Math.Abs(x), ay = Math.Abs(y);
            remX = remY = 0;
            if (ax <= dzX && ay <= dzY) return;
            double cx = ax / Math.Max(maxX, Epsilon);
            double cy = ay / Math.Max(maxY, Epsilon);
            double radius = Math.Max(cx, cy);
            if (radius <= Epsilon) return;
            // Where this ray first leaves the inner rectangle, measured
            // relative to the calibrated full-travel square.
            double inner = radius * Math.Min(ax > 0 ? dzX / ax : double.PositiveInfinity,
                ay > 0 ? dzY / ay : double.PositiveInfinity);
            if (inner >= 1) return;
            double travel = Math.Clamp((radius - inner) / (1 - inner), 0, 1);
            remX = travel * (cx / radius);
            remY = travel * (cy / radius);
        }

        /// <summary>X-shaped gate in the diagonal frame: U=(X+Y)/2 and
        /// V=(Y-X)/2. Independently remove the two perpendicular strips.
        /// Rescale against the reachable calibrated ray so full travel
        /// remains full travel, including on the cardinal axes.</summary>
        public static void ComputeDiagonalCross(double x, double y, double dzU, double dzV,
            double maxX, double maxY, out double remX, out double remY,
            out double signX, out double signY)
        {
            remX = remY = signX = signY = 0;
            double radius = Math.Max(Math.Abs(x) / Math.Max(maxX, Epsilon),
                Math.Abs(y) / Math.Max(maxY, Epsilon));
            if (radius <= Epsilon) return;
            double u = (x + y) * 0.5, v = (y - x) * 0.5;
            double ru = Math.Abs(u) / radius, rv = Math.Abs(v) / radius;
            double fullU = Math.Max(0, ru - dzU), fullV = Math.Max(0, rv - dzV);
            double available = fullU + fullV;
            if (available <= Epsilon) return;
            // Preserve exact raw thresholds before rescaling (important
            // when the post-deadzone anti-floor is enabled).
            double inputU = radius <= 1 ? Math.Abs(u) : ru;
            double inputV = radius <= 1 ? Math.Abs(v) : rv;
            double ou = Math.Sign(u) * Math.Max(0, inputU - dzU) / available;
            double ov = Math.Sign(v) * Math.Max(0, inputV - dzV) / available;
            double ox = Math.Clamp(ou - ov, -1, 1);
            double oy = Math.Clamp(ou + ov, -1, 1);
            remX = Math.Abs(ox);
            remY = Math.Abs(oy);
            signX = Math.Sign(ox);
            signY = Math.Sign(oy);
        }

        /// <summary>
        /// Near full travel, softly rotate toward the dominant cardinal axis
        /// inside its configurable angular region. Width zero is an exact
        /// no-op. The two widths never compete; the diagonal is unchanged.
        /// Preserve radial magnitude while rotating, within the output box.
        /// </summary>
        public static void ApplyOuterEdgesNormalized(ref double x, ref double y,
            double widthX, double widthY)
        {
            double ax = Math.Abs(x), ay = Math.Abs(y);
            bool horizontal = ax >= ay;
            double major = horizontal ? ax : ay, minor = horizontal ? ay : ax;
            double width = Unit(horizontal ? widthX : widthY, 0);
            if (width <= 0 || minor <= 0 || major <= 0) return;
            double ratio = minor / major;
            if (ratio >= width) return;
            double squared = ax * ax + ay * ay;
            if (squared <= 0.65 * 0.65) return;
            double radius = Math.Sqrt(squared);
            double angular = 1 - SmoothStep((ratio / width - 0.5) * 2);
            double radial = SmoothStep((radius - 0.65) / 0.35);
            double weight = angular * radial;
            if (weight <= 0) return;
            minor *= 1 - weight;
            double scale = radius / Math.Sqrt(major * major + minor * minor);
            major = Math.Min(1, major * scale);
            minor = Math.Min(1, minor * scale);
            if (horizontal)
            {
                x = Math.CopySign(major, x);
                y = Math.CopySign(minor, y);
            }
            else
            {
                x = Math.CopySign(minor, x);
                y = Math.CopySign(major, y);
            }
        }

        public static void ApplyOuterEdges(ref short x, ref short y, double widthX, double widthY)
        {
            if (widthX <= 0 && widthY <= 0) return;
            double nx = Normalize(x), ny = Normalize(y), ox = nx, oy = ny;
            ApplyOuterEdgesNormalized(ref nx, ref ny, widthX, widthY);
            // Do not requantize unchanged samples.
            if (nx != ox) x = Quantize(nx);
            if (ny != oy) y = Quantize(ny);
        }

        /// <summary>Scale the entire final envelope, preserving direction
        /// and the selected output geometry. This is not a calibration range.</summary>
        public static void ApplyMaxOutputNormalized(ref double x, ref double y, double percent)
        {
            double scale = Unit(percent, 100);
            if (scale >= 1) return;
            x *= scale;
            y *= scale;
        }

        public static void ApplyMaxOutput(ref short x, ref short y, double percent)
        {
            if (percent >= 100 || !double.IsFinite(percent)) return;
            double scale = Unit(percent, 100);
            // Signed short endpoints have different magnitudes; never modify
            // neutral settings and preserve the original quantized ratio.
            x = (short)Math.Round(x * scale, MidpointRounding.ToEven);
            y = (short)Math.Round(y * scale, MidpointRounding.ToEven);
        }

        private static double Unit(double percent, double fallback)
            => Math.Clamp(double.IsFinite(percent) ? percent : fallback, 0, 100) / 100;
        private static double SmoothStep(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
        private static double Normalize(short value)
            => value == short.MaxValue ? 1 : value / 32768.0;
        private static short Quantize(double value)
            => (short)Math.Clamp(Math.Round(value * 32768.0), short.MinValue, short.MaxValue);
    }
}
