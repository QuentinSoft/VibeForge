using System.Runtime.CompilerServices;
using System.Threading;
using PadForge.Engine;
using PadForge.Engine.Data;

namespace PadForge.Common.Input
{
    public partial class InputManager
    {
        // PadSettings are commonly shared across assignments and replaced
        // during profile changes. Weak keys allow old profiles to be collected.
        // Entries contain only immutable configuration (never filter state).
        private static readonly ConditionalWeakTable<PadSetting, GamepadTuningCacheEntry>
            s_gamepadTuningCache = new();

        private sealed class GamepadTuningCacheEntry
        {
            public CompiledGamepadTuning Value;
        }

        private static CompiledGamepadTuning GetCompiledGamepadTuning(PadSetting ps)
        {
            var entry = s_gamepadTuningCache.GetValue(ps, static _ => new GamepadTuningCacheEntry());
            long revision = ps.GetGamepadTuningRevision();
            var value = Volatile.Read(ref entry.Value);
            if (value != null && value.Revision == revision)
                return value;

            value = new CompiledGamepadTuning(ps, revision);
            // A live edit during compilation invalidates this snapshot.
            // Do not publish it as current; the next poll will recompile.
            if (ps.GetGamepadTuningRevision() == revision)
                Volatile.Write(ref entry.Value, value);
            return value;
        }

        private sealed class CompiledGamepadTuning
        {
            public readonly long Revision;
            public readonly CompiledTriggerTuning LeftTrigger, RightTrigger;
            public readonly CompiledStickTuning Left, Right;
            public readonly bool IsPassthrough;

            public CompiledGamepadTuning(PadSetting ps, long revision)
            {
                Revision = revision;
                LeftTrigger = new CompiledTriggerTuning(ps, true);
                RightTrigger = new CompiledTriggerTuning(ps, false);
                Left = new CompiledStickTuning(ps, true);
                Right = new CompiledStickTuning(ps, false);
                IsPassthrough = LeftTrigger.IsPassthrough && RightTrigger.IsPassthrough
                    && Left.IsPassthrough && Right.IsPassthrough;
            }
        }

        private readonly struct CompiledTriggerTuning
        {
            public readonly double DeadZone, AntiDeadZone, MaxRange;
            public readonly double[] Curve;
            public readonly bool IsPassthrough;

            public CompiledTriggerTuning(PadSetting ps, bool left)
            {
                DeadZone = System.Math.Clamp(TryParseDoubleStatic(left ? ps.LeftTriggerDeadZone : ps.RightTriggerDeadZone, 0), 0, 100);
                AntiDeadZone = System.Math.Clamp(TryParseDoubleStatic(left ? ps.LeftTriggerAntiDeadZone : ps.RightTriggerAntiDeadZone, 0), 0, 100);
                MaxRange = System.Math.Clamp(TryParseDoubleStatic(left ? ps.LeftTriggerMaxRange : ps.RightTriggerMaxRange, 100), 0, 100);
                Curve = Common.CurveLut.GetOrBuild(left ? ps.LeftTriggerSensitivityCurve : ps.RightTriggerSensitivityCurve);
                IsPassthrough = DeadZone <= 0 && AntiDeadZone <= 0 && MaxRange >= 100 && Curve == null;
            }
        }

        private sealed class CompiledStickTuning
        {
            public readonly double CenterOffsetX, CenterOffsetY;
            public readonly int CenterOffsetRawX, CenterOffsetRawY;
            public readonly double DeadZoneX, DeadZoneY, AntiDeadZoneX, AntiDeadZoneY, Linear;
            public readonly double MaxRangeX, MaxRangeY, MaxRangeXNeg, MaxRangeYNeg;
            public readonly double[] CurveX, CurveY, RadialCurve, Boundary;
            public readonly DeadZoneShape DeadZoneShape;
            public readonly InnerArmCurve ArmCurve;
            public readonly PreparedDiagonalStability Diagonal;
            public readonly double CenterBlendWidth;
            public readonly StickOutputTransform.PreparedShape OutputGeometry;
            public readonly double GainX, GainY;
            public readonly double OuterWidthX, OuterWidthY, MaxOutput;
            public readonly TemporaryEdgeOptions TemporaryEdges;
            public readonly bool ApplyAxisTuning, InvertX, InvertY;
            public readonly bool IsPassthrough, DeadzonePassthrough;
            public readonly StickCleanupOptions Cleanup;

