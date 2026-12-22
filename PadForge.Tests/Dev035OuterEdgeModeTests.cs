using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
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
    public class Dev035OuterEdgeModeTests
    {
        private const long Frequency = 1000;

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void BothSticksUseSelectedModeAndRestoreBaseline(bool permanent, bool temporary)
        {
            var ps = new PadSetting
            {
                LeftThumbPermanentEdgesEnabled = permanent ? "1" : "0",
                RightThumbPermanentEdgesEnabled = permanent ? "1" : "0",
                LeftThumbOuterWidthX = "40", LeftThumbOuterWidthY = "0",
                RightThumbOuterWidthX = "0", RightThumbOuterWidthY = "50",
                LeftThumbTemporaryEdgesEnabled = temporary ? "1" : "0",
                RightThumbTemporaryEdgesEnabled = temporary ? "1" : "0",
                LeftThumbTemporaryWidthX = "0", LeftThumbTemporaryWidthY = "30",
                RightThumbTemporaryWidthX = "20", RightThumbTemporaryWidthY = "0",
                LeftThumbTemporaryDurationMs = "150", RightThumbTemporaryDurationMs = "150"
            };
            var session = new InputManager.StickTuningTestSession(ps);
            var raw = new Gamepad
            {
                ThumbLX = -32750, ThumbLY = 3000,
                ThumbRX = -3000, ThumbRY = 32750,
                LeftTrigger = 8000, RightTrigger = 15000
            };

            Gamepad Expected(Gamepad input, bool active)
            {
                StickEdgeTuning.ApplyOuterEdges(ref input.ThumbLX, ref input.ThumbLY,
                    active ? 0 : permanent ? 40 : 0, active ? 30 : 0);
                StickEdgeTuning.ApplyOuterEdges(ref input.ThumbRX, ref input.ThumbRY,
                    active ? 20 : 0, active ? 0 : permanent ? 50 : 0);
                return input;
            }

            var gp = raw;
            session.Apply(ref gp, 0, Frequency);
            Assert.Equal(Expected(raw, false), gp);
            raw.Buttons = Gamepad.A;
            gp = raw;
            session.Apply(ref gp, 10, Frequency);
            Assert.Equal(Expected(raw, temporary), gp);
            Assert.Equal(temporary ? 3 : 0, session.TemporaryEdgeMask);
            gp = raw;
            session.Apply(ref gp, 159, Frequency);
            Assert.Equal(Expected(raw, temporary), gp);
            gp = raw;
            session.Apply(ref gp, 160, Frequency);
            Assert.Equal(Expected(raw, false), gp);
            Assert.Equal(0, session.TemporaryEdgeMask);

            // Disable does not destroy any configured widths.
            Assert.Equal("40", ps.LeftThumbOuterWidthX);
            Assert.Equal("50", ps.RightThumbOuterWidthY);
            Assert.Equal("30", ps.LeftThumbTemporaryWidthY);
            Assert.Equal("20", ps.RightThumbTemporaryWidthX);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ButtonOnlyAppliesNonzeroOverrideOnIndependentAxis(bool left)
        {
            var ps = new PadSetting
            {
                LeftThumbPermanentEdgesEnabled = "0", RightThumbPermanentEdgesEnabled = "0",
                LeftThumbOuterWidthX = "50", RightThumbOuterWidthY = "50",
                LeftThumbTemporaryEdgesEnabled = left ? "1" : "0",
                RightThumbTemporaryEdgesEnabled = left ? "0" : "1",
                LeftThumbTemporaryWidthX = "50", RightThumbTemporaryWidthY = "50"
            };
            var session = new InputManager.StickTuningTestSession(ps);
            var raw = new Gamepad { ThumbLX = -32750, ThumbLY = 3000, ThumbRX = 3000, ThumbRY = -32750 };
            var gp = raw;
            session.Apply(ref gp, 0, Frequency);
            Assert.Equal(raw, gp);
            raw.Buttons = Gamepad.A;
            gp = raw;
            session.Apply(ref gp, 10, Frequency);
            Assert.Equal(left ? 1 : 2, session.TemporaryEdgeMask);
            Assert.Equal(left ? (short)0 : raw.ThumbLY, gp.ThumbLY);
            Assert.Equal(left ? raw.ThumbRX : (short)0, gp.ThumbRX);
            gp = raw;
            session.Apply(ref gp, 160, Frequency);
            Assert.Equal(raw, gp);
        }

        [Fact]
        public void ChangingPermanentModeInvalidatesCompiledSnapshotWithoutChangingOtherStick()
        {
            var ps = new PadSetting { LeftThumbOuterWidthX = "40", RightThumbOuterWidthX = "40" };
            var raw = new Gamepad { ThumbLX = -32750, ThumbLY = 3000, ThumbRX = -32750, ThumbRY = 3000 };
            var first = InputManager.CompiledGamepadTuningIdentityForTest(ps);
            var gp = raw;
            InputManager.ApplyPadSettingTuningForTest(ref gp, ps);
            Assert.Equal((short)0, gp.ThumbLY);
            Assert.Equal((short)0, gp.ThumbRY);

            ps.LeftThumbPermanentEdgesEnabled = "0";
            Assert.NotSame(first, InputManager.CompiledGamepadTuningIdentityForTest(ps));
            gp = raw;
            InputManager.ApplyPadSettingTuningForTest(ref gp, ps);
            Assert.Equal(raw.ThumbLX, gp.ThumbLX);
            Assert.Equal(raw.ThumbLY, gp.ThumbLY);
            Assert.Equal((short)0, gp.ThumbRY);

            ps.LeftThumbPermanentEdgesEnabled = "1";
            gp = raw;
            InputManager.ApplyPadSettingTuningForTest(ref gp, ps);
            Assert.Equal((short)0, gp.ThumbLY);
        }

        [Fact]
        public void MissingXmlFieldsKeepLegacyEnabledBehaviorAndChecksum()
        {
            var ps = new PadSetting { LeftThumbOuterWidthX = "25", RightThumbOuterWidthY = "35" };
            var checksum = ps.ComputeChecksum();
            var serializer = new XmlSerializer(typeof(PadSetting));
            using var writer = new StringWriter();
            serializer.Serialize(writer, ps);
            var xml = XDocument.Parse(writer.ToString());
            xml.Root.Elements().Where(e => e.Name.LocalName.EndsWith("ThumbPermanentEdgesEnabled")).Remove();
            using var reader = xml.CreateReader();
            var oldProfile = (PadSetting)serializer.Deserialize(reader);
            Assert.Equal("1", oldProfile.LeftThumbPermanentEdgesEnabled);
            Assert.Equal("1", oldProfile.RightThumbPermanentEdgesEnabled);
            Assert.Equal(checksum, oldProfile.ComputeChecksum());

            oldProfile.RightThumbPermanentEdgesEnabled = "0";
            Assert.NotEqual(checksum, oldProfile.ComputeChecksum());
            var clone = oldProfile.CloneDeep();
            Assert.Equal("0", clone.RightThumbPermanentEdgesEnabled);
            Assert.Equal("35", clone.RightThumbOuterWidthY);
            Assert.Equal(oldProfile.ComputeChecksum(), clone.ComputeChecksum());
            using var savedWriter = new StringWriter();
            serializer.Serialize(savedWriter, clone);
            using var savedReader = new StringReader(savedWriter.ToString());
            var restored = (PadSetting)serializer.Deserialize(savedReader);
            Assert.Equal("1", restored.LeftThumbPermanentEdgesEnabled);
            Assert.Equal("0", restored.RightThumbPermanentEdgesEnabled);
            Assert.Equal(clone.ComputeChecksum(), restored.ComputeChecksum());
        }

        [Fact]
        public void PresetRoundtripAndOldJsonKeepStoredWidths()
        {
            var old = JsonSerializer.Deserialize<StickTuningPreset>("{\"Version\":1,\"OuterWidthX\":21.25}");
            Assert.True(old.PermanentEdgesEnabled);
            var item = new StickConfigItem(0, "Left") { SupportsOutputShape = true, OuterWidthX = 21.25 };
            item.PermanentEdgesEnabled = false;
            item.TemporaryEdgesEnabled = true;
            item.TemporaryWidthY = 37.5;
            var preset = StickTuningPreset.Capture(item);
            var loaded = JsonSerializer.Deserialize<StickTuningPreset>(JsonSerializer.Serialize(preset));
            var target = new StickConfigItem(1, "Right") { SupportsOutputShape = true };
            loaded.Apply(target);
            Assert.False(target.PermanentEdgesEnabled);
            Assert.True(target.TemporaryEdgesEnabled);
            Assert.Equal(21.25, target.OuterWidthX);
            Assert.Equal(37.5, target.TemporaryWidthY);
        }

        [Fact]
        public void MonitorUsesActualActiveWidthsAndKeepsGhostSeparate()
        {
            var item = new StickConfigItem(0, "Left")
            {
                SupportsOutputShape = true, OuterWidthX = 30,
                TemporaryEdgesEnabled = true, TemporaryWidthY = 45
            };
            Assert.True(item.HasPermanentEdgeRegion);
            Assert.False(item.OuterEdgeRegionGeometry.IsEmpty());
            Assert.False(item.TemporaryEdgeRegionGeometry.IsEmpty());
            Assert.Equal(30, item.EffectiveOuterWidthX);
            Assert.Equal(0, item.EffectiveOuterWidthY);
            item.PermanentEdgesEnabled = false;
            Assert.True(item.OuterEdgeRegionGeometry.IsEmpty());
            Assert.False(item.TemporaryEdgeRegionGeometry.IsEmpty());
            Assert.Empty(item.OutputBoundaryPoints);
            item.TemporaryEdgesActive = true;
            Assert.Equal(0, item.EffectiveOuterWidthX);
            Assert.Equal(45, item.EffectiveOuterWidthY);
            Assert.NotEmpty(item.OutputBoundaryPoints);
            item.TemporaryEdgesActive = false;
            Assert.Empty(item.OutputBoundaryPoints);
            item.PermanentEdgesEnabled = true;
            Assert.Equal(30, item.EffectiveOuterWidthX);
            Assert.NotEmpty(item.OutputBoundaryPoints);
        }

        [Fact]
        public void SelectedStickAndLinkingPreserveIndependentPermanentMode()
        {
            var pad = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var left = pad.StickConfigs[0];
            var right = pad.StickConfigs[1];
            left.OuterWidthX = 31;
            left.PermanentEdgesEnabled = false;
            Assert.False(pad.LeftPermanentEdgesEnabled);
            Assert.True(right.PermanentEdgesEnabled);
            pad.RebuildStickConfigs();
            left = pad.StickConfigs[0];
            right = pad.StickConfigs[1];
            Assert.False(left.PermanentEdgesEnabled);
            Assert.Equal(31, left.OuterWidthX);
            Assert.True(right.PermanentEdgesEnabled);
            pad.LinkStickTuning = true;
            pad.ApplyStickLinkCommand.Execute(null);
            Assert.False(right.PermanentEdgesEnabled);
            Assert.False(pad.RightPermanentEdgesEnabled);
            right.PermanentEdgesEnabled = true;
            Assert.True(left.PermanentEdgesEnabled);
            Assert.True(pad.LeftPermanentEdgesEnabled);
        }

        [Fact]
        public void FallbackMonitorMatchesRuntimeWithPermanentModeDisabledAndEnabled()
        {
            var pad = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var stick = pad.StickConfigs[0];
            stick.OuterWidthX = 40;
            var ps = new PadSetting { LeftThumbOuterWidthX = "40" };
            var raw = new Gamepad { ThumbLX = -32750, ThumbLY = 3000 };
            foreach (bool enabled in new[] { false, true })
            {
                stick.PermanentEdgesEnabled = enabled;
                ps.LeftThumbPermanentEdgesEnabled = enabled ? "1" : "0";
                var expected = raw;
                InputManager.ApplyPadSettingTuningForTest(ref expected, ps);
                pad.UpdateDeviceState(raw);
                Assert.Equal(expected.ThumbLX, stick.RawX);
                Assert.Equal(expected.ThumbLY, stick.RawY);
            }
        }
    }
}
