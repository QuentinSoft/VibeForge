using System;
using System.Globalization;

namespace PadForge.Engine
{
    public readonly record struct AdaptiveSmoothingOptions
    {
        public bool Enabled { get; }
        public double MinCutoff { get; }
        public double Beta { get; }
        public double DerivativeCutoff { get; }
        public static AdaptiveSmoothingOptions Default => new(false, 8, 2, 1);
        public AdaptiveSmoothingOptions(bool enabled, double minCutoff, double beta, double derivativeCutoff)
        {
            Enabled = enabled;
            MinCutoff = Limit(minCutoff, 0.1, 40, 8);
            Beta = Limit(beta, 0, 10, 2);
            DerivativeCutoff = Limit(derivativeCutoff, 0.1, 20, 1);
        }
        private static double Limit(double value, double min, double max, double fallback)
            => Math.Round(double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback, 2);
        public string ToStorage() => !Enabled && (this == Default || this == default) ? "" :
            FormattableString.Invariant($"1;{(Enabled ? 1 : 0)};{MinCutoff:0.##};{Beta:0.##};{DerivativeCutoff:0.##}");
        public static AdaptiveSmoothingOptions Parse(string value) => TryParse(value, out var result) ? result : Default;
        public static bool TryParse(string value, out AdaptiveSmoothingOptions result)
        {
            result = Default;
            if (string.IsNullOrEmpty(value)) return true;
            var parts = value.Split(';');
            if (parts.Length != 5 || parts[0] != "1" || (parts[1] != "0" && parts[1] != "1")) return false;
            var v = new double[3];
            for (int i = 0; i < v.Length; i++)
                if (!double.TryParse(parts[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !double.IsFinite(v[i])) return false;
            if (v[0] < .1 || v[0] > 40 || v[1] < 0 || v[1] > 10 || v[2] < .1 || v[2] > 20) return false;
            result = new(parts[1] == "1", v[0], v[1], v[2]);
            return true;
        }
    }

    // One Euro filter, using elapsed time and a shared two-dimensional speed.
    // Exact neutral/cardinal axes/endpoints take precedence over temporal history.
    internal struct AdaptiveSmoothingState
    {
        private bool _initialized;
        private long _last, _frequency;
        private double _rawX, _rawY, _x, _y, _dx, _dy;
        private AdaptiveSmoothingOptions _options;
        public void Apply(ref short x, ref short y, in AdaptiveSmoothingOptions options, long now, long frequency)
        {
            if (!options.Enabled || frequency <= 0) { this = default; return; }
            double nx = Normalize(x), ny = Normalize(y);
            double dt = ((double)now - _last) / frequency;
            if (!_initialized || dt < 0 || dt >= 0.1 || frequency != _frequency || options != _options)
            {
                this = default;
                _initialized = true; _last = now; _frequency = frequency; _options = options;
                _rawX = _x = nx; _rawY = _y = ny;
                return;
            }
            if (dt > 0)
            {
                double d = Alpha(options.DerivativeCutoff, dt);
                _dx += d * ((nx - _rawX) / dt - _dx);
                _dy += d * ((ny - _rawY) / dt - _dy);
                double cutoff = options.MinCutoff + options.Beta * Math.Sqrt(_dx * _dx + _dy * _dy);
                double a = Alpha(cutoff, dt);
                _x += a * (nx - _x); _y += a * (ny - _y);
                _rawX = nx; _rawY = ny; _last = now;
            }
            if (x == 0 || x == short.MinValue || x == short.MaxValue) _x = nx;
            if (y == 0 || y == short.MinValue || y == short.MaxValue) _y = ny;
            x = Quantize(_x); y = Quantize(_y);
        }
        private static double Alpha(double cutoff, double dt)
        {
            double r = 2 * Math.PI * cutoff * dt;
            return r / (1 + r);
        }
        private static double Normalize(short value) => value / (value < 0 ? 32768.0 : 32767.0);
        private static short Quantize(double value) => (short)Math.Clamp(Math.Round(value * (value < 0 ? 32768 : 32767)), short.MinValue, short.MaxValue);
    }
}
