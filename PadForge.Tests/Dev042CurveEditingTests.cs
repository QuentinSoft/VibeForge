using System;
using System.Linq;
using System.Xml.Linq;
using PadForge.Common;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.ViewModels;
using Xunit;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public sealed class Dev042CurveEditingTests
    {
        [Fact]
        public void DefaultArmIsNeutralAtMiddleAndCanWiden()
        {
            var c = InnerArmCurve.Default.WithEnabled(true);
            Assert.Equal(100, c.MidY);
            Assert.Equal(200, InnerArmCurve.MaxWidthPercent);
            Assert.Equal(1, c.Evaluate(.5), 10);

            c = c.WithPoint(0, 0, 200).WithPoint(1, 50, 200).WithPoint(2, 100, 200);
            Assert.Equal(2, c.Evaluate(.5), 10);
            Assert.True(InnerArmCurve.TryParse(c.ToStorage(), out var parsed));
            Assert.Equal(c.ToStorage(), parsed.ToStorage());

            // 8000 is outside a 15% axial deadzone but inside the widened 30%.
            var ps = new PadSetting
            {
                LeftThumbDeadZoneShape = ((int)DeadZoneShape.Axial).ToString(),
                LeftThumbDeadZoneX = "15", LeftThumbDeadZoneY = "15",
                LeftThumbInnerArmCurve = InnerArmCurve.Default.WithEnabled(true).ToStorage()
            };
            var raw = new Gamepad { ThumbLX = 8000, ThumbLY = 16000 };
            var ordinary = raw;
            InputManager.ApplyPadSettingTuningForTest(ref ordinary, ps);
            Assert.NotEqual((short)0, ordinary.ThumbLX);
            ps.LeftThumbInnerArmCurve = c.ToStorage();
            Assert.Equal(c.ToStorage(), ps.LeftThumbInnerArmCurve);
            InputManager.ApplyPadSettingTuningForTest(ref raw, ps);
            Assert.Equal((short)0, raw.ThumbLX);
        }

        [Theory]
        [InlineData(-150)]
        [InlineData(-125)]
        [InlineData(-100)]
        [InlineData(0)]
        [InlineData(100)]
        [InlineData(125)]
        [InlineData(150)]
        public void ExtendedEaseIsMonotoneBoundedAndRoundTrips(double ease)
        {
            var c = InnerArmCurve.Default.WithEnabled(true)
                .WithPoint(0, 0, 0).WithPoint(1, 50, 100)
                .WithPoint(2, 100, 200).WithEase(false, ease);
            Assert.Equal(ease, c.CenterEase);
            Assert.Equal(ease, c.EdgeEase);
            double previous = 0;
            for (int i = 0; i <= 1000; i++)
            {
                double next = c.Evaluate(i / 1000.0);
                Assert.InRange(next, previous - 1e-12, 2);
                previous = next;
            }
            Assert.Equal(0, c.Evaluate(0), 10);
            Assert.Equal(1, c.Evaluate(.5), 10);
            Assert.Equal(2, c.Evaluate(1), 10);
            Assert.Equal(c.ToStorage(), InnerArmCurve.Parse(c.ToStorage()).ToStorage());
        }

        [Fact]
        public void LegacyEaseMathRemainsExactlyTheSame()
        {
            foreach (double ease in new[] { -100d, -50d, 0d, 50d, 100d })
            {
                var c = InnerArmCurve.Default.WithEnabled(true).WithPoint(0, 0, 0).WithEase(true, ease);
                for (int i = 0; i <= 100; i++)
                {
                    double t = i / 100.0;
                    double expected = t - ease * .01 * t * (1 - t);
                    Assert.Equal(expected, c.Evaluate(t * .5), 10);
                }
            }
        }

        [Fact]
        public void AllSixPresetsLockBothAxisAndRadialEditors()
        {
            var stick = new StickConfigItem(0, "Left Stick");
            Assert.Equal(7, stick.CurvePresetChoices.Length);
            for (int i = 0; i < StickResponsePresets.CustomIndex; i++)
            {
                stick.ResponsePresetIndexBoth = i;
                stick.RadialPresetIndex = i;
                Assert.Equal(i, stick.ResponsePresetIndexX);
                Assert.Equal(i, stick.ResponsePresetIndexY);
                Assert.Equal(i, stick.RadialPresetIndex);
                Assert.False(stick.CanEditCurveX);
                Assert.False(stick.CanEditCurveY);
                Assert.False(stick.CanEditRadialCurve);
                Assert.Equal(stick.SensitivityCurveX, stick.RadialCurve);
                var actual = stick.SensitivityCurveX;
                stick.EditableSensitivityCurveX = "0,0;0.4,0.8;1,1";
                stick.EditableRadialCurve = "0,0;0.4,0.8;1,1";
                Assert.Equal(actual, stick.SensitivityCurveX);
                Assert.Equal(actual, stick.RadialCurve);
                var lut = CurveLut.GetOrBuild(actual);
                double previous = 0;
                for (int j = 0; j <= 100; j++)
                {
                    double next = CurveLut.Lookup(lut, j / 100.0);
                    Assert.InRange(next, previous - 1e-10, 1 + 1e-10);
                    previous = next;
                }
            }
        }

        [Fact]
        public void CustomStartsFromCurrentCurveAndLinearGetsFourMovablePoints()
        {
            var stick = new StickConfigItem(0, "Left Stick");
            stick.ResponsePresetIndexX = StickResponsePresets.CustomIndex;
            Assert.True(stick.CanEditCurveX);
            Assert.Equal(6, CurveLut.Parse(stick.SensitivityCurveX).Count);
            Assert.Null(CurveLut.GetOrBuild(stick.SensitivityCurveX));
            Assert.False(stick.CanEditCurveY);

            stick.RadialPresetIndex = 2;
            var old = stick.RadialCurve;
            stick.RadialPresetIndex = StickResponsePresets.CustomIndex;
            Assert.True(stick.CanEditRadialCurve);
            Assert.Equal(old, stick.RadialCurve);
            stick.EditableRadialCurve = "0,0;0.3,0.5;0.8,0.9;1,1";
            Assert.True(stick.CanEditRadialCurve);
            var reloaded = new StickConfigItem(0, "Reloaded") { RadialCurve = stick.RadialCurve };
            Assert.True(reloaded.CanEditRadialCurve);

            stick.ResetRadialCurveCommand.Execute(null);
            Assert.False(stick.CanEditRadialCurve);
            stick.ResetSensitivityBothCommand.Execute(null);
            Assert.False(stick.CanEditCurveX);
            Assert.False(stick.CanEditCurveY);
        }

        [Fact]
        public void CommonPresetTargetsTheActiveModeWithoutOverwritingInactiveCurves()
        {
            var stick = new StickConfigItem(0, "Left Stick") { SupportsOutputShape = true };
            stick.ActiveResponsePresetIndex = 5;
            string axisCurve = stick.SensitivityCurveX;
            stick.CurveMode = 1;
            stick.ActiveResponsePresetIndex = 2;
            Assert.Equal(2, stick.RadialPresetIndex);
            Assert.Equal(axisCurve, stick.SensitivityCurveX);
            Assert.Equal(axisCurve, stick.SensitivityCurveY);
            stick.ResetActiveResponsePresetCommand.Execute(null);
            Assert.Equal(0, stick.RadialPresetIndex);
            Assert.Equal(axisCurve, stick.SensitivityCurveX);
            stick.CurveMode = 0;
            Assert.Equal(5, stick.ActiveResponsePresetIndex);
        }

        [Fact]
        public void StickGraphsAreGuardedButOtherEditorsRetainTheirOwnBehavior()
        {
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            var graphs = page.Descendants().Where(e => e.Name.LocalName == "CurveEditor").ToList();
            foreach (var binding in new[] { "CanEditCurveX", "CanEditCurveY", "CanEditRadialCurve" })
                Assert.Single(graphs, e => (string)e.Attribute("IsCurveEditable") == "{Binding " + binding + "}");
            Assert.Contains(graphs, e => e.Attribute("IsCurveEditable") == null);
            foreach (var ease in new[] { "InnerArmCenterEase", "InnerArmEdgeEase" })
            {
                var slider = Assert.Single(page.Descendants(), e => e.Name.LocalName == "Slider" &&
                    (string)e.Attribute("Value") == "{Binding " + ease + ", Mode=TwoWay}");
                Assert.Equal("-150", (string)slider.Attribute("Minimum"));
                Assert.Equal("150", (string)slider.Attribute("Maximum"));
            }
        }
    }
}
