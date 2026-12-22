using System;
using PadForge.Common;
using PadForge.Resources.Strings;

namespace PadForge.ViewModels
{
    internal static class StickResponsePresets
    {
        public const int CustomIndex = 6;
        public const string Linear = "0,0;1,1";
        // Four immediately movable interior nodes, but an exactly linear LUT.
        public const string CustomLinear = "0,0;0.2,0.2;0.4,0.4;0.6,0.6;0.8,0.8;1,1";

        // Original VibeForge curves, shared by independent axes and radial
        // magnitude mode. Smooth/Aggressive keep their existing axis shapes.
        private static readonly string[] Curves =
        {
            Linear,
            "0,0;0.25,0.1;0.5,0.3;0.75,0.6;1,1",
            "0,0;0.25,0.1;0.5,0.5;0.75,0.9;1,1",
            "0,0;0.5,0.5;0.75,0.7;0.9,0.98;1,1",
            "0,0;0.5,0.2;1,1",
            "0,0;0.5,0.8;1,1"
        };

        private static readonly string[] Canonical = Array.ConvertAll(Curves, Normalize);

        private static string Normalize(string curve) =>
            CurveLut.Normalize(string.IsNullOrEmpty(curve) ? Linear : curve);

        public static string[] Names() => new[]
        {
            Strings.Instance.Curve_Linear,
            Strings.Instance.VibeForge_CurvePrecision,
            Strings.Instance.VibeForge_CurvePrecisionBoost,
            Strings.Instance.VibeForge_CurveQuickEdge,
            Strings.Instance.Curve_Smooth,
            Strings.Instance.Curve_Aggressive,
            Strings.Instance.Curve_Custom
        };

        public static int Match(string curve)
        {
            int index = Array.IndexOf(Canonical, Normalize(curve));
            return index < 0 ? CustomIndex : index;
        }

        public static string Curve(int index) => Curves[index];

        public static string ForSelection(int index, string current)
        {
            int match = Match(current);
            if (index == CustomIndex)
                return match == 0 ? CustomLinear : current;
            // Do not dirty the profile merely to canonicalize an existing preset.
            return index == match ? current : Curve(index);
        }
    }
}
