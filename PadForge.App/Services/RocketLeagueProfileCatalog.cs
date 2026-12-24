using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PadForge.Common;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.Resources.Strings;

namespace PadForge.Services
{
    // Local, original tuning recipes. No game bindings, macros, device
    // GUIDs, executable matching, or remote config downloads are supplied.
    internal static class RocketLeagueProfileCatalog
    {
        internal static IReadOnlyList<RocketLeagueProfileDefinition> All { get; } =
            Array.AsReadOnly(new[]
            {
                new RocketLeagueProfileDefinition("f8ce637e030540aa8db65462458dd087",
                    s => s.VibeForge_RocketLeagueBalanced, 3, 4, false),
                new RocketLeagueProfileDefinition("1ce9f1c54771418da123794d2929521b",
                    s => s.VibeForge_RocketLeagueHybrid, 5, 4, true),
                new RocketLeagueProfileDefinition("eaacbde2e4d54bff9a420e2be94e8c91",
                    s => s.VibeForge_RocketLeagueDriftResistant, 8, 8, false),
            });

        internal static RocketLeagueProfileDefinition Find(string id)
            => All.FirstOrDefault(p => p.Id == id);
    }

    internal sealed class RocketLeagueProfileDefinition
    {
        private readonly Func<Strings, string> _name;
        private readonly double _leftDeadzone;
        private readonly double _rightDeadzone;
        private readonly bool _hybrid;

        internal RocketLeagueProfileDefinition(string id, Func<Strings, string> name,
            double leftDeadzone, double rightDeadzone, bool hybrid)
        {
            Id = id;
            _name = name;
            _leftDeadzone = leftDeadzone;
            _rightDeadzone = rightDeadzone;
            _hybrid = hybrid;
        }

        internal string Id { get; }
        internal string Name => _name(Strings.Instance);

        // These are starting points, not measured pro settings. Keep the
        // camera stick radial and leave smoothing/temporary edges off.
        internal StickTuningPreset CreateStickPreset(bool left)
        {
            var preset = new StickTuningPreset
            {
                Version = StickTuningPreset.CurrentVersion,
                DeadZoneX = left ? _leftDeadzone : _rightDeadzone,
                DeadZoneY = left ? _leftDeadzone : _rightDeadzone,
                DeadZoneShape = (int)(left && _hybrid ? DeadZoneShape.Axial : DeadZoneShape.ScaledRadial),
                OutputShape = (int)(left && _hybrid ? StickOutputShape.VerticalHybrid : StickOutputShape.Default),
            };
            preset.Validate();
            return preset;
        }

        // SnapshotCurrentProfile deduplicates PadSettings by checksum. Clone
        // a single assignment's template rather than mutating shared data,
        // and update only that entry's checksum. Other devices/slots, trigger
        // settings, inversion, physical calibration, and mappings survive.
        internal bool TryApplyToSnapshot(ProfileData snapshot, int slot, Guid device)
        {
            if (snapshot == null || device == Guid.Empty || slot < 0
                || snapshot.SlotCreated == null || slot >= snapshot.SlotCreated.Length
                || !snapshot.SlotCreated[slot]
                || snapshot.SlotControllerTypes == null || slot >= snapshot.SlotControllerTypes.Length
                || (VirtualControllerType)snapshot.SlotControllerTypes[slot] is not
                    (VirtualControllerType.Xbox or VirtualControllerType.PlayStation))
                return false;

            var entry = snapshot.Entries?.FirstOrDefault(e =>
                e != null && e.MapTo == slot && e.InstanceGuid == device);
            if (entry == null || string.IsNullOrEmpty(entry.PadSettingChecksum)) return false;
            var original = snapshot.PadSettings?.FirstOrDefault(p =>
                p != null && p.PadSettingChecksum == entry.PadSettingChecksum);
            if (original == null) return false;

            var tuned = original.CloneDeep();
            WriteLeft(tuned, CreateStickPreset(left: true));
            WriteRight(tuned, CreateStickPreset(left: false));
            // Different left/right geometry must not be mirrored by the UI.
            tuned.LinkStickTuning = "0";
            tuned.UpdateChecksum();
            if (!snapshot.PadSettings.Any(p => p != null && p.PadSettingChecksum == tuned.PadSettingChecksum))
                snapshot.PadSettings = snapshot.PadSettings.Append(tuned).ToArray();
            entry.PadSettingChecksum = tuned.PadSettingChecksum;
            return true;
        }

        private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

