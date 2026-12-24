using System;
using System.Globalization;
using PadForge.Engine.Data;

namespace PadForge.Engine
{
    /// <summary>
    /// Optional per-stick directional deadzone envelope. Position is travel
    /// along an arm (0..100%); width is a fraction of that axis's configured
    /// inner deadzone. Sloped shapes retain their native slope and multiply it
    /// by this envelope. For X shapes the arm frame is the half-sum/difference.
    /// No response-curve semantics, allocations, or time dependence in Evaluate.
    /// </summary>
    public sealed class InnerArmCurve
    {
        public const double MinGap = 0.1;
        public const double MaxWidthPercent = 200;
        public const double MaxEasePercent = 150;
        public static InnerArmCurve Default { get; } = new(false, 0, 100, 50, 100, 100, 100, 0, 0, true);

        private readonly PreparedSegment _centerSegment, _edgeSegment;
        private readonly double _endSpan;

        private InnerArmCurve(bool enabled, double startX, double startY, double midX, double midY,
            double endX, double endY, double centerEase, double edgeEase, bool linked)
        {
            Enabled = enabled;
            StartX = startX; StartY = startY;
            MidX = midX; MidY = midY;
            EndX = endX; EndY = endY;
            CenterEase = centerEase; EdgeEase = edgeEase;
            Linked = linked;
            _centerSegment = new PreparedSegment(startX, startY, midX, midY, centerEase);
            _edgeSegment = new PreparedSegment(midX, midY, endX, endY, edgeEase);
            _endSpan = 100 - endX;
        }

        public bool Enabled { get; }
        public double StartX { get; }
        public double StartY { get; }
        public double MidX { get; }
        public double MidY { get; }
        public double EndX { get; }
        public double EndY { get; }
        public double CenterEase { get; }
        public double EdgeEase { get; }
        public bool Linked { get; }

        public static bool Supports(DeadZoneShape shape) => shape is DeadZoneShape.Axial
            or DeadZoneShape.SlopedAxial or DeadZoneShape.SlopedScaledAxial or DeadZoneShape.Hybrid
            or DeadZoneShape.DiagonalCross;

        public static bool IsSloped(DeadZoneShape shape) => shape is DeadZoneShape.SlopedAxial
            or DeadZoneShape.SlopedScaledAxial or DeadZoneShape.Hybrid;

        public InnerArmCurve ActiveFor(DeadZoneShape shape) => Enabled && Supports(shape) ? this : null;

        private static double Bounded(double value, double min, double max, double fallback)
            => Math.Clamp(Math.Round(double.IsFinite(value) ? value : fallback, 2), min, max);

        public InnerArmCurve WithEnabled(bool value) => new(value, StartX, StartY, MidX, MidY, EndX, EndY,
            CenterEase, EdgeEase, Linked);

        public (double Position, double Width) Point(int index) => index switch
        {
            0 => (StartX, StartY),
            1 => (MidX, MidY),
            2 => (EndX, EndY),
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };

        // Move only the selected point. The other points never jump when
        // a drag or numeric edit reaches a neighboring point.
        public InnerArmCurve WithPoint(int index, double position, double width) => index switch
        {
            0 => new(Enabled, Bounded(position, 0, Math.Round(MidX - MinGap, 2), StartX),
                Bounded(width, 0, MaxWidthPercent, StartY), MidX, MidY, EndX, EndY, CenterEase, EdgeEase, Linked),
            1 => new(Enabled, StartX, StartY,
                Bounded(position, Math.Round(StartX + MinGap, 2), Math.Round(EndX - MinGap, 2), MidX),
                Bounded(width, 0, MaxWidthPercent, MidY), EndX, EndY, CenterEase, EdgeEase, Linked),
            2 => new(Enabled, StartX, StartY, MidX, MidY,
                Bounded(position, Math.Round(MidX + MinGap, 2), 100, EndX),
                Bounded(width, 0, MaxWidthPercent, EndY), CenterEase, EdgeEase, Linked),
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };

        public InnerArmCurve WithEase(bool center, double value)
        {
            double next = Bounded(value, -MaxEasePercent, MaxEasePercent, center ? CenterEase : EdgeEase);
            return new(Enabled, StartX, StartY, MidX, MidY, EndX, EndY,
                center || Linked ? next : CenterEase,
                !center || Linked ? next : EdgeEase, Linked);
        }

        public InnerArmCurve WithLinked(bool linked) => new(Enabled, StartX, StartY, MidX, MidY, EndX, EndY,
            CenterEase, linked ? CenterEase : EdgeEase, linked);

