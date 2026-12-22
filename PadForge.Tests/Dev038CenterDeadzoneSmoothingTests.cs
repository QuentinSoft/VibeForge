using System;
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
    public class Dev038CenterDeadzoneSmoothingTests
    {
        private static PadSetting Profile(DeadZoneShape shape, bool active = true) => new()
        {
            LeftThumbDeadZoneShape = ((int)shape).ToString(),
            LeftThumbDeadZoneX = "20", LeftThumbDeadZoneY = "20",
            LeftThumbAntiDeadZoneX = "30", LeftThumbAntiDeadZoneY = "30",
            LeftThumbCenterDeadzoneSmoothing = active ? "100" : "0"
        };

        private static Gamepad Apply(PadSetting ps, short x, short y = 0)
        {
            var gp = new Gamepad { ThumbLX = x, ThumbLY = y };
            InputManager.ApplyPadSettingTuningForTest(ref gp, ps);
            return gp;
        }

        [Fact]
        public void FadeIsBoundedMonotonicAndExactlyIdentityOutsideTheBand()
        {
            double band = CenterDeadzoneSmoothing.Band(100);
            Assert.Equal(.05, band, 12);
            Assert.Equal(0, CenterDeadzoneSmoothing.Weight(.20, .20, 1, band));
            Assert.Equal(.5, CenterDeadzoneSmoothing.Weight(.225, .20, 1, band), 12);
            Assert.Equal(1, CenterDeadzoneSmoothing.Weight(.26, .20, 1, band));
            double previous = 0;
            for (int i = 0; i <= 2000; i++)
            {
                double w = CenterDeadzoneSmoothing.Weight(.2 + i * .00005, .2, 1, band);
                Assert.InRange(w, previous - 1e-12, 1);
                previous = w;
            }

            // Narrow or near-saturated gates shorten the transition.
            Assert.Equal(1, CenterDeadzoneSmoothing.Weight(.02, .01, 1, band));
            Assert.Equal(1, CenterDeadzoneSmoothing.Weight(.97, .96, .98, band));
            Assert.Equal(1, CenterDeadzoneSmoothing.Weight(.001, 0, 1, band));
            Assert.Equal(1, CenterDeadzoneSmoothing.Weight(.201, .20, 1, 0));
        }

        [Theory]
        [InlineData(DeadZoneShape.Axial, 6553, 6554, 7373, 9000)]
        [InlineData(DeadZoneShape.Radial, 6553, 6554, 7373, 9000)]
        [InlineData(DeadZoneShape.ScaledRadial, 6553, 6554, 7373, 9000)]
        [InlineData(DeadZoneShape.Hybrid, 6553, 6554, 7373, 9000)]
        [InlineData(DeadZoneShape.Square, 6553, 6554, 7373, 9000)]
        [InlineData(DeadZoneShape.DiagonalCross, 13107, 13108, 13926, 16000)]
        public void CenterExitFadesTheAntiFloorAndPreservesCardinalsAndEndpoints(
            DeadZoneShape shape, int inside, int near, int middle, int outside)
        {
            var ps = Profile(shape);
            var baseline = Profile(shape, false);
            foreach (int sign in new[] { -1, 1 })
            {
                var closed = Apply(ps, (short)(sign * inside));
                Assert.Equal((short)0, closed.ThumbLX);
                Assert.Equal((short)0, closed.ThumbLY);

                var edge = Apply(ps, (short)(sign * near));
                Assert.InRange(Math.Abs((int)edge.ThumbLX), 0, 5);
                Assert.True(Math.Abs((int)Apply(baseline, (short)(sign * near)).ThumbLX) > 5000);
                Assert.Equal((short)0, edge.ThumbLY);

                var half = Apply(ps, (short)(sign * middle));
                var unsmoothed = Apply(baseline, (short)(sign * middle));
                Assert.InRange(Math.Abs((double)half.ThumbLX / unsmoothed.ThumbLX), .48, .52);
                Assert.Equal((short)0, half.ThumbLY);

                Assert.Equal(Apply(baseline, (short)(sign * outside)), Apply(ps, (short)(sign * outside)));
            }
            Assert.Equal(Apply(baseline, short.MinValue), Apply(ps, short.MinValue));
            Assert.Equal(Apply(baseline, short.MaxValue), Apply(ps, short.MaxValue));
            Assert.Equal(default(Gamepad), Apply(ps, 0));
        }

        [Theory]
        [InlineData(DeadZoneShape.SlopedAxial)]
        [InlineData(DeadZoneShape.SlopedScaledAxial)]
        public void SoftExitFromSlopedArmDoesNotAttenuateTheOtherAxis(DeadZoneShape shape)
        {
            var ps = Profile(shape);
            var baseline = Profile(shape, false);
            // Y=.5 makes the X threshold .2*.5=.1. Step across it.
            var closed = Apply(ps, 3276, 16384);
            Assert.Equal((short)0, closed.ThumbLX);
            var edge = Apply(ps, 3277, 16384);
            Assert.InRange((int)edge.ThumbLX, 0, 5);
            var raw = Apply(baseline, 4096, 16384);
            var soft = Apply(ps, 4096, 16384);
            Assert.InRange((double)soft.ThumbLX / raw.ThumbLX, .48, .52);
            Assert.Equal(raw.ThumbLY, soft.ThumbLY);
            Assert.Equal(Apply(baseline, 8000, 16384), Apply(ps, 8000, 16384));
            Assert.Equal(Apply(baseline, short.MinValue), Apply(ps, short.MinValue));
        }

        [Fact]
        public void AuthoredInnerArmChangesWhereTheFadeStarts()
        {
            var ps = Profile(DeadZoneShape.Axial);
            // A half-width middle knot makes the gate at Y=.5 exactly .1.
            ps.LeftThumbInnerArmCurve = InnerArmCurve.Default.WithEnabled(true)
                .WithPoint(1, 50, 50).ToStorage();
            var baseline = ps.CloneDeep();
            baseline.LeftThumbCenterDeadzoneSmoothing = "0";
            Assert.Equal((short)0, Apply(ps, 3276, 16384).ThumbLX);
            var half = Apply(ps, 4096, 16384);
            var hard = Apply(baseline, 4096, 16384);
            Assert.True(hard.ThumbLX > 0);
            Assert.InRange((double)half.ThumbLX / hard.ThumbLX, .48, .52);
            Assert.Equal(hard.ThumbLY, half.ThumbLY);
        }

        [Theory]
        [InlineData(DeadZoneShape.Axial, false)]
        [InlineData(DeadZoneShape.Axial, true)]
        [InlineData(DeadZoneShape.Radial, false)]
        [InlineData(DeadZoneShape.ScaledRadial, true)]
        public void NonzeroCurveOriginsAndLinearSensitivityCannotUndoFade(DeadZoneShape shape, bool radial)
        {
            var ps = Profile(shape);
            ps.LeftThumbLinear = "100";
            ps.LeftThumbCurveMode = radial ? "1" : "0";
            ps.LeftThumbRadialCurve = "0,0.3;1,1";
            ps.LeftThumbSensitivityCurveX = "0,0.3;1,1";
            ps.LeftThumbSensitivityCurveY = "0,0.3;1,1";
            Assert.Equal(default(Gamepad), Apply(ps, 6553));
            Assert.InRange((int)Apply(ps, 6554).ThumbLX, 0, 5);
            var baseline = ps.CloneDeep();
            baseline.LeftThumbCenterDeadzoneSmoothing = "0";
            Assert.True(Apply(baseline, 6554).ThumbLX > 5000);
            Assert.Equal(Apply(baseline, 9000), Apply(ps, 9000));
        }

        [Theory]
        [InlineData(DeadZoneShape.Axial)]
        [InlineData(DeadZoneShape.Radial)]
        [InlineData(DeadZoneShape.ScaledRadial)]
        [InlineData(DeadZoneShape.SlopedAxial)]
        [InlineData(DeadZoneShape.SlopedScaledAxial)]
        [InlineData(DeadZoneShape.Hybrid)]
        [InlineData(DeadZoneShape.Square)]
        [InlineData(DeadZoneShape.DiagonalCross)]
        public void ZeroGateNeverIntroducesAnySmoothing(DeadZoneShape shape)
        {
            var ps = Profile(shape);
            ps.LeftThumbDeadZoneX = ps.LeftThumbDeadZoneY = "0";
            var baseline = ps.CloneDeep();
            baseline.LeftThumbCenterDeadzoneSmoothing = "0";
            var random = new Random(38);
            for (int i = 0; i < 128; i++)
            {
                short x = (short)random.Next(-32768, 32768);
                short y = (short)random.Next(-32768, 32768);
                Assert.Equal(Apply(baseline, x, y), Apply(ps, x, y));
            }
        }

        [Fact]
        public void CenterSmoothingAloneHasNoDependenceOnPollingRateOrHistory()
        {
            var ps = Profile(DeadZoneShape.ScaledRadial);
            var a = new InputManager.StickTuningTestSession(ps);
            var b = new InputManager.StickTuningTestSession(ps);
            int i = 0;
            foreach (short position in new short[] { 0, 9000, 7373, 0, -7373, 30000, 6554, 0 })
            {
                var raw = new Gamepad { ThumbLX = position, ThumbRX = 16000 };
                var fast = raw;
                var slow = raw;
                a.Apply(ref fast, i, 1000);
                b.Apply(ref slow, i * 8, 1000);
                Assert.Equal(fast, slow);
                Assert.Equal(raw.ThumbRX, fast.ThumbRX);
                Assert.Equal(Apply(ps, position).ThumbLX, fast.ThumbLX);
                i++;
            }
        }

        [Fact]
        public void ExactClosedCenterSurvivesTemporalCleanupAndTemporaryEdges()
        {
            var ps = Profile(DeadZoneShape.ScaledRadial);
            ps.LeftThumbSmoothingMs = "20";
            ps.LeftThumbAntiSnapbackStrength = "100";
            ps.LeftThumbJitterAmount = "1";
            ps.LeftThumbTemporaryEdgesEnabled = "1";
            ps.LeftThumbTemporaryWidthX = "50";
            ps.LeftThumbTemporaryDurationMs = "150";
            var session = new InputManager.StickTuningTestSession(ps);
            var gp = new Gamepad { ThumbLX = -30000 };
            session.Apply(ref gp, 0, 1000);
            Assert.True(gp.ThumbLX < -20000);
            gp = new Gamepad { ThumbLX = 1000, Buttons = Gamepad.A };
            session.Apply(ref gp, 5, 1000);
            Assert.Equal(1, session.TemporaryEdgeMask);
            Assert.Equal((short)0, gp.ThumbLX);
            Assert.Equal((short)0, gp.ThumbLY);
            gp = new Gamepad { ThumbLX = 2000, Buttons = Gamepad.A };
            session.Apply(ref gp, 155, 1000);
            Assert.Equal(0, session.TemporaryEdgeMask);
            Assert.Equal((short)0, gp.ThumbLX);
            Assert.Equal((short)0, gp.ThumbLY);
        }

        [Fact]
        public void OptInNeutralGuardDoesNotChangeTheExistingAxisFilterWhenDisabled()
        {
            var ps = Profile(DeadZoneShape.ScaledRadial, false);
            ps.LeftThumbSmoothingMs = "20";
            var session = new InputManager.StickTuningTestSession(ps);
            var gp = new Gamepad { ThumbLX = 30000 };
            session.Apply(ref gp, 0, 1000);
            gp = default;
            session.Apply(ref gp, 1, 1000);
            Assert.True(gp.ThumbLX > 0); // intentional legacy temporal filter tail
        }

        [Theory]
        [InlineData(DeadZoneShape.Axial)]
        [InlineData(DeadZoneShape.ScaledRadial)]
        [InlineData(DeadZoneShape.Hybrid)]
        [InlineData(DeadZoneShape.Square)]
        [InlineData(DeadZoneShape.DiagonalCross)]
        public void FallbackMonitorAndActualTuningUseSameStatelessResponse(DeadZoneShape shape)
        {
            var ps = Profile(shape);
            var pad = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var stick = pad.StickConfigs[0];
            stick.DeadZoneShape = shape;
            stick.DeadZoneX = stick.DeadZoneY = 20;
            stick.AntiDeadZoneX = stick.AntiDeadZoneY = 30;
            stick.CenterDeadzoneSmoothing = 100;
            foreach (short x in new short[] { -30000, -13926, -7373, 0, 6554, 7373, 13926, 30000 })
            {
                var raw = new Gamepad { ThumbLX = x, ThumbLY = 100 };
                var expected = raw;
                InputManager.ApplyPadSettingTuningForTest(ref expected, ps);
                pad.UpdateDeviceState(raw);
                Assert.Equal(expected.ThumbLX, stick.RawX);
                Assert.Equal(expected.ThumbLY, stick.RawY);
            }
        }

        [Fact]
        public void SettingsPersistInvalidateCompilationAndLinkIndependently()
        {
            var ps = Profile(DeadZoneShape.ScaledRadial, false);
            var checksum = ps.ComputeChecksum();
            var compiled = InputManager.CompiledGamepadTuningIdentityForTest(ps);
            ps.LeftThumbCenterDeadzoneSmoothing = "62.50";
            Assert.Equal("62.5", ps.LeftThumbCenterDeadzoneSmoothing);
            Assert.NotEqual(checksum, ps.ComputeChecksum());
            Assert.NotSame(compiled, InputManager.CompiledGamepadTuningIdentityForTest(ps));
            Assert.Equal(ps.LeftThumbCenterDeadzoneSmoothing, ps.CloneDeep().LeftThumbCenterDeadzoneSmoothing);
            var serializer = new XmlSerializer(typeof(PadSetting));
            using var writer = new StringWriter();
            serializer.Serialize(writer, ps);
            var xml = XDocument.Parse(writer.ToString());
            using (var reader = xml.CreateReader())
            {
                var restored = (PadSetting)serializer.Deserialize(reader);
                Assert.Equal(ps.ComputeChecksum(), restored.ComputeChecksum());
            }
            xml.Root.Elements().Where(e => e.Name.LocalName.EndsWith("ThumbCenterDeadzoneSmoothing")).Remove();
            using (var reader = xml.CreateReader())
            {
                var old = (PadSetting)serializer.Deserialize(reader);
                Assert.Equal("0", old.LeftThumbCenterDeadzoneSmoothing);
                Assert.Equal(checksum, old.ComputeChecksum());
            }

            var pad = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var left = pad.StickConfigs[0];
            left.CenterDeadzoneSmoothing = 62.5;
            left.SmoothingMs = 7;
            Assert.Equal(62.5, pad.LeftCenterDeadzoneSmoothing);
            Assert.Equal(0, pad.RightCenterDeadzoneSmoothing);
            pad.LinkStickTuning = true;
            pad.ApplyStickLinkCommand.Execute(null);
            Assert.Equal(62.5, pad.RightCenterDeadzoneSmoothing);
            left.CenterDeadzoneSmoothing = 85;
            Assert.Equal(85, pad.RightCenterDeadzoneSmoothing);
            Assert.Equal(7, left.SmoothingMs);
            var preset = StickTuningPreset.Capture(left);
            var loaded = JsonSerializer.Deserialize<StickTuningPreset>(JsonSerializer.Serialize(preset));
            var target = new StickConfigItem(1, "Right") { SupportsOutputShape = true };
            loaded.Apply(target);
            Assert.Equal(85, target.CenterDeadzoneSmoothing);
            Assert.Equal(7, target.SmoothingMs);
            target.ResetCenterDeadzoneSmoothingCommand.Execute(null);
            Assert.Equal(0, target.CenterDeadzoneSmoothing);
            Assert.Equal(7, target.SmoothingMs);
            Assert.Equal(0, JsonSerializer.Deserialize<StickTuningPreset>("{\"Version\":1}").CenterDeadzoneSmoothing);
        }

        [Theory]
        [InlineData("NaN", "0")]
        [InlineData("Infinity", "0")]
        [InlineData("-5", "0")]
        [InlineData("110", "100")]
        [InlineData("15.123", "15.12")]
        public void PersistedValuesAreFiniteBoundedAndInvariant(string input, string expected)
        {
            var ps = new PadSetting { LeftThumbCenterDeadzoneSmoothing = input };
            Assert.Equal(expected, ps.LeftThumbCenterDeadzoneSmoothing);
        }

        [Fact]
        public void UiPreservesAxisSmoothingAndAddsIndependentCenterPercentBox()
        {
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            Assert.Contains(page.Descendants(), e => (string)e.Attribute("Value") == "{Binding SmoothingMs, Mode=TwoWay}");
            Assert.Single(page.Descendants(), e => (string)e.Attribute("AutomationProperties.AutomationId") == "CenterDeadzoneSmoothing");
        }
    }
}
