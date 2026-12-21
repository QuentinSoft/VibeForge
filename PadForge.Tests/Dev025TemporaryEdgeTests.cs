using System;
using System.IO;
using System.Xml.Serialization;
using PadForge.Common;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.ViewModels;
using Xunit;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public class Dev025TemporaryEdgeTests
    {
        private const long Frequency = 1000;
        private static TemporaryEdgeOptions Options(int button = 0, int duration = 150)
            => new(true, button, 40, 30, duration);

        [Fact]
        public void RisingEdgeActivatesAndExpiresExactlyOnceWhileHeld()
        {
            var state = new TemporaryEdgeState();
            var options = Options();
            var gp = new Gamepad();
            Assert.False(state.Update(in options, in gp, 0, Frequency));
            gp.Buttons = Gamepad.A;
            Assert.True(state.Update(in options, in gp, 10, Frequency));
            Assert.True(state.Update(in options, in gp, 159, Frequency));
            Assert.False(state.Update(in options, in gp, 160, Frequency));
            Assert.False(state.Update(in options, in gp, 500, Frequency));
            gp.Buttons = 0;
            Assert.False(state.Update(in options, in gp, 510, Frequency));
            gp.Buttons = Gamepad.A;
            Assert.True(state.Update(in options, in gp, 511, Frequency));
        }

        [Fact]
        public void ReleaseDoesNotCancelAndAnotherPressRestartsWindow()
        {
            var state = new TemporaryEdgeState();
            var options = Options();
            var gp = new Gamepad();
            state.Update(in options, in gp, 0, Frequency);
            gp.Buttons = Gamepad.A;
            Assert.True(state.Update(in options, in gp, 5, Frequency));
            gp.Buttons = 0;
            Assert.True(state.Update(in options, in gp, 40, Frequency));
            gp.Buttons = Gamepad.B;
            Assert.True(state.Update(in options, in gp, 80, Frequency));
            gp.Buttons = Gamepad.A;
            Assert.True(state.Update(in options, in gp, 90, Frequency));
            Assert.True(state.Update(in options, in gp, 239, Frequency));
            Assert.False(state.Update(in options, in gp, 240, Frequency));
        }

        [Fact]
        public void AnalogTriggerUsesPressAndReleaseHysteresis()
        {
            var state = new TemporaryEdgeState();
            var options = Options((int)TemporaryEdgeButton.LeftTrigger);
            var gp = new Gamepad();
            state.Update(in options, in gp, 0, Frequency);
            gp.LeftTrigger = 32767;
            Assert.False(state.Update(in options, in gp, 1, Frequency));
            gp.LeftTrigger = 32768;
            Assert.True(state.Update(in options, in gp, 2, Frequency));
            gp.LeftTrigger = 30000;
            Assert.False(state.Update(in options, in gp, 152, Frequency));
            gp.LeftTrigger = 32768;
            Assert.False(state.Update(in options, in gp, 160, Frequency));
            gp.LeftTrigger = 26213;
            Assert.False(state.Update(in options, in gp, 161, Frequency));
            gp.LeftTrigger = 32768;
            Assert.True(state.Update(in options, in gp, 162, Frequency));
        }

        [Fact]
        public void ProfileChangeDisableAndClockResetNeverActivatePreHeldButton()
        {
            var state = new TemporaryEdgeState();
            var options = Options();
            var gp = new Gamepad { Buttons = Gamepad.A };
            Assert.False(state.Update(in options, in gp, 10, Frequency));
            gp.Buttons = 0;
            state.Update(in options, in gp, 11, Frequency);
            gp.Buttons = Gamepad.A;
            Assert.True(state.Update(in options, in gp, 12, Frequency));
            var changed = Options(duration: 200);
            Assert.False(state.Update(in changed, in gp, 13, Frequency));
            gp.Buttons = 0;
            state.Update(in changed, in gp, 14, Frequency);
            gp.Buttons = Gamepad.A;
            Assert.True(state.Update(in changed, in gp, 15, Frequency));
            Assert.False(state.Update(in changed, in gp, 1, Frequency));
            var disabled = new TemporaryEdgeOptions(false, 0, 40, 30, 200);
            Assert.False(state.Update(in disabled, in gp, 2, Frequency));
            Assert.False(state.Update(in changed, in gp, 3, Frequency));
        }

        [Theory]
        [InlineData(125)]
        [InlineData(1000)]
        [InlineData(8000)]
        [InlineData(10000000)]
        public void DurationDependsOnElapsedTimeNotSampleCount(long frequency)
        {
            var state = new TemporaryEdgeState();
            var options = Options(duration: 160);
            var gp = new Gamepad();
            state.Update(in options, in gp, 0, frequency);
            gp.Buttons = Gamepad.A;
            Assert.True(state.Update(in options, in gp, 1, frequency));
            long end = 1 + frequency * 160 / 1000;
            Assert.True(state.Update(in options, in gp, end - 1, frequency));
            Assert.False(state.Update(in options, in gp, end, frequency));
        }

        [Fact]
        public void RuntimeReplacesWidthsForOneStickAndRestoresWithoutChangingButtons()
        {
            var ps = new PadSetting
            {
                LeftThumbOuterWidthX = "0", LeftThumbOuterWidthY = "0",
                LeftThumbTemporaryEdgesEnabled = "1",
                LeftThumbTemporaryEdgeButton = "0",
                LeftThumbTemporaryWidthX = "40", LeftThumbTemporaryWidthY = "30",
                LeftThumbTemporaryDurationMs = "150"
            };
            var session = new InputManager.StickTuningTestSession(ps);
            var raw = new Gamepad { ThumbLX = 32750, ThumbLY = 3000, ThumbRX = 32750, ThumbRY = 3000 };
            var gp = raw;
            session.Apply(ref gp, 0, Frequency);
            Assert.Equal(raw, gp);
            gp = raw;
            gp.Buttons = Gamepad.A;
            session.Apply(ref gp, 10, Frequency);
            Assert.Equal(1, session.TemporaryEdgeMask);
            Assert.Equal(Gamepad.A, gp.Buttons);
            Assert.Equal((short)0, gp.ThumbLY);
            Assert.Equal(raw.ThumbRX, gp.ThumbRX);
            Assert.Equal(raw.ThumbRY, gp.ThumbRY);
            gp = raw;
            gp.Buttons = Gamepad.A;
            session.Apply(ref gp, 160, Frequency);
            Assert.Equal(0, session.TemporaryEdgeMask);
            Assert.Equal(raw.ThumbLY, gp.ThumbLY);
            Assert.Equal(Gamepad.A, gp.Buttons);
        }

        [Fact]
        public void ZeroTemporaryWidthCanTemporarilyDisableNormalEdgeTuning()
        {
            var ps = new PadSetting
            {
                LeftThumbOuterWidthX = "50",
                LeftThumbTemporaryEdgesEnabled = "1",
                LeftThumbTemporaryWidthX = "0"
            };
            var session = new InputManager.StickTuningTestSession(ps);
            var raw = new Gamepad { ThumbLX = 32750, ThumbLY = 2000 };
            var gp = raw;
            session.Apply(ref gp, 0, Frequency);
            Assert.Equal((short)0, gp.ThumbLY);
            gp = raw;
            gp.Buttons = Gamepad.A;
            session.Apply(ref gp, 10, Frequency);
            Assert.Equal(raw.ThumbLY, gp.ThumbLY);
            gp = raw;
            session.Apply(ref gp, 160, Frequency);
            Assert.Equal((short)0, gp.ThumbLY);
        }

        [Fact]
        public void LeftAndRightCanHaveDifferentButtonsAndDurations()
        {
            var ps = new PadSetting
            {
                LeftThumbTemporaryEdgesEnabled = "1", LeftThumbTemporaryDurationMs = "100",
                RightThumbTemporaryEdgesEnabled = "1", RightThumbTemporaryEdgeButton = "1",
                RightThumbTemporaryDurationMs = "200",
                LeftThumbTemporaryWidthX = "40", RightThumbTemporaryWidthY = "40"
            };
            var session = new InputManager.StickTuningTestSession(ps);
            var gp = new Gamepad();
            session.Apply(ref gp, 0, Frequency);
            gp.Buttons = Gamepad.A;
            session.Apply(ref gp, 10, Frequency);
            Assert.Equal(1, session.TemporaryEdgeMask);
            gp.Buttons = Gamepad.B;
            session.Apply(ref gp, 20, Frequency);
            Assert.Equal(3, session.TemporaryEdgeMask);
            session.Apply(ref gp, 110, Frequency);
            Assert.Equal(2, session.TemporaryEdgeMask);
            session.Apply(ref gp, 220, Frequency);
            Assert.Equal(0, session.TemporaryEdgeMask);
        }

        [Fact]
        public void DisabledProfileIsExactEvenWithNondefaultStoredWidths()
        {
            var ps = new PadSetting
            {
                LeftThumbTemporaryWidthX = "77", RightThumbTemporaryWidthY = "90",
                LeftThumbTemporaryDurationMs = "500", RightThumbTemporaryDurationMs = "100"
            };
            var raw = new Gamepad { Buttons = Gamepad.A, ThumbLX = 32767, ThumbLY = 2000 };
            var gp = raw;
            InputManager.ApplyPadSettingTuningForTest(ref gp, ps);
            Assert.Equal(raw, gp);
        }

        [Fact]
        public void NewFieldsAreClonedAndRoundtripAndDefaultsRemainNeutral()
        {
            var ps = new PadSetting
            {
                LeftThumbTemporaryEdgesEnabled = "1", LeftThumbTemporaryEdgeButton = "12",
                LeftThumbTemporaryWidthX = "21.25", RightThumbTemporaryWidthY = "42",
                LeftThumbTemporaryDurationMs = "350", RightThumbTemporaryDurationMs = "240"
            };
            var clone = ps.CloneDeep();
            Assert.Equal(ps.ComputeChecksum(), clone.ComputeChecksum());
            Assert.NotEqual(new PadSetting().ComputeChecksum(), clone.ComputeChecksum());
            var xml = new XmlSerializer(typeof(PadSetting));
            using var writer = new StringWriter();
            xml.Serialize(writer, clone);
            using var reader = new StringReader(writer.ToString());
            var restored = (PadSetting)xml.Deserialize(reader);
            Assert.Equal("1", restored.LeftThumbTemporaryEdgesEnabled);
            Assert.Equal("12", restored.LeftThumbTemporaryEdgeButton);
            Assert.Equal("21.25", restored.LeftThumbTemporaryWidthX);
            Assert.Equal("42", restored.RightThumbTemporaryWidthY);
            Assert.Equal("350", restored.LeftThumbTemporaryDurationMs);
            Assert.Equal("240", restored.RightThumbTemporaryDurationMs);

            var item = new StickConfigItem(0, "Left") { SupportsOutputShape = true };
            item.TemporaryEdgesEnabled = true;
            item.TemporaryEdgeButton = 12;
            item.TemporaryWidthX = 21.25;
            item.TemporaryDurationMs = 350;
            var preset = StickTuningPreset.Capture(item);
            var target = new StickConfigItem(1, "Right") { SupportsOutputShape = true };
            preset.Apply(target);
            Assert.True(target.TemporaryEdgesEnabled);
            Assert.Equal(12, target.TemporaryEdgeButton);
            Assert.Equal(21.25, target.TemporaryWidthX);
            Assert.Equal(350, target.TemporaryDurationMs);
            var defaults = new StickTuningPreset();
            Assert.False(defaults.TemporaryEdgesEnabled);
            Assert.Equal(150, defaults.TemporaryDurationMs);
        }
    }
}
