using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using PadForge.Engine.Data;
using PadForge.ViewModels;

namespace PadForge.Common
{
    /// <summary>
    /// Portable, versioned tuning-only preset. Source calibration and controller
    /// identity remain with the physical device. Full application profiles
    /// continue to use PadForge's existing profile storage.
    /// </summary>
    public sealed class StickTuningPreset
    {
        public const int CurrentVersion = 1;
        public const long MaxFileBytes = 65536;
        public int Version { get; set; }
        public int DeadZoneShape { get; set; } = (int)PadForge.Engine.Data.DeadZoneShape.ScaledRadial;
        public string InnerArmCurve { get; set; } = "";
        public string AdaptiveSmoothing { get; set; } = "";
        public string DirectionalDeadzone { get; set; } = "";
        public string DiagonalStability { get; set; } = "";
        public int OutputShape { get; set; }
        public int CurveMode { get; set; }
        public int JitterAxis { get; set; } = 2;
        public bool InvertX { get; set; }
        public bool InvertY { get; set; }
        public string SensitivityCurveX { get; set; } = RadialResponseCurve.Linear;
        public string SensitivityCurveY { get; set; } = RadialResponseCurve.Linear;
        public string RadialCurve { get; set; } = RadialResponseCurve.Linear;
        public double DeadZoneX { get; set; } = 0;
        public double DeadZoneY { get; set; } = 0;
        public double AntiDeadZoneX { get; set; } = 0;
        public double AntiDeadZoneY { get; set; } = 0;
        public double Linear { get; set; } = 0;
        public double HybridStrength { get; set; } = 100;
        public double HybridSideAngle { get; set; } = 30;
        public double HybridExpansionStart { get; set; } = 65;
        public bool PermanentEdgesEnabled { get; set; } = true;
        public double OuterWidthX { get; set; } = 0;
        public double OuterWidthY { get; set; } = 0;
        public double MaxOutput { get; set; } = 100;
        public bool TemporaryEdgesEnabled { get; set; } = false;
        public int TemporaryEdgeButton { get; set; } = 0;
        public double TemporaryWidthX { get; set; } = 0;
        public double TemporaryWidthY { get; set; } = 0;
        public int TemporaryDurationMs { get; set; } = 150;
        public double GainX { get; set; } = 100;
        public double GainY { get; set; } = 100;
        public double SmoothingMs { get; set; } = 0;
        public double CenterDeadzoneSmoothing { get; set; } = 0;
        public double AntiSnapbackStrength { get; set; } = 0;
        public double AntiSnapbackWindowMs { get; set; } = 25;
        public double JitterAmount { get; set; } = 0;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            MaxDepth = 8,
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
        };

        public static StickTuningPreset Capture(StickConfigItem item)
        {
            ArgumentNullException.ThrowIfNull(item);
            return new StickTuningPreset
            {
                Version = CurrentVersion,
                DeadZoneShape = (int)item.DeadZoneShape,
                InnerArmCurve = item.InnerArmCurve,
                AdaptiveSmoothing = item.AdaptiveSmoothing,
                DirectionalDeadzone = item.DirectionalDeadzone,
                DiagonalStability = item.DiagonalStability,
                OutputShape = (int)item.OutputShape,
                CurveMode = item.CurveMode,
                JitterAxis = item.JitterAxis,
                InvertX = item.InvertX,
                InvertY = item.InvertY,
                SensitivityCurveX = CurveLut.Normalize(item.SensitivityCurveX),
                SensitivityCurveY = CurveLut.Normalize(item.SensitivityCurveY),
                RadialCurve = CurveLut.Normalize(item.RadialCurve),
                DeadZoneX = item.DeadZoneX,
                DeadZoneY = item.DeadZoneY,
                AntiDeadZoneX = item.AntiDeadZoneX,
                AntiDeadZoneY = item.AntiDeadZoneY,
                Linear = item.Linear,
                HybridStrength = item.HybridStrength,
                HybridSideAngle = item.HybridSideAngle,
                HybridExpansionStart = item.HybridExpansionStart,
                PermanentEdgesEnabled = item.PermanentEdgesEnabled,
                OuterWidthX = item.OuterWidthX,
                OuterWidthY = item.OuterWidthY,
                MaxOutput = item.MaxOutput,
                TemporaryEdgesEnabled = item.TemporaryEdgesEnabled,
                TemporaryEdgeButton = item.TemporaryEdgeButton,
                TemporaryWidthX = item.TemporaryWidthX,
                TemporaryWidthY = item.TemporaryWidthY,
                TemporaryDurationMs = item.TemporaryDurationMs,
                GainX = item.GainX,
                GainY = item.GainY,
                SmoothingMs = item.SmoothingMs,
                CenterDeadzoneSmoothing = item.CenterDeadzoneSmoothing,
                AntiSnapbackStrength = item.AntiSnapbackStrength,
                AntiSnapbackWindowMs = item.AntiSnapbackWindowMs,
                JitterAmount = item.JitterAmount,
            };
        }

