using System;
using System.IO;
using System.Text.Json;
using System.Windows;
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
    public class Dev036InnerArmCurveTests
    {
        private static InnerArmCurve Shaped() => InnerArmCurve.Default.WithEnabled(true)
            .WithPoint(0, 7, 85).WithPoint(1, 25, 30).WithPoint(2, 87, 75)
            .WithLinked(false).WithEase(true, -35).WithEase(false, 60);

        [Fact]
        public void CurveKnotsAreExactAndEverySegmentContinuousBoundedAndOrdered()
        {
            var c = Shaped();
            Assert.Equal(0, c.Evaluate(0), 10);
            Assert.Equal(0.85, c.Evaluate(.07), 10);
            Assert.Equal(0.30, c.Evaluate(.25), 10);
            Assert.Equal(0.75, c.Evaluate(.87), 10);
            Assert.Equal(0, c.Evaluate(1), 10);
            for (int i = 0; i <= 10000; i++)
                Assert.InRange(c.Evaluate(i / 10000.0), 0, 1);
            foreach (double p in new[] { .07, .25, .87 })
            {
                Assert.InRange(Math.Abs(c.Evaluate(p - .000001) - c.Evaluate(p)), 0, .0001);
                Assert.InRange(Math.Abs(c.Evaluate(p + .000001) - c.Evaluate(p)), 0, .0001);
            }
            var limited = c.WithPoint(0, 99, -50).WithPoint(2, 0, 200);
            Assert.Equal(24.9, limited.StartX, 8);
            Assert.Equal(25.1, limited.EndX, 8);
            Assert.Equal(25, limited.MidX);
            Assert.Equal(0, limited.StartY);
            Assert.Equal(200, limited.EndY);
            Assert.True(InnerArmCurve.TryParse(limited.ToStorage(), out var parsed));
            Assert.Equal(limited.ToStorage(), parsed.ToStorage());
        }

        [Fact]
        public void EaseControlsCanBeEditedIndependentlyAndLinked()
        {
            var c = Shaped();
            Assert.NotEqual(c.CenterEase, c.EdgeEase);
            var linked = c.WithLinked(true);
            Assert.Equal(linked.CenterEase, linked.EdgeEase);
            linked = linked.WithEase(false, 12.5);
            Assert.Equal(12.5, linked.CenterEase);
            Assert.Equal(12.5, linked.EdgeEase);
            var unlinked = linked.WithLinked(false).WithEase(true, 75);
            Assert.Equal(75, unlinked.CenterEase);
            Assert.Equal(12.5, unlinked.EdgeEase);
        }

        [Theory]
        [InlineData("1;1;0;NaN;50;100;100;100;0;0;1")]
        [InlineData("1;1;60;100;50;100;100;100;0;0;1")]
        [InlineData("1;1;0;100;50;100;100;100;2;0;1")]
        [InlineData("1;1;0;100;50;100;100;201;0;0;1")]
        [InlineData("1;1;0;100;50;100;100;100;151;0;0")]
        public void InvalidSerializedCurvesCannotActivateTuning(string text)
        {
            Assert.False(InnerArmCurve.TryParse(text, out _));
            Assert.False(InnerArmCurve.Parse(text).Enabled);
            var ps = new PadSetting { LeftThumbInnerArmCurve = text };
            Assert.Equal("", ps.LeftThumbInnerArmCurve);
        }

        [Theory]
        [InlineData(DeadZoneShape.Axial)]
        [InlineData(DeadZoneShape.SlopedAxial)]
        [InlineData(DeadZoneShape.SlopedScaledAxial)]
        [InlineData(DeadZoneShape.Hybrid)]
        [InlineData(DeadZoneShape.DiagonalCross)]
        [InlineData(DeadZoneShape.Radial)]
        [InlineData(DeadZoneShape.ScaledRadial)]
        [InlineData(DeadZoneShape.Square)]
        public void FlatCurveIsExactlyOldBehaviorAcrossAllShapes(DeadZoneShape shape)
        {
            var ps = new PadSetting
            {
                LeftThumbDeadZoneShape = ((int)shape).ToString(),
                RightThumbDeadZoneShape = ((int)shape).ToString(),
                LeftThumbDeadZoneX = "12", LeftThumbDeadZoneY = "18",
                RightThumbDeadZoneX = "24", RightThumbDeadZoneY = "7",
                LeftThumbMaxRangeX = "80", RightThumbMaxRangeYNeg = "90",
                LeftThumbAntiDeadZoneX = "10", RightThumbAntiDeadZoneY = "5"
            };
            var custom = ps.CloneDeep();
            custom.LeftThumbInnerArmCurve = custom.RightThumbInnerArmCurve =
                InnerArmCurve.Default.WithEnabled(true).ToStorage();
            var rng = new Random(36);
            for (int i = 0; i < 256; i++)
            {
                var a = new Gamepad
                {
                    ThumbLX = (short)rng.Next(-32768, 32768), ThumbLY = (short)rng.Next(-32768, 32768),
                    ThumbRX = (short)rng.Next(-32768, 32768), ThumbRY = (short)rng.Next(-32768, 32768)
                };
                var b = a;
                InputManager.ApplyPadSettingTuningForTest(ref a, ps);
                InputManager.ApplyPadSettingTuningForTest(ref b, custom);
                Assert.Equal(a, b);
            }
        }

        [Theory]
        [InlineData(DeadZoneShape.Radial)]
        [InlineData(DeadZoneShape.ScaledRadial)]
        [InlineData(DeadZoneShape.Square)]
        public void NonDirectionalShapesIgnoreEvenNonflatSavedArmCurve(DeadZoneShape shape)
        {
            var ps = new PadSetting
            {
                LeftThumbDeadZoneShape = ((int)shape).ToString(),
                LeftThumbDeadZoneX = "20",
                LeftThumbDeadZoneY = "10"
            };
            var raw = new Gamepad { ThumbLX = 16384, ThumbLY = 3000 };
            var expected = raw;
            InputManager.ApplyPadSettingTuningForTest(ref expected, ps);
            ps.LeftThumbInnerArmCurve = Shaped().ToStorage();
            var actual = raw;
            InputManager.ApplyPadSettingTuningForTest(ref actual, ps);
            Assert.Equal(expected, actual);
            Assert.Null(Shaped().ActiveFor(shape));
        }

        [Theory]
        [InlineData(DeadZoneShape.Axial)]
        [InlineData(DeadZoneShape.SlopedAxial)]
        [InlineData(DeadZoneShape.SlopedScaledAxial)]
        [InlineData(DeadZoneShape.Hybrid)]
        public void NarrowMiddleChangesCardinalGateAndMatchesVisualGuide(DeadZoneShape shape)
        {
            // At 50% along the horizontal arm, a 0% width opens its minor axis.
            // At full deflection the normal threshold is retained.
            var c = InnerArmCurve.Default.WithEnabled(true).WithPoint(1, 50, 0);
            var ps = new PadSetting
            {
                LeftThumbDeadZoneShape = ((int)shape).ToString(),
                LeftThumbDeadZoneX = "20", LeftThumbDeadZoneY = "20"
            };
            var raw = new Gamepad { ThumbLX = 16384, ThumbLY = 1638 };
            var standard = raw;
            InputManager.ApplyPadSettingTuningForTest(ref standard, ps);
            Assert.Equal((short)0, standard.ThumbLY);

            ps.LeftThumbInnerArmCurve = c.ToStorage();
            var custom = raw;
            InputManager.ApplyPadSettingTuningForTest(ref custom, ps);
            Assert.True(custom.ThumbLY > 0);
            var regions = StickMonitorRegions.Create(shape, 20, 20, c);
            Assert.False(regions.CenterGate.FillContains(new Point(150, 95)));
            Assert.False(regions.DirectionalGate.FillContains(new Point(150, 95)));
            Assert.True(regions.DirectionalGate.FillContains(new Point(190, 95)));
            Assert.True(regions.CenterGate.IsFrozen);
            Assert.True(regions.DirectionalGate.IsFrozen);
        }

        [Fact]
        public void DiagonalArmIsExpressedInTheRotatedFrame()
        {
            var c = InnerArmCurve.Default.WithEnabled(true).WithPoint(1, 50, 0);
            var ps = new PadSetting
            {
                LeftThumbDeadZoneShape = ((int)DeadZoneShape.DiagonalCross).ToString(),
                LeftThumbDeadZoneX = "20", LeftThumbDeadZoneY = "20"
            };
            // U = (x+y)/2 = .5, V = (y-x)/2 = .05; the authored width
            // near U=.5 allows the V component instead of snapping to 45°.
            var gp = new Gamepad { ThumbLX = 14746, ThumbLY = 18022 };
            var standard = gp;
            InputManager.ApplyPadSettingTuningForTest(ref standard, ps);
            Assert.Equal(standard.ThumbLX, standard.ThumbLY);
            ps.LeftThumbInnerArmCurve = c.ToStorage();
            InputManager.ApplyPadSettingTuningForTest(ref gp, ps);
            Assert.NotEqual(gp.ThumbLX, gp.ThumbLY);
            var guide = StickMonitorRegions.Create(DeadZoneShape.DiagonalCross, 20, 20, c);
            Assert.False(guide.DirectionalGate.FillContains(new Point(145, 45)));
        }

        [Theory]
        [InlineData(DeadZoneShape.Axial)]
        [InlineData(DeadZoneShape.SlopedScaledAxial)]
        [InlineData(DeadZoneShape.Hybrid)]
        [InlineData(DeadZoneShape.DiagonalCross)]
        public void LiveFallbackAndRuntimeUseTheSameCurveAndRetainExactNeutral(DeadZoneShape shape)
        {
            var pad = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var stick = pad.StickConfigs[0];
            stick.DeadZoneShape = shape;
            stick.DeadZoneX = 12;
            stick.DeadZoneY = 18;
            stick.InnerArmCurve = Shaped().ToStorage();
            var ps = new PadSetting
            {
                LeftThumbDeadZoneShape = ((int)shape).ToString(),
                LeftThumbDeadZoneX = "12", LeftThumbDeadZoneY = "18",
                LeftThumbInnerArmCurve = stick.InnerArmCurve
            };
            var random = new Random(366);
            for (int i = 0; i < 32; i++)
            {
                var raw = new Gamepad { ThumbLX = (short)random.Next(-32768, 32768), ThumbLY = (short)random.Next(-32768, 32768) };
                var gp = raw;
                InputManager.ApplyPadSettingTuningForTest(ref gp, ps);
                pad.UpdateDeviceState(raw);
                Assert.Equal(gp.ThumbLX, stick.RawX);
                Assert.Equal(gp.ThumbLY, stick.RawY);
            }
            ps.LeftThumbAntiDeadZoneX = "50";
            ps.LeftThumbAntiDeadZoneY = "50";
            var neutral = new Gamepad();
            InputManager.ApplyPadSettingTuningForTest(ref neutral, ps);
            Assert.Equal(default(Gamepad), neutral);
        }

        [Fact]
        public void CurveChangesAreCachedPersistedAndLinkedWithoutAffectingOldProfiles()
        {
            var ps = new PadSetting();
            var original = ps.ComputeChecksum();
            var cache = InputManager.CompiledGamepadTuningIdentityForTest(ps);
            ps.LeftThumbInnerArmCurve = Shaped().ToStorage();
            Assert.NotSame(cache, InputManager.CompiledGamepadTuningIdentityForTest(ps));
            Assert.NotEqual(original, ps.ComputeChecksum());
            var clone = ps.CloneDeep();
            Assert.Equal(ps.LeftThumbInnerArmCurve, clone.LeftThumbInnerArmCurve);
            Assert.Equal(ps.ComputeChecksum(), clone.ComputeChecksum());
            var serializer = new XmlSerializer(typeof(PadSetting));
            using var writer = new StringWriter();
            serializer.Serialize(writer, clone);
            using var reader = new StringReader(writer.ToString());
            var restored = (PadSetting)serializer.Deserialize(reader);
            Assert.Equal(ps.LeftThumbInnerArmCurve, restored.LeftThumbInnerArmCurve);
            restored.LeftThumbInnerArmCurve = "";
            Assert.Equal(original, restored.ComputeChecksum());

            var pad = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var left = pad.StickConfigs[0];
            left.DeadZoneShape = DeadZoneShape.Axial;
            left.DeadZoneX = 20;
            var oldGuide = left.MonitorDirectionalGate;
            left.InnerArmCurve = ps.LeftThumbInnerArmCurve;
            Assert.NotSame(oldGuide, left.MonitorDirectionalGate);
            Assert.Same(left.MonitorDirectionalGate, left.MonitorDirectionalGate);
            Assert.Equal(left.InnerArmCurve, pad.LeftInnerArmCurve);
            Assert.Equal("", pad.RightInnerArmCurve);
            pad.LinkStickTuning = true;
            pad.ApplyStickLinkCommand.Execute(null);
            Assert.Equal(pad.LeftInnerArmCurve, pad.RightInnerArmCurve);
            var preset = StickTuningPreset.Capture(left);
            var loaded = JsonSerializer.Deserialize<StickTuningPreset>(JsonSerializer.Serialize(preset));
            var target = new StickConfigItem(1, "Right") { SupportsOutputShape = true };
            loaded.Apply(target);
            Assert.Equal(left.InnerArmCurve, target.InnerArmCurve);
            Assert.Equal("", JsonSerializer.Deserialize<StickTuningPreset>("{\"Version\":1}").InnerArmCurve);
        }

        [Fact]
        public void EditorHasThreePointNumericControlsAndDistinctResponseCurve()
        {
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            var graph = Assert.Single(page.Descendants(), e => e.Name.LocalName == "InnerArmCurveEditor");
            Assert.Contains("InnerArmCurve", (string)graph.Attribute("Curve"));
            foreach (string point in new[] { "Start", "Mid", "End" })
                foreach (string part in new[] { "Position", "Width" })
                    Assert.Single(page.Descendants(), e => (string)e.Attribute("AutomationProperties.AutomationId") == "InnerArm" + point + part);
            Assert.Contains(page.Descendants(), e => e.Name.LocalName == "CurveEditor");
        }
    }
}
