using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;

namespace PadForge.ViewModels
{
    // Presentation only; none of these properties is persisted or consumed by
    // the input engine. Keep notification work on existing UI view models.
    public partial class StickConfigItem
    {
        private static readonly HashSet<string> ExpertSummaryProperties = new(StringComparer.Ordinal)
        {
            nameof(PermanentEdgesEnabled), nameof(OuterWidthX), nameof(OuterWidthY), nameof(TemporaryEdgesEnabled),
            nameof(DirectionalEnabled), nameof(DirectionalDeadzone), nameof(DeadZoneShape),
            nameof(InnerArmEnabled), nameof(InnerArmCurve), nameof(OutputShape),
            nameof(HybridStrength), nameof(HybridSideAngle), nameof(HybridExpansionStart),
            nameof(CurveMode), nameof(ActiveResponsePresetIndex), nameof(SensitivityCurveX), nameof(SensitivityCurveY),
            nameof(RadialCurve), nameof(DiagonalStability), nameof(DiagonalStabilityEnabled),
            nameof(SmoothingMs), nameof(CenterDeadzoneSmoothing), nameof(AdaptiveSmoothing), nameof(AdaptiveEnabled),
            nameof(AntiSnapbackStrength), nameof(JitterAmount), nameof(GainX), nameof(GainY),
            nameof(InvertX), nameof(InvertY), nameof(CenterOffsetX), nameof(CenterOffsetY),
            nameof(AntiDeadZoneX), nameof(AntiDeadZoneY), nameof(Linear), nameof(BoundaryMap),
            nameof(MaxRangeX), nameof(MaxRangeY), nameof(MaxRangeXNeg), nameof(MaxRangeYNeg), nameof(MomentumEnabled),
            nameof(IsCalibrating), nameof(IsCalibratingBoundary)
        };

        private void OnPresentationSettingChanged(object sender, PropertyChangedEventArgs e)
        {
            // In particular, live-axis notifications must not allocate a
            // summary or cause repeated layout changes.
            if (string.IsNullOrEmpty(e.PropertyName) || ExpertSummaryProperties.Contains(e.PropertyName))
                OnPropertyChanged(nameof(HiddenAdvancedSummary));
        }

        public string HiddenAdvancedSummary
        {
            get
            {
                var active = new List<string>();
                if (SupportsOutputShape)
                {
                    if ((PermanentEdgesEnabled && (OuterWidthX > 0 || OuterWidthY > 0)) || TemporaryEdgesEnabled)
                        active.Add("outer edges");
                    if (DirectionalEnabled && SupportsDirectionalDeadzone) active.Add("directional deadzones");
                    if (InnerArmEnabled && SupportsInnerArmTuning) active.Add("custom inner arms");
                    if (IsHybridOutputShape && (HybridStrength != 100 || HybridSideAngle != 30 || HybridExpansionStart != 65))
                        active.Add("hybrid shape tuning");
                    if (DiagonalStabilityEnabled) active.Add("diagonal stability");
                    if (AdaptiveEnabled || SmoothingMs > 0 || CenterDeadzoneSmoothing > 0) active.Add("smoothing");
                    if (AntiSnapbackStrength > 0 || JitterAmount > 0) active.Add("stick cleanup");
                    if (GainX != 100 || GainY != 100 || InvertX || InvertY) active.Add("axis gain / inversion");
                }
                if (IsRadialCurve || ActiveResponsePresetIndex == StickResponsePresets.CustomIndex ||
                    (IsAxisCurve && !string.Equals(SensitivityCurveX, SensitivityCurveY, StringComparison.Ordinal)))
                    active.Add("advanced response curve");
                if (CenterOffsetX != 0 || CenterOffsetY != 0 || HasBoundaryCalibration ||
                    MaxRangeX != 100 || MaxRangeY != 100 || MaxRangeXNeg != 100 || MaxRangeYNeg != 100)
                    active.Add("calibration / range");
                if (AntiDeadZoneX != 0 || AntiDeadZoneY != 0 || Linear != 0 || MomentumEnabled)
                    active.Add("anti-deadzone / advanced tuning");
                string message = active.Count == 0 ? "No additional expert modifiers detected." :
                    "Expert settings configured (applied where supported): " + string.Join(", ", active) + ".";
                if (IsCalibrating || IsCalibratingBoundary)
                    message += " A calibration is in progress; open Expert to inspect or stop it.";
                return message;
            }
        }

        private static double SignedMonitorAxis(short value) => value < 0 ? value / 32768.0 : value / 32767.0;

        internal static string FormatMonitorAngle(double x, double y)
        {
            // Do not display unstable angles from sub-percent center noise.
            if (!double.IsFinite(x) || !double.IsFinite(y) || x * x + y * y < 0.000025) return "—";
            return (Math.Atan2(y, x) * 180 / Math.PI).ToString("F2", CultureInfo.CurrentCulture) + "°";
        }

        public string MonitorInputAngle => SupportsOutputShape
            ? FormatMonitorAngle(SignedMonitorAxis(HardwareRawX), SignedMonitorAxis(HardwareRawY))
            : FormatMonitorAngle((RawPosX - .5) * 2, (.5 - RawPosY) * 2);
        public string MonitorOutputAngle => FormatMonitorAngle(SignedMonitorAxis(RawX), SignedMonitorAxis(RawY));
    }
}