        public void Validate()
        {
            if (Version != CurrentVersion
                || !Enum.IsDefined(typeof(PadForge.Engine.Data.DeadZoneShape), DeadZoneShape)
                || !Enum.IsDefined(typeof(StickOutputShape), OutputShape)
                || CurveMode is < 0 or > 1 || JitterAxis is < 0 or > 2)
                throw new InvalidDataException("Invalid stick preset version or mode.");
            RequireRange(DeadZoneX, 0, 100, nameof(DeadZoneX));
            RequireRange(DeadZoneY, 0, 100, nameof(DeadZoneY));
            RequireRange(AntiDeadZoneX, 0, 100, nameof(AntiDeadZoneX));
            RequireRange(AntiDeadZoneY, 0, 100, nameof(AntiDeadZoneY));
            RequireRange(Linear, 0, 100, nameof(Linear));
            RequireRange(HybridStrength, 0, 100, nameof(HybridStrength));
            RequireRange(HybridSideAngle, 0, 44, nameof(HybridSideAngle));
            RequireRange(HybridExpansionStart, 0, 95, nameof(HybridExpansionStart));
            RequireRange(OuterWidthX, 0, 100, nameof(OuterWidthX));
            RequireRange(OuterWidthY, 0, 100, nameof(OuterWidthY));
            RequireRange(MaxOutput, 0, 100, nameof(MaxOutput));
            RequireRange(TemporaryEdgeButton, 0, 15, nameof(TemporaryEdgeButton));
            RequireRange(TemporaryWidthX, 0, 100, nameof(TemporaryWidthX));
            RequireRange(TemporaryWidthY, 0, 100, nameof(TemporaryWidthY));
            RequireRange(TemporaryDurationMs, 10, 1000, nameof(TemporaryDurationMs));
            RequireRange(GainX, 0, 200, nameof(GainX));
            RequireRange(GainY, 0, 200, nameof(GainY));
            RequireRange(SmoothingMs, 0, 50, nameof(SmoothingMs));
            RequireRange(CenterDeadzoneSmoothing, 0, 100, nameof(CenterDeadzoneSmoothing));
            RequireRange(AntiSnapbackStrength, 0, 100, nameof(AntiSnapbackStrength));
            RequireRange(AntiSnapbackWindowMs, 5, 50, nameof(AntiSnapbackWindowMs));
            RequireRange(JitterAmount, 0, 5, nameof(JitterAmount));
            if (!PadForge.Engine.DirectionalDeadzoneOptions.TryParse(DirectionalDeadzone, out _))
                throw new System.IO.InvalidDataException("Invalid DirectionalDeadzone settings.");
            if (!PadForge.Engine.AdaptiveSmoothingOptions.TryParse(AdaptiveSmoothing, out _))
                throw new System.IO.InvalidDataException("Invalid AdaptiveSmoothing settings.");
            if (!PadForge.Engine.InnerArmCurve.TryParse(InnerArmCurve, out _))
                throw new InvalidDataException("Invalid inner deadzone arm curve.");
            if (!PadForge.Engine.DiagonalStabilityOptions.TryParse(DiagonalStability, out _))
                throw new InvalidDataException("Invalid diagonal stability settings.");
            ValidateCurve(SensitivityCurveX);
            ValidateCurve(SensitivityCurveY);
            ValidateCurve(RadialCurve);
        }

