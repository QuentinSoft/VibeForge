using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PadForge.Common;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace PadForge.Tests
{
    // Tests the same compiled tuning path used by the gamepad mapper, not the
    // drawing controls. Independent mathematical oracles are distinguished
    // from invariants: symmetry alone cannot prove numerical correctness.
    [Collection("SettingsManagerStatics")]
    public sealed class Dev044StickCalculationAuditTests(ITestOutputHelper output)
    {
        private const int Hz = 1000;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static string N(double value) => value.ToString("R", Inv);
        private static string B(bool value) => value ? "1" : "0";
        private static int Endpoint(int sign) => sign < 0 ? short.MinValue : short.MaxValue;
        private static double Norm(int value) => value == short.MaxValue ? 1 : value / 32768.0;
        private static int Reflect(int value) => value == short.MaxValue ? short.MinValue :
            value == short.MinValue ? short.MaxValue : -value;
        private static string Pair((int X, int Y) p) =>
            FormattableString.Invariant($"({p.X}, {p.Y}) / ({Norm(p.X):F6}, {Norm(p.Y):F6})");
        private static Gamepad Frame(int x, int y) => new()
        {
            ThumbLX = (short)x, ThumbLY = (short)y, ThumbRX = (short)x, ThumbRY = (short)y
        };
        private static (int X, int Y) L(Gamepad p) => (p.ThumbLX, p.ThumbLY);
        private static (int X, int Y) R(Gamepad p) => (p.ThumbRX, p.ThumbRY);
        private static Gamepad Tune(PadSetting ps, int x, int y)
        {
            var p = Frame(x, y);
            InputManager.ApplyPadSettingTuningForTest(ref p, ps);
            return p;
        }

        // Report *every* category/configuration that fails, with bounded
        // examples instead of stopping at the first incorrect sample.
        private sealed class Audit(ITestOutputHelper log, string name)
        {
            private sealed class Issue
            {
                public int Count, WorstCounts;
                public readonly List<string> Examples = new();
            }
            private readonly SortedDictionary<string, Issue> _issues = new();
            private int _checks, _failed;

            public void Equal(string rule, string config, (int X, int Y) raw,
                (int X, int Y) expected, (int X, int Y) actual, int tolerance = 0)
            {
                _checks++;
                int ex = Math.Abs(expected.X - actual.X), ey = Math.Abs(expected.Y - actual.Y);
                int worst = Math.Max(ex, ey);
                if (worst <= tolerance) return;
                Add(rule, config, worst, $"Input {Pair(raw)}. Expected {Pair(expected)}; " +
                    $"actual {Pair(actual)}. Error X={actual.X - expected.X:+0;-0;0}, " +
                    $"Y={actual.Y - expected.Y:+0;-0;0} counts; allowed {tolerance}.");
            }

            public void Rule(bool pass, string rule, string config,
                (int X, int Y) input, (int X, int Y) actual, string expectation)
            {
                _checks++;
                if (!pass) Add(rule, config, 0,
                    $"Input {Pair(input)} produced {Pair(actual)}. Expected: {expectation}.");
            }

            private void Add(string rule, string config, int counts, string example)
            {
                _failed++;
                string key = rule + " | " + config;
                if (!_issues.TryGetValue(key, out var issue))
                    _issues.Add(key, issue = new Issue());
                issue.Count++;
                issue.WorstCounts = Math.Max(issue.WorstCounts, counts);
                if (issue.Examples.Count < 3) issue.Examples.Add(example);
            }

            public void Finish()
            {
                string summary = $"{name}: {_checks:N0} checks, {_checks - _failed:N0} correct, {_failed:N0} incorrect.";
                log.WriteLine(summary);
                foreach (var (key, issue) in _issues)
                {
                    string worst = issue.WorstCounts > 0 ? $"; maximum measured axis error {issue.WorstCounts} counts" : "";
                    log.WriteLine($"FAIL: {key} ({issue.Count:N0} failures{worst})");
                    foreach (string example in issue.Examples) log.WriteLine("  " + example);
                }
                if (_failed > 0)
                {
                    string examples = string.Join(Environment.NewLine, _issues.Take(4)
                        .Select(kv => $"{kv.Key}: {kv.Value.Examples[0]}"));
                    Assert.True(false, summary + Environment.NewLine + examples +
                        Environment.NewLine + "See test output for all affected configurations.");
                }
            }
        }

        [Fact]
        public void Identity_EverySignedAxisValueOnBothSticks()
        {
            var audit = new Audit(output, "Disabled tuning: exhaustive signed 16-bit axis test");
            var ps = new PadSetting();
            for (int i = short.MinValue; i <= short.MaxValue; i++)
            {
                // Both horizontal and vertical axes exercise every possible
                // signed value. Use the other stick to cross-check independence.
                int j = -1 - i;
                var raw = new Gamepad
                {
                    ThumbLX = (short)i, ThumbLY = (short)j, ThumbRX = (short)j, ThumbRY = (short)i
                };
                var actual = raw;
                InputManager.ApplyPadSettingTuningForTest(ref actual, ps);
                audit.Equal("Disabled tuning changed the left stick", "Defaults", L(raw), L(raw), L(actual));
                audit.Equal("Disabled tuning changed the right stick", "Defaults", R(raw), R(raw), R(actual));
            }
            audit.Finish();
        }

        // Independent, closed-form axial contract. Interior quantization may
        // differ by one integer count; neutral and full endpoints may NOT.
        private static int AxialReference(int raw, double deadzone, double anti, double range)
        {
            double magnitude = Math.Abs(Norm(raw));
            if (magnitude <= deadzone) return 0;
            if (magnitude >= range) return Endpoint(Math.Sign(raw));
            double progress = (magnitude - deadzone) / (range - deadzone);
            double result = anti + (1 - anti) * progress;
            return (int)(Math.Sign(raw) * result * short.MaxValue);
        }

        [Fact]
        public void Axial_IndependentNumericOracleAtThresholdsAndAcrossTravel()
        {
            var audit = new Audit(output, "Axial deadzone, anti-deadzone and calibrated travel");
            foreach (double dz in new[] { .125, .20, .50 })
            foreach (double anti in new[] { 0d, .15, .30 })
            foreach (double range in new[] { .75, 1d })
            {
                var ps = new PadSetting
                {
                    LeftThumbDeadZoneShape = ((int)DeadZoneShape.Axial).ToString(Inv),
                    RightThumbDeadZoneShape = ((int)DeadZoneShape.Axial).ToString(Inv),
                    LeftThumbDeadZoneX = N(dz * 100), LeftThumbDeadZoneY = N(dz * 100),
                    RightThumbDeadZoneX = N(dz * 100), RightThumbDeadZoneY = N(dz * 100),
                    LeftThumbAntiDeadZoneX = N(anti * 100), LeftThumbAntiDeadZoneY = N(anti * 100),
                    RightThumbAntiDeadZoneX = N(anti * 100), RightThumbAntiDeadZoneY = N(anti * 100),
                    LeftThumbMaxRangeX = N(range * 100), LeftThumbMaxRangeY = N(range * 100),
                    RightThumbMaxRangeX = N(range * 100), RightThumbMaxRangeY = N(range * 100),
                    LeftThumbMaxRangeXNeg = N(range * 100), LeftThumbMaxRangeYNeg = N(range * 100),
                    RightThumbMaxRangeXNeg = N(range * 100), RightThumbMaxRangeYNeg = N(range * 100)
                };
                string config = FormattableString.Invariant($"DZ {dz:P0}, anti-DZ {anti:P0}, range {range:P0}");
                var samples = new SortedSet<int> { short.MinValue, short.MaxValue, -1, 0, 1 };
                for (int value = -32768; value <= 32767; value += 257) samples.Add(value);
                foreach (int sign in new[] { -1, 1 })
                foreach (double boundary in new[] { dz, range })
                for (int delta = -3; delta <= 3; delta++)
                    samples.Add(Math.Clamp(sign * (int)Math.Round(boundary * 32768) + delta,
                        short.MinValue, short.MaxValue));

                foreach (int x in samples)
                {
                    // A nonzero companion verifies that X is unaffected by Y.
                    var raw = (X: x, Y: Math.Clamp(-x / 2, short.MinValue, short.MaxValue));
                    var expected = (X: AxialReference(raw.X, dz, anti, range),
                                    Y: AxialReference(raw.Y, dz, anti, range));
                    var actual = Tune(ps, raw.X, raw.Y);
                    foreach (var (side, p) in new[] { ("left", L(actual)), ("right", R(actual)) })
                    {
                        // Test each axis independently to avoid a tolerance
                        // on nonzero values inadvertently accepting neutral drift.
                        int tx = expected.X is 0 or short.MinValue or short.MaxValue ? 0 : 1;
                        int ty = expected.Y is 0 or short.MinValue or short.MaxValue ? 0 : 1;
                        audit.Equal("Axial X does not match the mathematical remap (" + side + " stick)",
                            config, raw, (expected.X, 0), (p.X, 0), tx);
                        audit.Equal("Axial Y does not match the mathematical remap (" + side + " stick)",
                            config, raw, (0, expected.Y), (0, p.Y), ty);
                    }
                }
            }
            audit.Finish();
        }

        [Fact]
        public void Geometry_NumericCircleClampSquareAndHybridCorners()
        {
            var audit = new Audit(output, "Output envelope mathematical reference");
            foreach (var shape in new[] { StickOutputShape.Circle, StickOutputShape.Square, StickOutputShape.VerticalHybrid })
            {
                var p = new PadSetting
                {
                    LeftThumbOutputShape = ((int)shape).ToString(Inv),
                    RightThumbOutputShape = ((int)shape).ToString(Inv)
                };
                foreach (int sx in new[] { -1, 1 })
                foreach (int sy in new[] { -1, 1 })
                {
                    // Input well beyond the unit circle guarantees full
                    // corner travel regardless of signed integer rounding.
                    var raw = (X: sx * 25000, Y: sy * 25000);
                    int ex = shape == StickOutputShape.Circle
                        ? sx * (int)Math.Round(32768 / Math.Sqrt(2)) : Endpoint(sx);
                    int ey = shape == StickOutputShape.Circle
                        ? sy * (int)Math.Round(32768 / Math.Sqrt(2)) : Endpoint(sy);
                    var gp = Tune(p, raw.X, raw.Y);
                    int tol = shape == StickOutputShape.Circle ? 1 : 0;
                    audit.Equal("Output envelope has the wrong full diagonal", shape.ToString(), raw, (ex, ey), L(gp), tol);
                    audit.Equal("Right output envelope has the wrong full diagonal", shape.ToString(), raw, (ex, ey), R(gp), tol);
                }
            }

            // Circle formula for non-cardinal angles and several radii,
            // evaluated in double precision before integer conversion.
            var circle = new PadSetting
            {
                LeftThumbOutputShape = ((int)StickOutputShape.Circle).ToString(Inv)
            };
            for (int angle = 0; angle < 360; angle++)
            foreach (double radius in new[] { .2, .5, .8, 1d, 1.2 })
            {
                double theta = angle * Math.PI / 180;
                int x = (int)Math.Clamp(Math.Round(32768 * radius * Math.Cos(theta)), short.MinValue, short.MaxValue);
                int y = (int)Math.Clamp(Math.Round(32768 * radius * Math.Sin(theta)), short.MinValue, short.MaxValue);
                double nx = Norm(x), ny = Norm(y);
                double divisor = Math.Max(1, Math.Sqrt(nx * nx + ny * ny));
                int ex = (int)Math.Clamp(Math.Round(32768 * nx / divisor), short.MinValue, short.MaxValue);
                int ey = (int)Math.Clamp(Math.Round(32768 * ny / divisor), short.MinValue, short.MaxValue);
                var actual = L(Tune(circle, x, y));
                audit.Equal("Circular envelope is not the expected direction-preserving clamp", "Circle", (x, y), (ex, ey), actual, 1);
            }
            audit.Finish();
        }

        [Fact]
        public void DiagonalStability_AnalyticTargetAngleAndCoverage()
        {
            var audit = new Audit(output, "Diagonal target-angle geometry");
            foreach (double target in new[] { 30d, 38d, 45d, 52d, 60d })
            foreach (int sx in new[] { -1, 1 })
            foreach (int sy in new[] { -1, 1 })
            {
                // Coverage 100% and hard blending: angle 45 lies in each
                // selected sector. Expected output follows sin/cos and
                // preserves the original 0.75 radial magnitude.
                var prepared = new PreparedDiagonalStability(new DiagonalStabilityOptions(true, 100, target, 0));
                double x = sx * .75 / Math.Sqrt(2), y = sy * .75 / Math.Sqrt(2);
                var raw = (X: (int)Math.Round(x * 32768), Y: (int)Math.Round(y * 32768));
                double radians = target * Math.PI / 180;
                double ex = sx * .75 * Math.Cos(radians), ey = sy * .75 * Math.Sin(radians);
                DiagonalStability.ApplyNormalized(ref x, ref y, in prepared);
                audit.Equal("The diagonal is not aligned to the requested angle",
                    FormattableString.Invariant($"target {target} degrees"),
                    raw, ((int)Math.Round(ex * 32768), (int)Math.Round(ey * 32768)),
                    ((int)Math.Round(x * 32768), (int)Math.Round(y * 32768)), 0);
                audit.Rule(Math.Abs(Math.Sqrt(x * x + y * y) - .75) < 1e-10,
                    "Diagonal correction changed radial magnitude",
                    FormattableString.Invariant($"target {target} degrees"), raw,
                    ((int)Math.Round(x * 32768), (int)Math.Round(y * 32768)), "original magnitude exactly 0.75 within floating-point precision");
            }
            audit.Finish();
        }

        [Fact]
        public void GainInversionAndTimeSmoothing_IndependentReference()
        {
            var audit = new Audit(output, "Gain, inversion and temporal cleanup");
            foreach (double gain in new[] { .5, 1d, 1.5, 2d })
            foreach (bool invert in new[] { false, true })
            {
                var p = new PadSetting
                {
                    LeftThumbAxisGainX = N(gain * 100), LeftThumbOutputInvertY = B(invert),
                    RightThumbAxisGainX = N(gain * 100), RightThumbOutputInvertY = B(invert)
                };
                foreach (int v in new[] { -32768, -20000, -8192, -1, 0, 1, 8192, 20000, 32767 })
                {
                    var expected = (X: Math.Clamp((int)Math.Round(v * gain), short.MinValue, short.MaxValue),
                        Y: invert ? Math.Clamp(-v, short.MinValue, short.MaxValue) : v);
                    // Inversion of the positive signed endpoint must reach
                    // the negative endpoint (not just -32767).
                    if (invert && v == short.MaxValue) expected.Y = short.MinValue;
                    var actual = Tune(p, v, v);
                    string config = FormattableString.Invariant($"gain X {gain:P0}, invert Y={invert}");
                    audit.Equal("Axis gain/inversion calculation is incorrect (left)", config, (v, v), expected, L(actual), 1);
                    audit.Equal("Axis gain/inversion calculation is incorrect (right)", config, (v, v), expected, R(actual), 1);
                }
            }

            foreach (double tau in new[] { 5d, 10d, 20d })
            foreach (int step in new[] { 1, 2, 5, 10 })
            {
                var p = new PadSetting
                {
                    LeftThumbSmoothingMs = N(tau), RightThumbSmoothingMs = N(tau)
                };
                var session = new InputManager.StickTuningTestSession(p);
                var initial = Frame(0, 0);
                session.Apply(ref initial, 0, Hz);
                for (int t = step; t <= 50; t += step)
                {
                    var actual = Frame(10000, -10000);
                    session.Apply(ref actual, t, Hz);
                    int expected = (int)Math.Round(10000 * (1 - Math.Exp(-t / tau)));
                    string config = FormattableString.Invariant($"smoothing {tau} ms, polling interval {step} ms, elapsed {t} ms");
                    audit.Equal("Smoothing step response differs from the time-constant model", config,
                        (10000, -10000), (expected, -expected), L(actual), 1);
                    audit.Equal("Right smoothing differs from the time-constant model", config,
                        (10000, -10000), (expected, -expected), R(actual), 1);
                }
            }
            audit.Finish();
        }

        // Same tuning on both sticks, no calibration/inversion and symmetric
        // X/Y parameters. A mirror input must mirror the output; the selected
        // shapes are NOT required to produce identical magnitudes.
        private static PadSetting MatrixProfile(DeadZoneShape inner, StickOutputShape outer, int variant)
        {
            var p = new PadSetting();
            p.LeftThumbDeadZoneShape = p.RightThumbDeadZoneShape = ((int)inner).ToString(Inv);
            p.LeftThumbOutputShape = p.RightThumbOutputShape = ((int)outer).ToString(Inv);
            p.LeftThumbDeadZoneX = p.RightThumbDeadZoneX =
                p.LeftThumbDeadZoneY = p.RightThumbDeadZoneY = variant == 0 ? "13.1" : "20";
            if (variant == 1)
            {
                p.LeftThumbInnerArmCurve = p.RightThumbInnerArmCurve =
                    InnerArmCurve.Default.WithEnabled(true).WithPoint(1, 50, 150)
                    .WithEase(true, -35).WithEase(false, 60).ToStorage();
                p.LeftThumbCurveMode = p.RightThumbCurveMode = "1";
                p.LeftThumbRadialCurve = p.RightThumbRadialCurve = "0,0;0.5,0.8;1,1";
                p.LeftThumbDiagonalStability = p.RightThumbDiagonalStability =
                    new DiagonalStabilityOptions(true, 23, 45, 34).ToStorage();
                p.LeftThumbPermanentEdgesEnabled = p.RightThumbPermanentEdgesEnabled = "1";
                p.LeftThumbOuterWidthX = p.RightThumbOuterWidthX =
                    p.LeftThumbOuterWidthY = p.RightThumbOuterWidthY = "38";
            }
            if (variant == 2)
            {
                p.LeftThumbAntiDeadZoneX = p.RightThumbAntiDeadZoneX =
                    p.LeftThumbAntiDeadZoneY = p.RightThumbAntiDeadZoneY = "12";
                p.LeftThumbCenterDeadzoneSmoothing = p.RightThumbCenterDeadzoneSmoothing = "100";
                p.LeftThumbMaxOutput = p.RightThumbMaxOutput = "80";
            }
            return p;
        }

        [Fact]
        public void Geometry_AllInnerAndOuterShapesAcrossEveryDegreeAndMultipleRadii()
        {
            var audit = new Audit(output, "Full directional sweep: each deadzone/output-shape combination");
            string[] name = { "linear / equal deadzones", "custom arms + radial curve + diagonal stability + edges",
                "anti-deadzone + center smoothing + 80% output limit" };
            int profiles = 0;
            foreach (DeadZoneShape inner in Enum.GetValues<DeadZoneShape>())
            foreach (StickOutputShape outer in Enum.GetValues<StickOutputShape>())
            for (int variant = 0; variant < name.Length; variant++)
            {
                var p = MatrixProfile(inner, outer, variant);
                profiles++;
                string config = $"{inner} / {outer} / {name[variant]}";
                int limit = variant == 2 ? 26215 : 32768; // 80% + one rounding count
                var center = Tune(p, 0, 0);
                audit.Equal("Neutral stick produces output", config, (0, 0), (0, 0), L(center));
                audit.Equal("Neutral right stick produces output", config, (0, 0), (0, 0), R(center));

                foreach (int sign in new[] { -1, 1 })
                foreach (bool horizontal in new[] { true, false })
                {
                    int full = Endpoint(sign);
                    var raw = horizontal ? (full, 0) : (0, full);
                    int expected = variant == 2 ? (int)Math.Round(full * .8) : full;
                    var exp = horizontal ? (expected, 0) : (0, expected);
                    var gp = Tune(p, raw.Item1, raw.Item2);
                    // Perpendicular axis remains exact even when output limit is enabled.
                    int tol = variant == 2 ? 1 : 0;
                    foreach (var actual in new[] { L(gp), R(gp) })
                    {
                        audit.Equal("Full cardinal output is not at the configured endpoint",
                            config, raw, exp, actual, tol);
                        audit.Rule(horizontal ? actual.Y == 0 : actual.X == 0,
                            "Full cardinal leaked perpendicular input", config, raw, actual, "exact zero on the perpendicular axis");
                    }
                }

                // First quadrant plus three reflections covers all 360 whole
                // degrees. Multiple radii exercise the center, gate and outer travel.
                foreach (double radius in new[] { .03, .10, .20, .35, .50, .65, .80, .95, 1d })
                for (int degree = 0; degree <= 90; degree++)
                {
                    double radians = degree * Math.PI / 180;
                    int x = (int)Math.Round(32767 * radius * Math.Cos(radians));
                    int y = (int)Math.Round(32767 * radius * Math.Sin(radians));
                    CheckDirections(x, y);
                }
                // Independent square-grid samples cover values outside the
                // circular input envelope, plus corner and near-axis cases.
                var rng = new Random(4401);
                for (int i = 0; i < 128; i++) CheckDirections(rng.Next(0, 32768), rng.Next(0, 32768));
                foreach (int v in new[] { 1, 4096, 8192, 16384, 23170, 30000, 32767 }) CheckDirections(v, v);

                void CheckDirections(int x, int y)
                {
                    var baseline = L(Tune(p, x, y));
                    foreach (int sx in new[] { -1, 1 })
                    foreach (int sy in new[] { -1, 1 })
                    {
                        // +32767 is the positive endpoint; its exact reflected
                        // input is -32768, not -32767. Preserve ordinary sign
                        // symmetry at every interior raw count.
                        var raw = (X: sx < 0 ? Reflect(x) : x, Y: sy < 0 ? Reflect(y) : y);
                        var gp = Tune(p, raw.X, raw.Y);
                        var actual = L(gp);
                        var mirror = (sx < 0 ? Reflect(baseline.X) : baseline.X,
                                      sy < 0 ? Reflect(baseline.Y) : baseline.Y);
                        audit.Equal("Mirrored input produced unequal opposite-direction output",
                            config, raw, mirror, actual, 2);
                        audit.Equal("The two identically configured sticks differ",
                            config, raw, actual, R(gp));
                        audit.Rule(Math.Abs(actual.X) <= limit && Math.Abs(actual.Y) <= limit,
                            "Output exceeded configured envelope", config, raw, actual, $"both magnitudes <= {limit} counts");
                        // Exact cardinals must not leak even at partial travel.
                        if (x == 0 || y == 0)
                            audit.Rule((x != 0 || actual.X == 0) && (y != 0 || actual.Y == 0),
                                "Cardinal input leaked into the other axis", config, raw, actual, "perpendicular axis exactly zero");
                        if (x == y)
                            audit.Rule(Math.Abs(Math.Abs(actual.X) - Math.Abs(actual.Y)) <= 1,
                                "Equal X/Y input is not a 45-degree diagonal", config, raw, actual,
                                "equal normalized X/Y magnitudes (one count for signed endpoint asymmetry)");
                    }
                }
            }
            output.WriteLine($"Configurations swept: {profiles}.");
            audit.Finish();
        }

        [Fact]
        public void ResponseCurves_AllPresetKnotsInBothModes()
        {
            var audit = new Audit(output, "Response curves: authored graph knots");
            // Hard-coded authored knots are independent of the runtime LUT.
            // Test the user-visible preset definitions themselves, not two
            // invocations of the same interpolation routine.
            (string Name, (double X, double Y)[] Knots)[] fixtures =
            {
                ("Linear", new[] { (0d, 0d), (.5, .5), (1d, 1d) }),
                ("Precision", new[] { (0d, 0d), (.25, .1), (.5, .3), (.75, .6), (1d, 1d) }),
                ("Precision Boost", new[] { (0d, 0d), (.25, .1), (.5, .5), (.75, .9), (1d, 1d) }),
                ("Quick Edge", new[] { (0d, 0d), (.5, .5), (.75, .7), (.9, .98), (1d, 1d) }),
                ("Smooth", new[] { (0d, 0d), (.5, .2), (1d, 1d) }),
                ("Aggressive", new[] { (0d, 0d), (.5, .8), (1d, 1d) }),
                ("Custom", new[] { (0d, 0d), (.25, .4), (.5, .6), (.75, .85), (1d, 1d) })
            };
            for (int index = 0; index < fixtures.Length; index++)
            foreach (int mode in new[] { 0, 1 })
            {
                var fixture = fixtures[index];
                string curve = index == 6 ? "0,0;0.25,0.4;0.5,0.6;0.75,0.85;1,1" : StickResponsePresets.Curve(index);
                var p = new PadSetting();
                p.LeftThumbCurveMode = p.RightThumbCurveMode = mode.ToString(Inv);
                p.LeftThumbSensitivityCurveX = p.RightThumbSensitivityCurveX =
                    p.LeftThumbSensitivityCurveY = p.RightThumbSensitivityCurveY = curve;
                p.LeftThumbRadialCurve = p.RightThumbRadialCurve = curve;
                string config = fixture.Name + (mode == 0 ? " / independent axes" : " / radial magnitude");
                foreach (var knot in fixture.Knots)
                foreach (int sign in new[] { -1, 1 })
                foreach (bool horizontal in new[] { true, false })
                {
                    int raw = knot.X == 1 ? Endpoint(sign) : sign * (int)Math.Round(knot.X * 32768);
                    int target = knot.Y == 1 ? Endpoint(sign) : sign * (int)Math.Round(knot.Y * 32767);
                    var input = horizontal ? (raw, 0) : (0, raw);
                    var expected = horizontal ? (target, 0) : (0, target);
                    var result = Tune(p, input.Item1, input.Item2);
                    // At interior knots, raw quantization and LUT sampling
                    // allow four counts (<0.013%); endpoints and zero are exact.
                    int tolerance = knot.X is 0 or 1 ? 0 : 4;
                    foreach (var actual in new[] { L(result), R(result) })
                    {
                        audit.Equal("Response curve missed its authored output", config, input, expected, actual, tolerance);
                        audit.Rule(horizontal ? actual.Y == 0 : actual.X == 0,
                            "Response curve changed an inactive axis", config, input, actual, "perpendicular axis exactly zero");
                    }
                }
            }
            audit.Finish();
        }

        [Fact]
        public void TemporaryEdges_ExpectedButtonPressHoldExpiryAndBothDirections()
        {
            var audit = new Audit(output, "Button-triggered outer edges");
            var p = new PadSetting
            {
                LeftThumbPermanentEdgesEnabled = "0", RightThumbPermanentEdgesEnabled = "0",
                LeftThumbTemporaryEdgesEnabled = "1", RightThumbTemporaryEdgesEnabled = "1",
                LeftThumbTemporaryWidthX = "38", RightThumbTemporaryWidthX = "38",
                LeftThumbTemporaryWidthY = "38", RightThumbTemporaryWidthY = "38",
                LeftThumbTemporaryDurationMs = "150", RightThumbTemporaryDurationMs = "150",
                LeftThumbTemporaryEdgeButton = "0", RightThumbTemporaryEdgeButton = "0"
            };
            foreach (int sign in new[] { -1, 1 })
            foreach (bool horizontal in new[] { true, false })
            {
                var session = new InputManager.StickTuningTestSession(p);
                int full = Endpoint(sign);
                var raw = horizontal ? (full, 1928) : (1928, full);
                var straight = horizontal ? (full, 0) : (0, full);
                foreach (var step in new (int Time, bool Pressed, bool Active)[] { (0, false, false),
                    (10, true, true), (159, true, true), (160, true, false), (161, false, false), (170, true, true) })
                {
                    var sample = Frame(raw.Item1, raw.Item2);
                    if (step.Pressed) sample.Buttons = Gamepad.A;
                    session.Apply(ref sample, step.Time, Hz);
                    var expected = step.Active ? straight : raw;
                    string config = $"button at {step.Time} ms; expected override {(step.Active ? "active" : "inactive")}";
                    audit.Equal("Temporary edge timing or output is incorrect (left)", config, raw, expected, L(sample));
                    audit.Equal("Temporary edge timing or output is incorrect (right)", config, raw, expected, R(sample));
                }
            }
            audit.Finish();
        }

        [Fact]
        public void Cleanup_JitterSelectedAxesAndSnapbackWindow()
        {
            var audit = new Audit(output, "Jitter and anti-snapback sequences");
            for (int axis = 0; axis <= 2; axis++)
            {
                var p = new PadSetting
                {
                    LeftThumbJitterAmount = "1", RightThumbJitterAmount = "1",
                    LeftThumbJitterAxis = axis.ToString(Inv), RightThumbJitterAxis = axis.ToString(Inv)
                };
                var session = new InputManager.StickTuningTestSession(p);
                var first = Frame(5000, -5000);
                session.Apply(ref first, 0, Hz);
                audit.Equal("Jitter filter changed the first sample", $"axes {axis}", (5000, -5000), (5000, -5000), L(first));
                var minor = Frame(5100, -5100);
                session.Apply(ref minor, 1, Hz);
                var expected = (axis is 0 or 2 ? 5000 : 5100, axis is 1 or 2 ? -5000 : -5100);
                audit.Equal("Jitter filter held the wrong selected axes", $"axes {axis}", (5100, -5100), expected, L(minor));
                audit.Equal("Jitter filter differs on the right stick", $"axes {axis}", (5100, -5100), expected, R(minor));
                var full = Frame(short.MaxValue, short.MinValue);
                session.Apply(ref full, 2, Hz);
                audit.Equal("Jitter filter suppressed exact endpoint", $"axes {axis}", (32767, -32768), (32767, -32768), L(full));
                var neutral = Frame(0, 0);
                session.Apply(ref neutral, 3, Hz);
                audit.Equal("Jitter filter did not report release", $"axes {axis}", (0, 0), (0, 0), L(neutral));
            }

            foreach (int sign in new[] { -1, 1 })
            foreach (bool suppress in new[] { false, true })
            {
                var p = new PadSetting
                {
                    LeftThumbAntiSnapbackStrength = suppress ? "100" : "0",
                    RightThumbAntiSnapbackStrength = suppress ? "100" : "0",
                    LeftThumbAntiSnapbackWindowMs = "25", RightThumbAntiSnapbackWindowMs = "25"
                };
                var session = new InputManager.StickTuningTestSession(p);
                var sample = Frame(sign * 28000, 0);
                session.Apply(ref sample, 0, Hz);
                sample = Frame(0, 0);
                session.Apply(ref sample, 5, Hz);
                sample = Frame(-sign * 4000, 800);
                session.Apply(ref sample, 8, Hz);
                var expected = (suppress ? 0 : -sign * 4000, 800);
                audit.Equal("Unexpected rebound after stick release", $"anti-snapback enabled={suppress}", (-sign * 4000, 800), expected, L(sample));
                audit.Equal("Right stick rebound differs", $"anti-snapback enabled={suppress}", (-sign * 4000, 800), expected, R(sample));
                sample = Frame(-sign * 4000, 800);
                session.Apply(ref sample, 31, Hz);
                audit.Equal("Anti-snapback still suppresses input after its window", $"enabled={suppress}", (-sign * 4000, 800), (-sign * 4000, 800), L(sample));
            }
            audit.Finish();
        }

        // Snapshot of the user's attached stick-preset.vibe-stick.json.
        // The file contains tuning only (no hardware offset/range/boundary map).
        private const string ReportedPresetJson = """
{
  "Version": 1,
  "DeadZoneShape": 4,
  "InnerArmCurve": "1;1;0;100;50;100;100;100;0;0;1",
  "DiagonalStability": "1;1;22.7;45;33.8",
  "OutputShape": 3,
  "CurveMode": 1,
  "JitterAxis": 2,
  "InvertX": false,
  "InvertY": false,
  "SensitivityCurveX": "0.000,0.000;1.000,1.000",
  "SensitivityCurveY": "0.000,0.000;1.000,1.000",
  "RadialCurve": "0.000,0.000;0.500,0.800;1.000,1.000",
  "DeadZoneX": 13.100000000000001,
  "DeadZoneY": 13.100000000000001,
  "AntiDeadZoneX": 0,
  "AntiDeadZoneY": 0,
  "Linear": 0,
  "HybridStrength": 100,
  "HybridSideAngle": 33.7,
  "HybridExpansionStart": 65,
  "PermanentEdgesEnabled": true,
  "OuterWidthX": 38,
  "OuterWidthY": 38,
  "MaxOutput": 100,
  "TemporaryEdgesEnabled": false,
  "TemporaryEdgeButton": 0,
  "TemporaryWidthX": 0,
  "TemporaryWidthY": 0,
  "TemporaryDurationMs": 150,
  "GainX": 100,
  "GainY": 100,
  "SmoothingMs": 0,
  "CenterDeadzoneSmoothing": 0,
  "AntiSnapbackStrength": 0,
  "AntiSnapbackWindowMs": 25,
  "JitterAmount": 5
}
""";

        private static StickTuningPreset LoadReportedPreset()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".vibe-stick.json");
            try
            {
                File.WriteAllText(path, ReportedPresetJson);
                return StickTuningPreset.Load(path);
            }
            finally { File.Delete(path); }
        }

        private static PadSetting ReportedProfile()
        {
            // Exercise the real preset loader, apply/capture from the real
            // editor model, then explicitly map every portable tuning field
            // to both engine sticks. Physical calibration remains default.
            var imported = LoadReportedPreset();
            var item = new StickConfigItem(0, "Left") { SupportsOutputShape = true };
            imported.Apply(item);
            var p = StickTuningPreset.Capture(item);
            Assert.Equal(imported.DeadZoneX, p.DeadZoneX, 10);
            Assert.Equal(imported.DeadZoneY, p.DeadZoneY, 10);
            Assert.Equal(imported.OutputShape, p.OutputShape);
            Assert.Equal(imported.DeadZoneShape, p.DeadZoneShape);
            Assert.Equal(imported.CurveMode, p.CurveMode);
            Assert.Equal(imported.PermanentEdgesEnabled, p.PermanentEdgesEnabled);
            Assert.Equal(imported.OuterWidthX, p.OuterWidthX, 10);
            Assert.Equal(imported.OuterWidthY, p.OuterWidthY, 10);
            Assert.Equal(imported.JitterAmount, p.JitterAmount, 10);
            Assert.Equal(imported.JitterAxis, p.JitterAxis);
            var s = new PadSetting();
            s.LeftThumbDeadZoneShape = s.RightThumbDeadZoneShape = p.DeadZoneShape.ToString(Inv);
            s.LeftThumbInnerArmCurve = s.RightThumbInnerArmCurve = p.InnerArmCurve;
            s.LeftThumbDiagonalStability = s.RightThumbDiagonalStability = p.DiagonalStability;
            s.LeftThumbOutputShape = s.RightThumbOutputShape = p.OutputShape.ToString(Inv);
            s.LeftThumbCurveMode = s.RightThumbCurveMode = p.CurveMode.ToString(Inv);
            s.LeftThumbJitterAxis = s.RightThumbJitterAxis = p.JitterAxis.ToString(Inv);
            s.LeftThumbOutputInvertX = s.RightThumbOutputInvertX = B(p.InvertX);
            s.LeftThumbOutputInvertY = s.RightThumbOutputInvertY = B(p.InvertY);
            s.LeftThumbSensitivityCurveX = s.RightThumbSensitivityCurveX = p.SensitivityCurveX;
            s.LeftThumbSensitivityCurveY = s.RightThumbSensitivityCurveY = p.SensitivityCurveY;
            s.LeftThumbRadialCurve = s.RightThumbRadialCurve = p.RadialCurve;
            s.LeftThumbDeadZoneX = s.RightThumbDeadZoneX = N(p.DeadZoneX);
            s.LeftThumbDeadZoneY = s.RightThumbDeadZoneY = N(p.DeadZoneY);
            s.LeftThumbAntiDeadZoneX = s.RightThumbAntiDeadZoneX = N(p.AntiDeadZoneX);
            s.LeftThumbAntiDeadZoneY = s.RightThumbAntiDeadZoneY = N(p.AntiDeadZoneY);
            s.LeftThumbLinear = s.RightThumbLinear = N(p.Linear);
            s.LeftThumbHybridStrength = s.RightThumbHybridStrength = N(p.HybridStrength);
            s.LeftThumbHybridSideAngle = s.RightThumbHybridSideAngle = N(p.HybridSideAngle);
            s.LeftThumbHybridExpansionStart = s.RightThumbHybridExpansionStart = N(p.HybridExpansionStart);
            s.LeftThumbPermanentEdgesEnabled = s.RightThumbPermanentEdgesEnabled = B(p.PermanentEdgesEnabled);
            s.LeftThumbOuterWidthX = s.RightThumbOuterWidthX = N(p.OuterWidthX);
            s.LeftThumbOuterWidthY = s.RightThumbOuterWidthY = N(p.OuterWidthY);
            s.LeftThumbMaxOutput = s.RightThumbMaxOutput = N(p.MaxOutput);
            s.LeftThumbTemporaryEdgesEnabled = s.RightThumbTemporaryEdgesEnabled = B(p.TemporaryEdgesEnabled);
            s.LeftThumbTemporaryEdgeButton = s.RightThumbTemporaryEdgeButton = p.TemporaryEdgeButton.ToString(Inv);
            s.LeftThumbTemporaryWidthX = s.RightThumbTemporaryWidthX = N(p.TemporaryWidthX);
            s.LeftThumbTemporaryWidthY = s.RightThumbTemporaryWidthY = N(p.TemporaryWidthY);
            s.LeftThumbTemporaryDurationMs = s.RightThumbTemporaryDurationMs = p.TemporaryDurationMs.ToString(Inv);
            s.LeftThumbAxisGainX = s.RightThumbAxisGainX = N(p.GainX);
            s.LeftThumbAxisGainY = s.RightThumbAxisGainY = N(p.GainY);
            s.LeftThumbSmoothingMs = s.RightThumbSmoothingMs = N(p.SmoothingMs);
            s.LeftThumbCenterDeadzoneSmoothing = s.RightThumbCenterDeadzoneSmoothing = N(p.CenterDeadzoneSmoothing);
            s.LeftThumbAntiSnapbackStrength = s.RightThumbAntiSnapbackStrength = N(p.AntiSnapbackStrength);
            s.LeftThumbAntiSnapbackWindowMs = s.RightThumbAntiSnapbackWindowMs = N(p.AntiSnapbackWindowMs);
            s.LeftThumbJitterAmount = s.RightThumbJitterAmount = N(p.JitterAmount);
            return s;
        }

        [Fact]
        public void ReportedPreset_FullCardinalsFromScreenshot_NoHistoryAndWithHistory()
        {
            var audit = new Audit(output, "Reported left-side bug: imported preset and exact cardinal endpoints");
            var p = ReportedProfile();
            // The screenshot is rounded to five decimal places:
            // raw X=-1, raw Y=.05884 corresponds to (-32768,1928).
            // Output X=-.99991 corresponds to about -32765. It is
            // NOT equivalent to -32768, even though Y=0.
            output.WriteLine("Fixture: sloped scaled axial, DZ 13.1%, vertical hybrid, radial custom, " +
                "38% permanent edges, diagonal target 45 degrees, 5% jitter. Calibration defaults.");
            Assert.Equal("4", p.LeftThumbDeadZoneShape);
            Assert.Equal("3", p.LeftThumbOutputShape);
            Assert.Equal("1", p.LeftThumbCurveMode);
            Assert.Equal("5", p.LeftThumbJitterAmount);
            foreach (int sign in new[] { -1, 1 })
            foreach (bool horizontal in new[] { true, false })
            foreach (int minor in new[] { -1928, -1024, -1, 0, 1, 1024, 1928 })
            {
                int full = Endpoint(sign);
                var raw = horizontal ? (full, minor) : (minor, full);
                var expected = horizontal ? (full, 0) : (0, full);
                string direction = horizontal ? (sign < 0 ? "LEFT" : "RIGHT") : (sign < 0 ? "DOWN" : "UP");
                var stateless = Tune(p, raw.Item1, raw.Item2);
                if (horizontal && minor == 1928)
                    output.WriteLine($"{direction} screenshot-style sample without history: raw {Pair(raw)}, expected {Pair(expected)}, actual {Pair(L(stateless))}");
                audit.Equal("Full cardinal misses exact endpoint without filter history (left stick)",
                    direction, raw, expected, L(stateless));
                audit.Equal("Full cardinal misses exact endpoint without filter history (right stick)",
                    direction, raw, expected, R(stateless));

                // Approach the edge in different ways. A 5% jitter filter
                // must never hold a stale value when the final output is an
                // exact endpoint or exact zero. Use a fresh session per path.
                foreach (int lead in new[] { 0, 24000, 31500, 32760, 32765 })
                {
                    var session = new InputManager.StickTuningTestSession(p);
                    var initial = Frame(0, 0);
                    session.Apply(ref initial, 0, Hz);
                    var approach = horizontal ? Frame(sign * lead, minor) : Frame(minor, sign * lead);
                    session.Apply(ref approach, 1, Hz);
                    for (int t = 2; t <= 17; t++)
                    {
                        var sample = Frame(raw.Item1, raw.Item2);
                        session.Apply(ref sample, t, Hz);
                        if (horizontal && minor == 1928 && lead == 32765 && t == 2)
                            output.WriteLine($"{direction} after near-endpoint history: raw {Pair(raw)}, expected {Pair(expected)}, actual {Pair(L(sample))}");
                        string config = $"{direction}, approach {lead} counts, held endpoint";
                        audit.Equal("Filter history prevented an exact endpoint (left stick)", config, raw, expected, L(sample));
                        audit.Equal("Filter history prevented an exact endpoint (right stick)", config, raw, expected, R(sample));
                    }
                    var released = Frame(0, 0);
                    session.Apply(ref released, 18, Hz);
                    audit.Equal("Release left residual output", direction, (0, 0), (0, 0), L(released));
                    audit.Equal("Release right residual output", direction, (0, 0), (0, 0), R(released));
                }
            }
            audit.Finish();
        }
    }
}
