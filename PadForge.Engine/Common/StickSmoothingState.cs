using System;

namespace PadForge.Engine
{
    /// <summary>
    /// One state instance per stick, per physical device and virtual slot.
    /// The caller owns lifecycle and supplies monotonic timestamps. The
    /// configurable time constant is in milliseconds, not polling samples.
    /// A time constant of zero is exact pass-through.
    /// </summary>
    public struct StickSmoothingState
    {
        private bool _initialized;
        private long _timestamp;
        private double _x, _y, _timeConstantMs;

        public void Reset() => this = default;

        public void Apply(ref short x, ref short y, double timeConstantMs,
            long timestamp, long timestampFrequency)
        {
            if (!double.IsFinite(timeConstantMs) || timeConstantMs <= 0 || timestampFrequency <= 0)
            {
                Reset();
                return;
            }

            timeConstantMs = Math.Min(timeConstantMs, 50.0);
            double elapsedMs = _initialized
                ? ((double)timestamp - _timestamp) * 1000.0 / timestampFrequency : 0;
            // Do not blend with stale data after a disconnect, a clock reset,
            // or changing the filter. Seed from the current input instead.
            if (!_initialized || timeConstantMs != _timeConstantMs
                || timestamp < _timestamp || elapsedMs >= 100)
            {
                _initialized = true;
                _timeConstantMs = timeConstantMs;
                _timestamp = timestamp;
                _x = x;
                _y = y;
                return;
            }

            // Continuous-time first-order low pass. Keeping the internal
            // values as doubles avoids a rounding plateau near neutral.
            double alpha = 1.0 - Math.Exp(-elapsedMs / timeConstantMs);
            _x += alpha * (x - _x);
            _y += alpha * (y - _y);
            _timestamp = timestamp;
            x = Quantize(_x);
            y = Quantize(_y);
        }

        private static short Quantize(double value) => (short)Math.Clamp(
            Math.Round(value, MidpointRounding.AwayFromZero), short.MinValue, short.MaxValue);
    }
}
