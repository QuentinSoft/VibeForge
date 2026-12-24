using System;
using System.Globalization;
using PadForge.Engine.Data;

namespace PadForge.Engine
{
    // Directional widths in calibrated stick coordinates, before output inversion.
    public readonly record struct DirectionalDeadzoneOptions
    {
        public bool Enabled { get; }
        public double Left { get; }
        public double Right { get; }
        public double Up { get; }
        public double Down { get; }
        public DirectionalDeadzoneOptions(bool enabled, double left, double right, double up, double down)
        {
            Enabled = enabled;
            Left = Limit(left); Right = Limit(right); Up = Limit(up); Down = Limit(down);
        }
        private static double Limit(double value) => double.IsFinite(value) ? Math.Round(Math.Clamp(value, 0, 100), 2) : 0;
        public bool HasWidth => Left > 0 || Right > 0 || Up > 0 || Down > 0;
        public static bool Supports(DeadZoneShape shape) => shape is DeadZoneShape.Axial or DeadZoneShape.Radial
            or DeadZoneShape.ScaledRadial or DeadZoneShape.Hybrid or DeadZoneShape.Square
            or DeadZoneShape.SlopedAxial or DeadZoneShape.SlopedScaledAxial;
        public DirectionalDeadzoneOptions ActiveFor(DeadZoneShape shape) => Enabled && Supports(shape) ? this : default;
        public void Resolve(DeadZoneShape shape, short x, short y, ref double widthX, ref double widthY)
        {
            if (!Enabled || !Supports(shape)) return;
            widthX = x < 0 ? Left : x > 0 ? Right : Math.Max(Left, Right);
            widthY = y < 0 ? Down : y > 0 ? Up : Math.Max(Up, Down);
        }
        public string ToStorage() => !Enabled && !HasWidth ? "" : FormattableString.Invariant($"1;{(Enabled ? 1 : 0)};{Left:0.##};{Right:0.##};{Up:0.##};{Down:0.##}");
        public static DirectionalDeadzoneOptions Parse(string value) => TryParse(value, out var result) ? result : default;
        public static bool TryParse(string value, out DirectionalDeadzoneOptions result)
        {
            result = default;
            if (string.IsNullOrEmpty(value)) return true;
            var parts = value.Split(';');
            if (parts.Length != 6 || parts[0] != "1" || (parts[1] != "0" && parts[1] != "1")) return false;
            var v = new double[4];
            for (int i = 0; i < v.Length; i++)
                if (!double.TryParse(parts[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])
                    || !double.IsFinite(v[i]) || v[i] < 0 || v[i] > 100) return false;
            result = new(parts[1] == "1", v[0], v[1], v[2], v[3]);
            return true;
        }
    }
}
