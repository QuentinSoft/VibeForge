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
    public class Dev037DiagonalStabilityTests
    {
        private static PreparedDiagonalStability Prepare(double coverage, double angle, double smoothness)
            => new(new DiagonalStabilityOptions(true, coverage, angle, smoothness));

        private static (double X, double Y) Polar(double angle, double radius = .75)
            => (radius * Math.Cos(angle * Math.PI / 180), radius * Math.Sin(angle * Math.PI / 180));

        private static double Angle(double x, double y)
            => Math.Atan2(Math.Abs(y), Math.Abs(x)) * 180 / Math.PI;

        [Fact]
        public void DisabledZeroCoverageAndCardinalAxesAreBitExact()
        {
            var disabled = new PreparedDiagonalStability(new DiagonalStabilityOptions(false, 100, 38, 9));
            var zero = Prepare(0, 38, 9);
            var active = Prepare(100, 38, 0);
            var rng = new Random(37);
            for (int i = 0; i < 300; i++)
            {
                short x = (short)rng.Next(-32768, 32768), y = (short)rng.Next(-32768, 32768);
                short a = x, b = y;
                DiagonalStability.Apply(ref a, ref b, in disabled);
                DiagonalStability.Apply(ref a, ref b, in zero);
                Assert.Equal(x, a);
                Assert.Equal(y, b);
            }

            foreach (short v in new short[] { short.MinValue, -32765, -1, 0, 1, 32765, short.MaxValue })
            {
                short x = v, y = 0;
                DiagonalStability.Apply(ref x, ref y, in active);
                Assert.Equal(v, x);
                Assert.Equal((short)0, y);
                x = 0; y = v;
                DiagonalStability.Apply(ref x, ref y, in active);
                Assert.Equal((short)0, x);
                Assert.Equal(v, y);
            }
        }

        [Theory]
        [InlineData(-1, -1)]
        [InlineData(-1, 1)]
        [InlineData(1, -1)]
        [InlineData(1, 1)]
        public void TargetAngleAndMagnitudeAreMirroredAcrossQuadrants(int sx, int sy)
        {
            var tuning = Prepare(57, 38, 9);
            var (x, y) = Polar(46);
            x *= sx; y *= sy;
            DiagonalStability.ApplyNormalized(ref x, ref y, in tuning);
            Assert.Equal(38, Angle(x, y), 10);
            Assert.Equal(.75, Math.Sqrt(x * x + y * y), 10);
            Assert.Equal(sx, Math.Sign(x));
            Assert.Equal(sy, Math.Sign(y));
        }

        [Fact]
        public void OutsideCoverageIsExactlyUnchangedEvenNearCardinalAxes()
        {
            var tuning = Prepare(100, 45, 50);
            foreach (double angle in new[] { .1, .9, 89.1, 89.9 })
            {
                var old = Polar(angle);
                var (x, y) = old;
                DiagonalStability.ApplyNormalized(ref x, ref y, in tuning);
                Assert.Equal(old, (x, y));
            }
            tuning = Prepare(10, 45, 50);
            var original = Polar(30);
            var (a, b) = original;
            DiagonalStability.ApplyNormalized(ref a, ref b, in tuning);
            Assert.Equal(original, (a, b));
        }

        [Fact]
        public void SmoothBandBlendsAndIsContinuousAtSectorBoundary()
        {
            var hard = Prepare(50, 45, 0);
            var smooth = Prepare(50, 45, 100);
            var (x, y) = Polar(60);
            DiagonalStability.ApplyNormalized(ref x, ref y, in smooth);
            Assert.InRange(Angle(x, y), 45.01, 59.99);
            Assert.Equal(.75, Math.Sqrt(x * x + y * y), 10);
            (x, y) = Polar(60);
            DiagonalStability.ApplyNormalized(ref x, ref y, in hard);
            Assert.Equal(45, Angle(x, y), 10);
            // Coverage 50% at 45 degrees gives a 22-degree half width.
            var outside = Polar(67.000001);
            (x, y) = Polar(66.999999);
            DiagonalStability.ApplyNormalized(ref x, ref y, in smooth);
            Assert.InRange(Math.Abs(x - outside.X) + Math.Abs(y - outside.Y), 0, .000001);
        }

        [Fact]
        public void RadiusIsClampedOnlyWhenNecessaryAndTargetDirectionRemainsCorrect()
        {
            var tuning = Prepare(100, 30, 0);
            double x = 1, y = 1;
            DiagonalStability.ApplyNormalized(ref x, ref y, in tuning);
            Assert.Equal(1, x, 12);
            Assert.Equal(Math.Tan(Math.PI / 6), y, 12);
            Assert.Equal(30, Angle(x, y), 10);
        }

        [Theory]
        [InlineData(StickOutputShape.Default)]
        [InlineData(StickOutputShape.Circle)]
        [InlineData(StickOutputShape.Square)]
        [InlineData(StickOutputShape.VerticalHybrid)]
        public void RuntimeRespectsFinalShapeAndLimitAndMatchesPreview(StickOutputShape shape)
        {
            var pad = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var stick = pad.StickConfigs[0];
            stick.DiagonalStability = new DiagonalStabilityOptions(true, 90, 38, 9).ToStorage();
            stick.OutputShape = shape;
            stick.MaxOutput = 80;
            var ps = new PadSetting
            {
                LeftThumbDiagonalStability = stick.DiagonalStability,
                LeftThumbOutputShape = ((int)shape).ToString(),
                LeftThumbMaxOutput = "80"
            };
            foreach (var raw in new[]
            {
                new Gamepad { ThumbLX = 23000, ThumbLY = 20000 },
                new Gamepad { ThumbLX = -32765 },
                new Gamepad { ThumbLY = short.MaxValue },
                default
            })
            {
                var gp = raw;
                InputManager.ApplyPadSettingTuningForTest(ref gp, ps);
                pad.UpdateDeviceState(raw);
                Assert.Equal(gp.ThumbLX, stick.RawX);
                Assert.Equal(gp.ThumbLY, stick.RawY);
                Assert.InRange(Math.Abs((int)gp.ThumbLX), 0, 26215);
                Assert.InRange(Math.Abs((int)gp.ThumbLY), 0, 26215);
                if (shape == StickOutputShape.Circle)
                    Assert.InRange(Math.Sqrt((double)gp.ThumbLX * gp.ThumbLX + (double)gp.ThumbLY * gp.ThumbLY), 0, 26216);
                if (raw.ThumbLX != 0 && raw.ThumbLY != 0)
                    Assert.InRange(Angle(gp.ThumbLX, gp.ThumbLY), 37.99, 38.01);
                else
                {
                    if (raw.ThumbLX == 0) Assert.Equal((short)0, gp.ThumbLX);
                    if (raw.ThumbLY == 0) Assert.Equal((short)0, gp.ThumbLY);
                }
            }
        }

        [Fact]
        public void ExistingOuterEdgeCardinalLockAndZeroZoneArePreserved()
        {
            var ps = new PadSetting
            {
                LeftThumbOuterWidthX = "100",
                LeftThumbDeadZoneX = "10", LeftThumbDeadZoneY = "10",
                LeftThumbDiagonalStability = new DiagonalStabilityOptions(true, 100, 45, 0).ToStorage()
            };
            var gp = new Gamepad { ThumbLX = -32768, ThumbLY = 300 };
            InputManager.ApplyPadSettingTuningForTest(ref gp, ps);
            Assert.True(gp.ThumbLX < -32000);
            Assert.Equal((short)0, gp.ThumbLY);
            gp = new Gamepad { ThumbLX = 10, ThumbLY = 10 };
            InputManager.ApplyPadSettingTuningForTest(ref gp, ps);
            Assert.Equal(default(Gamepad), gp);
        }

        [Fact]
        public void TemporaryEdgeOverrideWinsAtTheCardinalAndThenRestoresDiagonalCorrection()
        {
            var ps = new PadSetting
            {
                LeftThumbPermanentEdgesEnabled = "0",
                LeftThumbTemporaryEdgesEnabled = "1",
                LeftThumbTemporaryWidthX = "50",
                LeftThumbTemporaryDurationMs = "150",
                LeftThumbDiagonalStability = new DiagonalStabilityOptions(true, 100, 10, 0).ToStorage()
            };
            var session = new InputManager.StickTuningTestSession(ps);
            var raw = new Gamepad { ThumbLX = -32750, ThumbLY = 3000, ThumbRX = 16000, ThumbRY = 15000 };
            var gp = raw;
            session.Apply(ref gp, 0, 1000);
            Assert.InRange(Angle(gp.ThumbLX, gp.ThumbLY), 9.99, 10.01);
            Assert.Equal(raw.ThumbRX, gp.ThumbRX);
            Assert.Equal(raw.ThumbRY, gp.ThumbRY);
            var baseline = gp;

            raw.Buttons = Gamepad.A;
            gp = raw;
            session.Apply(ref gp, 10, 1000);
            Assert.Equal(1, session.TemporaryEdgeMask);
            Assert.Equal((short)0, gp.ThumbLY);
            gp = raw;
            session.Apply(ref gp, 160, 1000);
            Assert.Equal(0, session.TemporaryEdgeMask);
            Assert.Equal(baseline.ThumbLX, gp.ThumbLX);
            Assert.Equal(baseline.ThumbLY, gp.ThumbLY);
        }

        [Theory]
        [InlineData("1;1;NaN;45;50")]
        [InlineData("1;1;100;90;0")]
        [InlineData("1;1;101;45;50")]
        [InlineData("1;1;100;45;-1")]
        [InlineData("2;1;100;45;50")]
        public void InvalidSettingsCannotEnableCorrection(string value)
        {
            Assert.False(DiagonalStabilityOptions.TryParse(value, out _));
            Assert.False(DiagonalStabilityOptions.Parse(value).Active);
            var ps = new PadSetting { LeftThumbDiagonalStability = value };
            Assert.Equal("", ps.LeftThumbDiagonalStability);
        }

        [Fact]
        public void SettingsPersistAndRecompileWithoutChangingLegacyChecksums()
        {
            var ps = new PadSetting();
            var oldChecksum = ps.ComputeChecksum();
            var compiled = InputManager.CompiledGamepadTuningIdentityForTest(ps);
            var options = new DiagonalStabilityOptions(true, 57, 38, 9);
            ps.LeftThumbDiagonalStability = options.ToStorage();
            Assert.NotEqual(oldChecksum, ps.ComputeChecksum());
            var current = InputManager.CompiledGamepadTuningIdentityForTest(ps);
            Assert.NotSame(compiled, current);
            Assert.Same(current, InputManager.CompiledGamepadTuningIdentityForTest(ps));
            Assert.Equal(ps.LeftThumbDiagonalStability, ps.CloneDeep().LeftThumbDiagonalStability);
            var serializer = new XmlSerializer(typeof(PadSetting));
            using var writer = new StringWriter();
            serializer.Serialize(writer, ps);
            using var reader = new StringReader(writer.ToString());
            var restored = (PadSetting)serializer.Deserialize(reader);
            Assert.Equal(ps.LeftThumbDiagonalStability, restored.LeftThumbDiagonalStability);
            Assert.Equal(ps.ComputeChecksum(), restored.ComputeChecksum());
            restored.LeftThumbDiagonalStability = "";
            Assert.Equal(oldChecksum, restored.ComputeChecksum());
        }

        [Fact]
        public void StickLinkingPreviewGuidesAndOldPresetsAreCompatible()
        {
            var pad = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var left = pad.StickConfigs[0];
            left.DiagonalStability = new DiagonalStabilityOptions(true, 57, 38, 9).ToStorage();
            Assert.Equal(left.DiagonalStability, pad.LeftDiagonalStability);
            Assert.Equal("", pad.RightDiagonalStability);
            var guide = left.DiagonalCoverageGeometry;
            var (x, y) = Polar(38);
            Assert.True(guide.FillContains(new Point(100 + x * 100, 100 - y * 100)));
            Assert.False(guide.FillContains(new Point(160, 100)));
            Assert.True(guide.IsFrozen);
            Assert.True(left.DiagonalGuideGeometry.IsFrozen);
            Assert.Same(guide, left.DiagonalCoverageGeometry);
            left.DiagonalAngle = 60;
            Assert.NotSame(guide, left.DiagonalCoverageGeometry);
            pad.LinkStickTuning = true;
            pad.ApplyStickLinkCommand.Execute(null);
            Assert.Equal(pad.LeftDiagonalStability, pad.RightDiagonalStability);
            left.DiagonalCoverage = 32;
            Assert.Equal(32, pad.StickConfigs[1].DiagonalCoverage);

            var preset = StickTuningPreset.Capture(left);
            var loaded = JsonSerializer.Deserialize<StickTuningPreset>(JsonSerializer.Serialize(preset));
            var target = new StickConfigItem(1, "Right") { SupportsOutputShape = true };
            loaded.Apply(target);
            Assert.Equal(left.DiagonalStability, target.DiagonalStability);
            target.DiagonalStabilityEnabled = false;
            Assert.False(target.DiagonalStabilityActive);
            Assert.Equal(32, target.DiagonalCoverage);
            Assert.True(target.DiagonalCoverageGeometry.IsEmpty());
            target.ResetDiagonalStabilityCommand.Execute(null);
            Assert.Equal("", target.DiagonalStability);
            Assert.Equal("", JsonSerializer.Deserialize<StickTuningPreset>("{\"Version\":1}").DiagonalStability);
        }

        [Fact]
        public void TuningPageIncludesSettingsAndAngularMonitorOverlay()
        {
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            foreach (string id in new[] { "DiagonalStabilityToggle", "DiagonalCoverage", "DiagonalAngle", "DiagonalSmoothness" })
                Assert.Single(page.Descendants(), e => (string)e.Attribute("AutomationProperties.AutomationId") == id);
            foreach (string name in new[] { "DiagonalCoverageGeometry", "DiagonalCoreGeometry", "DiagonalGuideGeometry" })
                Assert.Single(page.Descendants(), e => (string)e.Attribute("Data") == "{Binding " + name + "}");
        }
    }
}
