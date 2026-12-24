using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.Services;
using Xunit;
using Xunit.Abstractions;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public sealed class Dev072DirectionalCalibrationTests(ITestOutputHelper output)
    {
        private static string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        private static short Q(double value) => (short)Math.Clamp(Math.Round(value * (value < 0 ? 32768 : 32767)), -32768, 32767);
        private static short Reference(short value, double negative, double positive)
        {
            double width = (value < 0 ? negative : positive) / 100;
            if (width <= 0) return value;
            double magnitude = value == short.MaxValue ? 1 : Math.Abs(value / 32768.0);
            if (magnitude <= width) return 0;
            if (magnitude >= 1) return value < 0 ? short.MinValue : short.MaxValue;
            return (short)(Math.Sign(value) * (magnitude - width) / (1 - width) * 32767);
        }

        [Fact]
        public void IndependentAxialWidthsMatchNumericOracleAcrossQuadrantsAndBothSticks()
        {
            var issues = new List<string>();
            int checks = 0, failures = 0;
            foreach (var widths in new[] {
                new DirectionalDeadzoneOptions(true, 10, 30, 20, 40),
                new DirectionalDeadzoneOptions(true, 0, 12.5, 37.5, 62.5),
                new DirectionalDeadzoneOptions(true, 71, 3, 5, 51) })
            {
                var other = new DirectionalDeadzoneOptions(true, widths.Right, widths.Left, widths.Down, widths.Up);
                var p = new PadSetting
                {
                    LeftThumbDeadZoneShape = N((int)DeadZoneShape.Axial),
                    RightThumbDeadZoneShape = N((int)DeadZoneShape.Axial),
                    LeftThumbDeadZoneX = "8", LeftThumbDeadZoneY = "9",
                    RightThumbDeadZoneX = "8", RightThumbDeadZoneY = "9",
                    LeftThumbDirectionalDeadzone = widths.ToStorage(), RightThumbDirectionalDeadzone = other.ToStorage()
                };
                var samples = new SortedSet<short> { short.MinValue, short.MaxValue, -1, 0, 1 };
                for (int i = -32768; i <= 32767; i += 1024) samples.Add((short)i);
                foreach (double w in new[] { widths.Left, widths.Right, widths.Up, widths.Down })
                foreach (int sign in new[] { -1, 1 })
                for (int d = -2; d <= 2; d++)
                    samples.Add((short)Math.Clamp(sign * (int)Math.Round(w * 32768 / 100) + d, -32768, 32767));

                foreach (short x in samples)
                foreach (short y in samples)
                {
                    var g = new Gamepad { ThumbLX = x, ThumbLY = y, ThumbRX = y, ThumbRY = x,
                        Buttons = Gamepad.A | Gamepad.LEFT_SHOULDER, LeftTrigger = 1234, RightTrigger = 60000 };
                    InputManager.ApplyPadSettingTuningForTest(ref g, p);
                    Check("left X", x, Reference(x, widths.Left, widths.Right), g.ThumbLX);
                    Check("left Y", y, Reference(y, widths.Down, widths.Up), g.ThumbLY);
                    Check("right X", y, Reference(y, other.Left, other.Right), g.ThumbRX);
                    Check("right Y", x, Reference(x, other.Down, other.Up), g.ThumbRY);
                    if (g.Buttons != (Gamepad.A | Gamepad.LEFT_SHOULDER) || g.LeftTrigger != 1234 || g.RightTrigger != 60000)
                        Assert.Fail("Directional stick tuning unexpectedly changed buttons or triggers.");

                    void Check(string axis, short input, short expected, short actual)
                    {
                        checks++;
                        int tolerance = expected is 0 or short.MinValue or short.MaxValue ? 0 : 1;
                        if (Math.Abs((int)expected - actual) <= tolerance) return;
                        failures++;
                        if (issues.Count < 20) issues.Add($"Width L/R/U/D {widths.Left}/{widths.Right}/{widths.Up}/{widths.Down}%; {axis}, input {input}, expected {expected}, observed {actual}, tolerance {tolerance} count(s).");
                    }
                }
            }
            output.WriteLine($"Directional oracle: {checks:N0} axis checks, {failures:N0} incorrect.");
            foreach (string issue in issues) output.WriteLine("FAIL: " + issue);
            Assert.True(failures == 0, $"{failures} directional axis mismatches.\n" + string.Join("\n", issues));
        }

        [Fact]
        public void DisabledDirectionalAndAdaptiveOptionsPreserveSharedLegacyTuningAfterXmlRoundTrip()
        {
            var baseline = new PadSetting { LeftThumbDeadZoneX = "15", LeftThumbDeadZoneY = "20" };
            var candidate = baseline.CloneDeep();
            candidate.LeftThumbDirectionalDeadzone = new DirectionalDeadzoneOptions(false, 50, 25, 30, 60).ToStorage();
            candidate.LeftThumbAdaptiveSmoothing = new AdaptiveSmoothingOptions(false, 4, 7, 2).ToStorage();
            using var stream = new MemoryStream();
            var serializer = new XmlSerializer(typeof(PadSetting));
            serializer.Serialize(stream, candidate);
            stream.Position = 0;
            var restored = (PadSetting)serializer.Deserialize(stream);
            Assert.False(DirectionalDeadzoneOptions.Parse(restored.LeftThumbDirectionalDeadzone).Enabled);
            Assert.False(AdaptiveSmoothingOptions.Parse(restored.LeftThumbAdaptiveSmoothing).Enabled);
            Assert.Equal(50d, DirectionalDeadzoneOptions.Parse(restored.LeftThumbDirectionalDeadzone).Left);
            var expected = new InputManager.StickTuningTestSession(baseline);
            var actual = new InputManager.StickTuningTestSession(restored);
            int i = 0;
            for (int raw = -32768; raw <= 32767; raw += 113)
            {
                var a = new Gamepad { ThumbLX = (short)raw, ThumbLY = (short)(-1 - raw) };
                var b = a;
                expected.Apply(ref a, ++i, 1000); actual.Apply(ref b, i, 1000);
                Assert.True(a.ThumbLX == b.ThumbLX && a.ThumbLY == b.ThumbLY,
                    $"Disabled directional/adaptive options changed legacy input {raw}: expected ({a.ThumbLX}, {a.ThumbLY}), got ({b.ThumbLX}, {b.ThumbLY}).");
            }
        }

        [Fact]
        public void DirectionalFieldsRejectInvalidStorageAndPersistIndependently()
        {
            Assert.False(DirectionalDeadzoneOptions.TryParse("1;1;NaN;2;3;4", out _));
            Assert.False(DirectionalDeadzoneOptions.TryParse("1;1;101;2;3;4", out _));
            Assert.False(AdaptiveSmoothingOptions.TryParse("1;1;0;2;1", out _));
            var p = new PadSetting();
            long before = p.GetGamepadTuningRevision();
            p.LeftThumbDirectionalDeadzone = new DirectionalDeadzoneOptions(true, 3.25, 4.5, 6, 8).ToStorage();
            p.RightThumbAdaptiveSmoothing = new AdaptiveSmoothingOptions(true, 3, 4, 1).ToStorage();
            Assert.True(p.GetGamepadTuningRevision() > before, "New settings must invalidate the compiled tuning cache.");
            var copy = p.CloneDeep();
            Assert.Equal(p.LeftThumbDirectionalDeadzone, copy.LeftThumbDirectionalDeadzone);
            Assert.Equal(p.RightThumbAdaptiveSmoothing, copy.RightThumbAdaptiveSmoothing);
            Assert.False(DirectionalDeadzoneOptions.Parse(copy.RightThumbDirectionalDeadzone).Enabled);
            Assert.False(AdaptiveSmoothingOptions.Parse(copy.LeftThumbAdaptiveSmoothing).Enabled);
        }

        private static StickTraceDocument CalibrationTrace(bool missingLeft = false, bool right = false)
        {
            const double cx = .025, cy = -.02, left = .84, r = .91, up = .88, down = .78;
            var frames = new StickTraceFrame[4001];
            for (int i = 0; i < frames.Length; i++)
            {
                double t = i * .005, x = cx, y = cy;
                if (t >= 3 && t < 10)
                {
                    double a = (t - 3) / 7 * 2 * Math.PI, aX = Math.Cos(a), aY = Math.Sin(a);
                    x += aX * (aX < 0 ? left : r); y += aY * (aY < 0 ? down : up);
                }
                else if (t >= 10 && t < 12 && !missingLeft) x -= left;
                else if (t >= 12 && t < 14) x += r;
                else if (t >= 14 && t < 16) y += up;
                else if (t >= 16 && t < 18) y -= down;
                var point = new TracePoint(Q(x), Q(y));
                var p = right ? new Gamepad { ThumbRX = point.X, ThumbRY = point.Y } :
                    new Gamepad { ThumbLX = point.X, ThumbLY = point.Y };
                var lane = TracePad.From(p);
                frames[i] = new(i * 5, right ? default : point, right ? point : default, lane, lane);
            }
            return new(1, 1000, "synthetic calibration", "Completed", frames, "Calibration");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CalibrationRecoversKnownCenterAndAsymmetricTravelWithoutEditingOtherStick(bool right)
        {
            var p = new PadSetting();
            var doc = CalibrationTrace(right: right);
            string unchanged = p.ComputeChecksum();
            var correction = StickCalibration.Recommend(doc, p, right);
            Assert.Equal(unchanged, p.ComputeChecksum());
            double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
            void Near(string label, double expected, string actual) =>
                Assert.True(Math.Abs(expected - D(actual)) < .1, $"{label}: expected {expected}%, observed {actual}%.");
            Near("X center correction", -2.5, correction.OffsetX); Near("Y center correction", 2, correction.OffsetY);
            Near("left travel", 84, correction.RangeXNeg); Near("right travel", 91, correction.RangeX);
            Near("up travel", 88, correction.RangeY); Near("down travel", 78, correction.RangeYNeg);
            var otherBefore = StickCalibration.Read(p, !right);
            correction.Write(p, right);
            Assert.Equal(otherBefore, StickCalibration.Read(p, !right));
            var tuned = StickTraceAnalysis.Replay(doc, p, right);
            Assert.Equal(new TracePoint(0, 0), tuned[20]);
            output.WriteLine("Recovered synthetic center and asymmetric cardinal travel; corrected rest is exactly neutral.");
        }

        [Fact]
        public void CalibrationRejectsMissingCardinalAndIncompleteCapture()
        {
            var p = new PadSetting();
            var ex = Assert.Throws<InvalidOperationException>(() => StickCalibration.Recommend(CalibrationTrace(missingLeft: true), p, false));
            Assert.Contains("cardinal", ex.Message, StringComparison.OrdinalIgnoreCase);
            var partial = CalibrationTrace() with { Completion = "Stopped early" };
            Assert.Contains("Incomplete", Assert.Throws<InvalidOperationException>(() => StickCalibration.Recommend(partial,p,false)).Message);
        }
    }
}
