using System;

namespace PadForge.Engine
{
    // Stable persisted indices. The UI lists these in this exact order.
    public enum TemporaryEdgeButton
    {
        South = 0, East = 1, West = 2, North = 3,
        LeftBumper = 4, RightBumper = 5, LeftStick = 6, RightStick = 7,
        DpadUp = 8, DpadDown = 9, DpadLeft = 10, DpadRight = 11,
        LeftTrigger = 12, RightTrigger = 13, Back = 14, Start = 15
    }

    /// <summary>Immutable configuration, compiled only when a profile changes.</summary>
    public readonly record struct TemporaryEdgeOptions
    {
        public const int DefaultDurationMs = 150;
        public const int MinDurationMs = 10;
        public const int MaxDurationMs = 1000;

        public TemporaryEdgeOptions(bool enabled, int button, double widthX, double widthY, int durationMs)
        {
            Enabled = enabled;
            Button = (TemporaryEdgeButton)ClampButton(button);
            WidthX = ClampWidth(widthX);
            WidthY = ClampWidth(widthY);
            DurationMs = ClampDuration(durationMs);
        }

        public bool Enabled { get; }
        public TemporaryEdgeButton Button { get; }
        public double WidthX { get; }
        public double WidthY { get; }
        public int DurationMs { get; }

        public static int ClampButton(int button) => Math.Clamp(button, 0, (int)TemporaryEdgeButton.Start);
        public static double ClampWidth(double width) => double.IsFinite(width) ? Math.Clamp(width, 0, 100) : 0;
        public static int ClampDuration(int ms) => Math.Clamp(ms, MinDurationMs, MaxDurationMs);

        public bool IsPressed(in Gamepad gp, bool wasDown)
        {
            ushort flag = Button switch
            {
                TemporaryEdgeButton.South => Gamepad.A,
                TemporaryEdgeButton.East => Gamepad.B,
                TemporaryEdgeButton.West => Gamepad.X,
                TemporaryEdgeButton.North => Gamepad.Y,
                TemporaryEdgeButton.LeftBumper => Gamepad.LEFT_SHOULDER,
                TemporaryEdgeButton.RightBumper => Gamepad.RIGHT_SHOULDER,
                TemporaryEdgeButton.LeftStick => Gamepad.LEFT_THUMB,
                TemporaryEdgeButton.RightStick => Gamepad.RIGHT_THUMB,
                TemporaryEdgeButton.DpadUp => Gamepad.DPAD_UP,
                TemporaryEdgeButton.DpadDown => Gamepad.DPAD_DOWN,
                TemporaryEdgeButton.DpadLeft => Gamepad.DPAD_LEFT,
                TemporaryEdgeButton.DpadRight => Gamepad.DPAD_RIGHT,
                TemporaryEdgeButton.Back => Gamepad.BACK,
                TemporaryEdgeButton.Start => Gamepad.START,
                _ => 0
            };
            // Hysteresis prevents repeated activation from analog trigger noise.
            ushort threshold = wasDown ? (ushort)26214 : (ushort)32768;
            return Button switch
            {
                TemporaryEdgeButton.LeftTrigger => gp.LeftTrigger >= threshold,
                TemporaryEdgeButton.RightTrigger => gp.RightTrigger >= threshold,
                _ => flag != 0 && gp.IsButtonPressed(flag)
            };
        }
    }

    /// <summary>
    /// Poll-owned, per assignment and per stick. An actual rising edge starts a
    /// fixed monotonic time window. A release does not cancel it; another rising
    /// edge restarts it. No elapsed time is accumulated from UI callbacks.
    /// </summary>
    public struct TemporaryEdgeState
    {
        private TemporaryEdgeOptions _options;
        private bool _initialized, _wasDown, _active;
        private long _lastTimestamp, _started, _frequency;

        public bool Active => _active;
        public bool Initialized => _initialized;

        public void Reset() => this = default;

        public bool Update(in TemporaryEdgeOptions options, in Gamepad rawMapped,
            long timestamp, long frequency)
        {
            if (!options.Enabled || frequency <= 0)
            {
                Reset();
                return false;
            }

            // Establish a fresh press baseline on activation, profile edits,
            // clock changes, reconnect or poll restart. A pre-held button
            // cannot unexpectedly activate a newly selected profile.
            if (!_initialized || _options != options || frequency != _frequency || timestamp < _lastTimestamp)
            {
                _options = options;
                _frequency = frequency;
                _lastTimestamp = timestamp;
                _wasDown = options.IsPressed(in rawMapped, false);
                _active = false;
                _initialized = true;
                return false;
            }

            bool down = options.IsPressed(in rawMapped, _wasDown);
            if (down && !_wasDown)
            {
                _started = timestamp;
                _active = true;
            }
            _wasDown = down;
            _lastTimestamp = timestamp;

            if (_active && ((double)timestamp - _started) * 1000 >= (double)options.DurationMs * frequency)
                _active = false;
            return _active;
        }
    }
}
