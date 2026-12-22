using System;
using System.Globalization;

namespace PadForge.Engine
{
    /// <summary>Per-stick angular correction settings. The angle is measured
    /// from the horizontal toward the vertical in each mirrored quadrant.</summary>
    public readonly struct DiagonalStabilityOptions
    {
        public const double MinAngle = 5, MaxAngle = 85;
        public static DiagonalStabilityOptions Default => new(false, 30, 45, 50);

        public DiagonalStabilityOptions(bool enabled, double coverage, double angle, double smoothness)
        {
            Enabled = enabled;
            Coverage = Limit(coverage, 0, 100, 30);
            Angle = Limit(angle, MinAngle, MaxAngle, 45);
            Smoothness = Limit(smoothness, 0, 100, 50);
        }

        public bool Enabled { get; }
        public double Coverage { get; }
        public double Angle { get; }
        public double Smoothness { get; }
        public bool Active => Enabled && Coverage > 0;
        private static double Limit(double value, double min, double max, double fallback)
            => Math.Round(Math.Clamp(double.IsFinite(value) ? value : fallback, min, max), 2);

        public string ToStorage()
        {
            if (!Enabled && Coverage == 30 && Angle == 45 && Smoothness == 50) return "";
            return FormattableString.Invariant($"1;{(Enabled ? 1 : 0)};{Coverage:R};{Angle:R};{Smoothness:R}");
        }

        public static DiagonalStabilityOptions Parse(string value)
            => TryParse(value, out var options) ? options : Default;

        public static bool TryParse(string value, out DiagonalStabilityOptions options)
        {
            options = Default;
            if (string.IsNullOrEmpty(value)) return true;
            var parts = value.Split(';');
            if (parts.Length != 5 || parts[0] != "1" || (parts[1] != "0" && parts[1] != "1")
                || !Read(parts[2], 0, 100, out double coverage)
                || !Read(parts[3], MinAngle, MaxAngle, out double angle)
                || !Read(parts[4], 0, 100, out double smoothness)) return false;
            options = new DiagonalStabilityOptions(parts[1] == "1", coverage, angle, smoothness);
            return true;
        }

        private static bool Read(string value, double min, double max, out double number)
            => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
                && double.IsFinite(number) && number >= min && number <= max;
    }

    /// <summary>Prepared once per settings change. All angle boundaries and
    /// slopes are shared by the runtime correction and the monitor guides.</summary>
    public readonly struct PreparedDiagonalStability
    {
        public readonly bool Active;
        public readonly double Target, HalfWidth, CoreHalfWidth;
        internal readonly double MinSlope, MaxSlope, CoreMinSlope, CoreMaxSlope;
        internal readonly double TargetCos, TargetSin, TransitionInverse;

        public PreparedDiagonalStability(DiagonalStabilityOptions options)
        {
            this = default;
            if (!options.Active) return;
            Active = true;
            const double degrees = Math.PI / 180;
            Target = options.Angle * degrees;
            // Keep at least one degree next to each cardinal unaffected.
            HalfWidth = (Math.Min(options.Angle, 90 - options.Angle) - 1)
                * options.Coverage / 100 * degrees;
            CoreHalfWidth = HalfWidth * (1 - options.Smoothness / 100);
            MinSlope = Math.Tan(Target - HalfWidth);
            MaxSlope = Math.Tan(Target + HalfWidth);
            CoreMinSlope = Math.Tan(Target - CoreHalfWidth);
            CoreMaxSlope = Math.Tan(Target + CoreHalfWidth);
            TargetCos = Math.Cos(Target);
            TargetSin = Math.Sin(Target);
            TransitionInverse = options.Smoothness > 0 ? 1 / (HalfWidth - CoreHalfWidth) : 0;
        }
    }

    public static class DiagonalStability
    {
        /// <summary>Stateless angular correction. Preserve radial magnitude
        /// unless the new direction would exceed the square axis envelope.
        /// Neutral, exact cardinals and inputs outside the sector are untouched.</summary>
        public static void ApplyNormalized(ref double x, ref double y, in PreparedDiagonalStability tuning)
        {
            if (!tuning.Active || x == 0 || y == 0 || !double.IsFinite(x) || !double.IsFinite(y)) return;
            double ax = Math.Abs(x), ay = Math.Abs(y);
            // Fast reject and full-lock paths need no per-sample trigonometry.
            if (ay <= ax * tuning.MinSlope || ay >= ax * tuning.MaxSlope) return;
            double cos = tuning.TargetCos, sin = tuning.TargetSin;
            if (tuning.TransitionInverse > 0
                && (ay < ax * tuning.CoreMinSlope || ay > ax * tuning.CoreMaxSlope))
            {
                double angle = Math.Atan2(ay, ax);
                double t = Math.Clamp((tuning.HalfWidth - Math.Abs(angle - tuning.Target))
                    * tuning.TransitionInverse, 0, 1);
                if (t == 0) return;
                double weight = t * t * (3 - 2 * t);
                double corrected = angle + (tuning.Target - angle) * weight;
                cos = Math.Cos(corrected);
                sin = Math.Sin(corrected);
            }
            double radius = Math.Sqrt(ax * ax + ay * ay);
            radius = Math.Min(radius, 1 / Math.Max(cos, sin));
            x = Math.CopySign(Math.Min(1, radius * cos), x);
            y = Math.CopySign(Math.Min(1, radius * sin), y);
        }

        public static void Apply(ref short x, ref short y, in PreparedDiagonalStability tuning)
        {
            if (!tuning.Active || x == 0 || y == 0) return;
            double nx = Normalize(x), ny = Normalize(y), ox = nx, oy = ny;
            ApplyNormalized(ref nx, ref ny, in tuning);
            if (nx != ox) x = Quantize(nx);
            if (ny != oy) y = Quantize(ny);
        }

        private static double Normalize(short value)
            => value == short.MaxValue ? 1 : value / 32768.0;
        private static short Quantize(double value)
            => (short)Math.Clamp(Math.Round(value * 32768), short.MinValue, short.MaxValue);
    }
}