        private static void WriteLeft(PadSetting ps, StickTuningPreset p)
        {
            ps.LeftThumbOutputShape = Number(p.OutputShape);
            ps.LeftThumbHybridStrength = Number(p.HybridStrength);
            ps.LeftThumbAxisGainX = Number(p.GainX);
            ps.LeftThumbAxisGainY = Number(p.GainY);
            ps.LeftThumbHybridSideAngle = Number(p.HybridSideAngle);
            ps.LeftThumbHybridExpansionStart = Number(p.HybridExpansionStart);
            ps.LeftThumbPermanentEdgesEnabled = p.PermanentEdgesEnabled ? "1" : "0";
            ps.LeftThumbOuterWidthX = Number(p.OuterWidthX);
            ps.LeftThumbOuterWidthY = Number(p.OuterWidthY);
            ps.LeftThumbMaxOutput = Number(p.MaxOutput);
            ps.LeftThumbTemporaryEdgeButton = Number(p.TemporaryEdgeButton);
            ps.LeftThumbTemporaryWidthX = Number(p.TemporaryWidthX);
            ps.LeftThumbTemporaryWidthY = Number(p.TemporaryWidthY);
            ps.LeftThumbTemporaryDurationMs = Number(p.TemporaryDurationMs);
            ps.LeftThumbSmoothingMs = Number(p.SmoothingMs);
            ps.LeftThumbCenterDeadzoneSmoothing = Number(p.CenterDeadzoneSmoothing);
            ps.LeftThumbAntiSnapbackStrength = Number(p.AntiSnapbackStrength);
            ps.LeftThumbAntiSnapbackWindowMs = Number(p.AntiSnapbackWindowMs);
            ps.LeftThumbJitterAmount = Number(p.JitterAmount);
            ps.LeftThumbJitterAxis = Number(p.JitterAxis);
            ps.LeftThumbCurveMode = Number(p.CurveMode);
            ps.LeftThumbDeadZoneShape = Number(p.DeadZoneShape);
            ps.LeftThumbInnerArmCurve = p.InnerArmCurve;
            ps.LeftThumbDirectionalDeadzone = p.DirectionalDeadzone;
            ps.LeftThumbAdaptiveSmoothing = p.AdaptiveSmoothing;
            ps.LeftThumbDiagonalStability = p.DiagonalStability;
            ps.LeftThumbDeadZoneX = Number(p.DeadZoneX);
            ps.LeftThumbDeadZoneY = Number(p.DeadZoneY);
            ps.LeftThumbAntiDeadZoneX = Number(p.AntiDeadZoneX);
            ps.LeftThumbAntiDeadZoneY = Number(p.AntiDeadZoneY);
            ps.LeftThumbLinear = Number(p.Linear);
            ps.LeftThumbRadialCurve = p.RadialCurve;
            ps.LeftThumbSensitivityCurveX = p.SensitivityCurveX;
            ps.LeftThumbSensitivityCurveY = p.SensitivityCurveY;
            ps.LeftThumbTemporaryEdgesEnabled = p.TemporaryEdgesEnabled ? "1" : "0";
            ps.LeftThumbAntiDeadZone = "0";
        }

        private static void WriteRight(PadSetting ps, StickTuningPreset p)
        {
            ps.RightThumbOutputShape = Number(p.OutputShape);
            ps.RightThumbHybridStrength = Number(p.HybridStrength);
            ps.RightThumbAxisGainX = Number(p.GainX);
            ps.RightThumbAxisGainY = Number(p.GainY);
            ps.RightThumbHybridSideAngle = Number(p.HybridSideAngle);
            ps.RightThumbHybridExpansionStart = Number(p.HybridExpansionStart);
            ps.RightThumbPermanentEdgesEnabled = p.PermanentEdgesEnabled ? "1" : "0";
            ps.RightThumbOuterWidthX = Number(p.OuterWidthX);
            ps.RightThumbOuterWidthY = Number(p.OuterWidthY);
            ps.RightThumbMaxOutput = Number(p.MaxOutput);
            ps.RightThumbTemporaryEdgeButton = Number(p.TemporaryEdgeButton);
            ps.RightThumbTemporaryWidthX = Number(p.TemporaryWidthX);
            ps.RightThumbTemporaryWidthY = Number(p.TemporaryWidthY);
            ps.RightThumbTemporaryDurationMs = Number(p.TemporaryDurationMs);
            ps.RightThumbSmoothingMs = Number(p.SmoothingMs);
            ps.RightThumbCenterDeadzoneSmoothing = Number(p.CenterDeadzoneSmoothing);
            ps.RightThumbAntiSnapbackStrength = Number(p.AntiSnapbackStrength);
            ps.RightThumbAntiSnapbackWindowMs = Number(p.AntiSnapbackWindowMs);
            ps.RightThumbJitterAmount = Number(p.JitterAmount);
            ps.RightThumbJitterAxis = Number(p.JitterAxis);
            ps.RightThumbCurveMode = Number(p.CurveMode);
            ps.RightThumbDeadZoneShape = Number(p.DeadZoneShape);
            ps.RightThumbInnerArmCurve = p.InnerArmCurve;
            ps.RightThumbDirectionalDeadzone = p.DirectionalDeadzone;
            ps.RightThumbAdaptiveSmoothing = p.AdaptiveSmoothing;
            ps.RightThumbDiagonalStability = p.DiagonalStability;
            ps.RightThumbDeadZoneX = Number(p.DeadZoneX);
            ps.RightThumbDeadZoneY = Number(p.DeadZoneY);
            ps.RightThumbAntiDeadZoneX = Number(p.AntiDeadZoneX);
            ps.RightThumbAntiDeadZoneY = Number(p.AntiDeadZoneY);
            ps.RightThumbLinear = Number(p.Linear);
            ps.RightThumbRadialCurve = p.RadialCurve;
            ps.RightThumbSensitivityCurveX = p.SensitivityCurveX;
            ps.RightThumbSensitivityCurveY = p.SensitivityCurveY;
            ps.RightThumbTemporaryEdgesEnabled = p.TemporaryEdgesEnabled ? "1" : "0";
            ps.RightThumbAntiDeadZone = "0";
        }
    }
}
