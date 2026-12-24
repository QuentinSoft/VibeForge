using System;
using System.Diagnostics;
using System.Text.Json;
using PadForge.Common;
using PadForge.Common.Input;
using PadForge.Engine;

namespace PadForge.ViewModels
{
    internal readonly record struct StickDiagnosticAxes(short X, short Y);

    /// <summary>
    /// Read-only, local snapshot. Distinguishes the live commands from an
    /// independent replay of the current UI preview math. No device/profile
    /// identity, mappings, credentials or other application settings are
    /// included. Does not alter the engine or its filter history.
    /// </summary>
    internal static class StickMonitorDiagnostic
    {
        internal static string Capture(StickConfigItem item)
        {
            if (item == null || !item.SupportsOutputShape || item.MonitorSampleTimestamp == 0)
                throw new InvalidOperationException("No gamepad stick sample available.");

            short x = item.HardwareRawX, y = item.HardwareRawY;
            var raw = new StickDiagnosticAxes(x, y);
            var device = item.MonitorDeviceCommand;
            var combined = item.MonitorCombinedCommand;
            var displayed = new StickDiagnosticAxes(item.RawX, item.RawY);
            double ageMs = Stopwatch.GetElapsedTime(item.MonitorSampleTimestamp).TotalMilliseconds;

            // Replay the same stateless preview stages used by PadViewModel.
            // These are not observations inside the compiled runtime path.
            // Especially jitter, snapback, smoothing and slot combining
            // can make the live commands differ from this replay.
            InputManager.CalibrateStickInput(ref x, ref y,
                item.CenterOffsetX, item.CenterOffsetY, StickBoundary.GetOrBuild(item.BoundaryMap));
            var calibrated = new StickDiagnosticAxes(x, y);
            var lutX = item.IsRadialCurve ? null : CurveLut.GetOrBuild(item.SensitivityCurveX);
            var lutY = item.IsRadialCurve ? null : CurveLut.GetOrBuild(item.SensitivityCurveY);
            var radialLut = item.IsRadialCurve ? RadialResponseCurve.GetLut(item.RadialCurve) : null;
            InputManager.ApplyPreviewDeadzone(ref x, ref y,
                item.DeadZoneX, item.DeadZoneY, item.AntiDeadZoneX, item.AntiDeadZoneY,
                item.Linear, item.MaxRangeX, item.MaxRangeY, item.MaxRangeXNeg, item.MaxRangeYNeg,
                lutX, lutY, item.DeadZoneShape, radialLut, item.ActiveInnerArmCurve, item.CenterBlendWidth, item.ActiveDirectionalDeadzone);
            var afterDeadzone = new StickDiagnosticAxes(x, y);

            StickOutputTransform.ApplyAxisTuning(ref x, ref y, item.GainX, item.GainY, item.InvertX, item.InvertY);
            var afterGain = new StickDiagnosticAxes(x, y);
            bool edgeLocked = StickEdgeTuning.TryApplyOuterEdgeContact(ref x, ref y,
                calibrated.X, calibrated.Y, item.EffectiveOuterWidthX, item.EffectiveOuterWidthY,
                item.MaxRangeX, item.MaxRangeY, item.MaxRangeXNeg, item.MaxRangeYNeg,
                item.InvertX, item.InvertY);
            var afterEdges = new StickDiagnosticAxes(x, y);
            if (!edgeLocked)
                DiagonalStability.Apply(ref x, ref y, item.PreparedDiagonal);
            var afterDiagonal = new StickDiagnosticAxes(x, y);
            if (!edgeLocked)
                StickOutputTransform.Apply(ref x, ref y, item.OutputShape,
                    item.HybridStrength / 100.0, item.HybridSideAngle, item.HybridExpansionStart / 100.0);
            var afterGeometry = new StickDiagnosticAxes(x, y);
            StickEdgeTuning.ApplyMaxOutput(ref x, ref y, item.MaxOutput);

            return JsonSerializer.Serialize(new
            {
                DiagnosticVersion = 1,
                Units = "Signed 16-bit integers: left/down -32768, neutral 0, right/up 32767",
                StickIndex = item.Index,
                SampleAgeMs = Math.Round(Math.Max(0, ageMs), 3),
                DisplaySource = combined.HasValue ? "Combined slot command" :
                    device.HasValue ? "Selected device command" : "Stateless preview",
                Raw = raw,
                DisplayedOutput = displayed,
                SelectedDeviceCommand = device,
                CombinedSlotCommand = combined,
                Calibration = new
                {
                    item.CenterOffsetX, item.CenterOffsetY,
                    item.MaxRangeX, item.MaxRangeY, item.MaxRangeXNeg, item.MaxRangeYNeg,
                    item.BoundaryMap
                },
                Tuning = StickTuningPreset.Capture(item),
                EdgeMode = new
                {
                    item.TemporaryEdgesActive, item.EffectiveOuterWidthX, item.EffectiveOuterWidthY
                },
                StatelessPreview = new
                {
                    Note = "Replay with current UI settings, no temporal filters or combined slot command; not a trace of live runtime internals.",
                    AfterCalibration = calibrated,
                    AfterDeadzoneAndResponseCurve = afterDeadzone,
                    AfterGain = afterGain,
                    OuterEdgeContactLocked = edgeLocked,
                    AfterOuterEdges = afterEdges,
                    AfterDiagonalStability = afterDiagonal,
                    AfterOutputShape = afterGeometry,
                    AfterMaxOutput = new StickDiagnosticAxes(x, y)
                }
            }, new JsonSerializerOptions { WriteIndented = true });
        }
    }
}
