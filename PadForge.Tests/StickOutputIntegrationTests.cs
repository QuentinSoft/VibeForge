using System;
using System.IO;
using System.Xml.Serialization;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using Xunit;

namespace PadForge.Tests
{
    public class StickOutputIntegrationTests
    {
        private static Gamepad Sample() => new Gamepad
        {
            ThumbLX = 23500,
            ThumbLY = 23500,
            ThumbRX = 23500,
            ThumbRY = -23500,
            Buttons = 123,
            LeftTrigger = 91,
            RightTrigger = 82
        };

        [Fact]
        public void NewProfileDefaultsToPassthrough()
        {
            var ps = new PadSetting();
            Assert.Equal("0", ps.LeftThumbOutputShape);
            Assert.Equal("0", ps.RightThumbOutputShape);
            Assert.Equal("100", ps.LeftThumbHybridStrength);
            Assert.Equal("100", ps.RightThumbHybridStrength);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("0")]
        [InlineData("99")]
        [InlineData("invalid")]
        public void UnknownShapeIsPassthrough(string value)
        {
            Assert.Equal(StickOutputShape.Default, StickOutputTransform.ParseShape(value));
        }

        [Fact]
        public void GamepadPipelineAppliesIndependentStickShapes()
        {
            var baseline = Sample();
            InputManager.ApplyPadSettingTuningForTest(ref baseline, new PadSetting());

            var gp = Sample();
            var ps = new PadSetting
            {
                LeftThumbOutputShape = "3",
                RightThumbOutputShape = "1"
            };
            InputManager.ApplyPadSettingTuningForTest(ref gp, ps);

            Assert.Equal(short.MaxValue, gp.ThumbLX);
            Assert.Equal(short.MaxValue, gp.ThumbLY);
            Assert.InRange((int)gp.ThumbRX, 23169, 23171);
            Assert.InRange((int)gp.ThumbRY, -23171, -23169);
            Assert.Equal(baseline.Buttons, gp.Buttons);
            Assert.Equal(baseline.LeftTrigger, gp.LeftTrigger);
            Assert.Equal(baseline.RightTrigger, gp.RightTrigger);
        }

        [Fact]
        public void ZeroHybridStrengthMatchesCircleInPipeline()
        {
            var a = Sample();
            var b = Sample();
            InputManager.ApplyPadSettingTuningForTest(ref a, new PadSetting
            {
                LeftThumbOutputShape = "3",
                LeftThumbHybridStrength = "0"
            });
            InputManager.ApplyPadSettingTuningForTest(ref b, new PadSetting
            {
                LeftThumbOutputShape = "1"
            });

            Assert.Equal(a.ThumbLX, b.ThumbLX);
            Assert.Equal(a.ThumbLY, b.ThumbLY);
            Assert.Equal(a.ThumbRX, b.ThumbRX);
            Assert.Equal(a.ThumbRY, b.ThumbRY);
        }

        [Fact]
        public void LegacyEmptyValuesHashLikeNewDefaults()
        {
            var ps = new PadSetting();
            string expected = ps.ComputeChecksum();
            ps.LeftThumbOutputShape = "";
            ps.RightThumbOutputShape = null;
            ps.LeftThumbHybridStrength = "";
            ps.RightThumbHybridStrength = null;
            Assert.Equal(expected, ps.ComputeChecksum());
        }

        [Fact]
        public void EveryNewSettingParticipatesInProfileChecksum()
        {
            var defaults = new PadSetting();
            string baseline = defaults.ComputeChecksum();
            Assert.NotEqual(baseline, new PadSetting { LeftThumbOutputShape = "3" }.ComputeChecksum());
            Assert.NotEqual(baseline, new PadSetting { RightThumbOutputShape = "3" }.ComputeChecksum());
            Assert.NotEqual(baseline, new PadSetting { LeftThumbHybridStrength = "75" }.ComputeChecksum());
            Assert.NotEqual(baseline, new PadSetting { RightThumbHybridStrength = "75" }.ComputeChecksum());
        }

        [Fact]
        public void NewSettingsSurviveCloneJsonAndXml()
        {
            var ps = new PadSetting
            {
                LeftThumbOutputShape = "3",
                RightThumbOutputShape = "2",
                LeftThumbHybridStrength = "75",
                RightThumbHybridStrength = "25"
            };

            AssertSettings(ps.CloneDeep());
            AssertSettings(PadSetting.FromJson(ps.ToJson()));

            var serializer = new XmlSerializer(typeof(PadSetting));
            using var writer = new StringWriter();
            serializer.Serialize(writer, ps);
            using var reader = new StringReader(writer.ToString());
            AssertSettings((PadSetting)serializer.Deserialize(reader));
        }

        private static void AssertSettings(PadSetting ps)
        {
            Assert.NotNull(ps);
            Assert.Equal("3", ps.LeftThumbOutputShape);
            Assert.Equal("2", ps.RightThumbOutputShape);
            Assert.Equal("75", ps.LeftThumbHybridStrength);
            Assert.Equal("25", ps.RightThumbHybridStrength);
        }
    }
}