        // Check before applying anything; reject malformed/non-finite values
        // rather than silently accepting a broken preset.
        private static void RequireRange(double value, double min, double max, string field)
        {
            if (!double.IsFinite(value) || value < min || value > max)
                throw new InvalidDataException("Invalid preset value: " + field);
        }

        private static void ValidateCurve(string curve)
        {
            if (string.IsNullOrEmpty(curve) || curve.Length > 8192)
                throw new InvalidDataException("Invalid response curve.");

            // Files written by Capture use the editor's canonical point format.
            var pairs = curve.Split(';');
            if (pairs.Length is < 2 or > 128)
                throw new InvalidDataException("Invalid number of response curve points.");
            double lastX = -1;
            for (int i = 0; i < pairs.Length; i++)
            {
                var parts = pairs[i].Split(',');
                if (parts.Length != 2
                    || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                    || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
                    || !double.IsFinite(x) || !double.IsFinite(y)
                    || x < 0 || x > 1 || y < 0 || y > 1 || x <= lastX
                    || (i == 0 && x > 0.001) || (i == pairs.Length - 1 && x < 0.999))
                    throw new InvalidDataException("Invalid response curve point.");
                lastX = x;
            }
        }

        public void Apply(StickConfigItem item)
        {
            ArgumentNullException.ThrowIfNull(item);
            Validate();
            item.DeadZoneShape = (PadForge.Engine.Data.DeadZoneShape)DeadZoneShape;
            item.InnerArmCurve = InnerArmCurve;
            item.AdaptiveSmoothing = AdaptiveSmoothing;
            item.DirectionalDeadzone = DirectionalDeadzone;
            item.DiagonalStability = DiagonalStability;
            item.OutputShape = (StickOutputShape)OutputShape;
            item.CurveMode = CurveMode;
            item.JitterAxis = JitterAxis;
            item.InvertX = InvertX;
            item.InvertY = InvertY;
            item.SensitivityCurveX = SensitivityCurveX;
            item.SensitivityCurveY = SensitivityCurveY;
            item.RadialCurve = RadialCurve;
            item.DeadZoneX = DeadZoneX;
            item.DeadZoneY = DeadZoneY;
            item.AntiDeadZoneX = AntiDeadZoneX;
            item.AntiDeadZoneY = AntiDeadZoneY;
            item.Linear = Linear;
            item.HybridStrength = HybridStrength;
            item.HybridSideAngle = HybridSideAngle;
            item.HybridExpansionStart = HybridExpansionStart;
            item.PermanentEdgesEnabled = PermanentEdgesEnabled;
            item.OuterWidthX = OuterWidthX;
            item.OuterWidthY = OuterWidthY;
            item.MaxOutput = MaxOutput;
            item.TemporaryEdgesEnabled = TemporaryEdgesEnabled;
            item.TemporaryEdgeButton = TemporaryEdgeButton;
            item.TemporaryWidthX = TemporaryWidthX;
            item.TemporaryWidthY = TemporaryWidthY;
            item.TemporaryDurationMs = TemporaryDurationMs;
            item.GainX = GainX;
            item.GainY = GainY;
            item.SmoothingMs = SmoothingMs;
            item.CenterDeadzoneSmoothing = CenterDeadzoneSmoothing;
            item.AntiSnapbackStrength = AntiSnapbackStrength;
            item.AntiSnapbackWindowMs = AntiSnapbackWindowMs;
            item.JitterAmount = JitterAmount;
        }

        public static StickTuningPreset Load(string file)
        {
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length <= 0 || input.Length > MaxFileBytes)
                throw new InvalidDataException("Invalid stick preset file size.");
            var preset = JsonSerializer.Deserialize<StickTuningPreset>(input, JsonOptions)
                ?? throw new InvalidDataException("Empty stick preset.");
            preset.Validate();
            return preset;
        }

        public void Save(string file)
        {
            Validate();
            // The chosen file is a tuning-only JSON document; no implicit
            // changes to the active controller configuration are performed.
            string json = JsonSerializer.Serialize(this, JsonOptions);
            if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxFileBytes)
                throw new InvalidDataException("Stick preset exceeds the size limit.");
            File.WriteAllText(file, json);
        }
    }
}
