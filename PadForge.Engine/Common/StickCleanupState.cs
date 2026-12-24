using System;

namespace PadForge.Engine
{
    public readonly struct StickCleanupOptions
    {
        public readonly double SmoothingMs, SnapbackStrength, SnapbackWindowMs, JitterPercent;
        public readonly int JitterAxis; // 0 = X, 1 = Y, 2 = both
        public readonly AdaptiveSmoothingOptions Adaptive;

        public StickCleanupOptions(double smoothingMs, double snapbackStrength, double snapbackWindowMs,
            double jitterPercent, int jitterAxis, AdaptiveSmoothingOptions adaptive = default)
        {
            SmoothingMs = Limit(smoothingMs, 0, 50, 0);
            SnapbackStrength = Limit(snapbackStrength, 0, 100, 0);
            SnapbackWindowMs = Limit(snapbackWindowMs, 5, 50, 25);
            JitterPercent = Limit(jitterPercent, 0, 5, 0);
            JitterAxis = jitterAxis is >= 0 and <= 2 ? jitterAxis : 2;
            Adaptive = adaptive;
        }

        public bool Enabled => SmoothingMs > 0 || SnapbackStrength > 0 || JitterPercent > 0 || Adaptive.Enabled;

        private static double Limit(double value, double min, double max, double fallback)
            => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    }

    /// <summary>
    /// One instance per stick, physical-device assignment and virtual slot.
    /// Snapback observes the calibrated pre-deadzone signal. Jitter and temporal
    /// smoothing observe the processed signal, before the final outer geometry.
    /// </summary>
    public struct StickCleanupState
    {
        private StickSnapbackState _snapback;
        private StickJitterState _jitter;
        private StickSmoothingState _smoothing;
        private AdaptiveSmoothingState _adaptive;
        private bool _hasActiveHistory;

        public void Reset() => this = default;

        // A disabled stick need not clear a large state struct every poll.
        // Reset once when it transitions out of an active cleanup session.
        public void ResetIfActive()
        {
            if (_hasActiveHistory) Reset();
        }

        public void BeforeDeadzone(ref short x, ref short y, in StickCleanupOptions options,
            long timestamp, long frequency)
        {
            if (options.SnapbackStrength > 0) _hasActiveHistory = true;
            _snapback.Apply(ref x, ref y, options.SnapbackStrength,
                options.SnapbackWindowMs, timestamp, frequency);
        }

        public void AfterGain(ref short x, ref short y, in StickCleanupOptions options,
            long timestamp, long frequency, bool preserveNeutral = false)
        {
            if (options.SmoothingMs > 0 || options.JitterPercent > 0 || options.Adaptive.Enabled) _hasActiveHistory = true;
            _jitter.Apply(ref x, ref y, options.JitterPercent, options.JitterAxis, timestamp, frequency);
            if (options.Adaptive.Enabled)
            {
                _smoothing.Reset();
                _adaptive.Apply(ref x, ref y, options.Adaptive, timestamp, frequency);
                return;
            }
            _adaptive = default;
            // The opt-in spatial center fade promises exact neutral. When
            // both axes enter the zero gate, seed the existing temporal
            // filter at zero instead of reviving a stale nonzero sample.
            // Legacy temporal smoothing is unchanged with center fade off.
            if (preserveNeutral && x == 0 && y == 0) _smoothing.Reset();
            _smoothing.Apply(ref x, ref y, options.SmoothingMs, timestamp, frequency);
        }
    }

    internal struct StickSnapbackState
    {
        // Conservative release detector: a fast return from a deliberate
        // deflection, followed by a small, short rebound in the opposite direction.
        private const double Scale = 32768.0;
        private const double OuterSquared = 0.55 * 0.55 * Scale * Scale;
        private const double CenterSquared = 0.20 * 0.20 * Scale * Scale;
        private const double ReboundSquared = 0.35 * 0.35 * Scale * Scale;
        private bool _initialized, _hasOuter, _armed;
        private long _last, _outerAt, _armedAt;
        private double _outerX, _outerY, _strength, _window;

        public void Apply(ref short x, ref short y, double strength, double window,
            long now, long frequency)
        {
            if (strength <= 0 || frequency <= 0)
            {
                this = default;
                return;
            }

            if (!_initialized || now < _last || Elapsed(now, _last, frequency) >= 100
                || strength != _strength || window != _window)
            {
                this = default;
                _initialized = true;
                _strength = strength;
                _window = window;
            }
            _last = now;

            double dx = x, dy = y;
            double radiusSquared = dx * dx + dy * dy;

            if (_armed)
            {
                if (Elapsed(now, _armedAt, frequency) >= window || radiusSquared > ReboundSquared)
                {
                    _armed = false;
                    _hasOuter = false;
                }
                else
                {
                    SuppressOpposite(ref x, ref y, dx, dy, strength);
                    return;
                }
            }

            if (radiusSquared >= OuterSquared)
            {
                _outerAt = now;
                _outerX = dx;
                _outerY = dy;
                _hasOuter = true;
                return;
            }

            if (!_hasOuter) return;
            // Measured in milliseconds, not frames. The release detector is
            // deliberately short and independent of the selected rebound window.
            if (Elapsed(now, _outerAt, frequency) > 25)
            {
                _hasOuter = false;
                return;
            }
            if (radiusSquared <= CenterSquared)
            {
                _armed = true;
                _armedAt = now;
                _hasOuter = false;
                SuppressOpposite(ref x, ref y, dx, dy, strength);
            }
        }

        private void SuppressOpposite(ref short x, ref short y, double dx, double dy, double strength)
        {
            double dot = dx * _outerX + dy * _outerY;
            if (dot >= 0) return;
            double lengthSquared = _outerX * _outerX + _outerY * _outerY;
            if (lengthSquared <= 0) return;
            // Remove only the component opposing the recorded release direction.
            // Perpendicular movement and large intentional reversals are preserved.
            double projection = dot / lengthSquared * (strength / 100.0);
            x = Quantize(dx - projection * _outerX);
            y = Quantize(dy - projection * _outerY);
        }

        private static double Elapsed(long now, long then, long frequency)
            => ((double)now - then) * 1000.0 / frequency;

        private static short Quantize(double value) => (short)Math.Clamp(
            Math.Round(value, MidpointRounding.AwayFromZero), short.MinValue, short.MaxValue);
    }

    internal struct StickJitterState
    {
        private bool _initialized;
        private long _last;
        private short _x, _y;
        private double _percent;
        private int _axis;

        public void Apply(ref short x, ref short y, double percent, int axis, long now, long frequency)
        {
            if (percent <= 0 || frequency <= 0)
            {
                this = default;
                return;
            }

            if (!_initialized || now < _last || ((double)now - _last) * 1000.0 / frequency >= 100
                || percent != _percent || axis != _axis)
            {
                _initialized = true;
                _percent = percent;
                _axis = axis;
                _x = x;
                _y = y;
                _last = now;
                return;
            }
            _last = now;
            double threshold = percent * 32768.0 / 100.0;
            if (axis != 1) x = HoldSmallDelta(x, _x, threshold);
            if (axis != 0) y = HoldSmallDelta(y, _y, threshold);
            _x = x;
            _y = y;
        }

        private static short HoldSmallDelta(short value, short previous, double threshold)
        {
            // Exact neutral and endpoints must always pass; avoid a stuck
            // nonzero output or a filtered full-throttle position.
            if (value == 0 || value == short.MinValue || value == short.MaxValue)
                return value;
            return Math.Abs((int)value - previous) < threshold ? previous : value;
        }
    }
}