            public CompiledStickTuning(PadSetting ps, bool left)
            {
                CenterOffsetX = TryParseDoubleStatic(left ? ps.LeftThumbCenterOffsetX : ps.RightThumbCenterOffsetX, 0);
                CenterOffsetY = TryParseDoubleStatic(left ? ps.LeftThumbCenterOffsetY : ps.RightThumbCenterOffsetY, 0);
                // Same truncation as ApplyCenterOffset, once per revision.
                CenterOffsetRawX = (int)(CenterOffsetX / 100.0 * 32768);
                CenterOffsetRawY = (int)(CenterOffsetY / 100.0 * 32768);
                Boundary = Common.StickBoundary.GetOrBuild(left ? ps.LeftThumbBoundaryMap : ps.RightThumbBoundaryMap);

                DeadZoneX = System.Math.Clamp(TryParseDoubleStatic(left ? ps.LeftThumbDeadZoneX : ps.RightThumbDeadZoneX, 0), 0, 100);
                DeadZoneY = System.Math.Clamp(TryParseDoubleStatic(left ? ps.LeftThumbDeadZoneY : ps.RightThumbDeadZoneY, 0), 0, 100);
                AntiDeadZoneX = System.Math.Clamp(TryParseDoubleStatic(left ? ps.LeftThumbAntiDeadZoneX : ps.RightThumbAntiDeadZoneX, 0), 0, 100);
                AntiDeadZoneY = System.Math.Clamp(TryParseDoubleStatic(left ? ps.LeftThumbAntiDeadZoneY : ps.RightThumbAntiDeadZoneY, 0), 0, 100);
                Linear = System.Math.Clamp(TryParseDoubleStatic(left ? ps.LeftThumbLinear : ps.RightThumbLinear, 0), 0, 100);
                MaxRangeX = System.Math.Clamp(TryParseDoubleStatic(left ? ps.LeftThumbMaxRangeX : ps.RightThumbMaxRangeX, 100), 0, 100);
                MaxRangeY = System.Math.Clamp(TryParseDoubleStatic(left ? ps.LeftThumbMaxRangeY : ps.RightThumbMaxRangeY, 100), 0, 100);
                MaxRangeXNeg = System.Math.Clamp(TryParseDoubleStatic(left ? ps.LeftThumbMaxRangeXNeg : ps.RightThumbMaxRangeXNeg, MaxRangeX), 0, 100);
                MaxRangeYNeg = System.Math.Clamp(TryParseDoubleStatic(left ? ps.LeftThumbMaxRangeYNeg : ps.RightThumbMaxRangeYNeg, MaxRangeY), 0, 100);
                DeadZoneShape = ParseDeadZoneShape(left ? ps.LeftThumbDeadZoneShape : ps.RightThumbDeadZoneShape);
                ArmCurve = InnerArmCurve.Parse(left ? ps.LeftThumbInnerArmCurve : ps.RightThumbInnerArmCurve).ActiveFor(DeadZoneShape);
                Diagonal = new PreparedDiagonalStability(DiagonalStabilityOptions.Parse(left ? ps.LeftThumbDiagonalStability : ps.RightThumbDiagonalStability));
                CenterBlendWidth = DeadZoneX > 0 || DeadZoneY > 0
                    ? CenterDeadzoneSmoothing.Band(TryParseDoubleStatic(left ? ps.LeftThumbCenterDeadzoneSmoothing : ps.RightThumbCenterDeadzoneSmoothing, 0))
                    : 0;

                bool radial = (left ? ps.LeftThumbCurveMode : ps.RightThumbCurveMode) == "1";
                CurveX = radial ? null : Common.CurveLut.GetOrBuild(left ? ps.LeftThumbSensitivityCurveX : ps.RightThumbSensitivityCurveX);
                CurveY = radial ? null : Common.CurveLut.GetOrBuild(left ? ps.LeftThumbSensitivityCurveY : ps.RightThumbSensitivityCurveY);
                RadialCurve = radial ? Common.RadialResponseCurve.GetLut(left ? ps.LeftThumbRadialCurve : ps.RightThumbRadialCurve) : null;

                string gainX = left ? ps.LeftThumbAxisGainX : ps.RightThumbAxisGainX;
                string gainY = left ? ps.LeftThumbAxisGainY : ps.RightThumbAxisGainY;
                InvertX = (left ? ps.LeftThumbOutputInvertX : ps.RightThumbOutputInvertX) == "1";
                InvertY = (left ? ps.LeftThumbOutputInvertY : ps.RightThumbOutputInvertY) == "1";
                GainX = TryParseDoubleStatic(gainX, 100);
                GainY = TryParseDoubleStatic(gainY, 100);
                // Numeric equivalents (e.g. 100.00) are no-ops too.
                ApplyAxisTuning = GainX != 100 || GainY != 100 || InvertX || InvertY;
                OutputGeometry = StickOutputTransform.Prepare(
                    StickOutputTransform.ParseShape(left ? ps.LeftThumbOutputShape : ps.RightThumbOutputShape),
                    TryParseDoubleStatic(left ? ps.LeftThumbHybridStrength : ps.RightThumbHybridStrength, 100) / 100.0,
                    TryParseDoubleStatic(left ? ps.LeftThumbHybridSideAngle : ps.RightThumbHybridSideAngle, 30),
                    TryParseDoubleStatic(left ? ps.LeftThumbHybridExpansionStart : ps.RightThumbHybridExpansionStart, 65) / 100.0);
                TemporaryEdges = new TemporaryEdgeOptions(
                    (left ? ps.LeftThumbTemporaryEdgesEnabled : ps.RightThumbTemporaryEdgesEnabled) == "1",
                    TryParseIntStatic(left ? ps.LeftThumbTemporaryEdgeButton : ps.RightThumbTemporaryEdgeButton, 0),
                    TryParseDoubleStatic(left ? ps.LeftThumbTemporaryWidthX : ps.RightThumbTemporaryWidthX, 0),
                    TryParseDoubleStatic(left ? ps.LeftThumbTemporaryWidthY : ps.RightThumbTemporaryWidthY, 0),
                    TryParseIntStatic(left ? ps.LeftThumbTemporaryDurationMs : ps.RightThumbTemporaryDurationMs, 150));
                Cleanup = ReadStickCleanupOptions(ps, left);
                bool permanentEdgesEnabled = (left ? ps.LeftThumbPermanentEdgesEnabled : ps.RightThumbPermanentEdgesEnabled) != "0";
                OuterWidthX = permanentEdgesEnabled
                    ? TemporaryEdgeOptions.ClampWidth(TryParseDoubleStatic(left ? ps.LeftThumbOuterWidthX : ps.RightThumbOuterWidthX, 0))
                    : 0;
                OuterWidthY = permanentEdgesEnabled
                    ? TemporaryEdgeOptions.ClampWidth(TryParseDoubleStatic(left ? ps.LeftThumbOuterWidthY : ps.RightThumbOuterWidthY, 0))
                    : 0;
                MaxOutput = System.Math.Clamp(TryParseDoubleStatic(left ? ps.LeftThumbMaxOutput : ps.RightThumbMaxOutput, 100), 0, 100);
                DeadzonePassthrough = IsIdentityDeadzone(DeadZoneX, DeadZoneY,
                    AntiDeadZoneX, AntiDeadZoneY, MaxRangeX, MaxRangeY,
                    MaxRangeXNeg, MaxRangeYNeg, CurveX, CurveY, RadialCurve);
                IsPassthrough = CenterOffsetX == 0 && CenterOffsetY == 0 && Boundary == null
                    && DeadzonePassthrough && !ApplyAxisTuning && !Cleanup.Enabled
                    && OuterWidthX == 0 && OuterWidthY == 0 && MaxOutput == 100 && !TemporaryEdges.Enabled && !Diagonal.Active
                    && OutputGeometry.Shape == StickOutputShape.Default;
            }
        }

        internal static object CompiledGamepadTuningIdentityForTest(PadSetting ps)
            => GetCompiledGamepadTuning(ps);

        internal static int ParseTemporaryEdgeInteger(string text, int fallback)
            => TryParseIntStatic(text, fallback);
    }
}
