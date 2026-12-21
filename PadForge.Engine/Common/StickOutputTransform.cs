using System;
using PadForge.Engine.Data;

namespace PadForge.Engine
{
    /// <summary>
    /// Original direction-preserving output geometry, independent of the
    /// existing inner deadzone and response curve stages.
    /// Input is normalized to a circular domain; calibrate the physical
    /// boundary separately when the device cannot reach a unit circle.
    /// </summary>
    public static class StickOutputTransform
    {
        private const double AxisScale = 32768.0;
        private const double Diagonal = 0.7071067811865475244;

        // Initial design parameters, not measurements of another product:
        // blend from 30 to 45 degrees from horizontal and preserve low input.
        public const double HybridAngularStart = 0.5;
        public const double HybridRadialStart = 0.65;
        public const double HybridSideAngleDegrees = 30.0;

        /// <summary>Independent post-deadzone axis gains and output inversion.
        /// Gains are percentages (100 is identity); no state or allocation.</summary>
        public static void ApplyAxisTuning(ref short x, ref short y, double gainXPercent,
            double gainYPercent, bool invertX = false, bool invertY = false)
        {
            x = TuneAxis(x, gainXPercent, invertX);
            y = TuneAxis(y, gainYPercent, invertY);
        }

        private static short TuneAxis(short value, double gainPercent, bool invert)
        {
            gainPercent = double.IsFinite(gainPercent) ? Math.Clamp(gainPercent, 0, 200) : 100;
            if (gainPercent == 100 && !invert) return value;
            double scaled = value * (gainPercent / 100.0);
            if (invert) scaled = -scaled;
            return (short)Math.Clamp(Math.Round(scaled, MidpointRounding.AwayFromZero),
                short.MinValue, short.MaxValue);
        }

        /// <summary>Stable persisted numeric values; unknown values are passthrough.</summary>
        public static StickOutputShape ParseShape(string value) => value switch
        {
            "1" => StickOutputShape.Circle,
            "2" => StickOutputShape.Square,
            "3" => StickOutputShape.VerticalHybrid,
            _ => StickOutputShape.Default
        };

        /// <summary>
        /// Immutable shape parameters. Compile once per settings change rather
        /// than clamping the same values and evaluating sine in every poll.
        /// Default(PreparedShape) is the default passthrough shape.
        /// </summary>
        public readonly struct PreparedShape
        {
            public readonly StickOutputShape Shape;
            internal readonly double Strength, AngularStart, AngularSpan;
            internal readonly double RadialStart, RadialStartSquared, RadialSpan;

            internal PreparedShape(StickOutputShape shape, double strength, double sideAngle, double expansionStart)
            {
                Shape = shape;
                Strength = AngularStart = AngularSpan = RadialStart = RadialStartSquared = RadialSpan = 0;
                if (shape != StickOutputShape.VerticalHybrid) return;

                Strength = double.IsFinite(strength) ? Math.Clamp(strength, 0.0, 1.0) : 0.0;
                double angle = double.IsFinite(sideAngle)
                    ? Math.Clamp(sideAngle, 0, 44) : HybridSideAngleDegrees;
                AngularStart = angle == HybridSideAngleDegrees
                    ? HybridAngularStart : Math.Sin(angle * (Math.PI / 180.0));
                AngularSpan = Diagonal - AngularStart;
                RadialStart = double.IsFinite(expansionStart)
                    ? Math.Clamp(expansionStart, 0, 0.95) : HybridRadialStart;
                RadialStartSquared = RadialStart * RadialStart;
                RadialSpan = 1.0 - RadialStart;
            }
        }

        public static PreparedShape Prepare(StickOutputShape shape, double hybridStrength = 1.0,
            double hybridSideAngleDegrees = HybridSideAngleDegrees,
            double hybridExpansionStart = HybridRadialStart)
            => new PreparedShape(shape, hybridStrength, hybridSideAngleDegrees, hybridExpansionStart);

