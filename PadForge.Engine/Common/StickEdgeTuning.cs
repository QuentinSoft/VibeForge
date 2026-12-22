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
        /// Standalone transform for a vector already in the full-travel frame.
        /// The live pipeline uses TryApplyOuterEdgeContact to preserve rim contact
        /// before inner-deadzone processing. Here, correction occurs when the vector
        /// reaches the unit-circle border (or lies past it). Within the chosen
        /// cardinal sector, the entire perpendicular component becomes zero.
        /// No radial ramp, angular blending, or state retained on release.
        /// Width denotes minor/major ratio; zero disables that axis. Exact
        /// equal-component diagonals never choose an arbitrary cardinal.
        /// </summary>
        public static void ApplyOuterEdgesNormalized(ref double x, ref double y,
            double widthX, double widthY)
        {
            if (!TryOuterEdge(x, y, widthX, widthY, false, out bool horizontal)) return;
            if (horizontal)
            {
                x = Math.CopySign(1.0, x);
                y = 0;
            }
            else
            {
                x = 0;
                y = Math.CopySign(1.0, y);
            }
        }

        public static void ApplyOuterEdges(ref short x, ref short y, double widthX, double widthY)
        {
            if (widthX <= 0 && widthY <= 0) return;
            double nx = Normalize(x), ny = Normalize(y);
            if (!TryOuterEdge(nx, ny, widthX, widthY, true, out bool horizontal)) return;
            // Write the signed endpoints directly: no float/short roundtrip,
            // no residual perpendicular input, and no asymmetric +/-32767.
            if (horizontal)
            {
                x = x < 0 ? short.MinValue : short.MaxValue;
                y = 0;
            }
            else
            {
                y = y < 0 ? short.MinValue : short.MaxValue;
                x = 0;
            }
        }

        /// <summary>
        /// Final cardinal lock using the calibrated, pre-inner-deadzone input.
        /// Inner gates, response curves, gains and output geometry can move a
        /// rim sample inside the unit circle or change its direction. They must
        /// not decide whether the original stick contacted the rim.
        /// Max travel is sign-specific; inversion is applied only to the
        /// selected output direction. On success the caller skips subsequent
        /// directional shaping, but still applies the configured max output.
        /// </summary>
        public static bool TryApplyOuterEdgeContact(ref short x, ref short y,
            short inputX, short inputY, double widthX, double widthY,
            double maxX, double maxY, double maxXNeg, double maxYNeg,
            bool invertX, bool invertY)
        {
            if (widthX <= 0 && widthY <= 0) return false;

            // Normalize to the calibrated travel range before testing the
            // circular input rim that the output-shape transform projects
            // onto its chosen envelope. Select the physical direction's
            // range BEFORE applying output inversion.
            double rangeX = Math.Max(.01, Unit(inputX >= 0 ? maxX : maxXNeg, 100));
            double rangeY = Math.Max(.01, Unit(inputY >= 0 ? maxY : maxYNeg, 100));
            double ax = Math.Abs(Normalize(inputX)) / rangeX;
            double ay = Math.Abs(Normalize(inputY)) / rangeY;
            if (ax == ay) return false; // neutral and exact diagonals

            bool horizontal = ax > ay;
            double major = horizontal ? ax : ay, minor = horizontal ? ay : ax;
            double width = Unit(horizontal ? widthX : widthY, 0);
            if (width <= 0 || minor > major * width + Epsilon) return false;

            if (ax * ax + ay * ay < 1 - Epsilon)
            {
                // A report cell can straddle the mathematical rim. This
                // is at most one axis count, scaled by the configured range;
                // do not introduce a percent-wide activation band. Already
                // cardinal samples strictly inside the rim stay unchanged.
                if (minor == 0) return false;
                const double count = 1.0 / 32768.0;
                double upperX = ax + count / rangeX;
                double upperY = ay + count / rangeY;
                if (upperX * upperX + upperY * upperY < 1 - Epsilon) return false;
            }

            if (horizontal)
            {
                x = ((inputX < 0) ^ invertX) ? short.MinValue : short.MaxValue;
                y = 0;
            }
            else
            {
                x = 0;
                y = ((inputY < 0) ^ invertY) ? short.MinValue : short.MaxValue;
            }
            return true;
        }

        private static bool TryOuterEdge(double x, double y,
            double widthX, double widthY, bool quantized, out bool horizontal)
        {
            double ax = Math.Abs(x), ay = Math.Abs(y);
            horizontal = ax > ay;
            if (!double.IsFinite(ax) || !double.IsFinite(ay) || ax == ay) return false;
            double major = horizontal ? ax : ay, minor = horizontal ? ay : ax;
            // Already cardinal (or neutral) must remain bit-for-bit unchanged,
            // including partial travel and values one count short of full.
            if (minor == 0) return false;
            double width = Unit(horizontal ? widthX : widthY, 0);
            // Include the configured sector boundary; never act on the diagonal.
            if (width <= 0 || minor > major * width + Epsilon) return false;

            // Floating-point preview inputs use an exact radius check with only
            // arithmetic roundoff tolerance. The runtime receives signed 16-bit
            // values which the earlier stages may truncate. An actual unit-circle
            // point can therefore be up to one raw count inside on each axis.
            // Test the upper end of that quantization cell, not a percent-wide
            // activation band. Exact cardinal partial samples are excluded above.
            if (ax * ax + ay * ay >= 1 - Epsilon) return true;
            if (!quantized) return false;
            const double count = 1.0 / 32768.0;
            double upperX = Math.Min(1, ax + count), upperY = Math.Min(1, ay + count);
            return upperX * upperX + upperY * upperY >= 1 - Epsilon;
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
        private static double Normalize(short value)
            => value == short.MaxValue ? 1 : value / 32768.0;
    }
}
