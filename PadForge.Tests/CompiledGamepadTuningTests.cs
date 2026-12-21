using System;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using Xunit;

namespace PadForge.Tests
{
    public class CompiledGamepadTuningTests
    {
        private static object Cache(PadSetting ps)
            => InputManager.CompiledGamepadTuningIdentityForTest(ps);

        private static Gamepad Apply(PadSetting ps, Gamepad sample)
        {
            InputManager.ApplyPadSettingTuningForTest(ref sample, ps);
            return sample;
        }

        [Fact]
        public void UnchangedConfigurationRetainsCompiledInstance()
        {
            var ps = new PadSetting();
            object first = Cache(ps);
            for (int i = 0; i < 100; i++)
                Assert.Same(first, Cache(ps));

            ps.LeftThumbAxisGainX = new string(new[] { '1', '0', '0' });
            ps.ButtonA = "Button 1";
            ps.PadSettingChecksum = "changed";
            Assert.Same(first, Cache(ps));
            Assert.NotSame(first, Cache(ps.CloneDeep()));
        }

        [Fact]
        public void EveryCompiledPropertyInvalidatesOnInPlaceEdit()
        {
            var ps = new PadSetting();
            string[] sticks =
            {
                "CenterOffsetX", "CenterOffsetY", "BoundaryMap",
                "DeadZoneX", "DeadZoneY", "AntiDeadZoneX", "AntiDeadZoneY", "Linear",
                "MaxRangeX", "MaxRangeY", "MaxRangeXNeg", "MaxRangeYNeg",
                "SensitivityCurveX", "SensitivityCurveY", "DeadZoneShape",
                "CurveMode", "RadialCurve", "OutputShape", "HybridStrength",
                "AxisGainX", "AxisGainY", "OutputInvertX", "OutputInvertY",
                "HybridSideAngle", "HybridExpansionStart", "OuterWidthX", "OuterWidthY", "MaxOutput", "TemporaryEdgesEnabled", "TemporaryEdgeButton",
                "TemporaryWidthX", "TemporaryWidthY", "TemporaryDurationMs", "SmoothingMs",
                "AntiSnapbackStrength", "AntiSnapbackWindowMs", "JitterAmount", "JitterAxis"
            };
            string[] triggers = { "DeadZone", "AntiDeadZone", "MaxRange", "SensitivityCurve" };
            foreach (string side in new[] { "Left", "Right" })
            {
                foreach (string suffix in sticks)
                    Check(side + "Thumb" + suffix);
                foreach (string suffix in triggers)
                    Check(side + "Trigger" + suffix);
            }

            void Check(string name)
            {
                var property = typeof(PadSetting).GetProperty(name);
                Assert.NotNull(property);
                string original = (string)property.GetValue(ps);
                string changed = original == "1" ? "0" : "1";
                object before = Cache(ps);
                long revision = ps.GetGamepadTuningRevision();
                property.SetValue(ps, changed);
                Assert.True(ps.GetGamepadTuningRevision() != revision, name);
                object edited = Cache(ps);
                Assert.NotSame(before, edited);
                property.SetValue(ps, changed);
                Assert.Same(edited, Cache(ps));
                property.SetValue(ps, original);
                Assert.NotSame(edited, Cache(ps));
            }
        }

        [Fact]
        public void EditedLiveProfileProducesSameOutputAsFreshProfile()
        {
            var ps = new PadSetting();
            var sample = new Gamepad
            {
                ThumbLX = 14000, ThumbLY = 17000, ThumbRX = -19000, ThumbRY = 11000,
                LeftTrigger = 30000, RightTrigger = 45000, Buttons = Gamepad.A
            };
            var original = Apply(ps, sample);
            ps.LeftThumbCurveMode = "1";
            ps.LeftThumbRadialCurve = "0,0;0.5,0.2;1,1";
            ps.LeftThumbDeadZoneX = "8";
            ps.LeftThumbOutputShape = "3";
            ps.LeftThumbHybridExpansionStart = "20";
            ps.LeftThumbAxisGainX = "140";
            ps.RightThumbOutputInvertY = "1";
            ps.RightThumbMaxRangeXNeg = "80";
            ps.LeftTriggerDeadZone = "25";
            ps.RightTriggerSensitivityCurve = "0,0;0.5,0.8;1,1";

            var edited = Apply(ps, sample);
            var fresh = Apply(ps.CloneDeep(), sample);
            Assert.Equal(fresh, edited);
            Assert.NotEqual(original.ThumbLX, edited.ThumbLX);
            Assert.NotEqual(original.ThumbRY, edited.ThumbRY);
            Assert.NotEqual(original.LeftTrigger, edited.LeftTrigger);
            Assert.Equal(sample.Buttons, edited.Buttons);

            for (int i = 0; i < 100; i++)
                Assert.Equal(edited, Apply(ps, sample));
        }

        [Fact]
        public void CleanupValueEditRefreshesCachedOptionsWithoutReplacingProfile()
        {
            var ps = new PadSetting { LeftThumbSmoothingMs = "20" };
            var left = new StickCleanupState();
            var right = new StickCleanupState();
            var gamepad = new Gamepad();
            InputManager.ApplyPadSettingCleanupForTest(ref gamepad, ps, ref left, ref right, 0, 1000);

            gamepad = new Gamepad { ThumbLX = 16000, ThumbRX = 16000 };
            var raw = gamepad;
            InputManager.ApplyPadSettingCleanupForTest(ref gamepad, ps, ref left, ref right, 10, 1000);
            Assert.True(gamepad.ThumbLX < gamepad.ThumbRX);

            ps.LeftThumbSmoothingMs = "0";
            gamepad = raw;
            InputManager.ApplyPadSettingCleanupForTest(ref gamepad, ps, ref left, ref right, 11, 1000);
            Assert.Equal(Apply(ps, raw), gamepad);
        }
    }
}