        /// <summary>Apply a shape to PadForge's signed-short gamepad axes.</summary>
        public static void Apply(ref short x, ref short y, StickOutputShape shape,
            double hybridStrength = 1.0, double hybridSideAngleDegrees = HybridSideAngleDegrees,
            double hybridExpansionStart = HybridRadialStart)
        {
            if (!IsActive(shape) || (x == 0 && y == 0))
                return;

            var prepared = Prepare(shape, hybridStrength, hybridSideAngleDegrees, hybridExpansionStart);
            Apply(ref x, ref y, in prepared);
        }

        /// <summary>Hot-path overload using precomputed, immutable geometry.</summary>
        public static void Apply(ref short x, ref short y, in PreparedShape prepared)
        {
            if (!IsActive(prepared.Shape) || (x == 0 && y == 0))
                return;

            double nx = x / AxisScale;
            double ny = y / AxisScale;
            ApplyNormalized(ref nx, ref ny, in prepared);
            x = Quantize(nx);
            y = Quantize(ny);
        }

        /// <summary>
        /// Map a normalized stick pair in place. Default is exact pass-through.
        /// Circle clamps to the unit circle. Square expands each ray to the
        /// square rim. VerticalHybrid preserves the inner response and blends
        /// circular sides into flat upper and lower boundaries.
        /// </summary>
        public static void ApplyNormalized(ref double x, ref double y,
            StickOutputShape shape, double hybridStrength = 1.0,
            double hybridSideAngleDegrees = HybridSideAngleDegrees,
            double hybridExpansionStart = HybridRadialStart)
        {
            var prepared = Prepare(shape, hybridStrength, hybridSideAngleDegrees, hybridExpansionStart);
            ApplyNormalized(ref x, ref y, in prepared);
        }

        public static void ApplyNormalized(ref double x, ref double y, in PreparedShape prepared)
        {
            var shape = prepared.Shape;
            if (!IsActive(shape))
                return;

            if (!double.IsFinite(x) || !double.IsFinite(y))
            {
                x = 0.0;
                y = 0.0;
                return;
            }

            // Clamp malformed input while preserving every valid axis value.
            x = Math.Clamp(x, -1.0, 1.0);
            y = Math.Clamp(y, -1.0, 1.0);

            double radiusSquared = x * x + y * y;
            if (radiusSquared == 0.0)
                return;

            if (shape == StickOutputShape.Circle && radiusSquared <= 1.0)
                return;

            if (shape == StickOutputShape.VerticalHybrid && radiusSquared <= prepared.RadialStartSquared)
                return;

            double radius = Math.Sqrt(radiusSquared);
            double ux = x / radius;
            double uy = y / radius;
            double travel = Math.Min(radius, 1.0);
            double outputRadius = travel;

            if (shape == StickOutputShape.Square ||
                shape == StickOutputShape.VerticalHybrid)
            {
                // Both circle and square are star-shaped about the origin.
                // This boundary radius avoids trigonometry and angle lookups.
                double squareRim = 1.0 / Math.Max(Math.Abs(ux), Math.Abs(uy));

                if (shape == StickOutputShape.Square)
                {
                    outputRadius = travel * squareRim;
                }
                else
                {
                    // Keep the original division/order of operations, without
                    // recomputing the settings-dependent angular and radial spans.
                    double angular = SmoothStep(
                        (Math.Abs(uy) - prepared.AngularStart) / prepared.AngularSpan);
                    double radial = SmoothStep(
                        (travel - prepared.RadialStart) / prepared.RadialSpan);

                    outputRadius = travel *
                        (1.0 + prepared.Strength * angular * radial * (squareRim - 1.0));
                }
            }

            x = Math.Clamp(ux * outputRadius, -1.0, 1.0);
            y = Math.Clamp(uy * outputRadius, -1.0, 1.0);
        }

        private static bool IsActive(StickOutputShape shape) =>
            shape == StickOutputShape.Circle ||
            shape == StickOutputShape.Square ||
            shape == StickOutputShape.VerticalHybrid;

        private static double SmoothStep(double value)
        {
            double t = Math.Clamp(value, 0.0, 1.0);
            return t * t * (3.0 - 2.0 * t);
        }

        private static short Quantize(double value) =>
            (short)Math.Clamp(Math.Round(value * AxisScale,
                MidpointRounding.AwayFromZero), short.MinValue, short.MaxValue);
    }
}