        /// <summary>
        /// Outside the start/end points extend linearly to zero at the nearest
        /// physical endpoint. At positions 0/100 the explicitly chosen width
        /// applies. Interior segments are monotone between their endpoint
        /// widths, with independent signed quadratic easing and no overshoot.
        /// Distance is normalized 0..1; width factor is 0..2.
        /// </summary>
        public double Evaluate(double distance)
        {
            double x = Math.Clamp(distance, 0, 1) * 100;
            if (x < StartX) return StartY * x / StartX / 100;
            if (x <= MidX) return _centerSegment.Evaluate(x) / 100;
            if (x <= EndX) return _edgeSegment.Evaluate(x) / 100;
            return EndY * (100 - x) / _endSpan / 100;
        }

        // Prepare the invariant differences and easing coefficients once.
        // Keep division and multiplication order identical to the existing
        // formula: a reciprocal or interpolated LUT could move a deadzone
        // boundary by a quantization step.
        private readonly struct PreparedSegment
        {
            private readonly double _x0, _y0, _span, _delta, _quadraticEase, _extension;
            private readonly bool _extended, _positive, _flatPositive;

            internal PreparedSegment(double x0, double y0, double x1, double y1, double ease)
            {
                _x0 = x0; _y0 = y0;
                _span = x1 - x0;
                _delta = y1 - y0;
                _extended = Math.Abs(ease) > 100;
                _positive = ease > 0;
                _quadraticEase = ease * 0.01;
                _extension = _extended ? (Math.Abs(ease) - 100) / (MaxEasePercent - 100) : 0;
                _flatPositive = y0 > 0 && _delta == 0;
            }

            internal double Evaluate(double x)
            {
                if (_flatPositive) return _y0; // finite x within this segment
                double t = (x - _x0) / _span;
                if (!_extended)
                    t -= _quadraticEase * t * (1 - t);
                else
                {
                    double u = _positive ? t : 1 - t;
                    double quadratic = u * u;
                    double curved = quadratic + _extension * (quadratic * u - quadratic);
                    t = _positive ? curved : 1 - curved;
                }
                return _y0 + _delta * t;
            }
        }

        // Shared by the visualizer and processing path. Sloped thresholds
        // include their existing linear travel multiplier after the envelope.
        public double WidthAt(DeadZoneShape shape, double baseWidth, double distance)
            => baseWidth * Evaluate(distance) * (IsSloped(shape) ? Math.Clamp(distance, 0, 1) : 1);

        /// <summary>Versioned short invariant storage; empty is the old default.</summary>
        public string ToStorage()
        {
            if (!Enabled && StartX == 0 && StartY == 100 && MidX == 50 && MidY == 100 &&
                EndX == 100 && EndY == 100 && CenterEase == 0 && EdgeEase == 0 && Linked)
                return string.Empty;
            return FormattableString.Invariant($"1;{(Enabled ? 1 : 0)};{StartX:0.##};{StartY:0.##};{MidX:0.##};{MidY:0.##};{EndX:0.##};{EndY:0.##};{CenterEase:0.##};{EdgeEase:0.##};{(Linked ? 1 : 0)}");
        }

        public static InnerArmCurve Parse(string value) => TryParse(value, out var curve) ? curve : Default;

        public static bool TryParse(string value, out InnerArmCurve curve)
        {
            curve = Default;
            if (string.IsNullOrEmpty(value)) return true;
            if (value.Length > 160) return false;
            var parts = value.Split(';');
            if (parts.Length != 11 || parts[0] != "1" ||
                parts[1] is not ("0" or "1") || parts[10] is not ("0" or "1"))
                return false;
            var values = new double[8];
            for (int i = 0; i < values.Length; i++)
            {
                double min = i < 6 ? 0 : -MaxEasePercent;
                double max = i >= 6 ? MaxEasePercent : i % 2 == 0 ? 100 : MaxWidthPercent;
                if (!double.TryParse(parts[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                    || !double.IsFinite(v) || v < min || v > max)
                    return false;
                values[i] = Math.Round(v, 2);
            }
            if (Math.Round(values[2] - values[0], 2) < MinGap ||
                Math.Round(values[4] - values[2], 2) < MinGap)
                return false;
            bool linked = parts[10] == "1";
            if (linked && values[6] != values[7]) return false;
            curve = new(parts[1] == "1", values[0], values[1], values[2], values[3],
                values[4], values[5], values[6], values[7], linked);
            return true;
        }
    }
}
