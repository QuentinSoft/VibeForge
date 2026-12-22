using System;
using System.IO;
using System.Text.Json;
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
    public class Dev024DeadzoneGeometryTests
    {
        [Fact]
        public void SquareCenterIsNotAnAxialCross()
        {
            StickEdgeTuning.ComputeSquare(.19, .19, .2, .2, 1, 1, out double x, out double y);
            Assert.Equal(0d, x);
            Assert.Equal(0d, y);
            // Outside the rectangle, even a small minor axis survives.
            StickEdgeTuning.ComputeSquare(.1, .6, .2, .2, 1, 1, out x, out y);
            Assert.True(x > 0);
            Assert.Equal(.5, y, 10);
            Assert.Equal(1d / 6, x / y, 10);
            StickEdgeTuning.ComputeSquare(1, 1, .2, .2, 1, 1, out x, out y);
            Assert.Equal(1d, x, 10);
            Assert.Equal(1d, y, 10);
        }

        [Theory]
        [InlineData(0.65, 0.55, 1, 1)]
        [InlineData(-0.65, -0.55, -1, -1)]
        [InlineData(-0.65, 0.55, -1, 1)]
        [InlineData(0.65, -0.55, 1, -1)]
        public void DiagonalCrossLocksToBothDiagonalDirections(double x, double y, int sx, int sy)
        {
            StickEdgeTuning.ComputeDiagonalCross(x, y, .1, .1, 1, 1,
                out double rx, out double ry, out double signX, out double signY);
            Assert.True(rx > 0);
            Assert.Equal(rx, ry, 10);
            Assert.Equal((double)sx, signX);
            Assert.Equal((double)sy, signY);
        }

        [Fact]
        public void DiagonalGateKeepsCardinalEndpointsAndNeutralCenter()
        {
            StickEdgeTuning.ComputeDiagonalCross(.1, .1, .1, .1, 1, 1,
                out double x, out double y, out _, out _);
            Assert.Equal(0d, x);
            Assert.Equal(0d, y);
            StickEdgeTuning.ComputeDiagonalCross(1, 0, .1, .1, 1, 1,
                out x, out y, out _, out _);
            Assert.Equal(1d, x, 10);
            Assert.Equal(0d, y, 10);
        }

        [Fact]
        public void OuterEdgeWidthsAreIndependentAndOnlyAffectOuterTravel()
        {
            double x = Math.Sqrt(.99), y = .1;
            StickEdgeTuning.ApplyOuterEdgesNormalized(ref x, ref y, 40, 0);
            Assert.Equal(1d, x, 10);
            Assert.Equal(0d, y, 10);

            x = .1; y = Math.Sqrt(.99);
            double originalY = y;
            StickEdgeTuning.ApplyOuterEdgesNormalized(ref x, ref y, 40, 0);
            Assert.Equal(.1, x);
            Assert.Equal(originalY, y);
            StickEdgeTuning.ApplyOuterEdgesNormalized(ref x, ref y, 0, 40);
            Assert.Equal(0d, x, 10);
            Assert.Equal(1d, y, 10);

            x = .3; y = .02;
            StickEdgeTuning.ApplyOuterEdgesNormalized(ref x, ref y, 100, 100);
            Assert.Equal(.3, x);
            Assert.Equal(.02, y);
            x = y = Math.Sqrt(.5);
            StickEdgeTuning.ApplyOuterEdgesNormalized(ref x, ref y, 100, 100);
            Assert.Equal(Math.Sqrt(.5), x);
            Assert.Equal(x, y);
        }

        [Fact]
        public void FullTravelSectorLocksToCardinalAndOutsideSectorIsUnchanged()
        {
            // DEV048 explicitly replaces the former angular/radial ramp.
            // A contact within (including on) the width boundary is exact;
            // immediately outside the sector, the original point is retained.
            for (int i = 0; i <= 800; i++)
            {
                double ratio = i / 1000.0;
                double x = 1 / Math.Sqrt(1 + ratio * ratio), y = x * ratio;
                var original = (x, y);
                StickEdgeTuning.ApplyOuterEdgesNormalized(ref x, ref y, 50, 0);
                if (ratio <= .5)
                    Assert.Equal((1d, 0d), (x, y));
                else
                    Assert.Equal(original, (x, y));
            }
        }

        [Fact]
        public void NeutralSettingsAreExactAndMaxOutputFollowsGeometry()
        {
            short a = short.MinValue, b = short.MaxValue;
            StickEdgeTuning.ApplyOuterEdges(ref a, ref b, 0, 0);
            StickEdgeTuning.ApplyMaxOutput(ref a, ref b, 100);
            Assert.Equal(short.MinValue, a);
            Assert.Equal(short.MaxValue, b);

            var ps = new PadSetting
            {
                LeftThumbOutputShape = ((int)StickOutputShape.Square).ToString(),
                LeftThumbMaxOutput = "50"
            };
            var raw = new Gamepad { ThumbLX = 23170, ThumbLY = 23170, ThumbRX = 23170, ThumbRY = 23170 };
            var output = raw;
            InputManager.ApplyPadSettingTuningForTest(ref output, ps);
            short x = raw.ThumbLX, y = raw.ThumbLY;
            StickOutputTransform.Apply(ref x, ref y, StickOutputShape.Square);
            StickEdgeTuning.ApplyMaxOutput(ref x, ref y, 50);
            Assert.Equal(x, output.ThumbLX);
            Assert.Equal(y, output.ThumbLY);
            Assert.Equal(raw.ThumbRX, output.ThumbRX);
            ps.LeftThumbMaxOutput = "0";
            output = raw;
            InputManager.ApplyPadSettingTuningForTest(ref output, ps);
            Assert.Equal((short)0, output.ThumbLX);
            Assert.Equal((short)0, output.ThumbLY);
        }

        [Theory]
        [InlineData(DeadZoneShape.Square)]
        [InlineData(DeadZoneShape.DiagonalCross)]
        public void PreviewAndRuntimeAgreeWithNewShapes(DeadZoneShape shape)
        {
            var ps = new PadSetting
            {
                LeftThumbDeadZoneShape = ((int)shape).ToString(),
                LeftThumbDeadZoneX = "10", LeftThumbDeadZoneY = "20",
                LeftThumbOuterWidthX = "35", LeftThumbOuterWidthY = "20",
                LeftThumbMaxOutput = "76"
            };
            var random = new Random(24);
            for (int i = 0; i < 512; i++)
            {
                short x = (short)random.Next(-32768, 32768);
                short y = (short)random.Next(-32768, 32768);
                short rawX = x, rawY = y;
                var output = new Gamepad { ThumbLX = x, ThumbLY = y };
                InputManager.ApplyPadSettingTuningForTest(ref output, ps);
                InputManager.ApplyPreviewDeadzone(ref x, ref y, 10, 20, 0, 0, 0,
                    100, 100, 100, 100, null, null, shape, null);
                StickEdgeTuning.TryApplyOuterEdgeContact(ref x, ref y, rawX, rawY, 35, 20,
                    100, 100, 100, 100, false, false);
                StickEdgeTuning.ApplyMaxOutput(ref x, ref y, 76);
                Assert.Equal(x, output.ThumbLX);
                Assert.Equal(y, output.ThumbLY);
            }
        }

        [Fact]
        public void NewFieldsAreClonedAndSavedWithDistinctChecksum()
        {
            var ps = new PadSetting
            {
                LeftThumbOuterWidthX = "21.25", RightThumbOuterWidthY = "43",
                LeftThumbMaxOutput = "80", RightThumbMaxOutput = "70",
                RightThumbDeadZoneShape = ((int)DeadZoneShape.DiagonalCross).ToString()
            };
            Assert.NotEqual(new PadSetting().ComputeChecksum(), ps.ComputeChecksum());
            var clone = ps.CloneDeep();
            Assert.Equal(ps.ComputeChecksum(), clone.ComputeChecksum());
            var serializer = new XmlSerializer(typeof(PadSetting));
            using var writer = new StringWriter();
            serializer.Serialize(writer, clone);
            using var reader = new StringReader(writer.ToString());
            var restored = (PadSetting)serializer.Deserialize(reader);
            Assert.Equal("21.25", restored.LeftThumbOuterWidthX);
            Assert.Equal("43", restored.RightThumbOuterWidthY);
            Assert.Equal("80", restored.LeftThumbMaxOutput);
            Assert.Equal("70", restored.RightThumbMaxOutput);
            Assert.Equal("7", restored.RightThumbDeadZoneShape);
        }

        [Fact]
        public void PortablePresetRoundtripAndOldPresetDefaults()
        {
            var item = new StickConfigItem(0, "Left") { SupportsOutputShape = true };
            item.OuterWidthX = 12.25;
            item.OuterWidthY = 36.5;
            item.MaxOutput = 81.75;
            item.DeadZoneShape = DeadZoneShape.DiagonalCross;
            var preset = StickTuningPreset.Capture(item);
            var target = new StickConfigItem(1, "Right") { SupportsOutputShape = true };
            var loaded = JsonSerializer.Deserialize<StickTuningPreset>(JsonSerializer.Serialize(preset));
            loaded.Apply(target);
            Assert.Equal(item.OuterWidthX, target.OuterWidthX);
            Assert.Equal(item.OuterWidthY, target.OuterWidthY);
            Assert.Equal(item.MaxOutput, target.MaxOutput);
            Assert.Equal(item.DeadZoneShape, target.DeadZoneShape);
            var old = JsonSerializer.Deserialize<StickTuningPreset>("{\"Version\":1}");
            Assert.Equal(0d, old.OuterWidthX);
            Assert.Equal(0d, old.OuterWidthY);
            Assert.Equal(100d, old.MaxOutput);
        }
    }
}
