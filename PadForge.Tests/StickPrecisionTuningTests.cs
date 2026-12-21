using System;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using Xunit;

namespace PadForge.Tests
{
    public class StickPrecisionTuningTests
    {
        [Fact]
        public void DefaultAxisTuningIsExact()
        {
            short x = short.MinValue, y = short.MaxValue;
            StickOutputTransform.ApplyAxisTuning(ref x, ref y, 100, 100);
            Assert.Equal(short.MinValue, x);
            Assert.Equal(short.MaxValue, y);
        }

        [Fact]
        public void GainAndInversionAreIndependentAndSaturate()
        {
            short x = 20000, y = -12000;
            StickOutputTransform.ApplyAxisTuning(ref x, ref y, 200, 50, false, true);
            Assert.Equal(short.MaxValue, x);
            Assert.Equal((short)6000, y);
        }

        [Fact]
        public void InvertedNegativeEndpointDoesNotOverflow()
        {
            short x = short.MinValue, y = 0;
            StickOutputTransform.ApplyAxisTuning(ref x, ref y, 100, 100, true, false);
            Assert.Equal(short.MaxValue, x);
            Assert.Equal((short)0, y);
        }

        [Fact]
        public void HybridSideTransitionChangesTheBoundary()
        {
            double theta = 37 * Math.PI / 180;
            double ax = Math.Cos(theta), ay = Math.Sin(theta);
            double bx = ax, by = ay;
            StickOutputTransform.ApplyNormalized(ref ax, ref ay, StickOutputShape.VerticalHybrid, 1, 10, .65);
            StickOutputTransform.ApplyNormalized(ref bx, ref by, StickOutputShape.VerticalHybrid, 1, 40, .65);
            Assert.True(ax > bx);
            Assert.True(ay > by);
            Assert.Equal(ay / ax, by / bx, 10);
        }

        [Fact]
        public void ExpansionStartControlsPartialTravel()
        {
            double ax = 0.6, ay = 0.6;
            double bx = ax, by = ay;
            StickOutputTransform.ApplyNormalized(ref ax, ref ay, StickOutputShape.VerticalHybrid, 1, 30, .2);
            StickOutputTransform.ApplyNormalized(ref bx, ref by, StickOutputShape.VerticalHybrid, 1, 30, .9);
            Assert.True(ax > bx);
            Assert.Equal(.6, bx);
            Assert.Equal(.6, by);
        }

        [Fact]
        public void NewSettingsReachTheGamepadPipeline()
        {
            var baseline = new Gamepad { ThumbLX = 10000, ThumbLY = 10000, ThumbRX = 10000, ThumbRY = 10000 };
            var tuned = baseline;
            InputManager.ApplyPadSettingTuningForTest(ref baseline, new PadSetting());
            InputManager.ApplyPadSettingTuningForTest(ref tuned, new PadSetting
            {
                LeftThumbAxisGainX = "150", LeftThumbOutputInvertY = "1"
            });
            Assert.InRange((int)tuned.ThumbLX, (int)Math.Round(baseline.ThumbLX * 1.5) - 1,
                (int)Math.Round(baseline.ThumbLX * 1.5) + 1);
            Assert.Equal((short)-baseline.ThumbLY, tuned.ThumbLY);
            Assert.Equal(baseline.ThumbRX, tuned.ThumbRX);
            Assert.Equal(baseline.ThumbRY, tuned.ThumbRY);
        }

        [Fact]
        public void NondefaultTuningSurvivesCloningAndHashesDifferently()
        {
            var ps = new PadSetting
            {
                RightThumbAxisGainY = "137", LeftThumbOutputInvertX = "1",
                LeftThumbHybridSideAngle = "25", RightThumbHybridExpansionStart = "82",
                LinkStickTuning = "1"
            };
            var copy = ps.CloneDeep();
            Assert.Equal("137", copy.RightThumbAxisGainY);
            Assert.Equal("1", copy.LeftThumbOutputInvertX);
            Assert.Equal("25", copy.LeftThumbHybridSideAngle);
            Assert.Equal("82", copy.RightThumbHybridExpansionStart);
            Assert.Equal("1", copy.LinkStickTuning);
            Assert.NotEqual(new PadSetting().ComputeChecksum(), ps.ComputeChecksum());
            Assert.Equal(ps.ComputeChecksum(), copy.ComputeChecksum());
        }
    }
}
