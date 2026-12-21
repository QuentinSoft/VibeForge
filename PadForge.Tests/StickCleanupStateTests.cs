using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using Xunit;

namespace PadForge.Tests
{
    public class StickCleanupStateTests
    {
        [Fact]
        public void DisabledCleanupIsExact()
        {
            var state = new StickCleanupState();
            var options = new StickCleanupOptions(0, 0, 25, 0, 2);
            short x = short.MinValue, y = short.MaxValue;
            state.BeforeDeadzone(ref x, ref y, in options, 0, 1000);
            state.AfterGain(ref x, ref y, in options, 0, 1000);
            Assert.Equal(short.MinValue, x);
            Assert.Equal(short.MaxValue, y);
        }

        [Fact]
        public void SmallOppositeReboundAfterReleaseIsSuppressed()
        {
            var state = new StickCleanupState();
            var options = new StickCleanupOptions(0, 100, 25, 0, 2);
            short x = 28000, y = 0;
            state.BeforeDeadzone(ref x, ref y, in options, 0, 1000);
            x = 0;
            state.BeforeDeadzone(ref x, ref y, in options, 5, 1000);
            x = -4000; y = 800;
            state.BeforeDeadzone(ref x, ref y, in options, 8, 1000);
            Assert.Equal((short)0, x);
            Assert.Equal((short)800, y);
        }

        [Fact]
        public void LargeIntentionalReversalPassesImmediately()
        {
            var state = new StickCleanupState();
            var options = new StickCleanupOptions(0, 100, 25, 0, 2);
            short x = 28000, y = 0;
            state.BeforeDeadzone(ref x, ref y, in options, 0, 1000);
            x = 0;
            state.BeforeDeadzone(ref x, ref y, in options, 5, 1000);
            x = -25000;
            state.BeforeDeadzone(ref x, ref y, in options, 8, 1000);
            Assert.Equal((short)-25000, x);
        }

        [Fact]
        public void ReboundWindowExpiresAndGapResets()
        {
            var state = new StickCleanupState();
            var options = new StickCleanupOptions(0, 100, 25, 0, 2);
            short x = 28000, y = 0;
            state.BeforeDeadzone(ref x, ref y, in options, 0, 1000);
            x = 0;
            state.BeforeDeadzone(ref x, ref y, in options, 5, 1000);
            x = -4000;
            state.BeforeDeadzone(ref x, ref y, in options, 31, 1000);
            Assert.Equal((short)-4000, x);
            x = 28000;
            state.BeforeDeadzone(ref x, ref y, in options, 40, 1000);
            x = -3500;
            state.BeforeDeadzone(ref x, ref y, in options, 200, 1000);
            Assert.Equal((short)-3500, x);
        }

        [Fact]
        public void JitterHoldsOnlySelectedAxisAndLetsNeutralThrough()
        {
            var state = new StickCleanupState();
            var options = new StickCleanupOptions(0, 0, 25, 1, 0);
            short x = 5000, y = 5000;
            state.AfterGain(ref x, ref y, in options, 0, 1000);
            x = 5100; y = 5100;
            state.AfterGain(ref x, ref y, in options, 1, 1000);
            Assert.Equal((short)5000, x);
            Assert.Equal((short)5100, y);
            x = 0;
            state.AfterGain(ref x, ref y, in options, 2, 1000);
            Assert.Equal((short)0, x);
        }

        [Fact]
        public void CleanupStatesAreIndependent()
        {
            var a = new StickCleanupState();
            var b = new StickCleanupState();
            var options = new StickCleanupOptions(10, 0, 25, 0, 2);
            short x = 28000, y = 0;
            a.AfterGain(ref x, ref y, in options, 1, 1000);
            x = -28000;
            b.AfterGain(ref x, ref y, in options, 2, 1000);
            Assert.Equal((short)-28000, x);
        }

        [Fact]
        public void ActualMapperAppliesSmoothingOnlyToConfiguredStick()
        {
            var settings = new PadSetting { LeftThumbSmoothingMs = "10" };
            var left = new StickCleanupState();
            var right = new StickCleanupState();
            var gp = new Gamepad();
            InputManager.ApplyPadSettingCleanupForTest(ref gp, settings, ref left, ref right, 0, 1000);
            gp = new Gamepad { ThumbLX = 10000, ThumbRX = 10000 };
            var baseline = gp;
            InputManager.ApplyPadSettingTuningForTest(ref baseline, settings);
            InputManager.ApplyPadSettingCleanupForTest(ref gp, settings, ref left, ref right, 10, 1000);
            Assert.True(gp.ThumbLX > 0 && gp.ThumbLX < baseline.ThumbLX);
            Assert.Equal(baseline.ThumbRX, gp.ThumbRX);
        }

        [Fact]
        public void CleanupProfileValuesSurviveCopy()
        {
            var ps = new PadSetting
            {
                LeftThumbSmoothingMs = "5",
                LeftThumbAntiSnapbackStrength = "70",
                RightThumbAntiSnapbackWindowMs = "30",
                RightThumbJitterAmount = "0.5",
                RightThumbJitterAxis = "1"
            };
            var copy = ps.CloneDeep();
            Assert.Equal("5", copy.LeftThumbSmoothingMs);
            Assert.Equal("70", copy.LeftThumbAntiSnapbackStrength);
            Assert.Equal("30", copy.RightThumbAntiSnapbackWindowMs);
            Assert.Equal("0.5", copy.RightThumbJitterAmount);
            Assert.Equal("1", copy.RightThumbJitterAxis);
            Assert.NotEqual(new PadSetting().ComputeChecksum(), ps.ComputeChecksum());
            Assert.Equal(ps.ComputeChecksum(), copy.ComputeChecksum());
        }
    }
}
