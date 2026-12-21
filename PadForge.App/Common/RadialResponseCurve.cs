using System;

namespace PadForge.Common
{
    internal static class RadialResponseCurve
    {
        public const string Linear = "0,0;1,1";

        // Stable order shared by the localized selector. These are original
        // monotonic response profiles, not another application's curve data.
        public static readonly string[] Presets =
        {
            Linear,
            "0,0;0.2,0.07;0.4,0.21;0.6,0.43;0.8,0.70;1,1", // Fine control
            "0,0;0.2,0.08;0.4,0.30;0.6,0.63;0.8,0.90;1,1", // Precision boost
            "0,0;0.2,0.16;0.4,0.35;0.6,0.57;0.8,0.90;1,1", // Fast edge
            "0,0;0.2,0.104;0.4,0.352;0.6,0.648;0.8,0.896;1,1", // S-curve
            "0,0;0.2,0.34;0.4,0.57;0.6,0.75;0.8,0.89;1,1"  // Quick response
        };

        // Normalize only on UI selection/editor changes, not on the poll path.
        private static readonly string[] CanonicalPresets = Array.ConvertAll(Presets, CurveLut.Normalize);

        public static int Match(string curve)
        {
            string normalized = CurveLut.Normalize(curve);
            for (int i = 0; i < CanonicalPresets.Length; i++)
                if (normalized == CanonicalPresets[i]) return i;
            return Presets.Length; // custom
        }

        public static double[] GetLut(string curve)
        {
            // Exact fast path for legacy, built-in and editor-canonical linear.
            if (string.IsNullOrEmpty(curve) || curve == "0" || curve == Linear
                || curve == "0.000,0.000;1.000,1.000")
                return null;
            return CurveLut.GetOrBuild(curve);
        }

        public static double Magnitude(double x, double y)
        {
            double squared = x * x + y * y;
            return squared >= 1.0 ? 1.0 : Math.Sqrt(squared);
        }

        /// <summary>
        /// Map the magnitude of the deadzone-remapped vector once, preserving
        /// its direction. Beyond a unit circle use the endpoint gain, rather
        /// than collapsing a square physical input to a circular rim.
        /// </summary>
        public static void Apply(ref double x, ref double y, double[] lut)
        {
            if (lut == null) return;
            double magnitude = Magnitude(x, y);
            if (!double.IsFinite(magnitude) || magnitude <= 0.0) return;
            double mapped = CurveLut.Lookup(lut, magnitude);
            if (!double.IsFinite(mapped)) return;
            double scale = Math.Clamp(mapped, 0, 1) / magnitude;
            // Do not move an exactly neutral vector, even with custom y(0)>0.
            x *= scale;
            y *= scale;
        }
    }
}
