using System;
using System.IO;
using PadForge.Common;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using Xunit;

namespace PadForge.Tests
{
    public class RadialResponseCurveTests
    {
        [Fact]
        public void NonlinearRadialCurvePreservesVectorDirection()
        {
            double x = 0.3, y = 0.4;
            double before = y / x;
            RadialResponseCurve.Apply(ref x, ref y,
                RadialResponseCurve.GetLut(RadialResponseCurve.Presets[1]));
            Assert.Equal(before, y / x, 10);
            Assert.True(x < 0.3 && y < 0.4);
        }

        [Fact]
        public void LinearPreservesTheSquareDomainExactly()
        {
            double x = 0.85, y = 0.85;
            RadialResponseCurve.Apply(ref x, ref y, RadialResponseCurve.GetLut(RadialResponseCurve.Linear));
            Assert.Equal(0.85, x);
            Assert.Equal(0.85, y);
        }

        [Fact]
        public void CustomCurveCannotGenerateOutputAtRest()
        {
            double x = 0, y = 0;
            RadialResponseCurve.Apply(ref x, ref y, RadialResponseCurve.GetLut("0,0.2;1,1"));
            Assert.Equal(0.0, x);
            Assert.Equal(0.0, y);
        }

        [Theory]
        [InlineData(DeadZoneShape.ScaledRadial)]
        [InlineData(DeadZoneShape.Axial)]
        public void MapperUsesRadialResponseNotInactiveAxisCurves(DeadZoneShape shape)
        {
            var a = new Gamepad { ThumbLX = 10000, ThumbLY = 16000, ThumbRX = 10000 };
            var b = a;
            var ps = new PadSetting
            {
                LeftThumbCurveMode = "1",
                LeftThumbRadialCurve = RadialResponseCurve.Presets[1],
                LeftThumbDeadZoneShape = ((int)shape).ToString()
            };
            InputManager.ApplyPadSettingTuningForTest(ref a, ps);
            ps.LeftThumbSensitivityCurveX = "0,0;0.2,0.9;1,1";
            ps.LeftThumbSensitivityCurveY = "0,0;0.8,0.1;1,1";
            InputManager.ApplyPadSettingTuningForTest(ref b, ps);
            Assert.Equal(a.ThumbLX, b.ThumbLX);
            Assert.Equal(a.ThumbLY, b.ThumbLY);
            Assert.True(a.ThumbLX > 0 && a.ThumbLX < 10000);
            Assert.True(a.ThumbLY > 0 && a.ThumbLY < 16000);
        }

        [Fact]
        public void CurveModeAndInactiveCurveSurviveProfileCopy()
        {
            var ps = new PadSetting
            {
                LeftThumbCurveMode = "1",
                LeftThumbRadialCurve = RadialResponseCurve.Presets[1],
                RightThumbRadialCurve = RadialResponseCurve.Presets[5]
            };
            var copy = ps.CloneDeep();
            Assert.Equal("1", copy.LeftThumbCurveMode);
            Assert.Equal(ps.LeftThumbRadialCurve, copy.LeftThumbRadialCurve);
            Assert.Equal(ps.RightThumbRadialCurve, copy.RightThumbRadialCurve);
            Assert.NotEqual(new PadSetting().ComputeChecksum(), ps.ComputeChecksum());
            Assert.Equal(ps.ComputeChecksum(), copy.ComputeChecksum());
        }

        [Fact]
        public void PortablePresetRoundTripsWithoutCalibrationFields()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".vibe-stick.json");
            try
            {
                var preset = new StickTuningPreset
                {
                    Version = StickTuningPreset.CurrentVersion, CurveMode = 1,
                    RadialCurve = RadialResponseCurve.Presets[2], HybridStrength = 73,
                    SmoothingMs = 3, GainX = 125
                };
                preset.Save(path);
                var loaded = StickTuningPreset.Load(path);
                Assert.Equal(1, loaded.CurveMode);
                Assert.Equal(preset.RadialCurve, loaded.RadialCurve);
                Assert.Equal(73.0, loaded.HybridStrength);
                Assert.Equal(3.0, loaded.SmoothingMs);
                Assert.Equal(125.0, loaded.GainX);
                string json = File.ReadAllText(path);
                Assert.DoesNotContain("BoundaryMap", json);
                Assert.DoesNotContain("CenterOffset", json);
                Assert.DoesNotContain("DeviceGuid", json);
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void InvalidPresetIsRejectedBeforeApplication()
        {
            var p = new StickTuningPreset { Version = 1, GainX = double.NaN };
            Assert.Throws<InvalidDataException>(() => p.Validate());
            p.GainX = 100;
            p.RadialCurve = "0,0;0.5,0.5;0.4,0.6;1,1";
            Assert.Throws<InvalidDataException>(() => p.Validate());
        }
    }
}
