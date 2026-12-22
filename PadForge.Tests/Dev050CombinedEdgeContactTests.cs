using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public sealed class Dev050CombinedEdgeContactTests(ITestOutputHelper output)
    {
        private static string N(double n) => n.ToString(CultureInfo.InvariantCulture);
        private static int End(int sign) => sign < 0 ? short.MinValue : short.MaxValue;
        private static (int X, int Y) L(Gamepad gp) => (gp.ThumbLX, gp.ThumbLY);
        private static (int X, int Y) R(Gamepad gp) => (gp.ThumbRX, gp.ThumbRY);
        private static Gamepad Frame(int x, int y) => new()
        {
            ThumbLX = (short)x, ThumbLY = (short)y, ThumbRX = (short)x, ThumbRY = (short)y
        };
        private static Gamepad Tune(PadSetting p, Gamepad frame)
        {
            InputManager.ApplyPadSettingTuningForTest(ref frame, p);
            return frame;
        }
        private static void Equal((int X, int Y) expected, (int X, int Y) actual, string label)
            => Assert.True(expected == actual, $"{label}: expected {expected}, got {actual} (signed 16-bit axes).");

        // Construct a quantized input from independently selected travel and
        // angular ratio; contact occurs at travel 1, not at a particular
        // processed magnitude. All examples here fit the signed-short domain.
        private static Gamepad At(double travel, double ratio, bool horizontal, int sign, int minorSign)
        {
            double major = travel / Math.Sqrt(1 + ratio * ratio);
            int a = (int)Math.Clamp(sign * major * 32768, short.MinValue, short.MaxValue);
            int b = (int)(minorSign * major * ratio * 32768);
            return horizontal ? Frame(a, b) : Frame(b, a);
        }

        private static PadSetting Profile(DeadZoneShape inner, StickOutputShape shape, bool edges, bool advanced)
        {
            var p = new PadSetting
            {
                LeftThumbDeadZoneShape = N((int)inner), RightThumbDeadZoneShape = N((int)inner),
                LeftThumbOutputShape = N((int)shape), RightThumbOutputShape = N((int)shape),
                LeftThumbDeadZoneX = "20", LeftThumbDeadZoneY = "20",
                RightThumbDeadZoneX = "20", RightThumbDeadZoneY = "20",
                LeftThumbPermanentEdgesEnabled = edges ? "1" : "0",
                RightThumbPermanentEdgesEnabled = edges ? "1" : "0",
                LeftThumbOuterWidthX = "38", LeftThumbOuterWidthY = "38",
                RightThumbOuterWidthX = "38", RightThumbOuterWidthY = "38"
            };
            if (advanced)
            {
                p.LeftThumbInnerArmCurve = p.RightThumbInnerArmCurve =
                    InnerArmCurve.Default.WithEnabled(true).WithPoint(1, 50, 150).ToStorage();
                p.LeftThumbCurveMode = p.RightThumbCurveMode = "1";
                p.LeftThumbRadialCurve = p.RightThumbRadialCurve = "0,0;0.5,0.25;1,1";
                p.LeftThumbAxisGainX = p.RightThumbAxisGainX =
                    p.LeftThumbAxisGainY = p.RightThumbAxisGainY = "75";
                p.LeftThumbDiagonalStability = p.RightThumbDiagonalStability =
                    new DiagonalStabilityOptions(true, 100, 38, 0).ToStorage();
                p.LeftThumbMaxOutput = p.RightThumbMaxOutput = "80";
            }
            return p;
        }

        [Fact]
        public void Repro_AxialDeadzoneReducesTheRimMagnitudeButMustNotPreventAnExactLock()
        {
            var raw = At(1, .25, true, -1, 1);
            var baseline = Profile(DeadZoneShape.Axial, StickOutputShape.Default, false, false);
            var processed = Tune(baseline, raw);
            var before = L(processed);
            // This is the defect: the old contact check would see a vector
            // inside the circle because the inner deadzone has shortened it.
            Assert.True((double)before.X * before.X + (double)before.Y * before.Y < 32768d * 32768,
                $"Repro fixture must move inside the circle after inner tuning; got {before}.");
            short oldX = processed.ThumbLX, oldY = processed.ThumbLY;
            StickEdgeTuning.ApplyOuterEdges(ref oldX, ref oldY, 38, 38);
            Equal(before, (oldX, oldY), "Old processed-vector check fails to detect the original rim contact");

            var fixedOutput = Tune(Profile(DeadZoneShape.Axial, StickOutputShape.Default, true, false), raw);
            Equal((short.MinValue, 0), L(fixedOutput), "Combined axial deadzone / edge lock, left stick");
            Equal((short.MinValue, 0), R(fixedOutput), "Combined axial deadzone / edge lock, right stick");
            output.WriteLine($"PASS: calibrated rim {L(raw)}, inner output {before}, final lock {L(fixedOutput)}.");
        }

        [Fact]
        public void EveryInnerAndOuterShapeLocksAtContactAndLeavesInteriorAndOutsideSectorAlone()
        {
            int checks = 0;
            foreach (DeadZoneShape inner in Enum.GetValues<DeadZoneShape>())
            foreach (StickOutputShape outer in Enum.GetValues<StickOutputShape>())
            foreach (bool advanced in new[] { false, true })
            {
                var off = Profile(inner, outer, false, advanced);
                var on = Profile(inner, outer, true, advanced);
                foreach (bool horizontal in new[] { true, false })
                foreach (int sign in new[] { -1, 1 })
                foreach (int minorSign in new[] { -1, 1 })
                {
                    int endpoint = advanced ? (int)Math.Round(End(sign) * .8, MidpointRounding.ToEven) : End(sign);
                    var cardinal = horizontal ? (endpoint, 0) : (0, endpoint);
                    foreach (var sample in new[]
                    {
                        (Travel: 1d, Ratio: .05, Locked: true),
                        (Travel: 1d, Ratio: .25, Locked: true),
                        (Travel: 1d, Ratio: .37, Locked: true),
                        (Travel: .98, Ratio: .25, Locked: false),
                        (Travel: .75, Ratio: .25, Locked: false),
                        (Travel: 1d, Ratio: .45, Locked: false),
                        (Travel: 1d, Ratio: 1d, Locked: false)
                    })
                    {
                        var frame = At(sample.Travel, sample.Ratio, horizontal, sign, minorSign);
                        var expected = Tune(off, frame);
                        var actual = Tune(on, frame);
                        string context = $"{inner} / {outer}, advanced={advanced}, travel={sample.Travel}, ratio={sample.Ratio}, raw={L(frame)}";
                        Equal(sample.Locked ? cardinal : L(expected), L(actual), "Left " + context);
                        Equal(sample.Locked ? cardinal : R(expected), R(actual), "Right " + context);
                        checks += 2;
                    }
                }
            }
            output.WriteLine($"PASS: {checks} exact pipeline comparisons across all inner/output shape combinations, both sticks and all directions (including curve/gain/diagonal/max-output settings).");
        }

        [Fact]
        public void ContactUsesCalibratedRangeBeforeInversionAndNeverUsesTheProcessedRadius()
        {
            // The input's negative X range is 75%. Other directions have
            // independent ranges. The processed output is intentionally far
            // inside the circle: only calibrated input contact matters.
            short x = -18000, y = 3400;
            Assert.True(StickEdgeTuning.TryApplyOuterEdgeContact(ref x, ref y,
                -24576, 4000, 38, 38, 100, 100, 75, 100, true, false));
            Equal((short.MaxValue, 0), (x, y), "Negative-X contact with positive-X inversion");

            x = short.MaxValue; y = 4000;
            Assert.False(StickEdgeTuning.TryApplyOuterEdgeContact(ref x, ref y,
                -21000, 3000, 38, 38, 100, 100, 75, 100, false, false));
            Equal((short.MaxValue, 4000), (x, y), "Interior physical input even if a curve/gain produced full output");

            x = -12000; y = -10000;
            Assert.False(StickEdgeTuning.TryApplyOuterEdgeContact(ref x, ref y,
                short.MinValue, -22000, 38, 38, 100, 100, 100, 100, false, false));
            Equal((-12000, -10000), (x, y), "Outside sector even if inner tuning rotates toward a cardinal");

            x = -100; y = -200;
            Assert.False(StickEdgeTuning.TryApplyOuterEdgeContact(ref x, ref y,
                -32767, 0, 100, 100, 100, 100, 100, 100, false, false));
            Equal((-100, -200), (x, y), "Do not prematurely activate at a partial cardinal");
            output.WriteLine("PASS: physical range, inversion, sector selection and contact are independent of post-deadzone output.");
        }

        [Fact]
        public void TemporaryOverrideUsesSameCombinedLockAndRestoresImmediatelyOnExpiry()
        {
            var p = Profile(DeadZoneShape.SlopedScaledAxial, StickOutputShape.VerticalHybrid, false, true);
            p.LeftThumbTemporaryEdgesEnabled = p.RightThumbTemporaryEdgesEnabled = "1";
            p.LeftThumbTemporaryWidthX = p.RightThumbTemporaryWidthX = "38";
            p.LeftThumbTemporaryWidthY = p.RightThumbTemporaryWidthY = "38";
            p.LeftThumbTemporaryDurationMs = p.RightThumbTemporaryDurationMs = "150";
            var baseline = Profile(DeadZoneShape.SlopedScaledAxial, StickOutputShape.VerticalHybrid, false, true);
            foreach (bool horizontal in new[] { false, true })
            foreach (int sign in new[] { -1, 1 })
            {
                var session = new InputManager.StickTuningTestSession(p);
                var contact = At(1, .25, horizontal, sign, 1);
                var interior = At(.90, .25, horizontal, sign, 1);
                int capped = (int)Math.Round(End(sign) * .8, MidpointRounding.ToEven);
                var expectedCardinal = horizontal ? (capped, 0) : (0, capped);
                foreach (var step in new[]
                {
                    (Time: 0, Press: false, Active: false, Input: contact, Lock: false),
                    (Time: 10, Press: true, Active: true, Input: contact, Lock: true),
                    (Time: 11, Press: false, Active: true, Input: interior, Lock: false),
                    (Time: 12, Press: false, Active: true, Input: contact, Lock: true),
                    (Time: 160, Press: false, Active: false, Input: contact, Lock: false)
                })
                {
                    var input = step.Input;
                    input.Buttons = step.Press ? Gamepad.A : (ushort)0;
                    var expected = Tune(baseline, input);
                    session.Apply(ref input, step.Time, 1000);
                    Equal(step.Lock ? expectedCardinal : L(expected), L(input), $"Temporary combined left at {step.Time}ms");
                    Equal(step.Lock ? expectedCardinal : R(expected), R(input), $"Temporary combined right at {step.Time}ms");
                    Assert.Equal(step.Active ? 3 : 0, session.TemporaryEdgeMask);
                }
            }
            output.WriteLine("PASS: temporary combined contact, release toward center, recontact, and expiry.");
        }

        [Fact]
        public void PhysicalRimLockOverridesFilterLagWithoutLatchingOrChangingFilterHistory()
        {
            var on = Profile(DeadZoneShape.Axial, StickOutputShape.Circle, true, false);
            var off = Profile(DeadZoneShape.Axial, StickOutputShape.Circle, false, false);
            foreach (var p in new[] { on, off })
            {
                p.LeftThumbSmoothingMs = p.RightThumbSmoothingMs = "20";
                p.LeftThumbJitterAmount = p.RightThumbJitterAmount = "5";
                p.LeftThumbJitterAxis = p.RightThumbJitterAxis = "2";
            }
            var enabled = new InputManager.StickTuningTestSession(on);
            var disabled = new InputManager.StickTuningTestSession(off);
            foreach (var step in new[]
            {
                (Time: 0, Input: Frame(0, 0), Lock: false),
                (Time: 1, Input: At(.90, .25, true, -1, 1), Lock: false),
                (Time: 2, Input: At(1, .25, true, -1, 1), Lock: true),
                (Time: 3, Input: At(.98, .25, true, -1, 1), Lock: false),
                (Time: 4, Input: At(1, .25, true, -1, 1), Lock: true),
                (Time: 5, Input: Frame(0, 0), Lock: false)
            })
            {
                var a = step.Input;
                var b = step.Input;
                enabled.Apply(ref a, step.Time, 1000);
                disabled.Apply(ref b, step.Time, 1000);
                Equal(step.Lock ? (short.MinValue, 0) : L(b), L(a), $"Left rim/cleanup t={step.Time}ms");
                Equal(step.Lock ? (short.MinValue, 0) : R(b), R(a), $"Right rim/cleanup t={step.Time}ms");
            }
            output.WriteLine("PASS: lock uses calibrated physical contact even with temporal filters; release matches unchanged filter history.");
        }

        [Fact]
        public void PreviousSlopedHybridPresetAndMonitorDiagnosticUseTheSameFinalCardinalLock()
        {
            // Representative settings from the previous signed-axis bug
            // report, without temporal jitter to isolate geometry.
            var p = Profile(DeadZoneShape.SlopedScaledAxial, StickOutputShape.VerticalHybrid, true, false);
            p.LeftThumbDeadZoneX = p.RightThumbDeadZoneX = p.LeftThumbDeadZoneY = p.RightThumbDeadZoneY = "13.1";
            p.LeftThumbCurveMode = p.RightThumbCurveMode = "1";
            p.LeftThumbRadialCurve = p.RightThumbRadialCurve = "0,0;0.264,0.461;1,1";
            p.LeftThumbHybridSideAngle = p.RightThumbHybridSideAngle = "33.7";
            p.LeftThumbCenterOffsetX = "-0.4"; p.LeftThumbCenterOffsetY = "-1.2";
            var raw = Frame(short.MinValue, -9637);
            Equal((short.MinValue, 0), L(Tune(p, raw)), "Previous sloped/hybrid profile, calibrated left rim");

            var vm = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var item = vm.StickConfigs[0];
            item.DeadZoneShape = DeadZoneShape.Axial;
            item.DeadZoneX = item.DeadZoneY = 20;
            item.OutputShape = StickOutputShape.VerticalHybrid;
            item.PermanentEdgesEnabled = true;
            item.OuterWidthX = item.OuterWidthY = 38;
            var contact = At(1, .25, true, -1, 1);
            vm.UpdateDeviceState(contact);
            Equal((short.MinValue, 0), (item.RawX, item.RawY), "Fallback monitor");
            using var doc = JsonDocument.Parse(StickMonitorDiagnostic.Capture(item));
            var replay = doc.RootElement.GetProperty("StatelessPreview");
            Assert.True(replay.GetProperty("OuterEdgeContactLocked").GetBoolean());
            foreach (string stage in new[] { "AfterOuterEdges", "AfterDiagonalStability", "AfterOutputShape", "AfterMaxOutput" })
            {
                var pair = replay.GetProperty(stage);
                Equal((short.MinValue, 0), (pair.GetProperty("X").GetInt32(), pair.GetProperty("Y").GetInt32()), stage);
            }
            output.WriteLine("PASS: reported sloped/hybrid profile, fallback monitor and diagnostic all retain exact cardinal output.");
        }

        [Fact]
        public void OuterEdgeWidthsDoNotPinchTheDrawnOutputEnvelope()
        {
            foreach (var shape in new[] { StickOutputShape.Circle, StickOutputShape.Square, StickOutputShape.VerticalHybrid })
            {
                var item = new StickConfigItem(0, "Left")
                {
                    SupportsOutputShape = true, OutputShape = shape,
                    PermanentEdgesEnabled = false
                };
                var before = item.OutputBoundaryPoints.ToArray();
                Assert.NotEmpty(before);
                item.OuterWidthX = item.OuterWidthY = 38;
                item.PermanentEdgesEnabled = true;
                Assert.Equal(before, item.OutputBoundaryPoints.ToArray());
                item.TemporaryWidthX = 25; item.TemporaryWidthY = 60;
                item.TemporaryEdgesEnabled = true;
                item.TemporaryEdgesActive = true;
                Assert.Equal(before, item.OutputBoundaryPoints.ToArray());
                item.TemporaryEdgesActive = false;
                Assert.Equal(before, item.OutputBoundaryPoints.ToArray());
            }
            output.WriteLine("PASS: the reference shape remains intact when either edge mode activates.");
        }
    }
}
